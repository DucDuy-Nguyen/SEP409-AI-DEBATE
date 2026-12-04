using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.DTOs.Competition.Management;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Payment;
using SystemService.DAL.Repositories.Competition.Interfaces;
using SystemService.DAL.Repositories.Identity.Interfaces;
using SystemService.DAL.Repositories.Payment.Interfaces;

namespace SystemService.BLL.Services.Competition.Implementations
{
    public class CompetitionService : ICompetitionService
    {
        private readonly ICompetitionRepository _competitionRepository;
        private readonly IDebateFormatRepository _debateFormatRepository;
        private readonly IUserRepository _userRepository;
        private readonly ICompetitionRegistrationRepository _registrationRepository;
        private readonly ICompetitionTeamRepository _teamRepository;
        private readonly IWalletRepository? _walletRepository;
        private readonly ICreditService? _creditService;
        private readonly SystemDbContext? _dbContext;
        private readonly ICreditRealtimeNotifier? _creditNotifier;
        private readonly IEntitlementService? _entitlementService;
        private readonly SystemService.BLL.Services.Terms.ITermsService? _terms;
        private readonly ICompetitionRealtimeNotifier? _competitionNotifier;
        private readonly INotificationService? _notifications;
        private readonly IMediaStorage? _mediaStorage;

        public const long MaxCoverImageBytes = 50L * 1024 * 1024;

        public CompetitionService(
            ICompetitionRepository competitionRepository,
            IDebateFormatRepository debateFormatRepository,
            IUserRepository userRepository,
            ICompetitionRegistrationRepository registrationRepository,
            ICompetitionTeamRepository teamRepository,
            IWalletRepository? walletRepository = null,
            ICreditService? creditService = null,
            SystemDbContext? dbContext = null,
            ICreditRealtimeNotifier? creditNotifier = null,
            IEntitlementService? entitlementService = null,
            ICompetitionRealtimeNotifier? competitionNotifier = null,
            INotificationService? notifications = null,
            SystemService.BLL.Services.Terms.ITermsService? terms = null,
            IMediaStorage? mediaStorage = null)
        {
            _terms = terms;
            _competitionNotifier = competitionNotifier;
            _notifications = notifications;
            _mediaStorage = mediaStorage;
            _competitionRepository = competitionRepository;
            _debateFormatRepository = debateFormatRepository;
            _userRepository = userRepository;
            _registrationRepository = registrationRepository;
            _teamRepository = teamRepository;
            _walletRepository = walletRepository;
            _creditService = creditService;
            _dbContext = dbContext;
            _creditNotifier = creditNotifier;
            _entitlementService = entitlementService;
        }

        public async Task<ApiResponse<CompetitionResponse>> CreateAsync(int createdByUserId, CreateCompetitionRequest request, CancellationToken cancellationToken = default)
        {
            var creator = await _userRepository.GetUserWithRolesAsync(createdByUserId, cancellationToken);
            if (creator == null)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("User not found.");
            }

            if (!creator.IsActive)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("User account is inactive.", CompetitionErrorCodes.Forbidden);
            }

            if (_terms != null && !await _terms.HasAcceptedOrganizerTermsAsync(createdByUserId, cancellationToken))
                return ApiResponse<CompetitionResponse>.FailureWithCode("Hãy đọc và xác nhận Quy định dành cho ban tổ chức trước khi tạo hoặc gửi duyệt giải.", SystemService.BLL.Services.Terms.TermsErrorCodes.OrganizerTermsRequired, CompetitionErrorCodes.Conflict);


