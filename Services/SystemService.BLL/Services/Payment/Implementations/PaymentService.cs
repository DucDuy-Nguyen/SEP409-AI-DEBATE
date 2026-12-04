using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using PayOS.Models.Webhooks;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Identity;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.Identity.Interfaces;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Payment;
using SystemService.DAL.Repositories.Identity.Interfaces;
using SystemService.DAL.Repositories.Payment.Interfaces;

namespace SystemService.BLL.Services.Payment.Implementations
{
    public class PaymentService : IPaymentService
    {
        private static long _lastOrderCode = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        private readonly SystemDbContext _context;
        private readonly IWalletRepository _walletRepository;
        private readonly ICreditPackageRepository _packageRepository;
        private readonly IPaymentRepository _paymentRepository;
        private readonly IPaymentGateway _paymentGateway;
        private readonly IConfiguration _configuration;
        private readonly ILogger<PaymentService> _logger;
        private readonly IRewardRepository? _rewardRepository;
        private readonly ICreditRealtimeNotifier? _creditNotifier;
        private readonly IServicePackageRepository? _servicePackageRepository;
        private readonly IEntitlementRepository? _entitlementRepository;
        private readonly INotificationService? _notifications;
        private readonly IAuditMonitoringService? _auditMonitoring;
        private readonly IUserRepository? _userRepository;

        public PaymentService(
            SystemDbContext context,
            IWalletRepository walletRepository,
            ICreditPackageRepository packageRepository,
            IPaymentRepository paymentRepository,
            IPaymentGateway paymentGateway,
            IConfiguration configuration,
            ILogger<PaymentService> logger,
            IRewardRepository? rewardRepository = null,
            ICreditRealtimeNotifier? creditNotifier = null,
            IServicePackageRepository? servicePackageRepository = null,
            IEntitlementRepository? entitlementRepository = null,
            INotificationService? notifications = null,
            IAuditMonitoringService? auditMonitoring = null,
            IUserRepository? userRepository = null)
        {
            _context = context;
            _notifications = notifications;
            _auditMonitoring = auditMonitoring;
            _walletRepository = walletRepository;
            _packageRepository = packageRepository;
            _paymentRepository = paymentRepository;
            _paymentGateway = paymentGateway;
            _configuration = configuration;
            _logger = logger;
            _rewardRepository = rewardRepository;
            _creditNotifier = creditNotifier;
            _servicePackageRepository = servicePackageRepository;
            _entitlementRepository = entitlementRepository;
            _userRepository = userRepository;
        }

        private async Task<ApiResponse<PaymentLinkResponse>?> EnsureUserHasPackageRoleAsync(
            int userId,
            bool isOrganizerPackage,
            CancellationToken cancellationToken)
        {
            if (_userRepository == null) return null;

            var user = await _userRepository.GetUserWithRolesAsync(userId, cancellationToken);
            if (user == null)
            {
                return ApiResponse<PaymentLinkResponse>.FailureResponse("User not found.");
            }

            var roleNames = user.UserRoles
                .Where(ur => ur.Role != null)
                .Select(ur => ur.Role.RoleName)
                .ToList();

            bool isAdmin = roleNames.Any(r =>
                string.Equals(r, "Admin", StringComparison.OrdinalIgnoreCase));
            if (isAdmin) return null;

            if (isOrganizerPackage)
            {
                bool isOrganizer = roleNames.Any(r =>
                    string.Equals(r, "Organizer", StringComparison.OrdinalIgnoreCase));
                if (!isOrganizer)
                {
                    return ApiResponse<PaymentLinkResponse>.FailureWithCode(
                        "Chỉ tài khoản Người tổ chức (Organizer) mới có thể mua gói tổ chức cuộc thi.",
                        "FORBIDDEN_PACKAGE_WORKSPACE");
                }
                if (OrganizerVerificationStatuses.IsBlockedFromOrganizerActions(user.OrganizerVerificationStatus))
                {
                    return ApiResponse<PaymentLinkResponse>.FailureWithCode(
                        "Tài khoản Organizer cần hoàn tất xác minh hồ sơ và được Quản trị viên phê duyệt trước khi mua gói tổ chức giải.",
                        "ORGANIZER_VERIFICATION_REQUIRED");
                }
            }
            else
            {
                bool isDebater = roleNames.Any(r =>
                    string.Equals(r, "Debater", StringComparison.OrdinalIgnoreCase));
                if (!isDebater)
                {
                    return ApiResponse<PaymentLinkResponse>.FailureWithCode(
                        "Chỉ tài khoản Người tranh biện (Debater) mới có thể mua gói lượt AI Debate.",
                        "FORBIDDEN_PACKAGE_WORKSPACE");
                }
            }

            return null;
        }

