using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Entities.Payment;
using SystemService.DAL.Repositories.Identity.Interfaces;
using SystemService.DAL.Repositories.Payment.Interfaces;

namespace SystemService.BLL.Services.Payment.Implementations
{
    public class EntitlementService : IEntitlementService
    {
        private readonly IEntitlementRepository _entitlementRepository;
        private readonly ILogger<EntitlementService>? _logger;
        private readonly SystemDbContext? _dbContext;
        private readonly IUserRepository? _userRepository;
        private readonly ICreditRealtimeNotifier? _creditNotifier;
        private readonly INotificationService? _notifications;

        public EntitlementService(
            IEntitlementRepository entitlementRepository,
            ILogger<EntitlementService>? logger = null,
            SystemDbContext? dbContext = null,
            IUserRepository? userRepository = null,
            ICreditRealtimeNotifier? creditNotifier = null,
            INotificationService? notifications = null)
        {
            _entitlementRepository = entitlementRepository;
            _notifications = notifications;
            _logger = logger;
            _dbContext = dbContext;
            _userRepository = userRepository;
            _creditNotifier = creditNotifier;
        }

        public async Task<ApiResponse<DebatePassesSummaryResponse>> GetMyDebatePassesAsync(
            int userId,
            CancellationToken cancellationToken = default)
        {
            var allEntitlements = await _entitlementRepository.GetUserEntitlementsAsync(
                userId,
                PackageConstants.EntitlementTypeDebatePass,
                onlyActiveWithRemaining: false,
                cancellationToken);

            var nowUtc = DateTime.UtcNow;
            var soonThreshold = nowUtc.AddDays(7);
            var activeEntitlements = allEntitlements
                .Where(e => e.RemainingUses > 0 && (e.ExpiresAt == null || e.ExpiresAt > nowUtc))
                .ToList();

            var response = new DebatePassesSummaryResponse
            {
                TotalRemainingPasses = activeEntitlements.Sum(e => e.RemainingUses),
                TotalGrantedPasses = allEntitlements.Sum(e => e.GrantedUses),
                TotalUsedPasses = allEntitlements.Sum(e => Math.Max(0, e.GrantedUses - e.RemainingUses)),
                TotalPurchasedPasses = allEntitlements
                    .Where(e => string.Equals(e.GrantSource, PackageConstants.GrantSourcePayOS, StringComparison.OrdinalIgnoreCase))
                    .Sum(e => e.GrantedUses),
                TotalAdminGrantedPasses = allEntitlements
                    .Where(e => string.Equals(e.GrantSource, PackageConstants.GrantSourceAdmin, StringComparison.OrdinalIgnoreCase))
                    .Sum(e => e.GrantedUses),
                ExpiringSoonPasses = activeEntitlements
                    .Where(e => e.ExpiresAt.HasValue && e.ExpiresAt.Value <= soonThreshold)
                    .Sum(e => e.RemainingUses),
                ActiveEntitlementsCount = activeEntitlements.Count,
                Entitlements = activeEntitlements.Select(MapToItemDto).ToList()
            };

            return ApiResponse<DebatePassesSummaryResponse>.SuccessResponse(response);
        }

