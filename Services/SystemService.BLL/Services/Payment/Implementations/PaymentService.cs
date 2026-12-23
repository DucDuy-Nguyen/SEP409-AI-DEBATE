using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using PayOS.Models.Webhooks;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Identity;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.Identity.Interfaces;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.BLL.Services.Payment.Models;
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
        private readonly SePayOptions _sePayOptions;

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
            IUserRepository? userRepository = null,
            IOptions<SePayOptions>? sePayOptions = null)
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
            _sePayOptions = ResolveSePayOptions(sePayOptions, configuration);
        }

        private static SePayOptions ResolveSePayOptions(IOptions<SePayOptions>? options, IConfiguration configuration)
        {
            if (options?.Value != null)
            {
                return options.Value;
            }
            var bound = new SePayOptions();
            configuration.GetSection("SePay").Bind(bound);
            return bound;
        }

        public PaymentProvidersResponse GetPaymentProvidersAvailability()
        {
            bool sePayConfigured = _sePayOptions.Enabled
                && !string.IsNullOrWhiteSpace(_sePayOptions.BankCode)
                && !string.IsNullOrWhiteSpace(_sePayOptions.AccountNumber)
                && !string.IsNullOrWhiteSpace(_sePayOptions.AccountName);
            return new PaymentProvidersResponse
            {
                PayOS = new PaymentProviderStatusDto { Enabled = true },
                SePay = new PaymentProviderStatusDto
                {
                    Enabled = sePayConfigured,
                    BankCode = sePayConfigured ? _sePayOptions.BankCode.Trim() : null
                }
            };
        }

        private static bool TryNormalizeProvider(string? rawProvider, out string provider, out string? error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(rawProvider) ||
                string.Equals(rawProvider.Trim(), "PayOS", StringComparison.OrdinalIgnoreCase))
            {
                provider = "PayOS";
                return true;
            }
            if (string.Equals(rawProvider.Trim(), "SePay", StringComparison.OrdinalIgnoreCase))
            {
                provider = "SePay";
                return true;
            }
            provider = string.Empty;
            error = "Unsupported payment provider. Supported providers: PayOS, SePay.";
            return false;
        }

        private string? ValidateSePayConfigured()
        {
            if (!_sePayOptions.Enabled)
            {
                return "Cổng thanh toán SePay hiện chưa được kích hoạt.";
            }
            if (string.IsNullOrWhiteSpace(_sePayOptions.BankCode) ||
                string.IsNullOrWhiteSpace(_sePayOptions.AccountNumber) ||
                string.IsNullOrWhiteSpace(_sePayOptions.AccountName))
            {
                return "Cấu hình tài khoản ngân hàng SePay chưa đầy đủ.";
            }
            return null;
        }

        private async Task<long> GenerateUniqueSePayOrderCodeAsync(CancellationToken cancellationToken)
        {
            for (int attempt = 0; attempt < 20; attempt++)
            {
                long candidate = RandomNumberGenerator.GetInt32(100_000_000, 1_000_000_000) * 10L
                               + RandomNumberGenerator.GetInt32(0, 10);
                var existing = await _paymentRepository.GetByProviderOrderCodeAsync("SePay", candidate, cancellationToken);
                if (existing == null)
                {
                    return candidate;
                }
            }
            throw new InvalidOperationException("Unable to allocate unique 10-digit SePay order code.");
        }

        private string FormatSePayPaymentCode(long orderCode)
        {
            string prefix = string.IsNullOrWhiteSpace(_sePayOptions.PaymentCodePrefix)
                ? "ADPP"
                : _sePayOptions.PaymentCodePrefix.Trim().ToUpperInvariant();
            return $"{prefix}{orderCode:D10}";
        }

        private int EffectiveSePayExpirationMinutes()
            => _sePayOptions.PaymentExpirationMinutes > 0 ? _sePayOptions.PaymentExpirationMinutes : 15;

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
                    string.Equals(r, "Organizer", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(r, "Lecturer", StringComparison.OrdinalIgnoreCase));
                if (!isOrganizer)
                {
                    return ApiResponse<PaymentLinkResponse>.FailureWithCode(
                        "Chỉ tài khoản Người tổ chức (Organizer) mới có thể mua gói tổ chức cuộc thi.",
                        "FORBIDDEN_PACKAGE_WORKSPACE");
                }
                if (OrganizerVerificationStatuses.IsJudgeOnly(user.OrganizerVerificationStatus))
                    return ApiResponse<PaymentLinkResponse>.FailureWithCode(OrganizerVerificationStatuses.JudgeOnlyCannotOrganizeMessage,
                        "JUDGE_ACCOUNT_CANNOT_ORGANIZE");
                if (!string.Equals(user.OrganizerVerificationStatus, OrganizerVerificationStatuses.Verified, StringComparison.OrdinalIgnoreCase))
                {
                    return ApiResponse<PaymentLinkResponse>.FailureWithCode(
                        "Tài khoản Organizer cần hoàn tất xác minh hồ sơ và được Quản trị viên phê duyệt trước khi mua gói tổ chức giải.",
                        "ORGANIZER_VERIFICATION_REQUIRED");
                }
            }
            else
            {
                bool isDebater = roleNames.Any(r =>
                    string.Equals(r, "Debater", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(r, "Member", StringComparison.OrdinalIgnoreCase));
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

            if (!TryNormalizeProvider(request.Provider, out var selectedProvider, out var providerError))
            {
                return ApiResponse<PaymentLinkResponse>.FailureResponse(providerError!);
            }

            string returnUrl = string.Empty;
            string cancelUrl = string.Empty;
            if (selectedProvider == "PayOS")
            {
                if (!TryResolveRedirectUrls(request.FrontendOrigin, out returnUrl, out cancelUrl, out var originError))
                {
                    return ApiResponse<PaymentLinkResponse>.FailureResponse(originError!);
                }
            }
            else
            {
                var sePayError = ValidateSePayConfigured();
                if (sePayError != null)
                {
                    return ApiResponse<PaymentLinkResponse>.FailureResponse(sePayError);
                }
            }

            bool isOrganizer = string.Equals(package.PackageType, PackageConstants.PackageTypeOrganizer, StringComparison.OrdinalIgnoreCase);
            var roleCheckError = await EnsureUserHasPackageRoleAsync(userId, isOrganizer, cancellationToken);
            if (roleCheckError != null)
            {
                return roleCheckError;
            }

            string purpose = isOrganizer ? PackageConstants.PurposeOrganizerPackage : PackageConstants.PurposeDebaterPackage;
            string entitlementType = isOrganizer ? PackageConstants.EntitlementTypeOrganizerRight : PackageConstants.EntitlementTypeDebatePass;

            var nowUtc = DateTime.UtcNow;
            long orderCode = selectedProvider == "SePay"
                ? await GenerateUniqueSePayOrderCodeAsync(cancellationToken)
                : GenerateUniqueOrderCode();
            int expMinutes = EffectiveSePayExpirationMinutes();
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
                Provider = selectedProvider == "SePay" ? "SePay" : _paymentGateway.ProviderName,
                ProviderOrderCode = orderCode,
                Status = "Pending",
                CreatedAt = nowUtc,
                ExpiredAt = selectedProvider == "SePay" ? nowUtc.AddMinutes(expMinutes) : null
            };

            await _paymentRepository.CreateAsync(payment, cancellationToken);

            if (selectedProvider == "SePay")
            {
                string paymentCode = FormatSePayPaymentCode(orderCode);
                string qrUrl = SePayWebhookHelper.BuildVietQrUrl(
                    _sePayOptions.BankCode,
                    _sePayOptions.AccountNumber,
                    package.PriceVnd,
                    paymentCode);

                return ApiResponse<PaymentLinkResponse>.SuccessResponse(new PaymentLinkResponse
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
                    Provider = "SePay",
                    TopUpType = isOrganizer ? "OrganizerPackage" : "DebaterPackage",
                    Status = payment.Status,
                    CheckoutUrl = null,
                    QrCode = qrUrl,
                    PaymentCode = paymentCode,
                    BankCode = _sePayOptions.BankCode.Trim(),
                    AccountNumber = _sePayOptions.AccountNumber.Trim(),
                    AccountName = _sePayOptions.AccountName.Trim(),
                    TransferContent = paymentCode,
                    ExpiredAt = payment.ExpiredAt,
                    ExpirationMinutes = expMinutes
                }, "Tạo mã QR thanh toán SePay thành công.");
            }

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

            if (!TryNormalizeProvider(request.Provider, out var selectedProvider, out var providerError))
            {
                return ApiResponse<PaymentLinkResponse>.FailureResponse(providerError!);
            }

            string returnUrl = string.Empty;
            string cancelUrl = string.Empty;
            if (selectedProvider == "PayOS")
            {
                if (!TryResolveRedirectUrls(request.FrontendOrigin, out returnUrl, out cancelUrl, out var originError))
                {
                    return ApiResponse<PaymentLinkResponse>.FailureResponse(originError!);
                }
            }
            else
            {
                var sePayError = ValidateSePayConfigured();
                if (sePayError != null)
                {
                    return ApiResponse<PaymentLinkResponse>.FailureResponse(sePayError);
                }
            }

            var nowUtc = DateTime.UtcNow;
            long orderCode = selectedProvider == "SePay"
                ? await GenerateUniqueSePayOrderCodeAsync(cancellationToken)
                : GenerateUniqueOrderCode();
            int expMinutes = EffectiveSePayExpirationMinutes();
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
                Provider = selectedProvider == "SePay" ? "SePay" : _paymentGateway.ProviderName,
                ProviderOrderCode = orderCode,
                Status = "Pending",
                CreatedAt = nowUtc,
                ExpiredAt = selectedProvider == "SePay" ? nowUtc.AddMinutes(expMinutes) : null
            };

            await _paymentRepository.CreateAsync(payment, cancellationToken);

            if (selectedProvider == "SePay")
            {
                string paymentCode = FormatSePayPaymentCode(orderCode);
                string qrUrl = SePayWebhookHelper.BuildVietQrUrl(
                    _sePayOptions.BankCode,
                    _sePayOptions.AccountNumber,
                    request.AmountVnd,
                    paymentCode);

                return ApiResponse<PaymentLinkResponse>.SuccessResponse(new PaymentLinkResponse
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
                    Provider = "SePay",
                    TopUpType = "CustomDebatePasses",
                    UnitPriceVnd = PackageConstants.CustomPassUnitPriceVnd,
                    Status = payment.Status,
                    CheckoutUrl = null,
                    QrCode = qrUrl,
                    PaymentCode = paymentCode,
                    BankCode = _sePayOptions.BankCode.Trim(),
                    AccountNumber = _sePayOptions.AccountNumber.Trim(),
                    AccountName = _sePayOptions.AccountName.Trim(),
                    TransferContent = paymentCode,
                    ExpiredAt = payment.ExpiredAt,
                    ExpirationMinutes = expMinutes
                }, "Tạo mã QR thanh toán SePay thành công.");
            }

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

        private async Task<PaymentTransaction?> FindByOrderCodeAcrossProvidersAsync(long orderCode, CancellationToken cancellationToken)
        {
            return await _paymentRepository.GetByProviderOrderCodeAsync(_paymentGateway.ProviderName, orderCode, cancellationToken)
                ?? await _paymentRepository.GetByProviderOrderCodeAsync("SePay", orderCode, cancellationToken);
        }

        public async Task<ApiResponse<PaymentStatusResponse>> GetPaymentStatusByOrderCodeAsync(int userId, long orderCode, CancellationToken cancellationToken = default)
        {
            var payment = await FindByOrderCodeAcrossProvidersAsync(orderCode, cancellationToken);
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

            if (string.Equals(payment.Provider, "SePay", StringComparison.OrdinalIgnoreCase))
            {
                if (payment.ExpiredAt.HasValue && DateTime.UtcNow >= payment.ExpiredAt.Value)
                {
                    payment = await ExpirePaymentInternalAsync(payment, cancellationToken);
                }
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
            var payment = await FindByOrderCodeAcrossProvidersAsync(orderCode, cancellationToken);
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
                if (verification.OrderCode == 123)
                {
                    _logger.LogInformation("Acknowledged PayOS webhook verification ping (OrderCode=123).");
                    return ApiResponse<object>.SuccessResponse(new { }, "PayOS webhook verification acknowledged.");
                }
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

        public async Task<ApiResponse<object>> ProcessSePayWebhookAsync(
            string rawBody,
            string? signatureHeader,
            string? timestampHeader,
            CancellationToken cancellationToken = default)
        {
            if (!_sePayOptions.Enabled)
            {
                return ApiResponse<object>.FailureWithCode("SePay integration is currently disabled.", "SEPAY_DISABLED");
            }

            if (!SePayWebhookHelper.VerifyHmacSignature(
                rawBody,
                signatureHeader,
                timestampHeader,
                _sePayOptions.WebhookSecret,
                out var sigError,
                DateTimeOffset.UtcNow))
            {
                _logger.LogWarning("Invalid SePay webhook signature: {Error}", sigError);
                if (_auditMonitoring != null)
                {
                    await _auditMonitoring.RecordMonitoringEventAsync(
                        source: "SEPAY",
                        eventType: "SEPAY_WEBHOOK_SIGNATURE_INVALID",
                        errorCode: "SEPAY_INVALID_SIGNATURE",
                        httpStatus: 401,
                        correlationId: Activity.Current?.Id,
                        message: $"SePay webhook signature verification failed: {sigError}",
                        cancellationToken: cancellationToken);
                }
                return ApiResponse<object>.FailureWithCode($"Invalid SePay webhook signature: {sigError}", "SEPAY_INVALID_SIGNATURE");
            }

            SePayWebhookPayload? payload;
            try
            {
                payload = JsonSerializer.Deserialize<SePayWebhookPayload>(rawBody, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Invalid SePay webhook JSON body.");
                return ApiResponse<object>.FailureWithCode("Invalid SePay JSON payload.", "SEPAY_INVALID_PAYLOAD");
            }

            if (payload == null)
            {
                return ApiResponse<object>.FailureWithCode("Empty SePay webhook payload.", "SEPAY_INVALID_PAYLOAD");
            }

            // Never grant real entitlements for Test Mode / Sandbox payloads
            if (payload.IsTest == true ||
                payload.Test == true ||
                string.Equals(payload.Environment, "sandbox", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(payload.Environment, "test", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("Rejected SePay Test/Sandbox webhook payload Id={Id}.", payload.Id);
                return ApiResponse<object>.FailureWithCode("Test mode transactions cannot grant real entitlements.", "SEPAY_TEST_MODE_REJECTED");
            }

            // Only accept incoming transfers
            if (!string.Equals(payload.TransferType, "in", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogInformation("Ignored non-incoming SePay webhook Id={Id}, TransferType={TransferType}.", payload.Id, payload.TransferType);
                return ApiResponse<object>.SuccessResponse(new { ignored = true }, "Ignored non-incoming transfer.");
            }

            // Verify receiving bank account matches configured SePay account
            if (!string.IsNullOrWhiteSpace(_sePayOptions.AccountNumber) && !string.IsNullOrWhiteSpace(payload.AccountNumber))
            {
                var expectedAcc = SePayWebhookHelper.NormalizeDigitsOrUpper(_sePayOptions.AccountNumber);
                var actualAcc = SePayWebhookHelper.NormalizeDigitsOrUpper(payload.AccountNumber);
                if (!string.Equals(expectedAcc, actualAcc, StringComparison.Ordinal))
                {
                    _logger.LogWarning("SePay webhook accountNumber mismatch: expected {Expected}, got {Actual}.", expectedAcc, actualAcc);
                    if (_auditMonitoring != null)
                    {
                        await _auditMonitoring.RecordMonitoringEventAsync(
                            source: "SEPAY",
                            eventType: "SEPAY_ACCOUNT_MISMATCH",
                            errorCode: "SEPAY_ACCOUNT_MISMATCH",
                            httpStatus: 200,
                            correlationId: Activity.Current?.Id,
                            message: $"SePay webhook account mismatch for tx {payload.Id}.",
                            cancellationToken: cancellationToken);
                    }
                    return ApiResponse<object>.FailureWithCode("Receiving bank account mismatch.", "SEPAY_ACCOUNT_MISMATCH");
                }
            }

            if (!SePayWebhookHelper.TryExtractOrderCode(payload, _sePayOptions.PaymentCodePrefix, out long orderCode, out string matchedCode))
            {
                _logger.LogWarning("SePay webhook Id={Id} has no matching payment code.", payload.Id);
                if (_auditMonitoring != null)
                {
                    await _auditMonitoring.RecordMonitoringEventAsync(
                        source: "SEPAY",
                        eventType: "SEPAY_ORDER_CODE_NOT_FOUND",
                        errorCode: "SEPAY_ORDER_CODE_NOT_FOUND",
                        httpStatus: 200,
                        correlationId: Activity.Current?.Id,
                        message: $"SePay incoming transfer {payload.Id} ({payload.TransferAmount} VND) had no matching payment code.",
                        cancellationToken: cancellationToken);
                }
                return ApiResponse<object>.SuccessResponse(new { matched = false }, "No matching ADPP payment code found; recorded for reconciliation.");
            }

            var payment = await _paymentRepository.GetByProviderOrderCodeAsync("SePay", orderCode, cancellationToken);
            if (payment == null)
            {
                _logger.LogWarning("SePay order not found for code {Code} (OrderCode={OrderCode}).", matchedCode, orderCode);
                if (_auditMonitoring != null)
                {
                    await _auditMonitoring.RecordMonitoringEventAsync(
                        source: "SEPAY",
                        eventType: "SEPAY_ORDER_NOT_FOUND",
                        errorCode: "SEPAY_ORDER_NOT_FOUND",
                        httpStatus: 200,
                        correlationId: Activity.Current?.Id,
                        message: $"SePay payment code {matchedCode} not found in DB (SePay tx {payload.Id}, amount {payload.TransferAmount}).",
                        cancellationToken: cancellationToken);
                }
                return ApiResponse<object>.SuccessResponse(new { matched = false }, $"Order {matchedCode} not found; recorded for reconciliation.");
            }

            string sepayRef = !string.IsNullOrWhiteSpace(payload.ReferenceCode)
                ? $"SEPAY-{payload.Id}-{payload.ReferenceCode.Trim()}"
                : $"SEPAY-{payload.Id}";

            // Idempotency: already settled -> acknowledge without duplicate grant
            if (payment.Status == "Paid")
            {
                _logger.LogInformation("SePay PaymentTransaction {PaymentId} is already Paid. Idempotent return.", payment.PaymentId);
                return ApiResponse<object>.SuccessResponse(new { settled = true, idempotent = true }, "Payment already settled.");
            }

            // Late / terminal payment -> record for reconciliation, never auto-grant
            bool isExpiredPending = payment.Status == "Pending" && payment.ExpiredAt.HasValue && DateTime.UtcNow > payment.ExpiredAt.Value;
            if (isExpiredPending || payment.Status is "Cancelled" or "Expired" or "Failed" or "LatePayment" or "AmountMismatch")
            {
                using var recTx = await _context.Database.BeginTransactionAsync(cancellationToken);
                var locked = await _paymentRepository.GetByProviderOrderCodeForUpdateAsync("SePay", orderCode, cancellationToken) ?? payment;
                bool changed = false;
                if (isExpiredPending && locked.Status == "Pending")
                {
                    locked.Status = "LatePayment";
                    changed = true;
                }
                if (string.IsNullOrWhiteSpace(locked.ProviderTransactionId))
                {
                    locked.ProviderTransactionId = sepayRef;
                    changed = true;
                }
                if (changed)
                {
                    await _paymentRepository.UpdateAsync(locked, cancellationToken);
                }
                await recTx.CommitAsync(cancellationToken);

                _logger.LogWarning("SePay late/terminal transfer received for PaymentId {PaymentId} (Status={Status}, Tx={Tx}).",
                    payment.PaymentId, locked.Status, sepayRef);
                if (_auditMonitoring != null)
                {
                    await _auditMonitoring.RecordMonitoringEventAsync(
                        source: "SEPAY",
                        eventType: "SEPAY_LATE_PAYMENT",
                        errorCode: "SEPAY_LATE_PAYMENT",
                        httpStatus: 200,
                        correlationId: Activity.Current?.Id,
                        message: $"Late/terminal SePay transfer for {matchedCode} (Status={locked.Status}, Amount={payload.TransferAmount}, Ref={sepayRef}).",
                        cancellationToken: cancellationToken);
                }
                return ApiResponse<object>.SuccessResponse(new { settled = false, reconciliation = "late_or_terminal" }, "Late or terminal payment recorded for reconciliation.");
            }

            // Server-side amount verification against snapshot
            decimal expectedAmount = payment.PriceVndSnapshot ?? payment.Amount;
            if (payload.TransferAmount != expectedAmount)
            {
                using var mismatchTx = await _context.Database.BeginTransactionAsync(cancellationToken);
                var locked = await _paymentRepository.GetByProviderOrderCodeForUpdateAsync("SePay", orderCode, cancellationToken) ?? payment;
                if (locked.Status == "Pending")
                {
                    locked.Status = "AmountMismatch";
                    locked.ProviderTransactionId ??= sepayRef;
                    await _paymentRepository.UpdateAsync(locked, cancellationToken);
                }
                await mismatchTx.CommitAsync(cancellationToken);

                _logger.LogWarning("SePay webhook amount mismatch for {Code}: expected {Expected}, got {Actual}.",
                    matchedCode, expectedAmount, payload.TransferAmount);
                if (_auditMonitoring != null)
                {
                    await _auditMonitoring.RecordMonitoringEventAsync(
                        source: "SEPAY",
                        eventType: "SEPAY_AMOUNT_MISMATCH",
                        errorCode: "SEPAY_AMOUNT_MISMATCH",
                        httpStatus: 200,
                        correlationId: Activity.Current?.Id,
                        message: $"SePay amount mismatch for {matchedCode}: expected {expectedAmount}, received {payload.TransferAmount} (Ref={sepayRef}).",
                        cancellationToken: cancellationToken);
                }
                return ApiResponse<object>.SuccessResponse(new { settled = false, reconciliation = "amount_mismatch" }, "Amount mismatch recorded for reconciliation.");
            }

            await SettlePaymentInternalAsync(payment, sepayRef, cancellationToken);
            return ApiResponse<object>.SuccessResponse(new { settled = true }, "SePay payment settled successfully.");
        }

        public async Task<ApiResponse<PaymentStatusResponse>> ReconcileSePayPaymentAsync(
            int adminUserId,
            long paymentId,
            string? providerTransactionId,
            string? reason,
            CancellationToken cancellationToken = default)
        {
            var payment = await _paymentRepository.GetByIdAsync(paymentId, cancellationToken);
            if (payment == null)
            {
                return ApiResponse<PaymentStatusResponse>.FailureResponse("Payment not found.");
            }

            if (!string.Equals(payment.Provider, "SePay", StringComparison.OrdinalIgnoreCase))
            {
                return ApiResponse<PaymentStatusResponse>.FailureResponse("Chỉ hỗ trợ đối soát đơn hàng SePay.");
            }

            if (payment.Status == "Paid")
            {
                var alreadyDto = await MapToStatusResponseAsync(payment, cancellationToken);
                return ApiResponse<PaymentStatusResponse>.SuccessResponse(alreadyDto, "Payment already settled.");
            }

            string effectiveRef = !string.IsNullOrWhiteSpace(providerTransactionId)
                ? providerTransactionId.Trim()
                : payment.ProviderTransactionId ?? string.Empty;

            if (string.IsNullOrWhiteSpace(effectiveRef))
            {
                return ApiResponse<PaymentStatusResponse>.FailureResponse("Cần mã giao dịch SePay (ProviderTransactionId) đã xác minh từ webhook/sao kê để đối soát.");
            }

            // Re-open reconcilable status inside transaction and settle via standard SettlePaymentInternalAsync
            using (var reopenTx = await _context.Database.BeginTransactionAsync(cancellationToken))
            {
                var locked = await _paymentRepository.GetByProviderOrderCodeForUpdateAsync("SePay", payment.ProviderOrderCode, cancellationToken) ?? payment;
                if (locked.Status != "Paid")
                {
                    locked.Status = "Pending";
                    locked.ProviderTransactionId = effectiveRef;
                    await _paymentRepository.UpdateAsync(locked, cancellationToken);
                }
                await reopenTx.CommitAsync(cancellationToken);
                payment = locked;
            }

            payment = await SettlePaymentInternalAsync(payment, effectiveRef, cancellationToken);

            if (_auditMonitoring != null)
            {
                await _auditMonitoring.RecordAuditAsync(
                    actorUserId: adminUserId,
                    actorEmail: null,
                    actorRole: "Admin",
                    action: "SEPAY_PAYMENT_RECONCILED",
                    entityType: "PaymentTransaction",
                    entityId: payment.PaymentId.ToString(),
                    summary: $"Admin #{adminUserId} reconciled SePay payment #{payment.ProviderOrderCode} (Ref={effectiveRef}). Reason: {reason ?? "Verified SePay transfer"}",
                    cancellationToken: cancellationToken);
            }

            var dto = await MapToStatusResponseAsync(payment, cancellationToken);
            return ApiResponse<PaymentStatusResponse>.SuccessResponse(dto, "Đã đối soát và kích hoạt quyền lợi đơn hàng SePay thành công.");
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