            // Who may create one is decided by the Organizer package (entitlement check below), not by the role
            if (string.IsNullOrWhiteSpace(request.Title))
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("Title is required.");
            }

            var trimmedTitle = request.Title.Trim();
            if (trimmedTitle.Length > 200)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("Title must not exceed 200 characters.");
            }

            if (request.ForfeitAfterMinutes is < CompetitionStaff.MinForfeitMinutes or > CompetitionStaff.MaxForfeitMinutes)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse(
                    $"ForfeitAfterMinutes must be between {CompetitionStaff.MinForfeitMinutes} and {CompetitionStaff.MaxForfeitMinutes}.");
            }

            if (CompetitionStaff.ValidateTiming(request.MatchPrepSeconds, request.MatchTurnSeconds, request.MatchTurnPrepSeconds) is { } invalidTiming)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("Match" + invalidTiming);
            }

            var type = request.CompetitionType?.ToUpperInvariant();
            if (type != "INDIVIDUAL" && type != "TEAM")
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("CompetitionType must be either INDIVIDUAL or TEAM.");
            }

            // The format follows the competition type (matches are played in "1 vs 1" / "2 vs 2" rooms);
            // a FormatId sent by the client is ignored because format ids differ between databases.
            int formatId = await _debateFormatRepository.GetOrCreateForCompetitionTypeAsync(type, cancellationToken);

            if (!CreditRuleCodes.TryResolveCompetitionScale(
                    type,
                    request.MaxParticipants,
                    maxTeams: null,
                    out var scale,
                    out var ruleCode,
                    out var normalizedMaxParticipants,
                    out _,
                    out var scaleError))
            {
                return ApiResponse<CompetitionResponse>.FailureResponse(scaleError ?? "Invalid competition capacity.");
            }

            if (request.RegistrationEnd <= request.RegistrationStart)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("RegistrationEnd must be after RegistrationStart.");
            }

            if (request.StartDate < request.RegistrationEnd)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("StartDate must be on or after RegistrationEnd.");
            }

            if (request.EndDate.HasValue && request.EndDate.Value < request.StartDate)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("EndDate must be on or after StartDate.");
            }

            var requestId = request.RequestId?.Trim();

            if (_dbContext != null)
            {
                await using var transaction = await _dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                try
                {
                    // Duplicate submit protection within short retry window (idempotent replay)
                    var duplicateWindowStart = DateTime.UtcNow.AddSeconds(-30);
                    var recentDuplicate = await _dbContext.Competitions
                        .AsNoTracking()
                        .FirstOrDefaultAsync(c =>
                            c.CreatedBy == createdByUserId
                            && c.Title == trimmedTitle
                            && c.CompetitionType == type
                            && c.MaxParticipants == normalizedMaxParticipants
                            && c.RegistrationStart == request.RegistrationStart
                            && c.RegistrationEnd == request.RegistrationEnd
                            && c.StartDate == request.StartDate
                            && c.CreatedAt >= duplicateWindowStart,
                            cancellationToken);

                    if (recentDuplicate != null)
                    {
                        await transaction.CommitAsync(cancellationToken);
                        var dupResp = MapToResponse(recentDuplicate, scale, 0, null);
                        return ApiResponse<CompetitionResponse>.SuccessResponse(dupResp, "Competition already created.");
                    }

                    // Pre-check Organizer entitlement before creating Competition row (prevents partial state on non-relational InMemory DB)
                    if (_entitlementService != null)
                    {
                        var entitlementsResp = await _entitlementService.GetMyOrganizerEntitlementsAsync(createdByUserId, cancellationToken);
                        var eligibleScales = PackageConstants.GetEligibleOrganizerScalesInPriorityOrder(scale);
                        bool hasEligible = entitlementsResp.Success
                            && entitlementsResp.Data != null
                            && entitlementsResp.Data.Entitlements.Any(e =>
                                e.RemainingUses > 0
                                && e.CompetitionScale != null
                                && eligibleScales.Contains(e.CompetitionScale));

                        if (!hasEligible)
                        {
                            await transaction.RollbackAsync(cancellationToken);
                            return ApiResponse<CompetitionResponse>.InsufficientOrganizerEntitlementResponse(scale);
                        }
                    }

                    var competition = new SystemService.DAL.Entities.Competition.Competition
                    {
                        Title = trimmedTitle,
                        Description = request.Description,
                        CreatedBy = createdByUserId,
                        CompetitionType = type,
                        FormatId = formatId,
                        MaxParticipants = normalizedMaxParticipants,
                        RegistrationStart = request.RegistrationStart,
                        RegistrationEnd = request.RegistrationEnd,
                        StartDate = request.StartDate,
                        EndDate = request.EndDate,
                        Status = "Draft",
                        ApprovalStatus = CompetitionApprovalStatuses.NotSubmitted,
                        IsPublic = request.IsPublic,
                        ForfeitAfterMinutes = request.ForfeitAfterMinutes ?? CompetitionStaff.DefaultForfeitMinutes,
                MatchPrepSeconds = request.MatchPrepSeconds ?? 300,
                MatchTurnSeconds = request.MatchTurnSeconds ?? 180,
                MatchTurnPrepSeconds = request.MatchTurnPrepSeconds ?? 60,
                        AllowSpectators = request.AllowSpectators,
                        CreatedAt = DateTime.UtcNow
                    };

                    await _dbContext.Competitions.AddAsync(competition, cancellationToken);
                    await _dbContext.SaveChangesAsync(cancellationToken);

                    // Only auto-assign creator as CompetitionJudge if creator already holds Organizer or Admin role.
                    // Regular Debater accounts are not default-qualified as Judges.
                    bool isQualifiedJudge = creator.UserRoles.Any(ur =>
                        ur.Role != null && (ur.Role.RoleName == "Organizer" || ur.Role.RoleName == "Admin"));
                    if (isQualifiedJudge)
                    {
                        var judge = new CompetitionJudge
                        {
                            CompetitionId = competition.CompetitionId,
                            UserId = createdByUserId,
                            AssignedAt = DateTime.UtcNow
                        };
                        await _dbContext.CompetitionJudges.AddAsync(judge, cancellationToken);
                        await _dbContext.SaveChangesAsync(cancellationToken);
                    }

                    EntitlementConsumptionResult? consumption = null;
                    if (_entitlementService != null)
                    {
                        var consumeResult = await _entitlementService.ConsumeOrganizerRightAsync(
                            createdByUserId, scale, competition.CompetitionId, cancellationToken);

                        if (!consumeResult.Success)
                        {
                            await transaction.RollbackAsync(cancellationToken);
                            if (!_dbContext.Database.IsRelational())
                            {
                                _dbContext.Competitions.Remove(competition);
                                await _dbContext.SaveChangesAsync(cancellationToken);
                            }
                            return ApiResponse<CompetitionResponse>.InsufficientOrganizerEntitlementResponse(scale);
                        }
                        consumption = consumeResult.Data;
                    }

                    await transaction.CommitAsync(cancellationToken);

                    if (consumption != null && !consumption.AlreadyConsumed && _creditNotifier != null)
                    {
                        _ = _creditNotifier.NotifyEntitlementUpdatedAsync(
                            createdByUserId,
                            PackageConstants.EntitlementTypeOrganizerRight,
                            -1,
                            null,
                            consumption.ConsumedScale ?? scale,
                            "CREATE_COMPETITION",
                            CancellationToken.None);
                    }

                    var response = MapToResponse(competition, scale, 0, null);
                    if (consumption != null)
                    {
                        response.ConsumedEntitlementType = consumption.ConsumedScale;
                        response.ConsumedUses = consumption.AlreadyConsumed ? 0 : 1;
                        response.RemainingUses = consumption.TotalRemainingUsesForType;
                    }
                    return ApiResponse<CompetitionResponse>.SuccessResponse(response, "Competition created successfully.");
                }
                catch
                {
                    await transaction.RollbackAsync(cancellationToken);
                    throw;
                }
            }

            var fallbackCompetition = new SystemService.DAL.Entities.Competition.Competition
            {
                Title = trimmedTitle,
                Description = request.Description,
                CreatedBy = createdByUserId,
                CompetitionType = type,
                FormatId = formatId,
                MaxParticipants = normalizedMaxParticipants,
                RegistrationStart = request.RegistrationStart,
                RegistrationEnd = request.RegistrationEnd,
                StartDate = request.StartDate,
                EndDate = request.EndDate,
                Status = "Draft",
                ApprovalStatus = CompetitionApprovalStatuses.NotSubmitted,
                IsPublic = request.IsPublic,
                ForfeitAfterMinutes = request.ForfeitAfterMinutes ?? CompetitionStaff.DefaultForfeitMinutes,
                MatchPrepSeconds = request.MatchPrepSeconds ?? 300,
                MatchTurnSeconds = request.MatchTurnSeconds ?? 180,
                MatchTurnPrepSeconds = request.MatchTurnPrepSeconds ?? 60,
                        AllowSpectators = request.AllowSpectators,
                CreatedAt = DateTime.UtcNow
            };

            var fallbackJudge = new CompetitionJudge
            {
                UserId = createdByUserId,
                AssignedAt = DateTime.UtcNow
            };

            await _competitionRepository.CreateWithJudgeAsync(fallbackCompetition, fallbackJudge, cancellationToken);

            var fallbackResponse = MapToResponse(fallbackCompetition, scale, 0, null);
            return ApiResponse<CompetitionResponse>.SuccessResponse(fallbackResponse, "Competition created successfully.");
        }

        public async Task<ApiResponse<CompetitionResponse>> PatchAsync(int competitionId, int currentUserId, PatchCompetitionRequest request, CancellationToken cancellationToken = default)
        {
            var competition = await _competitionRepository.GetByIdAsync(competitionId, cancellationToken);
            if (competition == null)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("Competition not found.", CompetitionErrorCodes.NotFound);
            }

            if (competition.CreatedBy != currentUserId)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("Only the competition creator may manage it.", CompetitionErrorCodes.Forbidden);
            }

            if (competition.Status == "Completed" || competition.Status == "Cancelled")
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("Completed or cancelled competitions cannot be changed.", CompetitionErrorCodes.Conflict);
            }

            if (competition.IsBlocked)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("Giải đấu đang bị quản trị viên tạm khóa.", CompetitionErrorCodes.Conflict);
            }

            if (competition.ApprovalStatus == CompetitionApprovalStatuses.Pending)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse(
                    "Giải đang chờ duyệt nên không sửa được. Rút lại yêu cầu duyệt nếu cần sửa.", CompetitionErrorCodes.Conflict);
            }

            var existingRounds = await _competitionRepository.GetRoundsWithMatchesAsync(competitionId, cancellationToken);

            if (!request.HasAnyProperty)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("At least one field must be provided for update.");
            }

            if (request.HasTitle)
            {
                if (string.IsNullOrWhiteSpace(request.Title))
                {
                    return ApiResponse<CompetitionResponse>.FailureResponse("Title cannot be empty or whitespace.");
                }
                var trimmedTitle = request.Title.Trim();
                if (trimmedTitle.Length > 200)
                {
                    return ApiResponse<CompetitionResponse>.FailureResponse("Title must not exceed 200 characters.");
                }
            }


            // Same rule as on create: the format follows the competition type, whatever id the client sent.
            int? patchedFormatId = request.HasFormatId
                ? await _debateFormatRepository.GetOrCreateForCompetitionTypeAsync(competition.CompetitionType, cancellationToken)
                : null;

            string? upgradedScale = null;
            string? upgradedRuleCode = null;

            if (request.HasMaxParticipants)
            {
                if (!CreditRuleCodes.TryResolveCompetitionScale(
                        competition.CompetitionType,
                        request.MaxParticipants,
                        maxTeams: null,
                        out var newScale,
                        out var newRuleCode,
                        out var normalizedNewCapacity,
                        out _,
                        out var scaleError))
                {
                    return ApiResponse<CompetitionResponse>.FailureResponse(scaleError ?? "Invalid MaxParticipants.");
                }

                upgradedScale = newScale;
                upgradedRuleCode = newRuleCode;
                request.MaxParticipants = normalizedNewCapacity;
            }

            // The new capacity must still hold everyone already accepted (approved players, or 2 per active team)
            if (request.HasMaxParticipants && request.MaxParticipants.HasValue)
            {
                bool isTeam = competition.CompetitionType == "TEAM";
                int taken = isTeam
                    ? await _teamRepository.GetActiveTeamCountAsync(competitionId, cancellationToken) * 2
                    : await _registrationRepository.GetApprovedCountAsync(competitionId, cancellationToken);
                if (request.MaxParticipants.Value < taken)
                {
                    return ApiResponse<CompetitionResponse>.FailureResponse(
                        isTeam
                            ? $"MaxParticipants cannot be lower than the {taken} players of the {taken / 2} active teams."
                            : $"MaxParticipants cannot be lower than the {taken} approved participants.",
                        CompetitionErrorCodes.Conflict);
                }
            }

            if (existingRounds.Count > 0 && (request.HasFormatId || request.HasMaxParticipants || request.HasRegistrationStart || request.HasRegistrationEnd))
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("Bracket-dependent settings cannot change after bracket creation.", CompetitionErrorCodes.Conflict);
            }

            if (request.HasRegistrationStart && !request.RegistrationStart.HasValue)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("RegistrationStart cannot be null.");
            }

            if (request.HasRegistrationEnd && !request.RegistrationEnd.HasValue)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("RegistrationEnd cannot be null.");
            }

            if (request.HasForfeitAfterMinutes
                && request.ForfeitAfterMinutes is not (>= CompetitionStaff.MinForfeitMinutes and <= CompetitionStaff.MaxForfeitMinutes))
            {
                return ApiResponse<CompetitionResponse>.FailureResponse(
                    $"ForfeitAfterMinutes must be between {CompetitionStaff.MinForfeitMinutes} and {CompetitionStaff.MaxForfeitMinutes}.");
            }

            if (request.HasAllowSpectators && !request.AllowSpectators.HasValue)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("AllowSpectators cannot be null.");
            }

            if (request.HasMatchPrepSeconds && !request.MatchPrepSeconds.HasValue
                || request.HasMatchTurnSeconds && !request.MatchTurnSeconds.HasValue
                || request.HasMatchTurnPrepSeconds && !request.MatchTurnPrepSeconds.HasValue)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("MatchPrepSeconds, MatchTurnSeconds and MatchTurnPrepSeconds cannot be null.");
            }

            if (CompetitionStaff.ValidateTiming(request.HasMatchPrepSeconds ? request.MatchPrepSeconds : null,
                    request.HasMatchTurnSeconds ? request.MatchTurnSeconds : null,
                    request.HasMatchTurnPrepSeconds ? request.MatchTurnPrepSeconds : null) is { } invalidTiming)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("Match" + invalidTiming);
            }

            if (request.HasStartDate && !request.StartDate.HasValue)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("StartDate cannot be null.");
            }

            if (request.HasIsPublic && !request.IsPublic.HasValue)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("IsPublic cannot be null.");
            }

            var effectiveRegistrationStart = request.HasRegistrationStart && request.RegistrationStart.HasValue
                ? request.RegistrationStart.Value
                : competition.RegistrationStart;

            var effectiveRegistrationEnd = request.HasRegistrationEnd && request.RegistrationEnd.HasValue
                ? request.RegistrationEnd.Value
                : competition.RegistrationEnd;

            var effectiveStartDate = request.HasStartDate && request.StartDate.HasValue
                ? request.StartDate.Value
                : competition.StartDate;

            var effectiveEndDate = request.HasEndDate
                ? request.EndDate
                : competition.EndDate;

            if (effectiveRegistrationEnd <= effectiveRegistrationStart)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("RegistrationEnd must be after RegistrationStart.");
            }

            if (effectiveStartDate < effectiveRegistrationEnd)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("StartDate must be on or after RegistrationEnd.");
            }

            if (effectiveEndDate.HasValue && effectiveEndDate.Value < effectiveStartDate)
            {
                return ApiResponse<CompetitionResponse>.FailureResponse("EndDate must be on or after StartDate.");
            }

            if (request.HasMaxParticipants && upgradedRuleCode != null && _dbContext != null)
            {
                string? oldScale = null;
                if (competition.MaxParticipants.HasValue
                    && CreditRuleCodes.TryResolveCompetitionScale(
                        competition.CompetitionType,
                        competition.MaxParticipants,
                        maxTeams: null,
                        out var resolvedOldScale,
                        out _,
                        out _,
                        out _,
                        out _))
                {
                    oldScale = resolvedOldScale;
                }

                bool isScaleUpgrade = PackageConstants.GetScaleRank(upgradedScale) > PackageConstants.GetScaleRank(oldScale);
                if (isScaleUpgrade && _entitlementService != null)
                {
                    var entitlementsResp = await _entitlementService.GetMyOrganizerEntitlementsAsync(currentUserId, cancellationToken);
                    var eligibleScales = PackageConstants.GetEligibleOrganizerScalesInPriorityOrder(upgradedScale!);
                    bool hasEligible = entitlementsResp.Success
                        && entitlementsResp.Data != null
                        && entitlementsResp.Data.Entitlements.Any(e =>
                            e.RemainingUses > 0
                            && e.CompetitionScale != null
                            && eligibleScales.Contains(e.CompetitionScale));

                    if (!hasEligible)
                    {
                        return ApiResponse<CompetitionResponse>.InsufficientOrganizerEntitlementResponse(upgradedScale!);
                    }
                }

                ApplyPatchFields(competition, request, patchedFormatId);
                await _competitionRepository.UpdateAsync(competition, cancellationToken);

                return ApiResponse<CompetitionResponse>.SuccessResponse(
                    MapToResponse(competition, upgradedScale, 0, null),
                    "Competition updated successfully.");
            }

            ApplyPatchFields(competition, request, patchedFormatId);
            await _competitionRepository.UpdateAsync(competition, cancellationToken);

            var response = MapToResponse(competition, upgradedScale, 0, null);
            return ApiResponse<CompetitionResponse>.SuccessResponse(response, "Competition updated successfully.");
        }

        private static void ApplyPatchFields(SystemService.DAL.Entities.Competition.Competition competition, PatchCompetitionRequest request, int? formatId)
        {
            if (request.HasTitle)
            {
                competition.Title = request.Title!.Trim();
            }

            if (request.HasDescription)
            {
                competition.Description = request.Description;
            }

            if (request.HasFormatId)
            {
                competition.FormatId = formatId;
            }

            if (request.HasMaxParticipants)
            {
                competition.MaxParticipants = request.MaxParticipants;
            }

            if (request.HasRegistrationStart)
            {
                competition.RegistrationStart = request.RegistrationStart!.Value;
            }

            if (request.HasRegistrationEnd)
            {
                competition.RegistrationEnd = request.RegistrationEnd!.Value;
            }

            if (request.HasStartDate)
            {
                competition.StartDate = request.StartDate!.Value;
            }

            if (request.HasEndDate)
            {
                competition.EndDate = request.EndDate;
            }

            if (request.HasForfeitAfterMinutes)
            {
                competition.ForfeitAfterMinutes = request.ForfeitAfterMinutes!.Value;
            }

            if (request.HasMatchPrepSeconds && request.MatchPrepSeconds.HasValue)
            {
                competition.MatchPrepSeconds = request.MatchPrepSeconds.Value;
            }

            if (request.HasMatchTurnSeconds && request.MatchTurnSeconds.HasValue)
            {
                competition.MatchTurnSeconds = request.MatchTurnSeconds.Value;
            }

            if (request.HasMatchTurnPrepSeconds && request.MatchTurnPrepSeconds.HasValue)
            {
                competition.MatchTurnPrepSeconds = request.MatchTurnPrepSeconds.Value;
            }

            if (request.HasAllowSpectators && request.AllowSpectators.HasValue)
            {
                competition.AllowSpectators = request.AllowSpectators.Value;
            }

            if (request.HasIsPublic)
            {
                competition.IsPublic = request.IsPublic!.Value;
            }

            competition.UpdatedAt = DateTime.UtcNow;
        }

        public async Task<ApiResponse<CompetitionDetailResponse>> GetByIdAsync(int competitionId, CancellationToken cancellationToken = default,
            int? viewerId = null, bool viewerIsAdmin = false)
        {
            var competition = await _competitionRepository.GetDetailByIdAsync(competitionId, cancellationToken);
            bool mayView = competition != null
                && (competition.ApprovalStatus == CompetitionApprovalStatuses.Approved
                    || viewerIsAdmin
                    || (viewerId is int viewer && (competition.CreatedBy == viewer || competition.Judges.Any(j => j.UserId == viewer))));
            if (competition == null || !mayView)
            {
                return ApiResponse<CompetitionDetailResponse>.FailureResponse("Competition not found.");
            }

            var response = new CompetitionDetailResponse
            {
                CompetitionId = competition.CompetitionId,
                Title = competition.Title,
                Description = competition.Description,
                CreatedBy = competition.CreatedBy,
                CreatedByName = competition.Creator?.FullName ?? string.Empty,
                CompetitionType = competition.CompetitionType,
                FormatId = competition.FormatId,
                FormatName = null, // Format name mapped if loaded
                MaxParticipants = competition.MaxParticipants,
                RegistrationStart = competition.RegistrationStart,
                RegistrationEnd = competition.RegistrationEnd,
                StartDate = competition.StartDate,
                EndDate = competition.EndDate,
                Status = competition.Status,
                IsPublic = competition.IsPublic,
                CreatedAt = competition.CreatedAt,
                UpdatedAt = competition.UpdatedAt,
                ForfeitAfterMinutes = competition.ForfeitAfterMinutes,
                MatchPrepSeconds = competition.MatchPrepSeconds,
                MatchTurnSeconds = competition.MatchTurnSeconds,
                MatchTurnPrepSeconds = competition.MatchTurnPrepSeconds,
                AllowSpectators = competition.AllowSpectators,
                StartedAt = competition.StartedAt,
                CompletedAt = competition.CompletedAt,
                ApprovalStatus = competition.ApprovalStatus,
                ExpectedReviewBy = competition.ExpectedReviewBy,
                IsHidden = competition.IsHidden,
                IsBlocked = competition.IsBlocked,
                // the reason is between the admins and the organizer side
                BlockReason = viewerIsAdmin || (viewerId is int v && (competition.CreatedBy == v || competition.Judges.Any(j => j.UserId == v)))
                    ? competition.BlockReason : null,
                ImageUrl = BuildImageUrl(competition),
                ImageUpdatedAt = competition.ImageUpdatedAt
            };

            return ApiResponse<CompetitionDetailResponse>.SuccessResponse(response);
        }

        /// <summary>A competition over: the others (Draft, OpenRegistration, RegistrationClosed, Ongoing) are upcoming or under way.</summary>
        private static readonly string[] PastCompetitionStatuses = { "Completed", "Cancelled" };

        public async Task<ApiResponse<List<CompetitionListItemResponse>>> GetListAsync(CompetitionQueryRequest query, CancellationToken cancellationToken = default,
            bool viewerIsAdmin = false)
        {
            var scope = (query.Scope ?? (viewerIsAdmin ? "all" : "current")).Trim().ToLowerInvariant();
            if (scope is not ("current" or "past" or "all"))
            {
                return ApiResponse<List<CompetitionListItemResponse>>.FailureResponse("scope must be 'current', 'past' or 'all'.");
            }

            var list = await _competitionRepository.GetListAsync(
                query.Status,
                query.CompetitionType,
                query.IsPublic,
                query.Keyword,
                cancellationToken);

            // A competition is public only once an admin approved it; admins manage every competition
            var visible = viewerIsAdmin ? list : list.Where(c => c.ApprovalStatus == CompetitionApprovalStatuses.Approved && !c.IsHidden && !c.IsBlocked);
            if (string.IsNullOrWhiteSpace(query.Status) && scope != "all")
            {
                visible = visible.Where(c => PastCompetitionStatuses.Contains(c.Status) == (scope == "past"));
            }

            var result = visible.Select(c => new CompetitionListItemResponse
            {
                CompetitionId = c.CompetitionId,
                Title = c.Title,
                CompetitionType = c.CompetitionType,
                RegistrationStart = c.RegistrationStart,
                RegistrationEnd = c.RegistrationEnd,
                StartDate = c.StartDate,
                Status = c.Status,
                IsPublic = c.IsPublic,
                StartedAt = c.StartedAt,
                CompletedAt = c.CompletedAt,
                ApprovalStatus = c.ApprovalStatus,
                ExpectedReviewBy = c.ExpectedReviewBy,
                IsHidden = c.IsHidden,
                IsBlocked = c.IsBlocked,
                ImageUrl = BuildImageUrl(c),
                ImageUpdatedAt = c.ImageUpdatedAt
            }).ToList();

            return ApiResponse<List<CompetitionListItemResponse>>.SuccessResponse(result);
        }

        public async Task<ApiResponse<object>> OpenRegistrationAsync(int competitionId, int currentUserId, CancellationToken cancellationToken = default)
        {
            return await UpdateStatusInternalAsync(competitionId, currentUserId, "OpenRegistration", cancellationToken);
        }

        public async Task<ApiResponse<object>> CloseRegistrationAsync(int competitionId, int currentUserId, CancellationToken cancellationToken = default)
        {
            return await UpdateStatusInternalAsync(competitionId, currentUserId, "RegistrationClosed", cancellationToken);
        }

        public async Task<ApiResponse<object>> StartCompetitionAsync(int competitionId, int currentUserId, CancellationToken cancellationToken = default)
        {
            return await UpdateStatusInternalAsync(competitionId, currentUserId, "Ongoing", cancellationToken);
        }

        public async Task<ApiResponse<object>> CompleteCompetitionAsync(int competitionId, int currentUserId, CancellationToken cancellationToken = default)
        {
            return await UpdateStatusInternalAsync(competitionId, currentUserId, "Completed", cancellationToken);
        }

        public async Task<ApiResponse<object>> CancelCompetitionAsync(int competitionId, int currentUserId, CancellationToken cancellationToken = default)
        {
            return await UpdateStatusInternalAsync(competitionId, currentUserId, "Cancelled", cancellationToken);
        }

        private async Task<ApiResponse<object>> UpdateStatusInternalAsync(int competitionId, int currentUserId, string newStatus, CancellationToken cancellationToken)
        {
            var competition = await _competitionRepository.GetByIdAsync(competitionId, cancellationToken);
            if (competition == null)
            {
                return ApiResponse<object>.FailureResponse("Competition not found.", CompetitionErrorCodes.NotFound);
            }

            if (competition.CreatedBy != currentUserId)
            {
                return ApiResponse<object>.FailureResponse("Only the competition creator may manage it.", CompetitionErrorCodes.Forbidden);
            }

            if (competition.Status == "Completed" || competition.Status == "Cancelled")
            {
                return ApiResponse<object>.FailureResponse("Completed or cancelled competitions cannot be reopened.", CompetitionErrorCodes.Conflict);
            }

            // A blocked competition is frozen; the organizer may still cancel it
            if (competition.IsBlocked && newStatus != "Cancelled")
            {
                return ApiResponse<object>.FailureResponse("Giải đấu đang bị quản trị viên tạm khóa.", CompetitionErrorCodes.Conflict);
            }

            var now = DateTime.UtcNow;
            // Registration dates and StartDate are the planned schedule: the organiser may open, close and start early.
            if (newStatus == "OpenRegistration")
            {
                if (competition.Status != "Draft")
                    return ApiResponse<object>.FailureResponse("Registration can only be opened from Draft.", CompetitionErrorCodes.Conflict);
                if (competition.ApprovalStatus != CompetitionApprovalStatuses.Approved)
                    return ApiResponse<object>.FailureResponse(competition.ApprovalStatus == CompetitionApprovalStatuses.Pending
                        ? "Giải đang chờ admin duyệt, chưa mở đăng ký được."
                        : "Giải cần được admin duyệt trước khi mở đăng ký. Hãy gửi giải để duyệt.", CompetitionErrorCodes.Conflict);
                if (now >= competition.RegistrationEnd)
                    return ApiResponse<object>.FailureResponse("The registration deadline has passed. Move RegistrationEnd later before opening registration.", CompetitionErrorCodes.Conflict);
                if (now < competition.RegistrationStart) competition.RegistrationStart = now; // opened early
            }
            else if (newStatus == "RegistrationClosed")
            {
                if (competition.Status != "OpenRegistration")
                    return ApiResponse<object>.FailureResponse("Only open registration can be closed.", CompetitionErrorCodes.Conflict);
                if (now < competition.RegistrationEnd) competition.RegistrationEnd = now; // closed early
            }
            else if (newStatus == "Ongoing")
            {
                if (competition.Status != "RegistrationClosed")
                    return ApiResponse<object>.FailureResponse("Competition can start only after registration closes.", CompetitionErrorCodes.Conflict);

                // Competitions made under the review flow play on their own topics (older ones keep the catalogue)
                if (_dbContext != null && competition.SubmittedForReviewAt != null
                    && !await _dbContext.Topics.AnyAsync(t => t.CompetitionId == competitionId && t.IsActive && !t.IsBlockedByAdmin, cancellationToken))
                    return ApiResponse<object>.FailureResponse("Hãy soạn ít nhất một đề thi cho giải trước khi bắt đầu.", CompetitionErrorCodes.Conflict);

                var rounds = await _competitionRepository.GetRoundsWithMatchesAsync(competitionId, cancellationToken);
                if (!await HasValidStartBracketAsync(competition, rounds, cancellationToken))
                    return ApiResponse<object>.FailureResponse("A valid bracket and eligible entrants are required before start.", CompetitionErrorCodes.Conflict);

                if (!await _competitionRepository.StartWithReadyMatchesAsync(competitionId, cancellationToken, now))
                    return ApiResponse<object>.FailureResponse("Competition was already started or changed.", CompetitionErrorCodes.Conflict);

                var startedAt = now;
                if (_competitionNotifier != null || _notifications != null)
                {
                    var recipients = await _competitionRepository.GetMemberUserIdsAsync(competitionId, cancellationToken);
                    if (_competitionNotifier != null)
                        await _competitionNotifier.NotifyCompetitionStartedAsync(
                            competitionId, competition.Title, competition.StartDate, startedAt, recipients, cancellationToken);
                    if (_notifications != null)
                        await _notifications.NotifyAsync(recipients, Notices.CompetitionStarted(competitionId, competition.Title), cancellationToken);
                }
                return ApiResponse<object>.SuccessResponse(new
                {
                    startedAt,
                    plannedStartDate = competition.StartDate,
                    startedEarly = startedAt < competition.StartDate
                }, "Competition status updated to Ongoing.");
            }
            else if (newStatus == "Completed")
            {
                return ApiResponse<object>.FailureResponse("Official final result and champion confirmation are required before completion.", CompetitionErrorCodes.Conflict);
            }
            else if (newStatus == "Cancelled" && competition.Status != "Draft" && competition.Status != "OpenRegistration" && competition.Status != "RegistrationClosed")
            {
                return ApiResponse<object>.FailureResponse("This competition cannot be cancelled from its current state.", CompetitionErrorCodes.Conflict);
            }

            competition.Status = newStatus;
            competition.UpdatedAt = DateTime.UtcNow;

            await _competitionRepository.UpdateAsync(competition, cancellationToken);
            return ApiResponse<object>.SuccessResponse(new { }, $"Competition status updated to {newStatus}.");
        }

        private async Task<bool> HasValidStartBracketAsync(SystemService.DAL.Entities.Competition.Competition competition, List<CompetitionRound> rounds, CancellationToken cancellationToken)
        {
            if (rounds.Count == 0 || rounds[0].RoundNumber != 1 || rounds.Select(r => r.RoundNumber).Distinct().Count() != rounds.Count)
                return false;

            for (var i = 0; i < rounds.Count; i++)
            {
                if (rounds[i].RoundNumber != i + 1 || rounds[i].Matches.Count == 0 || rounds[i].Matches.Any(m => m.CompetitionId != competition.CompetitionId || m.CompetitionRoundId != rounds[i].CompetitionRoundId))
                    return false;
            }

            var firstMatches = rounds[0].Matches;
            if (firstMatches.Any(m => m.Participants.Count is < 1 or > 2
                || m.Participants.Select(p => p.Side).Distinct().Count() != m.Participants.Count
                || m.Participants.Any(p => p.Side != "PRO" && p.Side != "CON")
                || (m.Participants.Count == 1 && (m.Status != "Bye" || m.DebateSessionId.HasValue
                    || m.WinnerUserId != m.Participants.Single().UserId || m.WinnerTeamId != m.Participants.Single().TeamId))
                || (m.Participants.Count == 2 && m.Status != "Scheduled")))
                return false;

            var bracketSize = firstMatches.Count * 2;
            var entrantCount = firstMatches.Sum(m => m.Participants.Count);
            if (entrantCount < 2 || (bracketSize & (bracketSize - 1)) != 0)
                return false;
            var expectedMatchCount = bracketSize / 2;
            for (var roundIndex = 0; roundIndex < rounds.Count; roundIndex++)
            {
                if (rounds[roundIndex].Matches.Count != expectedMatchCount
                    || (roundIndex > 0 && rounds[roundIndex].Matches.Any(m => m.Participants.Count > 2)))
                    return false;

                var nextIds = roundIndex + 1 < rounds.Count
                    ? rounds[roundIndex + 1].Matches.Select(m => m.CompetitionMatchId).ToHashSet()
                    : new HashSet<int>();
                if (rounds[roundIndex].Matches.Any(m => roundIndex + 1 < rounds.Count
                    ? !m.NextMatchId.HasValue || !nextIds.Contains(m.NextMatchId.Value)
                    : m.NextMatchId.HasValue))
                    return false;

                expectedMatchCount /= 2;
            }
            if (expectedMatchCount != 0)
                return false;

            if (competition.CompetitionType == "INDIVIDUAL")
            {
                var approved = await _registrationRepository.GetListByCompetitionAsync(competition.CompetitionId, "Approved", cancellationToken);
                var eligible = approved.Select(r => r.UserId).ToHashSet();
                var entered = firstMatches.SelectMany(m => m.Participants).Select(p => p.UserId).ToList();
                return eligible.Count == entrantCount && approved.All(r => r.User?.IsActive == true)
                    && (!competition.MaxParticipants.HasValue || eligible.Count <= competition.MaxParticipants.Value)
                    && entered.All(id => id.HasValue) && entered.Select(id => id!.Value).ToHashSet().SetEquals(eligible);
            }

            if (competition.CompetitionType == "TEAM")
            {
                var teams = await _teamRepository.GetListByCompetitionAsync(competition.CompetitionId, cancellationToken);
                var active = teams.Where(t => t.Status == "Active").ToList();
                if (active.Count != entrantCount || (competition.MaxParticipants.HasValue && active.Count * 2 > competition.MaxParticipants.Value))
                    return false;

                var users = new HashSet<int>();
                foreach (var team in active)
                {
                    var full = await _teamRepository.GetWithMembersAsync(team.TeamId, cancellationToken);
                    if (full == null || full.Captain?.IsActive != true || full.TeamMembers.Count != 1
                        || full.TeamMembers.Single().User?.IsActive != true
                        || full.CaptainUserId == full.TeamMembers.Single().UserId
                        || !users.Add(full.CaptainUserId) || !users.Add(full.TeamMembers.Single().UserId))
                        return false;
                }

                var entered = firstMatches.SelectMany(m => m.Participants).Select(p => p.TeamId).ToList();
                return entered.All(id => id.HasValue) && entered.Select(id => id!.Value).ToHashSet().SetEquals(active.Select(t => t.TeamId));
            }

            return false;
        }

        private static CompetitionResponse MapToResponse(
            SystemService.DAL.Entities.Competition.Competition c,
            string? scale = null,
            long creditsCharged = 0,
            long? remainingCredits = null)
        {
            if (scale == null && c.MaxParticipants.HasValue
                && CreditRuleCodes.TryResolveCompetitionScale(
                    c.CompetitionType, c.MaxParticipants, null, out var resolvedScale, out _, out _, out _, out _))
            {
                scale = resolvedScale;
            }

            return new CompetitionResponse
            {
                CompetitionId = c.CompetitionId,
                Title = c.Title,
                Description = c.Description,
                CreatedBy = c.CreatedBy,
                CompetitionType = c.CompetitionType,
                FormatId = c.FormatId,
                MaxParticipants = c.MaxParticipants,
                RegistrationStart = c.RegistrationStart,
                RegistrationEnd = c.RegistrationEnd,
                StartDate = c.StartDate,
                EndDate = c.EndDate,
                Status = c.Status,
                ApprovalStatus = c.ApprovalStatus,
                ExpectedReviewBy = c.ExpectedReviewBy,
                IsPublic = c.IsPublic,
                CreatedAt = c.CreatedAt,
                UpdatedAt = c.UpdatedAt,
                ForfeitAfterMinutes = c.ForfeitAfterMinutes,
                MatchPrepSeconds = c.MatchPrepSeconds,
                MatchTurnSeconds = c.MatchTurnSeconds,
                MatchTurnPrepSeconds = c.MatchTurnPrepSeconds,
                AllowSpectators = c.AllowSpectators,
                StartedAt = c.StartedAt,
                CompletedAt = c.CompletedAt,
                Scale = scale,
                ImageUrl = BuildImageUrl(c),
                ImageUpdatedAt = c.ImageUpdatedAt,
                CreditsCharged = creditsCharged,
                RemainingCredits = remainingCredits
            };
        }

        internal static string? BuildImageUrl(SystemService.DAL.Entities.Competition.Competition c)
            => BuildImageUrl(c.CompetitionId, c.ImageStorageKey, c.ImageUpdatedAt);

        internal static string? BuildImageUrl(int competitionId, string? imageStorageKey, DateTime? imageUpdatedAt)
        {
            if (string.IsNullOrWhiteSpace(imageStorageKey)) return null;
            var version = imageUpdatedAt?.Ticks ?? 0;
            return $"/api/competitions/{competitionId}/image?v={version}";
        }

        private static (string? Extension, string? ContentType) DetectImageFormat(byte[] header, int bytesRead, string? fileName)
        {
            // PNG: 89 50 4E 47 0D 0A 1A 0A
            if (bytesRead >= 8 && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47
                && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A)
                return ("png", "image/png");

            // JPEG: FF D8 FF
            if (bytesRead >= 3 && header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
                return ("jpg", "image/jpeg");

            // WebP: "RIFF" .... "WEBP"
            if (bytesRead >= 12
                && header[0] == 'R' && header[1] == 'I' && header[2] == 'F' && header[3] == 'F'
                && header[8] == 'W' && header[9] == 'E' && header[10] == 'B' && header[11] == 'P')
                return ("webp", "image/webp");

            return (null, null);
        }

        public async Task<ApiResponse<CompetitionImageResult>> UploadCoverImageAsync(
            int competitionId,
            int currentUserId,
            string fileName,
            string? contentType,
            long length,
            Stream content,
            CancellationToken cancellationToken = default)
        {
            if (_mediaStorage == null)
                return ApiResponse<CompetitionImageResult>.FailureResponse("Dịch vụ lưu trữ ảnh chưa được cấu hình.", CompetitionErrorCodes.Conflict);

            var competition = await _competitionRepository.GetByIdAsync(competitionId, cancellationToken);
            if (competition == null)
                return ApiResponse<CompetitionImageResult>.FailureResponse("Không tìm thấy cuộc thi.", CompetitionErrorCodes.NotFound);

            if (competition.CreatedBy != currentUserId)
                return ApiResponse<CompetitionImageResult>.FailureResponse("Bạn không có quyền chỉnh sửa ảnh bìa của cuộc thi này.", CompetitionErrorCodes.Forbidden);

            if (competition.IsBlocked)
                return ApiResponse<CompetitionImageResult>.FailureResponse("Cuộc thi đang bị khóa, không thể đổi ảnh bìa.", CompetitionErrorCodes.Conflict);

            if (length <= 0)
                return ApiResponse<CompetitionImageResult>.FailureResponse("Tệp ảnh trống.");

            if (length > MaxCoverImageBytes)
                return ApiResponse<CompetitionImageResult>.FailureResponse("Dung lượng ảnh vượt quá 50 MB. Vui lòng chọn ảnh nhỏ hơn.");

            if (content == null)
                return ApiResponse<CompetitionImageResult>.FailureResponse("Không đọc được nội dung tệp ảnh.");

            var header = new byte[12];
            int headerRead = 0;
            while (headerRead < header.Length)
            {
                int n = await content.ReadAsync(header.AsMemory(headerRead, header.Length - headerRead), cancellationToken);
                if (n == 0) break;
                headerRead += n;
            }

            var (ext, canonicalMime) = DetectImageFormat(header, headerRead, fileName);
            if (ext == null || canonicalMime == null)
                return ApiResponse<CompetitionImageResult>.FailureResponse("Chỉ hỗ trợ ảnh hợp lệ định dạng PNG, JPG hoặc WebP.");

            var newKey = $"competitions/{competitionId}/cover-{Guid.NewGuid():N}.{ext}";
            var previousKey = competition.ImageStorageKey;

            // Combine header bytes + remaining stream into a single seekable/readable upload
            using var combined = new MemoryStream();
            await combined.WriteAsync(header.AsMemory(0, headerRead), cancellationToken);
            await content.CopyToAsync(combined, cancellationToken);
            if (combined.Length > MaxCoverImageBytes)
                return ApiResponse<CompetitionImageResult>.FailureResponse("Dung lượng ảnh vượt quá 50 MB. Vui lòng chọn ảnh nhỏ hơn.");
            combined.Position = 0;

            await _mediaStorage.SaveAsync(newKey, combined, cancellationToken);

            var now = DateTime.UtcNow;
            competition.ImageStorageKey = newKey;
            competition.ImageContentType = canonicalMime;
            competition.ImageUpdatedAt = now;
            competition.UpdatedAt = now;

            try
            {
                await _competitionRepository.UpdateAsync(competition, cancellationToken);
            }
            catch
            {
                await _mediaStorage.DeleteAsync(newKey, CancellationToken.None);
                throw;
            }

            if (!string.IsNullOrWhiteSpace(previousKey) && !string.Equals(previousKey, newKey, StringComparison.Ordinal))
            {
                try { await _mediaStorage.DeleteAsync(previousKey, CancellationToken.None); } catch { /* best-effort cleanup */ }
            }

            return ApiResponse<CompetitionImageResult>.SuccessResponse(new CompetitionImageResult
            {
                CompetitionId = competition.CompetitionId,
                ImageUrl = BuildImageUrl(competition),
                ImageUpdatedAt = competition.ImageUpdatedAt
            }, "Đã lưu ảnh bìa cuộc thi.");
        }

        public async Task<ApiResponse<(Stream Stream, string ContentType, string FileName)>> OpenCoverImageAsync(
            int competitionId,
            CancellationToken cancellationToken = default)
        {
            if (_mediaStorage == null)
                return ApiResponse<(Stream, string, string)>.FailureResponse("Dịch vụ lưu trữ ảnh chưa được cấu hình.", CompetitionErrorCodes.NotFound);

            var competition = await _competitionRepository.GetByIdAsync(competitionId, cancellationToken);
            if (competition == null || string.IsNullOrWhiteSpace(competition.ImageStorageKey))
                return ApiResponse<(Stream, string, string)>.FailureResponse("Không tìm thấy ảnh bìa.", CompetitionErrorCodes.NotFound);

            var stream = await _mediaStorage.OpenReadAsync(competition.ImageStorageKey, cancellationToken);
            if (stream == null)
                return ApiResponse<(Stream, string, string)>.FailureResponse("Không tìm thấy tệp ảnh bìa.", CompetitionErrorCodes.NotFound);

            var contentType = string.IsNullOrWhiteSpace(competition.ImageContentType) ? "image/png" : competition.ImageContentType;
            var ext = contentType switch
            {
                "image/jpeg" => "jpg",
                "image/webp" => "webp",
                _ => "png"
            };
            return ApiResponse<(Stream, string, string)>.SuccessResponse((stream, contentType, $"competition-{competitionId}-cover.{ext}"));
        }

        public async Task<ApiResponse<CompetitionImageResult>> DeleteCoverImageAsync(
            int competitionId,
            int currentUserId,
            bool isAdmin = false,
            CancellationToken cancellationToken = default)
        {
            var competition = await _competitionRepository.GetByIdAsync(competitionId, cancellationToken);
            if (competition == null)
                return ApiResponse<CompetitionImageResult>.FailureResponse("Không tìm thấy cuộc thi.", CompetitionErrorCodes.NotFound);

            if (!isAdmin && competition.CreatedBy != currentUserId)
                return ApiResponse<CompetitionImageResult>.FailureResponse("Bạn không có quyền xóa ảnh bìa của cuộc thi này.", CompetitionErrorCodes.Forbidden);

            if (!isAdmin && competition.IsBlocked)
                return ApiResponse<CompetitionImageResult>.FailureResponse("Cuộc thi đang bị khóa, không thể xóa ảnh bìa.", CompetitionErrorCodes.Conflict);

            var previousKey = competition.ImageStorageKey;
            competition.ImageStorageKey = null;
            competition.ImageContentType = null;
            competition.ImageUpdatedAt = null;
            competition.UpdatedAt = DateTime.UtcNow;

            await _competitionRepository.UpdateAsync(competition, cancellationToken);

            if (_mediaStorage != null && !string.IsNullOrWhiteSpace(previousKey))
            {
                try { await _mediaStorage.DeleteAsync(previousKey, CancellationToken.None); } catch { /* best-effort cleanup */ }
            }

            return ApiResponse<CompetitionImageResult>.SuccessResponse(new CompetitionImageResult
            {
                CompetitionId = competition.CompetitionId,
                ImageUrl = null,
                ImageUpdatedAt = null
            }, "Đã xóa ảnh bìa cuộc thi.");
        }
    }
}