        public async Task<ApiResponse<OrganizerEntitlementsSummaryResponse>> GetMyOrganizerEntitlementsAsync(
            int userId,
            CancellationToken cancellationToken = default)
        {
            var allEntitlements = await _entitlementRepository.GetUserEntitlementsAsync(
                userId,
                PackageConstants.EntitlementTypeOrganizerRight,
                onlyActiveWithRemaining: false,
                cancellationToken);

            var nowUtc = DateTime.UtcNow;
            var activeEntitlements = allEntitlements
                .Where(e => e.RemainingUses > 0 && (e.ExpiresAt == null || e.ExpiresAt > nowUtc))
                .ToList();

            var remainingByScale = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                [CreditRuleCodes.ScaleSmall] = 0,
                [CreditRuleCodes.ScaleMedium] = 0,
                [CreditRuleCodes.ScaleLarge] = 0
            };
            var grantedByScale = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                [CreditRuleCodes.ScaleSmall] = 0,
                [CreditRuleCodes.ScaleMedium] = 0,
                [CreditRuleCodes.ScaleLarge] = 0
            };
            var usedByScale = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                [CreditRuleCodes.ScaleSmall] = 0,
                [CreditRuleCodes.ScaleMedium] = 0,
                [CreditRuleCodes.ScaleLarge] = 0
            };

            foreach (var e in activeEntitlements)
            {
                var scale = e.CompetitionScale?.Trim().ToUpperInvariant();
                if (!string.IsNullOrEmpty(scale))
                {
                    remainingByScale[scale] = remainingByScale.GetValueOrDefault(scale) + e.RemainingUses;
                }
            }

            foreach (var e in allEntitlements)
            {
                var scale = e.CompetitionScale?.Trim().ToUpperInvariant();
                if (!string.IsNullOrEmpty(scale))
                {
                    grantedByScale[scale] = grantedByScale.GetValueOrDefault(scale) + e.GrantedUses;
                    usedByScale[scale] = usedByScale.GetValueOrDefault(scale) + Math.Max(0, e.GrantedUses - e.RemainingUses);
                }
            }

            var response = new OrganizerEntitlementsSummaryResponse
            {
                TotalRemainingRights = activeEntitlements.Sum(e => e.RemainingUses),
                TotalGrantedRights = allEntitlements.Sum(e => e.GrantedUses),
                TotalUsedRights = allEntitlements.Sum(e => Math.Max(0, e.GrantedUses - e.RemainingUses)),
                RemainingByScale = remainingByScale,
                GrantedByScale = grantedByScale,
                UsedByScale = usedByScale,
                Entitlements = activeEntitlements.Select(MapToItemDto).ToList()
            };

            return ApiResponse<OrganizerEntitlementsSummaryResponse>.SuccessResponse(response);
        }

        public async Task<ApiResponse<List<PackageUsageHistoryItemDto>>> GetMyUsageHistoryAsync(
            int userId,
            int page = 1,
            int pageSize = 20,
            string? usageType = null,
            CancellationToken cancellationToken = default)
        {
            var (items, totalCount) = await _entitlementRepository.GetUsageHistoryAsync(
                userId, page, pageSize, usageType?.Trim().ToUpperInvariant(), cancellationToken);

            var result = items.Select(u => new PackageUsageHistoryItemDto
            {
                UsageId = u.UsageId,
                EntitlementId = u.EntitlementId,
                PackageCode = u.Entitlement?.ServicePackage?.PackageCode ?? (u.UsageType is PackageConstants.UsageTypeAiDebatePass or PackageConstants.UsageTypeP2pDebatePass ? "CUSTOM_DEBATE_PASSES" : null),
                PackageName = u.Entitlement?.ServicePackage?.PackageName ?? (u.UsageType == PackageConstants.UsageTypeAiDebatePass ? "Lượt Tranh biện AI" : u.UsageType == PackageConstants.UsageTypeP2pDebatePass ? "Lượt Tranh biện P2P" : null),
                CompetitionScale = u.Entitlement?.CompetitionScale,
                UsageType = u.UsageType,
                ReferenceType = u.ReferenceType,
                ReferenceId = u.ReferenceId,
                Status = u.Status,
                CreatedAt = u.CreatedAt,
                RefundedAt = u.RefundedAt
            }).ToList();

            return ApiResponse<List<PackageUsageHistoryItemDto>>.SuccessResponse(
                result,
                $"Page {page} of usage history (Total: {totalCount})");
        }

        public async Task<int> GetAvailableDebatePassCountAsync(int userId, CancellationToken cancellationToken = default)
        {
            var entitlements = await _entitlementRepository.GetUserEntitlementsAsync(
                userId,
                PackageConstants.EntitlementTypeDebatePass,
                onlyActiveWithRemaining: true,
                cancellationToken);

            return entitlements.Sum(e => e.RemainingUses);
        }

        public async Task<ApiResponse<EntitlementConsumptionResult>> ConsumeDebatePassAsync(
            int userId,
            int debateSessionId,
            CancellationToken cancellationToken = default)
        {
            var existingUsage = await _entitlementRepository.GetActiveUsageByReferenceAsync(
                PackageConstants.UsageTypeAiDebatePass,
                PackageConstants.ReferenceTypeDebateSession,
                debateSessionId,
                cancellationToken);

            if (existingUsage != null)
            {
                var remainingTotal = await GetAvailableDebatePassCountAsync(userId, cancellationToken);
                return ApiResponse<EntitlementConsumptionResult>.SuccessResponse(new EntitlementConsumptionResult
                {
                    UsageId = existingUsage.UsageId,
                    EntitlementId = existingUsage.EntitlementId,
                    RemainingUsesOnEntitlement = 0,
                    TotalRemainingUsesForType = remainingTotal,
                    AlreadyConsumed = true
                }, "Debate pass already consumed for this session.");
            }

            var nowUtc = DateTime.UtcNow;
            var candidates = await _entitlementRepository.GetAvailableDebatePassEntitlementsForUpdateAsync(userId, nowUtc, cancellationToken);
            int totalAvailable = candidates.Sum(c => c.RemainingUses);
            if (totalAvailable <= 0)
            {
                return ApiResponse<EntitlementConsumptionResult>.InsufficientDebatePassesResponse(1, 0);
            }

            // Priority: earliest ExpiresAt (non-null first), then earliest PurchasedAt, then EntitlementId
            var selected = candidates
                .OrderBy(e => e.ExpiresAt == null ? 1 : 0)
                .ThenBy(e => e.ExpiresAt)
                .ThenBy(e => e.PurchasedAt)
                .ThenBy(e => e.EntitlementId)
                .First();

            if (selected.RemainingUses <= 0)
            {
                return ApiResponse<EntitlementConsumptionResult>.InsufficientDebatePassesResponse(1, 0);
            }

            selected.RemainingUses -= 1;
            await _entitlementRepository.UpdateEntitlementAsync(selected, cancellationToken);

            var usage = new PackageUsageTransaction
            {
                EntitlementId = selected.EntitlementId,
                UserId = userId,
                UsageType = PackageConstants.UsageTypeAiDebatePass,
                ReferenceType = PackageConstants.ReferenceTypeDebateSession,
                ReferenceId = debateSessionId,
                Status = PackageConstants.UsageStatusConsumed,
                CreatedAt = nowUtc
            };

            try
            {
                await _entitlementRepository.AddUsageTransactionAsync(usage, cancellationToken);
            }
            catch (DbUpdateException ex)
            {
                _logger?.LogWarning(ex, "Concurrent Debate Pass consumption detected for DebateSession {SessionId}", debateSessionId);
                throw;
            }

            if (_creditNotifier != null)
            {
                _ = _creditNotifier.NotifyEntitlementUpdatedAsync(
                    userId,
                    PackageConstants.EntitlementTypeDebatePass,
                    -1,
                    selected.PaymentId,
                    null,
                    PackageConstants.UsageTypeAiDebatePass,
                    CancellationToken.None);
            }

            return ApiResponse<EntitlementConsumptionResult>.SuccessResponse(new EntitlementConsumptionResult
            {
                UsageId = usage.UsageId,
                EntitlementId = selected.EntitlementId,
                RemainingUsesOnEntitlement = selected.RemainingUses,
                TotalRemainingUsesForType = totalAvailable - 1,
                AlreadyConsumed = false
            }, "Consumed 1 AI Debate Pass.");
        }

        public async Task<ApiResponse<int>> RefundDebatePassAsync(
            int userId,
            int debateSessionId,
            CancellationToken cancellationToken = default)
        {
            var activeUsage = await _entitlementRepository.GetActiveUsageByReferenceAsync(
                PackageConstants.UsageTypeAiDebatePass,
                PackageConstants.ReferenceTypeDebateSession,
                debateSessionId,
                cancellationToken);

            if (activeUsage == null || activeUsage.UserId != userId)
            {
                var remaining = await GetAvailableDebatePassCountAsync(userId, cancellationToken);
                return ApiResponse<int>.SuccessResponse(remaining, "No active debate pass charge to refund.");
            }

            var entitlement = await _entitlementRepository.GetEntitlementByIdForUpdateAsync(activeUsage.EntitlementId, cancellationToken);
            if (entitlement != null && entitlement.RemainingUses < entitlement.GrantedUses)
            {
                entitlement.RemainingUses += 1;
                await _entitlementRepository.UpdateEntitlementAsync(entitlement, cancellationToken);
            }

            activeUsage.Status = PackageConstants.UsageStatusRefunded;
            activeUsage.RefundedAt = DateTime.UtcNow;
            await _entitlementRepository.UpdateUsageTransactionAsync(activeUsage, cancellationToken);

            if (_creditNotifier != null)
            {
                _ = _creditNotifier.NotifyEntitlementUpdatedAsync(
                    userId,
                    PackageConstants.EntitlementTypeDebatePass,
                    1,
                    entitlement?.PaymentId,
                    null,
                    "REFUND_AI_DEBATE_PASS",
                    CancellationToken.None);
            }
            if (_notifications != null)
                await _notifications.NotifyAsync(userId, Notices.DebatePassRefunded(debateSessionId), CancellationToken.None);

            var newTotal = await GetAvailableDebatePassCountAsync(userId, cancellationToken);
            return ApiResponse<int>.SuccessResponse(newTotal, "Refunded 1 AI Debate Pass.");
        }

        public async Task<ApiResponse<EntitlementConsumptionResult>> ConsumeParticipantDebatePassAsync(
            int userId,
            int participantId,
            CancellationToken cancellationToken = default)
        {
            var existingUsage = await _entitlementRepository.GetActiveUsageByReferenceAsync(
                PackageConstants.UsageTypeP2pDebatePass,
                PackageConstants.ReferenceTypeDebateParticipant,
                participantId,
                cancellationToken);

            if (existingUsage != null)
            {
                var remainingTotal = await GetAvailableDebatePassCountAsync(userId, cancellationToken);
                return ApiResponse<EntitlementConsumptionResult>.SuccessResponse(new EntitlementConsumptionResult
                {
                    UsageId = existingUsage.UsageId,
                    EntitlementId = existingUsage.EntitlementId,
                    RemainingUsesOnEntitlement = 0,
                    TotalRemainingUsesForType = remainingTotal,
                    AlreadyConsumed = true
                }, "Debate pass already consumed for this participant.");
            }

            var nowUtc = DateTime.UtcNow;
            var candidates = await _entitlementRepository.GetAvailableDebatePassEntitlementsForUpdateAsync(userId, nowUtc, cancellationToken);
            int totalAvailable = candidates.Sum(c => c.RemainingUses);
            if (totalAvailable <= 0)
            {
                return ApiResponse<EntitlementConsumptionResult>.InsufficientDebatePassesResponse(1, 0);
            }

            var selected = candidates
                .OrderBy(e => e.ExpiresAt == null ? 1 : 0)
                .ThenBy(e => e.ExpiresAt)
                .ThenBy(e => e.PurchasedAt)
                .ThenBy(e => e.EntitlementId)
                .First();

            if (selected.RemainingUses <= 0)
            {
                return ApiResponse<EntitlementConsumptionResult>.InsufficientDebatePassesResponse(1, 0);
            }

            selected.RemainingUses -= 1;
            await _entitlementRepository.UpdateEntitlementAsync(selected, cancellationToken);

            var usage = new PackageUsageTransaction
            {
                EntitlementId = selected.EntitlementId,
                UserId = userId,
                UsageType = PackageConstants.UsageTypeP2pDebatePass,
                ReferenceType = PackageConstants.ReferenceTypeDebateParticipant,
                ReferenceId = participantId,
                Status = PackageConstants.UsageStatusConsumed,
                CreatedAt = nowUtc
            };

            try
            {
                await _entitlementRepository.AddUsageTransactionAsync(usage, cancellationToken);
            }
            catch (DbUpdateException ex)
            {
                _logger?.LogWarning(ex, "Concurrent P2P Debate Pass consumption detected for DebateParticipant {ParticipantId}", participantId);
                throw;
            }

            if (_creditNotifier != null)
            {
                _ = _creditNotifier.NotifyEntitlementUpdatedAsync(
                    userId,
                    PackageConstants.EntitlementTypeDebatePass,
                    -1,
                    selected.PaymentId,
                    null,
                    PackageConstants.UsageTypeP2pDebatePass,
                    CancellationToken.None);
            }

            return ApiResponse<EntitlementConsumptionResult>.SuccessResponse(new EntitlementConsumptionResult
            {
                UsageId = usage.UsageId,
                EntitlementId = selected.EntitlementId,
                RemainingUsesOnEntitlement = selected.RemainingUses,
                TotalRemainingUsesForType = totalAvailable - 1,
                AlreadyConsumed = false
            }, "Consumed 1 P2P Debate Pass.");
        }

        public async Task<ApiResponse<int>> RefundParticipantDebatePassAsync(
            int userId,
            int participantId,
            CancellationToken cancellationToken = default)
        {
            var activeUsage = await _entitlementRepository.GetActiveUsageByReferenceAsync(
                PackageConstants.UsageTypeP2pDebatePass,
                PackageConstants.ReferenceTypeDebateParticipant,
                participantId,
                cancellationToken);

            if (activeUsage == null || activeUsage.UserId != userId)
            {
                var remaining = await GetAvailableDebatePassCountAsync(userId, cancellationToken);
                return ApiResponse<int>.SuccessResponse(remaining, "No active P2P debate pass charge to refund.");
            }

            var entitlement = await _entitlementRepository.GetEntitlementByIdForUpdateAsync(activeUsage.EntitlementId, cancellationToken);
            if (entitlement != null && entitlement.RemainingUses < entitlement.GrantedUses)
            {
                entitlement.RemainingUses += 1;
                await _entitlementRepository.UpdateEntitlementAsync(entitlement, cancellationToken);
            }

            activeUsage.Status = PackageConstants.UsageStatusRefunded;
            activeUsage.RefundedAt = DateTime.UtcNow;
            await _entitlementRepository.UpdateUsageTransactionAsync(activeUsage, cancellationToken);

            if (_creditNotifier != null)
            {
                _ = _creditNotifier.NotifyEntitlementUpdatedAsync(
                    userId,
                    PackageConstants.EntitlementTypeDebatePass,
                    1,
                    entitlement?.PaymentId,
                    null,
                    "REFUND_P2P_DEBATE_PASS",
                    CancellationToken.None);
            }
            if (_notifications != null)
                await _notifications.NotifyAsync(userId, Notices.P2pDebatePassRefunded(participantId), CancellationToken.None);

            var newTotal = await GetAvailableDebatePassCountAsync(userId, cancellationToken);
            return ApiResponse<int>.SuccessResponse(newTotal, "Refunded 1 P2P Debate Pass.");
        }

        public async Task<ApiResponse<EntitlementConsumptionResult>> ConsumeOrganizerRightAsync(
            int userId,
            string requiredScale,
            int competitionId,
            CancellationToken cancellationToken = default)
        {
            var existingUsage = await _entitlementRepository.GetActiveUsageByReferenceAsync(
                PackageConstants.UsageTypeCreateCompetition,
                PackageConstants.ReferenceTypeCompetition,
                competitionId,
                cancellationToken);

            if (existingUsage != null)
            {
                return ApiResponse<EntitlementConsumptionResult>.SuccessResponse(new EntitlementConsumptionResult
                {
                    UsageId = existingUsage.UsageId,
                    EntitlementId = existingUsage.EntitlementId,
                    AlreadyConsumed = true
                }, "Organizer right already consumed for this competition.");
            }

            var eligibleScales = PackageConstants.GetEligibleOrganizerScalesInPriorityOrder(requiredScale);
            if (eligibleScales.Count == 0)
            {
                return ApiResponse<EntitlementConsumptionResult>.FailureResponse($"Unsupported competition scale: {requiredScale}");
            }

            var nowUtc = DateTime.UtcNow;
            var candidates = await _entitlementRepository.GetAvailableOrganizerEntitlementsForUpdateAsync(
                userId, eligibleScales, nowUtc, cancellationToken);

            if (candidates.Count == 0)
            {
                return ApiResponse<EntitlementConsumptionResult>.InsufficientOrganizerEntitlementResponse(requiredScale);
            }

            // Priority: smallest eligible scale first (to avoid wasting LARGE on SMALL),
            // then earliest ExpiresAt (non-null first), then earliest PurchasedAt, then EntitlementId.
            var selected = candidates
                .OrderBy(e => PackageConstants.GetScaleRank(e.CompetitionScale))
                .ThenBy(e => e.ExpiresAt == null ? 1 : 0)
                .ThenBy(e => e.ExpiresAt)
                .ThenBy(e => e.PurchasedAt)
                .ThenBy(e => e.EntitlementId)
                .First();

            if (selected.RemainingUses <= 0)
            {
                return ApiResponse<EntitlementConsumptionResult>.InsufficientOrganizerEntitlementResponse(requiredScale);
            }

            selected.RemainingUses -= 1;
            await _entitlementRepository.UpdateEntitlementAsync(selected, cancellationToken);

            var usage = new PackageUsageTransaction
            {
                EntitlementId = selected.EntitlementId,
                UserId = userId,
                UsageType = PackageConstants.UsageTypeCreateCompetition,
                ReferenceType = PackageConstants.ReferenceTypeCompetition,
                ReferenceId = competitionId,
                Status = PackageConstants.UsageStatusConsumed,
                CreatedAt = nowUtc
            };

            await _entitlementRepository.AddUsageTransactionAsync(usage, cancellationToken);

            if (_creditNotifier != null)
            {
                _ = _creditNotifier.NotifyEntitlementUpdatedAsync(
                    userId,
                    PackageConstants.EntitlementTypeOrganizerRight,
                    -1,
                    selected.PaymentId,
                    selected.CompetitionScale,
                    PackageConstants.UsageTypeCreateCompetition,
                    CancellationToken.None);
            }

            int remainingRights = candidates.Sum(c => c.RemainingUses);
            return ApiResponse<EntitlementConsumptionResult>.SuccessResponse(new EntitlementConsumptionResult
            {
                UsageId = usage.UsageId,
                EntitlementId = selected.EntitlementId,
                RemainingUsesOnEntitlement = selected.RemainingUses,
                TotalRemainingUsesForType = remainingRights,
                ConsumedScale = selected.CompetitionScale,
                AlreadyConsumed = false
            }, "Consumed 1 Organizer right.");
        }

        public async Task<ApiResponse<int>> RefundOrganizerRightAsync(
            int userId,
            int competitionId,
            CancellationToken cancellationToken = default)
        {
            var activeUsage = await _entitlementRepository.GetActiveUsageByReferenceAsync(
                PackageConstants.UsageTypeCreateCompetition,
                PackageConstants.ReferenceTypeCompetition,
                competitionId,
                cancellationToken);

            if (activeUsage == null || activeUsage.UserId != userId)
            {
                return ApiResponse<int>.SuccessResponse(0, "No active organizer right charge to refund.");
            }

            var entitlement = await _entitlementRepository.GetEntitlementByIdForUpdateAsync(activeUsage.EntitlementId, cancellationToken);
            if (entitlement != null && entitlement.RemainingUses < entitlement.GrantedUses)
            {
                entitlement.RemainingUses += 1;
                await _entitlementRepository.UpdateEntitlementAsync(entitlement, cancellationToken);
            }

            activeUsage.Status = PackageConstants.UsageStatusRefunded;
            activeUsage.RefundedAt = DateTime.UtcNow;
            await _entitlementRepository.UpdateUsageTransactionAsync(activeUsage, cancellationToken);

            if (_creditNotifier != null)
            {
                _ = _creditNotifier.NotifyEntitlementUpdatedAsync(
                    userId,
                    PackageConstants.EntitlementTypeOrganizerRight,
                    1,
                    entitlement?.PaymentId,
                    entitlement?.CompetitionScale,
                    "REFUND_ORGANIZER_RIGHT",
                    CancellationToken.None);
            }

            return ApiResponse<int>.SuccessResponse(1, "Refunded 1 Organizer right.");
        }

        public async Task<ApiResponse<AdminEntitlementGrantResponse>> AdminGrantDebatePassesAsync(
            int adminUserId,
            AdminGrantDebatePassesRequest request,
            CancellationToken cancellationToken = default)
        {
            if (request == null)
            {
                return ApiResponse<AdminEntitlementGrantResponse>.FailureResponse("Request body is required.");
            }

            if (request.Amount <= 0 || request.Amount > 100000)
            {
                return ApiResponse<AdminEntitlementGrantResponse>.FailureResponse("Amount must be between 1 and 100,000 passes.");
            }

            var reason = request.Reason?.Trim();
            if (string.IsNullOrWhiteSpace(reason) || reason.Length > 500)
            {
                return ApiResponse<AdminEntitlementGrantResponse>.FailureResponse("Reason is required and must not exceed 500 characters.");
            }

            var requestId = request.RequestId?.Trim();
            if (string.IsNullOrWhiteSpace(requestId) || requestId.Length > 100)
            {
                return ApiResponse<AdminEntitlementGrantResponse>.FailureResponse("RequestId (or X-Idempotency-Key) is required and must not exceed 100 characters.");
            }

            if (_userRepository == null)
            {
                return ApiResponse<AdminEntitlementGrantResponse>.FailureResponse("UserRepository is not configured.");
            }

            var adminUser = await _userRepository.GetUserWithRolesAsync(adminUserId, cancellationToken);
            if (adminUser == null || !adminUser.IsActive || !adminUser.UserRoles.Any(ur => ur.Role != null && ur.Role.RoleName == "Admin"))
            {
                return ApiResponse<AdminEntitlementGrantResponse>.FailureWithCode("Only active Admin accounts can grant debate passes.", "FORBIDDEN");
            }

            User? targetUser = null;
            if (request.TargetUserId.HasValue && request.TargetUserId.Value > 0)
            {
                targetUser = await _userRepository.GetByIdAsync(request.TargetUserId.Value, cancellationToken);
            }
            else if (!string.IsNullOrWhiteSpace(request.TargetEmail))
            {
                targetUser = await _userRepository.GetByEmailAsync(request.TargetEmail.Trim(), cancellationToken);
            }
            else
            {
                return ApiResponse<AdminEntitlementGrantResponse>.FailureResponse("TargetUserId or TargetEmail is required.");
            }

            if (targetUser == null || !targetUser.IsActive)
            {
                return ApiResponse<AdminEntitlementGrantResponse>.FailureWithCode("Target user not found or inactive.", "USER_NOT_FOUND");
            }

            var existingGrant = await _entitlementRepository.GetAdminGrantByRequestIdAsync(requestId, cancellationToken);
            if (existingGrant != null)
            {
                int currentTotal = await GetAvailableDebatePassCountAsync(existingGrant.TargetUserId, cancellationToken);
                return ApiResponse<AdminEntitlementGrantResponse>.SuccessResponse(new AdminEntitlementGrantResponse
                {
                    GrantId = existingGrant.GrantId,
                    AdminUserId = existingGrant.AdminUserId,
                    TargetUserId = existingGrant.TargetUserId,
                    TargetEmail = existingGrant.TargetUser?.Email ?? targetUser.Email,
                    EntitlementId = existingGrant.EntitlementId,
                    EntitlementType = existingGrant.EntitlementType,
                    Amount = existingGrant.Amount,
                    Reason = existingGrant.Reason,
                    RequestId = existingGrant.RequestId,
                    GrantedAt = existingGrant.GrantedAt,
                    AlreadyGranted = true,
                    TargetTotalRemainingPasses = currentTotal
                }, "Debate passes already granted for this RequestId (idempotent replay).");
            }

            var nowUtc = DateTime.UtcNow;
            var entitlement = new UserPackageEntitlement
            {
                UserId = targetUser.UserId,
                PackageId = null,
                PaymentId = null,
                GrantSource = PackageConstants.GrantSourceAdmin,
                EntitlementType = PackageConstants.EntitlementTypeDebatePass,
                GrantedUses = request.Amount,
                RemainingUses = request.Amount,
                CompetitionScale = null,
                PurchasedAt = nowUtc,
                ExpiresAt = null
            };

            AdminEntitlementGrant grant;
            if (_dbContext != null)
            {
                await using var tx = await _dbContext.Database.BeginTransactionAsync(cancellationToken);
                try
                {
                    var dup = await _entitlementRepository.GetAdminGrantByRequestIdAsync(requestId, cancellationToken);
                    if (dup != null)
                    {
                        await tx.CommitAsync(cancellationToken);
                        int currentTotal = await GetAvailableDebatePassCountAsync(dup.TargetUserId, cancellationToken);
                        return ApiResponse<AdminEntitlementGrantResponse>.SuccessResponse(new AdminEntitlementGrantResponse
                        {
                            GrantId = dup.GrantId,
                            AdminUserId = dup.AdminUserId,
                            TargetUserId = dup.TargetUserId,
                            TargetEmail = dup.TargetUser?.Email ?? targetUser.Email,
                            EntitlementId = dup.EntitlementId,
                            EntitlementType = dup.EntitlementType,
                            Amount = dup.Amount,
                            Reason = dup.Reason,
                            RequestId = dup.RequestId,
                            GrantedAt = dup.GrantedAt,
                            AlreadyGranted = true,
                            TargetTotalRemainingPasses = currentTotal
                        }, "Debate passes already granted for this RequestId (idempotent replay).");
                    }

                    await _entitlementRepository.AddEntitlementAsync(entitlement, cancellationToken);

                    grant = new AdminEntitlementGrant
                    {
                        AdminUserId = adminUserId,
                        TargetUserId = targetUser.UserId,
                        EntitlementId = entitlement.EntitlementId,
                        EntitlementType = PackageConstants.EntitlementTypeDebatePass,
                        Amount = request.Amount,
                        CompetitionScale = null,
                        Reason = reason,
                        RequestId = requestId,
                        GrantedAt = nowUtc
                    };
                    await _entitlementRepository.AddAdminGrantAsync(grant, cancellationToken);

                    await tx.CommitAsync(cancellationToken);
                }
                catch
                {
                    await tx.RollbackAsync(cancellationToken);
                    throw;
                }
            }
            else
            {
                await _entitlementRepository.AddEntitlementAsync(entitlement, cancellationToken);
                grant = new AdminEntitlementGrant
                {
                    AdminUserId = adminUserId,
                    TargetUserId = targetUser.UserId,
                    EntitlementId = entitlement.EntitlementId,
                    EntitlementType = PackageConstants.EntitlementTypeDebatePass,
                    Amount = request.Amount,
                    CompetitionScale = null,
                    Reason = reason,
                    RequestId = requestId,
                    GrantedAt = nowUtc
                };
                await _entitlementRepository.AddAdminGrantAsync(grant, cancellationToken);
            }

            if (_creditNotifier != null)
            {
                _ = _creditNotifier.NotifyEntitlementUpdatedAsync(
                    targetUser.UserId,
                    PackageConstants.EntitlementTypeDebatePass,
                    request.Amount,
                    null,
                    null,
                    PackageConstants.GrantSourceAdmin,
                    CancellationToken.None);
            }
            if (_notifications != null)
                await _notifications.NotifyAsync(targetUser.UserId, Notices.DebatePassesGranted(request.Amount), CancellationToken.None);

            int totalRemaining = await GetAvailableDebatePassCountAsync(targetUser.UserId, cancellationToken);
            _logger?.LogInformation("Admin {AdminId} granted {Amount} AI Debate passes to User {TargetId} ({Email}) [RequestId={RequestId}].",
                adminUserId, request.Amount, targetUser.UserId, targetUser.Email, requestId);

            return ApiResponse<AdminEntitlementGrantResponse>.SuccessResponse(new AdminEntitlementGrantResponse
            {
                GrantId = grant.GrantId,
                AdminUserId = grant.AdminUserId,
                TargetUserId = grant.TargetUserId,
                TargetEmail = targetUser.Email,
                EntitlementId = grant.EntitlementId,
                EntitlementType = grant.EntitlementType,
                Amount = grant.Amount,
                Reason = grant.Reason,
                RequestId = grant.RequestId,
                GrantedAt = grant.GrantedAt,
                AlreadyGranted = false,
                TargetTotalRemainingPasses = totalRemaining
            }, $"Đã cấp {request.Amount} lượt AI Debate cho {targetUser.Email}.");
        }

        public async Task<ApiResponse<List<AdminEntitlementGrantResponse>>> GetAdminGrantsAsync(
            int? targetUserId = null,
            int page = 1,
            int pageSize = 20,
            CancellationToken cancellationToken = default)
        {
            var (items, totalCount) = await _entitlementRepository.GetAdminGrantsAsync(targetUserId, page, pageSize, cancellationToken);
            var response = items.Select(g => new AdminEntitlementGrantResponse
            {
                GrantId = g.GrantId,
                AdminUserId = g.AdminUserId,
                TargetUserId = g.TargetUserId,
                TargetEmail = g.TargetUser?.Email,
                EntitlementId = g.EntitlementId,
                EntitlementType = g.EntitlementType,
                Amount = g.Amount,
                Reason = g.Reason,
                RequestId = g.RequestId,
                GrantedAt = g.GrantedAt,
                AlreadyGranted = false,
                TargetTotalRemainingPasses = 0
            }).ToList();

            return ApiResponse<List<AdminEntitlementGrantResponse>>.SuccessResponse(response, $"Page {page} of admin grants (Total: {totalCount})");
        }

        private static UserEntitlementItemDto MapToItemDto(UserPackageEntitlement e)
        {
            string? packageCode = e.ServicePackage?.PackageCode;
            string? packageName = e.ServicePackage?.PackageName;

            if (string.IsNullOrEmpty(packageCode))
            {
                if (e.GrantSource == PackageConstants.GrantSourceAdmin)
                {
                    packageCode = PackageConstants.GrantSourceAdmin;
                    packageName = "Admin cấp lượt AI Debate";
                }
                else if (e.GrantSource == PackageConstants.GrantSourceWelcomeBonus)
                {
                    packageCode = PackageConstants.GrantSourceWelcomeBonus;
                    packageName = "Quà chào mừng thành viên mới (5 lượt AI Debate)";
                }
                else if (e.GrantSource == PackageConstants.GrantSourceRewardRedeem)
                {
                    packageCode = PackageConstants.GrantSourceRewardRedeem;
                    packageName = "Đổi từ Điểm thưởng";
                }
                else if (e.EntitlementType == PackageConstants.EntitlementTypeDebatePass)
                {
                    packageCode = "CUSTOM_DEBATE_PASSES";
                    packageName = "Lượt AI Debate tự do";
                }
            }

            return new UserEntitlementItemDto
            {
                EntitlementId = e.EntitlementId,
                PackageId = e.PackageId,
                PackageCode = packageCode,
                PackageName = packageName,
                PaymentId = e.PaymentId,
                GrantSource = e.GrantSource,
                EntitlementType = e.EntitlementType,
                GrantedUses = e.GrantedUses,
                RemainingUses = e.RemainingUses,
                CompetitionScale = e.CompetitionScale,
                PurchasedAt = e.PurchasedAt,
                ExpiresAt = e.ExpiresAt
            };
        }

        public async Task<bool> GrantWelcomeDebatePassesAsync(
            int userId,
            int passCount = PackageConstants.DefaultWelcomeDebatePasses,
            CancellationToken cancellationToken = default)
        {
            if (passCount <= 0) return false;

            var existing = await _entitlementRepository.GetUserEntitlementsAsync(
                userId, PackageConstants.EntitlementTypeDebatePass, onlyActiveWithRemaining: false, cancellationToken: cancellationToken);
            if (existing.Any(e => string.Equals(e.GrantSource, PackageConstants.GrantSourceWelcomeBonus, StringComparison.OrdinalIgnoreCase)))
            {
                return false;
            }

            var entitlement = new UserPackageEntitlement
            {
                UserId = userId,
                PackageId = null,
                PaymentId = null,
                GrantSource = PackageConstants.GrantSourceWelcomeBonus,
                EntitlementType = PackageConstants.EntitlementTypeDebatePass,
                GrantedUses = passCount,
                RemainingUses = passCount,
                CompetitionScale = null,
                PurchasedAt = DateTime.UtcNow,
                ExpiresAt = null
            };

            await _entitlementRepository.AddEntitlementAsync(entitlement, cancellationToken);
            _logger?.LogInformation("Granted {PassCount} welcome AI Debate passes to user {UserId}", passCount, userId);

            if (_creditNotifier != null)
            {
                _ = _creditNotifier.NotifyEntitlementUpdatedAsync(
                    userId, PackageConstants.EntitlementTypeDebatePass, passCount,
                    paymentId: null, competitionScale: null, reason: "WELCOME_BONUS", cancellationToken: CancellationToken.None);
            }

            return true;
        }
    }
}