        public Task<ApiResponse<CustomDebatePassesQuoteResponse>> GetCustomDebatePassesQuoteAsync(
            decimal amountVnd,
            CancellationToken cancellationToken = default)
        {
            var validationError = ValidateCustomDebatePassesAmount(amountVnd, out int grantedPasses);
            if (validationError != null)
            {
                return Task.FromResult(ApiResponse<CustomDebatePassesQuoteResponse>.FailureResponse(validationError));
            }

            return Task.FromResult(ApiResponse<CustomDebatePassesQuoteResponse>.SuccessResponse(
                new CustomDebatePassesQuoteResponse
                {
                    AmountVnd = amountVnd,
                    UnitPriceVnd = PackageConstants.CustomPassUnitPriceVnd,
                    GrantedPasses = grantedPasses,
                    Currency = "VND",
                    MinAmountVnd = PackageConstants.CustomPassMinAmountVnd,
                    MaxAmountVnd = PackageConstants.CustomPassMaxAmountVnd,
                    StepAmountVnd = PackageConstants.CustomPassUnitPriceVnd,
                    MinPasses = PackageConstants.CustomPassMinUses,
                    MaxPasses = PackageConstants.CustomPassMaxUses
                },
                "Tính báo giá mua lượt AI Debate tự do thành công."));
        }

        public async Task<ApiResponse<PaymentLinkResponse>> CreatePackagePurchasePaymentAsync(
            int userId,
            PackagePurchaseRequest request,
            CancellationToken cancellationToken = default)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.PackageCode))
            {
                return ApiResponse<PaymentLinkResponse>.FailureResponse("PackageCode is required.");
            }

            if (_servicePackageRepository == null)
            {
                return ApiResponse<PaymentLinkResponse>.FailureResponse("ServicePackage repository is not configured.");
            }

            var package = await _servicePackageRepository.GetActiveByCodeAsync(request.PackageCode, cancellationToken);
            if (package == null)
            {
                return ApiResponse<PaymentLinkResponse>.FailureResponse("Service package not found or is currently inactive.");
            }

            if (!TryResolveRedirectUrls(request.FrontendOrigin, out var returnUrl, out var cancelUrl, out var originError))
            {
                return ApiResponse<PaymentLinkResponse>.FailureResponse(originError!);
            }

            bool isOrganizer = string.Equals(package.PackageType, PackageConstants.PackageTypeOrganizer, StringComparison.OrdinalIgnoreCase);
            var roleCheckError = await EnsureUserHasPackageRoleAsync(userId, isOrganizer, cancellationToken);
            if (roleCheckError != null)
            {
                return roleCheckError;
            }

            string purpose = isOrganizer ? PackageConstants.PurposeOrganizerPackage : PackageConstants.PurposeDebaterPackage;
            string entitlementType = isOrganizer ? PackageConstants.EntitlementTypeOrganizerRight : PackageConstants.EntitlementTypeDebatePass;

            long orderCode = GenerateUniqueOrderCode();
            var payment = new PaymentTransaction
            {
                UserId = userId,
                WalletId = null,
                PackageId = null,
                ServicePackageId = package.PackageId,
                PaymentPurpose = purpose,
                PurchasedUses = package.GrantedUses,
                EntitlementType = entitlementType,
                CompetitionScale = package.CompetitionScale,
                PriceVndSnapshot = package.PriceVnd,
                Amount = package.PriceVnd,
                Currency = "VND",
                CreditAmount = 0,
                Provider = _paymentGateway.ProviderName,
                ProviderOrderCode = orderCode,
                Status = "Pending",
                CreatedAt = DateTime.UtcNow
            };

            await _paymentRepository.CreateAsync(payment, cancellationToken);

            var desc = $"ADPP {package.PackageCode}";
            if (desc.Length > 25)
            {
                desc = desc[..25];
            }

            var gatewayResult = await _paymentGateway.CreatePaymentLinkAsync(new PaymentLinkArgs
            {
                OrderCode = orderCode,
                Amount = package.PriceVnd,
                Description = desc,
                ReturnUrl = returnUrl,
                CancelUrl = cancelUrl
            }, cancellationToken);

            var response = new PaymentLinkResponse
            {
                PaymentId = payment.PaymentId,
                ProviderOrderCode = payment.ProviderOrderCode,
                Amount = payment.Amount,
                PriceVndSnapshot = payment.PriceVndSnapshot,
                Currency = payment.Currency,
                CreditAmount = 0,
                PurchasedUses = payment.PurchasedUses,
                PaymentPurpose = payment.PaymentPurpose,
                EntitlementType = payment.EntitlementType,
                PackageCode = package.PackageCode,
                PackageName = package.PackageName,
                CompetitionScale = payment.CompetitionScale,
                Provider = payment.Provider,
                TopUpType = isOrganizer ? "OrganizerPackage" : "DebaterPackage",
                Status = payment.Status,
                CheckoutUrl = gatewayResult.CheckoutUrl,
                QrCode = gatewayResult.QrCode
            };

            if (!gatewayResult.Success)
            {
                _logger.LogWarning("Package payment link creation returned warning/error: {Error}", gatewayResult.ErrorMessage);
                return ApiResponse<PaymentLinkResponse>.SuccessResponse(response, $"Payment created pending gateway confirmation: {gatewayResult.ErrorMessage}");
            }

            return ApiResponse<PaymentLinkResponse>.SuccessResponse(response, "Package payment link created successfully.");
        }

        public async Task<ApiResponse<PaymentLinkResponse>> CreateCustomDebatePassesPaymentAsync(
            int userId,
            CustomDebatePassesRequest request,
            CancellationToken cancellationToken = default)
        {
            if (request == null)
            {
                return ApiResponse<PaymentLinkResponse>.FailureResponse("Request body is required.");
            }

            var roleCheckError = await EnsureUserHasPackageRoleAsync(userId, false, cancellationToken);
            if (roleCheckError != null)
            {
                return roleCheckError;
            }

            var validationError = ValidateCustomDebatePassesAmount(request.AmountVnd, out int grantedPasses);
            if (validationError != null)
            {
                return ApiResponse<PaymentLinkResponse>.FailureResponse(validationError);
            }

            if (!TryResolveRedirectUrls(request.FrontendOrigin, out var returnUrl, out var cancelUrl, out var originError))
            {
                return ApiResponse<PaymentLinkResponse>.FailureResponse(originError!);
            }

            long orderCode = GenerateUniqueOrderCode();
            var payment = new PaymentTransaction
            {
                UserId = userId,
                WalletId = null,
                PackageId = null,
                ServicePackageId = null,
                PaymentPurpose = PackageConstants.PurposeCustomDebatePasses,
                PurchasedUses = grantedPasses,
                EntitlementType = PackageConstants.EntitlementTypeDebatePass,
                CompetitionScale = null,
                PriceVndSnapshot = request.AmountVnd,
                Amount = request.AmountVnd,
                Currency = "VND",
                CreditAmount = 0,
                Provider = _paymentGateway.ProviderName,
                ProviderOrderCode = orderCode,
                Status = "Pending",
                CreatedAt = DateTime.UtcNow
            };

            await _paymentRepository.CreateAsync(payment, cancellationToken);

            var gatewayResult = await _paymentGateway.CreatePaymentLinkAsync(new PaymentLinkArgs
            {
                OrderCode = orderCode,
                Amount = request.AmountVnd,
                Description = $"ADPP {grantedPasses} DebatePass",
                ReturnUrl = returnUrl,
                CancelUrl = cancelUrl
            }, cancellationToken);

            var response = new PaymentLinkResponse
            {
                PaymentId = payment.PaymentId,
                ProviderOrderCode = payment.ProviderOrderCode,
                Amount = payment.Amount,
                PriceVndSnapshot = payment.PriceVndSnapshot,
                Currency = payment.Currency,
                CreditAmount = 0,
                PurchasedUses = grantedPasses,
                PaymentPurpose = payment.PaymentPurpose,
                EntitlementType = payment.EntitlementType,
                PackageCode = "CUSTOM_DEBATE_PASSES",
                PackageName = $"Mua {grantedPasses} lượt AI Debate tự do",
                Provider = payment.Provider,
                TopUpType = "CustomDebatePasses",
                UnitPriceVnd = PackageConstants.CustomPassUnitPriceVnd,
                Status = payment.Status,
                CheckoutUrl = gatewayResult.CheckoutUrl,
                QrCode = gatewayResult.QrCode
            };

            if (!gatewayResult.Success)
            {
                _logger.LogWarning("Custom debate passes payment link creation returned warning/error: {Error}", gatewayResult.ErrorMessage);
                return ApiResponse<PaymentLinkResponse>.SuccessResponse(response, $"Payment created pending gateway confirmation: {gatewayResult.ErrorMessage}");
            }

            return ApiResponse<PaymentLinkResponse>.SuccessResponse(response, "Custom debate passes payment link created successfully.");
        }

        // Legacy Credit top-up endpoints are disabled
        public Task<ApiResponse<CustomTopUpQuoteResponse>> GetCustomTopUpQuoteAsync(
            long creditAmount,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ApiResponse<CustomTopUpQuoteResponse>.FailureWithCode(
                "Chức năng mua Credit đã ngừng hoạt động. Vui lòng sử dụng gói Debater hoặc mua lượt AI Debate tự do.",
                PackageConstants.ErrorLegacyTopupDisabled));
        }

        public Task<ApiResponse<PaymentLinkResponse>> CreateCustomTopUpPaymentAsync(
            int userId,
            CustomTopUpRequest request,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ApiResponse<PaymentLinkResponse>.FailureWithCode(
                "Chức năng mua Credit tự do đã ngừng hoạt động. Vui lòng sử dụng /api/payments/custom-debate-passes.",
                PackageConstants.ErrorLegacyTopupDisabled));
        }

        public Task<ApiResponse<PaymentLinkResponse>> CreateTopUpPaymentAsync(
            int userId,
            TopUpRequest request,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(ApiResponse<PaymentLinkResponse>.FailureWithCode(
                "Chức năng mua gói Credit đã ngừng hoạt động. Vui lòng sử dụng /api/payments/package-purchase.",
                PackageConstants.ErrorLegacyTopupDisabled));
        }

        public async Task<ApiResponse<PaymentStatusResponse>> GetPaymentStatusAsync(int userId, long paymentId, CancellationToken cancellationToken = default)
        {
            var payment = await _paymentRepository.GetByIdAsync(paymentId, cancellationToken);
            if (payment == null)
            {
                return ApiResponse<PaymentStatusResponse>.FailureResponse("Payment not found.");
            }

            if (payment.UserId != userId)
            {
                return ApiResponse<PaymentStatusResponse>.FailureResponse("Access denied.");
            }

            payment = await SyncPendingPaymentWithGatewayAsync(payment, cancellationToken);
            var response = await MapToStatusResponseAsync(payment, cancellationToken);
            return ApiResponse<PaymentStatusResponse>.SuccessResponse(response);
        }

        public async Task<ApiResponse<PaymentStatusResponse>> GetPaymentStatusByOrderCodeAsync(int userId, long orderCode, CancellationToken cancellationToken = default)
        {
            var payment = await _paymentRepository.GetByProviderOrderCodeAsync(_paymentGateway.ProviderName, orderCode, cancellationToken);
            if (payment == null)
            {
                return ApiResponse<PaymentStatusResponse>.FailureResponse("Payment not found.");
            }

            if (payment.UserId != userId)
            {
                return ApiResponse<PaymentStatusResponse>.FailureResponse("Access denied.");
            }

            payment = await SyncPendingPaymentWithGatewayAsync(payment, cancellationToken);
            var response = await MapToStatusResponseAsync(payment, cancellationToken);
            return ApiResponse<PaymentStatusResponse>.SuccessResponse(response);
        }

        private async Task<PaymentTransaction> SyncPendingPaymentWithGatewayAsync(PaymentTransaction payment, CancellationToken cancellationToken)
        {
            if (payment.Status != "Pending")
            {
                return payment;
            }

            try
            {
                var gatewayInfo = await _paymentGateway.GetPaymentLinkInformationAsync(payment.ProviderOrderCode, cancellationToken);
                if (gatewayInfo.Success && !string.IsNullOrWhiteSpace(gatewayInfo.Status))
                {
                    var upperStatus = gatewayInfo.Status.ToUpperInvariant();
                    if (upperStatus == "PAID")
                    {
                        if (gatewayInfo.AmountPaid >= payment.Amount || gatewayInfo.Amount == payment.Amount)
                        {
                            payment = await SettlePaymentInternalAsync(payment, gatewayInfo.Reference, cancellationToken);
                        }
                        else
                        {
                            _logger.LogWarning("Gateway PAID status for OrderCode {OrderCode} has mismatched amount: paid={Paid}, expected={Expected}.",
                                payment.ProviderOrderCode, gatewayInfo.AmountPaid, payment.Amount);
                        }
                    }
                    else if (upperStatus is "CANCELLED" or "CANCELED")
                    {
                        payment = await CancelPaymentInternalAsync(payment, cancellationToken);
                    }
                    else if (upperStatus == "EXPIRED")
                    {
                        payment = await ExpirePaymentInternalAsync(payment, cancellationToken);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to query PayOS payment link status for OrderCode {OrderCode}. Returning current DB status {Status}.",
                    payment.ProviderOrderCode, payment.Status);
            }

            return payment;
        }

        public async Task<ApiResponse<PaymentStatusResponse>> CancelPaymentByOrderCodeAsync(int userId, long orderCode, CancellationToken cancellationToken = default)
        {
            var payment = await _paymentRepository.GetByProviderOrderCodeAsync(_paymentGateway.ProviderName, orderCode, cancellationToken);
            if (payment == null)
            {
                return ApiResponse<PaymentStatusResponse>.FailureResponse("Payment not found.");
            }

            if (payment.UserId != userId)
            {
                return ApiResponse<PaymentStatusResponse>.FailureResponse("Access denied.");
            }

            if (payment.Status == "Paid")
            {
                return ApiResponse<PaymentStatusResponse>.FailureResponse("Cannot cancel a completed payment.");
            }

            if (payment.Status == "Pending")
            {
                payment = await CancelPaymentInternalAsync(payment, cancellationToken);
            }

            var response = await MapToStatusResponseAsync(payment, cancellationToken);
            return ApiResponse<PaymentStatusResponse>.SuccessResponse(response, "Payment cancelled successfully.");
        }

        public async Task<ApiResponse<object>> ProcessPayOSWebhookAsync(Webhook webhook, CancellationToken cancellationToken = default)
        {
            var verification = await _paymentGateway.VerifyWebhookAsync(webhook, cancellationToken);
            if (!verification.IsValid)
            {
                _logger.LogWarning("Invalid PayOS webhook signature: {Error}", verification.ErrorMessage);
                if (_auditMonitoring != null)
                {
                    await _auditMonitoring.RecordMonitoringEventAsync(
                        source: "PAYOS",
                        eventType: "PAYOS_WEBHOOK_SIGNATURE_INVALID",
                        errorCode: "PAYOS_INVALID_SIGNATURE",
                        httpStatus: 400,
                        correlationId: Activity.Current?.Id,
                        message: "PayOS webhook signature verification failed.",
                        cancellationToken: cancellationToken);
                }
                return ApiResponse<object>.FailureResponse($"Invalid webhook signature: {verification.ErrorMessage}");
            }

            var payment = await _paymentRepository.GetByProviderOrderCodeAsync(_paymentGateway.ProviderName, verification.OrderCode, cancellationToken);
            if (payment == null)
            {
                _logger.LogWarning("PaymentTransaction not found for ProviderOrderCode {OrderCode}", verification.OrderCode);
                return ApiResponse<object>.FailureResponse($"Payment transaction not found for order code {verification.OrderCode}.");
            }

            // Idempotency check: if already Paid, acknowledge without duplicate grant
            if (payment.Status == "Paid")
            {
                _logger.LogInformation("PaymentTransaction {PaymentId} is already Paid. Idempotent return.", payment.PaymentId);
                return ApiResponse<object>.SuccessResponse(new { }, "Payment already settled.");
            }

            // Do not grant cancelled/expired/failed transactions
            if (payment.Status is "Cancelled" or "Expired" or "Failed")
            {
                _logger.LogWarning("PaymentTransaction {PaymentId} has terminal status {Status}. Ignoring settlement.", payment.PaymentId, payment.Status);
                return ApiResponse<object>.FailureResponse($"Payment transaction is {payment.Status} and cannot be settled.");
            }

            // Verify PayOS payment result code ("00" means success)
            if (!string.Equals(verification.Code, "00", StringComparison.OrdinalIgnoreCase))
            {
                using var failTx = await _context.Database.BeginTransactionAsync(cancellationToken);
                var lockedPayment = await _paymentRepository.GetByProviderOrderCodeForUpdateAsync(_paymentGateway.ProviderName, verification.OrderCode, cancellationToken) ?? payment;
                if (lockedPayment.Status == "Pending")
                {
                    lockedPayment.Status = "Failed";
                    await _paymentRepository.UpdateAsync(lockedPayment, cancellationToken);
                }
                await failTx.CommitAsync(cancellationToken);
                _logger.LogWarning("PayOS webhook for OrderCode {OrderCode} returned non-success code {Code}.", verification.OrderCode, verification.Code);
                return ApiResponse<object>.FailureResponse($"Payment was not successful (Code: {verification.Code}).");
            }

            // Server-side amount verification against snapshot
            decimal expectedAmount = payment.PriceVndSnapshot ?? payment.Amount;
            if (verification.Amount != expectedAmount)
            {
                _logger.LogWarning("PayOS webhook amount mismatch for OrderCode {OrderCode}: expected {Expected}, got {Actual}.",
                    verification.OrderCode, expectedAmount, verification.Amount);
                return ApiResponse<object>.FailureResponse("Webhook payment amount does not match expected payment amount.");
            }

            await SettlePaymentInternalAsync(payment, verification.Reference, cancellationToken);
            return ApiResponse<object>.SuccessResponse(new { }, "Payment settled successfully.");
        }

        private async Task<PaymentTransaction> SettlePaymentInternalAsync(
            PaymentTransaction payment,
            string? providerTransactionId,
            CancellationToken cancellationToken)
        {
            using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
            try
            {
                var lockedPayment = await _paymentRepository.GetByProviderOrderCodeForUpdateAsync(
                    payment.Provider, payment.ProviderOrderCode, cancellationToken) ?? payment;

                if (lockedPayment.Status == "Paid")
                {
                    _logger.LogInformation("PaymentTransaction {PaymentId} is already Paid. Idempotent return.", lockedPayment.PaymentId);
                    await transaction.CommitAsync(cancellationToken);
                    return lockedPayment;
                }

                if (lockedPayment.Status is "Cancelled" or "Expired" or "Failed")
                {
                    await transaction.CommitAsync(cancellationToken);
                    return lockedPayment;
                }

                var nowUtc = DateTime.UtcNow;
                lockedPayment.Status = "Paid";
                lockedPayment.PaidAt = nowUtc;
                if (!string.IsNullOrWhiteSpace(providerTransactionId))
                {
                    lockedPayment.ProviderTransactionId = providerTransactionId;
                }

                bool isPackageOrPassPayment = lockedPayment.PaymentPurpose is
                    PackageConstants.PurposeDebaterPackage or
                    PackageConstants.PurposeCustomDebatePasses or
                    PackageConstants.PurposeOrganizerPackage;

                if (isPackageOrPassPayment)
                {
                    if (_entitlementRepository == null)
                    {
                        throw new InvalidOperationException("EntitlementRepository is not configured.");
                    }

                    var existingEntitlement = await _entitlementRepository.GetByPaymentIdAsync(lockedPayment.PaymentId, cancellationToken);
                    if (existingEntitlement == null)
                    {
                        int uses = lockedPayment.PurchasedUses ?? 0;
                        if (uses <= 0)
                        {
                            throw new InvalidOperationException($"PaymentTransaction {lockedPayment.PaymentId} has invalid PurchasedUses ({uses}).");
                        }

                        var entitlement = new UserPackageEntitlement
                        {
                            UserId = lockedPayment.UserId,
                            PackageId = lockedPayment.ServicePackageId,
                            PaymentId = lockedPayment.PaymentId,
                            EntitlementType = lockedPayment.EntitlementType ?? PackageConstants.EntitlementTypeDebatePass,
                            GrantedUses = uses,
                            RemainingUses = uses,
                            CompetitionScale = lockedPayment.CompetitionScale,
                            PurchasedAt = nowUtc,
                            ExpiresAt = null
                        };

                        await _entitlementRepository.AddEntitlementAsync(entitlement, cancellationToken);
                    }

                    lockedPayment.GrantedAt ??= nowUtc;
                    await _paymentRepository.UpdateAsync(lockedPayment, cancellationToken);
                    await transaction.CommitAsync(cancellationToken);

                    if (_creditNotifier != null)
                    {
                        _ = _creditNotifier.NotifyEntitlementUpdatedAsync(
                            lockedPayment.UserId,
                            lockedPayment.EntitlementType ?? PackageConstants.EntitlementTypeDebatePass,
                            lockedPayment.PurchasedUses ?? 0,
                            lockedPayment.PaymentId,
                            lockedPayment.CompetitionScale,
                            lockedPayment.PaymentPurpose,
                            CancellationToken.None);
                    }
                    if (_notifications != null)
                    {
                        await _notifications.NotifyAsync(lockedPayment.UserId, Notices.PackagePurchased(
                            lockedPayment.PaymentId,
                            lockedPayment.EntitlementType ?? PackageConstants.EntitlementTypeDebatePass,
                            lockedPayment.PurchasedUses ?? 0,
                            lockedPayment.PaymentPurpose == PackageConstants.PurposeOrganizerPackage), CancellationToken.None);
                    }

                    _logger.LogInformation(
                        "PaymentTransaction {PaymentId} settled as {Purpose}. Granted {Uses} {EntitlementType} to User {UserId}.",
                        lockedPayment.PaymentId, lockedPayment.PaymentPurpose, lockedPayment.PurchasedUses, lockedPayment.EntitlementType, lockedPayment.UserId);

                    return lockedPayment;
                }

                // Legacy Credit top-up settlement (only if an existing legacy pending row settles)
                await _paymentRepository.UpdateAsync(lockedPayment, cancellationToken);
                if (!lockedPayment.WalletId.HasValue)
                {
                    await transaction.CommitAsync(cancellationToken);
                    return lockedPayment;
                }

                var wallet = await _walletRepository.GetByIdForUpdateAsync(lockedPayment.WalletId.Value, cancellationToken);
                if (wallet == null)
                {
                    throw new InvalidOperationException($"Wallet {lockedPayment.WalletId} not found for payment {lockedPayment.PaymentId}.");
                }

                var existingLedger = await _walletRepository.GetTransactionByReferenceAsync(
                    wallet.WalletId, "Credit", "TopUp", "PaymentTransaction", lockedPayment.PaymentId, cancellationToken);

                if (existingLedger != null)
                {
                    await transaction.CommitAsync(cancellationToken);
                    return lockedPayment;
                }

                long balanceBefore = wallet.Balance;
                long balanceAfter = balanceBefore + lockedPayment.CreditAmount;

                wallet.Balance = balanceAfter;
                wallet.UpdatedAt = nowUtc;
                await _walletRepository.UpdateWalletAsync(wallet, cancellationToken);

                var walletTx = new WalletTransaction
                {
                    WalletId = wallet.WalletId,
                    TransactionType = "Credit",
                    SourceType = "TopUp",
                    Amount = lockedPayment.CreditAmount,
                    BalanceBefore = balanceBefore,
                    BalanceAfter = balanceAfter,
                    ReferenceType = "PaymentTransaction",
                    ReferenceId = lockedPayment.PaymentId,
                    Description = lockedPayment.PackageId.HasValue
                        ? $"Top up via PayOS - Order #{lockedPayment.ProviderOrderCode}"
                        : $"Custom top up {lockedPayment.CreditAmount} credits via PayOS - Order #{lockedPayment.ProviderOrderCode}",
                    CreatedAt = nowUtc
                };

                await _walletRepository.AddTransactionAsync(walletTx, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                if (_notifications != null)
                {
                    await _notifications.NotifyAsync(lockedPayment.UserId,
                        Notices.WalletToppedUp(lockedPayment.PaymentId, lockedPayment.CreditAmount, balanceAfter), CancellationToken.None);
                }

                return lockedPayment;
            }
            catch (DbUpdateException ex)
            {
                await transaction.RollbackAsync(cancellationToken);
                _logger.LogWarning(ex, "Concurrency conflict during payment settlement for PaymentId {PaymentId}.", payment.PaymentId);
                throw;
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(cancellationToken);
                _logger.LogError(ex, "Error occurred during payment settlement for PaymentId {PaymentId}", payment.PaymentId);
                throw;
            }
        }

        private async Task<PaymentTransaction> CancelPaymentInternalAsync(
            PaymentTransaction payment,
            CancellationToken cancellationToken)
        {
            using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
            try
            {
                var lockedPayment = await _paymentRepository.GetByProviderOrderCodeForUpdateAsync(
                    payment.Provider, payment.ProviderOrderCode, cancellationToken) ?? payment;

                if (lockedPayment.Status == "Paid")
                {
                    await transaction.CommitAsync(cancellationToken);
                    return lockedPayment;
                }

                if (lockedPayment.Status != "Cancelled")
                {
                    lockedPayment.Status = "Cancelled";
                    lockedPayment.CancelledAt = DateTime.UtcNow;
                    await _paymentRepository.UpdateAsync(lockedPayment, cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
                return lockedPayment;
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(cancellationToken);
                _logger.LogError(ex, "Error occurred during payment cancellation for PaymentId {PaymentId}", payment.PaymentId);
                throw;
            }
        }

        private async Task<PaymentTransaction> ExpirePaymentInternalAsync(
            PaymentTransaction payment,
            CancellationToken cancellationToken)
        {
            using var transaction = await _context.Database.BeginTransactionAsync(cancellationToken);
            try
            {
                var lockedPayment = await _paymentRepository.GetByProviderOrderCodeForUpdateAsync(
                    payment.Provider, payment.ProviderOrderCode, cancellationToken) ?? payment;

                if (lockedPayment.Status == "Paid")
                {
                    await transaction.CommitAsync(cancellationToken);
                    return lockedPayment;
                }

                if (lockedPayment.Status != "Expired")
                {
                    lockedPayment.Status = "Expired";
                    lockedPayment.ExpiredAt = DateTime.UtcNow;
                    await _paymentRepository.UpdateAsync(lockedPayment, cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
                return lockedPayment;
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(cancellationToken);
                _logger.LogError(ex, "Error occurred while expiring PaymentId {PaymentId}", payment.PaymentId);
                throw;
            }
        }

        private async Task<PaymentStatusResponse> MapToStatusResponseAsync(
            PaymentTransaction payment,
            CancellationToken cancellationToken)
        {
            if (payment.ServicePackageId.HasValue && payment.ServicePackage == null && _servicePackageRepository != null)
            {
                payment.ServicePackage = await _servicePackageRepository.GetByIdAsync(payment.ServicePackageId.Value, cancellationToken);
            }

            if (payment.PackageId.HasValue && payment.Package == null)
            {
                payment.Package = await _packageRepository.GetByIdAsync(payment.PackageId.Value, cancellationToken);
            }

            string topUpType = payment.PaymentPurpose switch
            {
                PackageConstants.PurposeDebaterPackage => "DebaterPackage",
                PackageConstants.PurposeCustomDebatePasses => "CustomDebatePasses",
                PackageConstants.PurposeOrganizerPackage => "OrganizerPackage",
                _ => payment.PackageId.HasValue ? "Package" : "Custom"
            };

            string? packageCode = payment.ServicePackage?.PackageCode
                ?? (payment.PaymentPurpose == PackageConstants.PurposeCustomDebatePasses ? "CUSTOM_DEBATE_PASSES" : null)
                ?? (payment.PackageId.HasValue ? payment.Package?.PackageCode : "CUSTOM");

            string? packageName = payment.ServicePackage?.PackageName
                ?? (payment.PaymentPurpose == PackageConstants.PurposeCustomDebatePasses ? $"Mua {payment.PurchasedUses ?? 0} lượt AI Debate tự do" : null)
                ?? (payment.PackageId.HasValue ? payment.Package?.PackageName : "Nạp Credit tự do");

            return new PaymentStatusResponse
            {
                PaymentId = payment.PaymentId,
                TopUpType = topUpType,
                PaymentPurpose = payment.PaymentPurpose,
                PackageCode = packageCode,
                PackageName = packageName,
                Amount = payment.Amount,
                PriceVndSnapshot = payment.PriceVndSnapshot ?? payment.Amount,
                Currency = payment.Currency,
                CreditAmount = payment.CreditAmount,
                PurchasedUses = payment.PurchasedUses,
                EntitlementType = payment.EntitlementType,
                CompetitionScale = payment.CompetitionScale,
                Provider = payment.Provider,
                ProviderOrderCode = payment.ProviderOrderCode,
                Status = payment.Status,
                CreatedAt = payment.CreatedAt,
                PaidAt = payment.PaidAt,
                GrantedAt = payment.GrantedAt,
                CancelledAt = payment.CancelledAt,
                ExpiredAt = payment.ExpiredAt
            };
        }

        public async Task<ApiResponse<PagedPaymentHistoryResponse>> GetMyPaymentsAsync(
            int userId,
            string? status = null,
            string? purpose = null,
            string? search = null,
            DateTime? fromDate = null,
            DateTime? toDate = null,
            int page = 1,
            int pageSize = 20,
            CancellationToken cancellationToken = default,
            string? workspace = null)
        {
            if (page < 1) page = 1;
            if (pageSize < 1) pageSize = 20;
            if (pageSize > 100) pageSize = 100;

            var (items, totalCount) = await _paymentRepository.GetUserPaymentsAsync(
                userId, status, purpose, search, fromDate, toDate, page, pageSize, cancellationToken, workspace);

            var dtoItems = items.Select(pt => new PaymentHistoryItemDto
            {
                PaymentId = pt.PaymentId,
                ProviderOrderCode = pt.ProviderOrderCode,
                ProviderTransactionId = pt.ProviderTransactionId,
                Provider = pt.Provider,
                Status = pt.Status,
                PaymentPurpose = pt.PaymentPurpose,
                PackageCode = pt.ServicePackage?.PackageCode ?? pt.Package?.PackageCode
                    ?? (pt.PaymentPurpose == PackageConstants.PurposeCustomDebatePasses ? "CUSTOM_DEBATE_PASSES" : null),
                PackageName = pt.ServicePackage?.PackageName ?? pt.Package?.PackageName
                    ?? (pt.PaymentPurpose == PackageConstants.PurposeCustomDebatePasses
                        ? $"Mua {pt.PurchasedUses ?? 0} lượt AI Debate tự do"
                        : pt.CreditAmount > 0 ? $"Nạp {pt.CreditAmount:N0} Credit (Cũ)" : "Thanh toán dịch vụ"),
                EntitlementType = pt.EntitlementType,
                CompetitionScale = pt.CompetitionScale,
                PurchasedUses = pt.PurchasedUses,
                CreditAmount = pt.CreditAmount,
                Amount = pt.Amount,
                PriceVndSnapshot = pt.PriceVndSnapshot,
                Currency = pt.Currency,
                EntitlementId = pt.Entitlement?.EntitlementId,
                GrantedUses = pt.Entitlement?.GrantedUses,
                RemainingUses = pt.Entitlement?.RemainingUses,
                CreatedAt = pt.CreatedAt,
                PaidAt = pt.PaidAt,
                GrantedAt = pt.GrantedAt,
                CancelledAt = pt.CancelledAt,
                ExpiredAt = pt.ExpiredAt
            }).ToList();

            int totalPages = totalCount == 0 ? 0 : (int)Math.Ceiling(totalCount / (double)pageSize);

            return ApiResponse<PagedPaymentHistoryResponse>.SuccessResponse(new PagedPaymentHistoryResponse
            {
                Items = dtoItems,
                Page = page,
                PageSize = pageSize,
                TotalCount = totalCount,
                TotalPages = totalPages
            });
        }

        private static string? ValidateCustomDebatePassesAmount(decimal amountVnd, out int grantedPasses)
        {
            grantedPasses = 0;

            if (amountVnd <= 0)
            {
                return "Số tiền phải lớn hơn 0 VNĐ.";
            }

            if (decimal.Truncate(amountVnd) != amountVnd)
            {
                return "Số tiền VNĐ phải là số nguyên.";
            }

            if (amountVnd < PackageConstants.CustomPassMinAmountVnd)
            {
                return $"Số tiền tối thiểu là {PackageConstants.CustomPassMinAmountVnd:N0} VNĐ ({PackageConstants.CustomPassMinUses} lượt).";
            }

            if (amountVnd > PackageConstants.CustomPassMaxAmountVnd)
            {
                return $"Số tiền tối đa là {PackageConstants.CustomPassMaxAmountVnd:N0} VNĐ ({PackageConstants.CustomPassMaxUses} lượt).";
            }

            if (amountVnd % PackageConstants.CustomPassUnitPriceVnd != 0)
            {
                return $"Số tiền phải chia hết cho {PackageConstants.CustomPassUnitPriceVnd:N0} VNĐ.";
            }

            grantedPasses = (int)(amountVnd / PackageConstants.CustomPassUnitPriceVnd);
            return null;
        }

        private bool TryResolveRedirectUrls(
            string? requestedOrigin,
            out string returnUrl,
            out string cancelUrl,
            out string? errorMessage)
        {
            var allowedOrigins = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "http://localhost:5173",
                "http://localhost:5174"
            };

            var configuredOrigin = _configuration["PayOS:FrontendOrigin"]?.Trim().TrimEnd('/');
            if (!string.IsNullOrWhiteSpace(configuredOrigin))
            {
                allowedOrigins.Add(configuredOrigin);
            }

            var frontendOrigin = requestedOrigin?.Trim().TrimEnd('/');
            if (string.IsNullOrWhiteSpace(frontendOrigin))
            {
                frontendOrigin = configuredOrigin;
            }

            if (string.IsNullOrWhiteSpace(frontendOrigin) || !allowedOrigins.Contains(frontendOrigin))
            {
                returnUrl = string.Empty;
                cancelUrl = string.Empty;
                errorMessage = "Invalid frontend origin.";
                return false;
            }

            returnUrl = $"{frontendOrigin}/payment/success";
            cancelUrl = $"{frontendOrigin}/payment/cancel";
            errorMessage = null;
            return true;
        }

        private static long GenerateUniqueOrderCode()
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            while (true)
            {
                long current = Interlocked.Read(ref _lastOrderCode);
                long next = now > current ? now : current + 1;
                if (Interlocked.CompareExchange(ref _lastOrderCode, next, current) == current)
                {
                    return next;
                }
            }
        }
    }
}
