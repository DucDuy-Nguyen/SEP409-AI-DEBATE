using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.AI;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.AI.Interfaces;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Entities.Payment;
using SystemService.DAL.Repositories.Debate.Interfaces;
using SystemService.DAL.Repositories.Payment.Interfaces;

namespace SystemService.BLL.Services.Payment.Implementations
{
    public class CreditService : ICreditService
    {
        private static readonly TimeSpan AiHintTimeout = TimeSpan.FromSeconds(60);
        // A Pending hint older than this was abandoned (crash, restart): a new request may take it over
        private static readonly TimeSpan AiHintPendingTimeout = TimeSpan.FromMinutes(3);

        private readonly SystemDbContext _context;
        private readonly IRewardRepository _rewardRepository;
        private readonly IWalletRepository _walletRepository;
        private readonly IDebateRepository _debateRepository;
        private readonly IAiEvaluatorClient? _aiEvaluatorClient;
        private readonly ILogger<CreditService>? _logger;
        private readonly IConfiguration? _configuration;
        private readonly ICreditRealtimeNotifier? _creditNotifier;

        public CreditService(
            SystemDbContext context,
            IRewardRepository rewardRepository,
            IWalletRepository walletRepository,
            IDebateRepository debateRepository,
            IAiEvaluatorClient? aiEvaluatorClient = null,
            ILogger<CreditService>? logger = null,
            IConfiguration? configuration = null,
            ICreditRealtimeNotifier? creditNotifier = null)
        {
            _context = context;
            _rewardRepository = rewardRepository;
            _walletRepository = walletRepository;
            _debateRepository = debateRepository;
            _aiEvaluatorClient = aiEvaluatorClient;
            _logger = logger;
            _configuration = configuration;
            _creditNotifier = creditNotifier;
        }

        public async Task<long> GetRulePriceAsync(string ruleCode, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(ruleCode))
            {
                return 0;
            }

            if (string.Equals(ruleCode, CreditRuleCodes.P2pMatchPerUser, StringComparison.OrdinalIgnoreCase))
            {
                return 0;
            }

            var rule = await _rewardRepository.GetActiveRuleByCodeAsync(ruleCode, cancellationToken);
            if (rule != null && rule.CreditAmount > 0)
            {
                return rule.CreditAmount;
            }

            return CreditRuleCodes.GetDefaultPrice(ruleCode);
        }

        public async Task<ApiResponse<CreditPricesResponse>> GetPricesAsync(CancellationToken cancellationToken = default)
        {
            var aiHint = await GetRulePriceAsync(CreditRuleCodes.AiHint, cancellationToken);

            var dbRules = await _rewardRepository.GetAllRulesAsync(cancellationToken);
            var ruleLookup = dbRules.ToDictionary(r => r.RuleCode, StringComparer.OrdinalIgnoreCase);

            var items = new List<CreditPriceRuleItemDto>
            {
                BuildRuleItem(ruleLookup, CreditRuleCodes.AiHint, aiHint, "AI Hint miễn phí (1 lần ở vòng Phản biện)", true, "Usage"),
                new()
                {
                    RuleCode = "P2P_1V1",
                    CreditAmount = 0,
                    Description = "Debate P2P 1v1 (Miễn phí)",
                    IsActive = true,
                    Category = "Free"
                },
                new()
                {
                    RuleCode = "P2P_2V2",
                    CreditAmount = 0,
                    Description = "Debate P2P 2v2 (Miễn phí)",
                    IsActive = true,
                    Category = "Free"
                },
                new()
                {
                    RuleCode = "COMPETITION_JOIN",
                    CreditAmount = 0,
                    Description = "Tham gia Competition (Miễn phí)",
                    IsActive = true,
                    Category = "Free"
                },
                new()
                {
                    RuleCode = "AI_EVALUATOR_P2P",
                    CreditAmount = 0,
                    Description = "AI Evaluator chấm P2P (Miễn phí)",
                    IsActive = true,
                    Category = "Free"
                }
            };

            foreach (var rewardCode in new[] { CreditRuleCodes.DailyLogin, CreditRuleCodes.FirstLogin })
            {
                if (ruleLookup.TryGetValue(rewardCode, out var rewardRule) && rewardRule.IsActive)
                {
                    items.Add(new CreditPriceRuleItemDto
                    {
                        RuleCode = rewardRule.RuleCode,
                        CreditAmount = rewardRule.CreditAmount,
                        Description = rewardRule.Description,
                        IsActive = rewardRule.IsActive,
                        Category = "Reward"
                    });
                }
            }

            var response = new CreditPricesResponse
            {
                AiPracticeRag = 0,
                AiPracticeNoRag = 0,
                IsAiPracticeNoRagSupported = false,
                AiHint = aiHint,
                CompetitionSmall = 0,
                CompetitionMedium = 0,
                CompetitionLarge = 0,
                P2p1v1 = 0,
                P2p2v2 = 0,
                CompetitionJoin = 0,
                AiEvaluatorP2p = 0,
                CustomTopUpUnitPriceVnd = 0,
                CustomTopUpMinCredits = 0,
                CustomTopUpMaxCredits = 0,
                Rules = items
            };

            return ApiResponse<CreditPricesResponse>.SuccessResponse(response, "Lấy bảng điểm thưởng (Reward Points) thành công.");
        }

        private decimal ResolveCustomTopUpUnitPrice(IReadOnlyDictionary<string, CreditRule> ruleLookup)
        {
            if (ruleLookup.TryGetValue(CreditRuleCodes.CustomTopUpUnitPriceVnd, out var dbRule)
                && dbRule.IsActive
                && dbRule.CreditAmount > 0)
            {
                return dbRule.CreditAmount;
            }

            var configured = _configuration?.GetValue<decimal?>("CustomTopUp:UnitPriceVnd");
            if (configured.HasValue && configured.Value > 0)
            {
                return configured.Value;
            }

            return CreditRuleCodes.DefaultCustomTopUpUnitPriceVnd;
        }

        public async Task<ApiResponse<CompetitionPriceQuoteResponse>> GetCompetitionPriceQuoteAsync(
            string competitionType,
            int? maxParticipants,
            int? maxTeams = null,
            CancellationToken cancellationToken = default)
        {
            if (!CreditRuleCodes.TryResolveCompetitionScale(
                    competitionType,
                    maxParticipants,
                    maxTeams,
                    out var scale,
                    out var ruleCode,
                    out var normalizedMaxParticipants,
                    out var normalizedMaxTeams,
                    out var errorMessage))
            {
                return ApiResponse<CompetitionPriceQuoteResponse>.FailureResponse(
                    errorMessage ?? "Invalid competition capacity.",
                    DebateErrorCodes.InvalidRequest);
            }

            var requiredCredits = await GetRulePriceAsync(ruleCode, cancellationToken);
            var normalizedType = competitionType.Trim().ToUpperInvariant() is "TEAM" or "2V2" ? "TEAM" : "INDIVIDUAL";

            return ApiResponse<CompetitionPriceQuoteResponse>.SuccessResponse(new CompetitionPriceQuoteResponse
            {
                CompetitionType = normalizedType,
                Scale = scale,
                RuleCode = ruleCode,
                MaxParticipants = normalizedMaxParticipants,
                MaxTeams = normalizedMaxTeams,
                RequiredCredits = requiredCredits
            }, "Tính phí tạo Competition thành công.");
        }

        public async Task<ApiResponse<AiHintResponse>> RequestArgumentHintAsync(
            int userId,
            AiHintRequest request,
            CancellationToken cancellationToken = default)
        {
            if (request == null || request.SessionId <= 0)
            {
                return ApiResponse<AiHintResponse>.FailureWithCode("SessionId is required.", DebateErrorCodes.InvalidRequest);
            }

            var requestId = request.RequestId?.Trim();
            if (string.IsNullOrWhiteSpace(requestId))
            {
                return ApiResponse<AiHintResponse>.FailureWithCode(
                    "RequestId (or X-Idempotency-Key) is required to prevent duplicate charges.",
                    DebateErrorCodes.InvalidRequest);
            }

            if (requestId.Length > 100)
            {
                return ApiResponse<AiHintResponse>.FailureWithCode(
                    "RequestId cannot exceed 100 characters.",
                    DebateErrorCodes.InvalidRequest);
            }

            if (_aiEvaluatorClient == null)
            {
                return ApiResponse<AiHintResponse>.FailureResponse("AI Evaluator service is not configured.");
            }

            var session = await _debateRepository.GetSessionWithDetailsAsync(request.SessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<AiHintResponse>.FailureWithCode(
                    "Debate session not found.",
                    DebateErrorCodes.SessionNotFound);
            }

            // A competition match is played without AI help: refuse before anything is charged,
            // whatever the session status (the FE hides the button; this stops direct API calls).
            if (await _context.CompetitionMatches.AsNoTracking()
                    .AnyAsync(m => m.DebateSessionId == session.DebateSessionId, cancellationToken))
            {
                return ApiResponse<AiHintResponse>.FailureWithCode(
                    "Không thể dùng gợi ý AI trong trận đấu của giải.",
                    DebateErrorCodes.HintNotAllowedInCompetition);
            }

            if (session.Status == SessionStatus.Cancelled)
            {
                return ApiResponse<AiHintResponse>.FailureWithCode(
                    "Debate session has been cancelled.",
                    DebateErrorCodes.SessionNotInProgress);
            }

            if (session.Status == SessionStatus.Completed)
            {
                return ApiResponse<AiHintResponse>.FailureWithCode(
                    "Debate session has already completed.",
                    DebateErrorCodes.SessionNotInProgress);
            }

            if (session.Status == SessionStatus.Waiting)
            {
                return ApiResponse<AiHintResponse>.FailureWithCode(
                    "Debate session has not started yet.",
                    DebateErrorCodes.SessionNotInProgress);
            }

            var participant = session.Participants
                .FirstOrDefault(p => p.UserId == userId && p.ParticipantType == ParticipantType.USER);
            if (participant == null)
            {
                return ApiResponse<AiHintResponse>.FailureWithCode(
                    "You are not a participant in this debate session.",
                    DebateErrorCodes.NotParticipant);
            }

            // One free hint per debater per debate: asking again (another tab, device, reload) returns the same hint
            var existing = await _context.AiHintUsages
                .FirstOrDefaultAsync(u => u.DebateSessionId == session.DebateSessionId && u.UserId == userId, cancellationToken);
            if (existing?.Status == AiHintUsageStatuses.Completed)
            {
                var replay = await ReplayHintAsync(existing, userId, cancellationToken);
                if (replay != null) return replay;
            }

            // Only while the current round of the debate is the Rebuttal (round 2), whatever round the client names:
            // the round under way or in its preparation minute
            var currentRound = DebatePreparation.CurrentRound(session);
            if (currentRound == null || currentRound.RoundType != RoundType.REBUTTAL)
            {
                return RebuttalOnly();
            }

            // Resolve target round & argument BEFORE invoking AI Evaluator.
            var target = ResolveHintTarget(session, participant, request, currentRound);
            if (!target.Success)
            {
                return ApiResponse<AiHintResponse>.FailureWithCode(target.ErrorMessage!, DebateErrorCodes.InvalidRequest);
            }
            if (target.RoundNumber != currentRound.RoundNumber)
            {
                return RebuttalOnly();
            }

            var now = DateTime.UtcNow;
            if (existing != null)
            {
                if (existing.Status != AiHintUsageStatuses.Completed && existing.CreatedAt > now - AiHintPendingTimeout)
                {
                    return HintInProgress();
                }
                // Abandoned (or unreadable): delete it first, on its own, so the insert below cannot meet it on the
                // unique index; a concurrent taker finds the row already gone and loses
                _context.AiHintUsages.Remove(existing);
                try
                {
                    await _context.SaveChangesAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException)
                {
                    _context.ChangeTracker.Clear();
                    return HintInProgress();
                }
            }

            var usage = new AiHintUsage
            {
                DebateSessionId = session.DebateSessionId,
                UserId = userId,
                RequestId = requestId,
                Status = AiHintUsageStatuses.Pending,
                CreatedAt = now
            };
            _context.AiHintUsages.Add(usage);
            try
            {
                await _context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                // Another request of this debater holds the hint (unique (DebateSessionId, UserId))
                _context.ChangeTracker.Clear();
                var winner = await _context.AiHintUsages.AsNoTracking()
                    .FirstOrDefaultAsync(u => u.DebateSessionId == session.DebateSessionId && u.UserId == userId, cancellationToken);
                return winner?.Status == AiHintUsageStatuses.Completed
                    ? await ReplayHintAsync(winner, userId, cancellationToken) ?? HintInProgress()
                    : HintInProgress();
            }

            // Call AI Evaluator outside any DB transaction. AI Hint is free (0 reward points / credits).
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(AiHintTimeout);

                var evalReq = new EvaluateArgumentRequest(
                    Motion: target.Motion,
                    Side: target.SideStr,
                    Stage: target.StageStr,
                    ArgumentText: target.ArgumentText,
                    OpponentArgumentText: target.OpponentArgumentText,
                    DeliveryAnalytics: null);

                var evalRes = await _aiEvaluatorClient.EvaluateArgumentAsync(evalReq, timeoutCts.Token);
                if (evalRes == null || evalRes.Criteria == null || evalRes.Criteria.Count == 0)
                {
                    throw new InvalidOperationException("AI Evaluator returned an invalid argument evaluation.");
                }

                var ragTopic = TopicCategories.EvidenceTopic(session.Topic?.Category);
                // AI practice priority preset (null elsewhere): the hint explains that criterion in more detail
                var coachReq = new ArgumentCoachingRequest(
                    evalReq with { Topic = ragTopic },
                    evalRes,
                    WeightPreset: session.ScoringPreset);
                var coachRes = await _aiEvaluatorClient.CoachArgumentAsync(coachReq, timeoutCts.Token);

                if (coachRes == null || coachRes.FocusCriteria == null || coachRes.FocusCriteria.Count == 0 || coachRes.IdeaDevelopment == null)
                {
                    throw new InvalidOperationException("AI Evaluator returned an empty coaching hint.");
                }

                var hintResponse = new AiHintResponse
                {
                    SessionId = session.DebateSessionId,
                    ArgumentId = target.ArgumentId,
                    RequestId = requestId,
                    CreditsCharged = 0,
                    RemainingBalance = await WalletBalanceAsync(userId, cancellationToken),
                    AlreadyProcessed = false,
                    Hint = coachRes,
                    Evaluation = new SingleArgumentEvaluationResponse
                    {
                        ArgumentId = target.ArgumentId ?? 0,
                        SessionId = session.DebateSessionId,
                        RoundNumber = target.RoundNumber,
                        Stage = target.StageStr,
                        Side = participant.Side.ToString(),
                        SpeakerName = participant.User?.FullName ?? $"User {userId}",
                        OverallScore = evalRes.OverallScore,
                        OverallReasoning = evalRes.OverallReasoning,
                        Criteria = evalRes.Criteria,
                        Strengths = evalRes.Strengths,
                        Weaknesses = evalRes.Weaknesses,
                        Suggestions = evalRes.Suggestions
                    }
                };

                usage.Status = AiHintUsageStatuses.Completed;
                usage.ResponseJson = System.Text.Json.JsonSerializer.Serialize(hintResponse);
                usage.CompletedAt = DateTime.UtcNow;
                await _context.SaveChangesAsync(CancellationToken.None);
                return ApiResponse<AiHintResponse>.SuccessResponse(hintResponse, "Lấy gợi ý AI thành công.");
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "AI Hint failed for user {UserId}, session {SessionId}, requestId {RequestId}.",
                    userId, session.DebateSessionId, requestId);
                await ReleaseHintAsync(usage);

                return ApiResponse<AiHintResponse>.FailureWithCode(
                    "Không thể tạo gợi ý AI lúc này. Vui lòng thử lại sau.",
                    "AI_HINT_FAILED");
            }
        }

        private static ApiResponse<AiHintResponse> RebuttalOnly() => ApiResponse<AiHintResponse>.FailureWithCode(
            "AI Hint chỉ khả dụng ở vòng Phản biện (Rebuttal).", "AI_HINT_REBUTTAL_ONLY");

        private static ApiResponse<AiHintResponse> HintInProgress() => ApiResponse<AiHintResponse>.FailureWithCode(
            "Gợi ý AI của bạn đang được tạo. Vui lòng chờ trong giây lát.", "AI_HINT_IN_PROGRESS");

        private async Task<long> WalletBalanceAsync(int userId, CancellationToken cancellationToken)
            => await _context.Wallets.AsNoTracking().Where(w => w.UserId == userId).Select(w => w.Balance).FirstOrDefaultAsync(cancellationToken);

        /// <summary>The debater's hint of this debate, already given: the same content (AlreadyProcessed). Null when it cannot be read.</summary>
        private async Task<ApiResponse<AiHintResponse>?> ReplayHintAsync(AiHintUsage usage, int userId, CancellationToken cancellationToken)
        {
            AiHintResponse? stored = null;
            try
            {
                stored = string.IsNullOrWhiteSpace(usage.ResponseJson)
                    ? null
                    : System.Text.Json.JsonSerializer.Deserialize<AiHintResponse>(usage.ResponseJson);
            }
            catch (System.Text.Json.JsonException ex)
            {
                _logger?.LogWarning(ex, "Stored AI Hint {UsageId} cannot be read; it will be generated again.", usage.AiHintUsageId);
            }
            if (stored?.Hint == null) return null;
            stored.AlreadyProcessed = true;
            stored.CreditsCharged = 0;
            stored.RemainingBalance = await WalletBalanceAsync(userId, cancellationToken);
            return ApiResponse<AiHintResponse>.SuccessResponse(stored, "Bạn đã nhận gợi ý AI của phiên này (mỗi phiên 1 lần).");
        }

        /// <summary>The generation failed: free the debater's hint so a later request may try again.</summary>
        private async Task ReleaseHintAsync(AiHintUsage usage)
        {
            try
            {
                _context.AiHintUsages.Remove(usage);
                await _context.SaveChangesAsync(CancellationToken.None);
            }
            catch (Exception releaseEx)
            {
                // Left Pending: taken over after AiHintPendingTimeout
                _logger?.LogWarning(releaseEx, "Could not release the AI Hint of user {UserId}, session {SessionId}.", usage.UserId, usage.DebateSessionId);
                _context.ChangeTracker.Clear();
            }
        }

        private static CreditPriceRuleItemDto BuildRuleItem(
            Dictionary<string, CreditRule> lookup,
            string ruleCode,
            long activeAmount,
            string fallbackDescription,
            bool defaultActive,
            string category)
        {
            if (lookup.TryGetValue(ruleCode, out var rule))
            {
                return new CreditPriceRuleItemDto
                {
                    RuleCode = rule.RuleCode,
                    CreditAmount = activeAmount,
                    Description = string.IsNullOrWhiteSpace(rule.Description) ? fallbackDescription : rule.Description,
                    IsActive = rule.IsActive,
                    Category = category
                };
            }

            return new CreditPriceRuleItemDto
            {
                RuleCode = ruleCode,
                CreditAmount = activeAmount,
                Description = fallbackDescription,
                IsActive = defaultActive,
                Category = category
            };
        }

        private sealed record HintTargetResult(
            bool Success,
            string? ErrorMessage,
            int? ArgumentId,
            int RoundNumber,
            string Motion,
            string SideStr,
            string StageStr,
            string ArgumentText,
            string? OpponentArgumentText);

        private static HintTargetResult ResolveHintTarget(DebateSession session, DebateParticipant participant, AiHintRequest request, DebateRound currentRound)
        {
            var motion = SystemService.BLL.Common.Debate.DebateSideGuide.ResolveMotion(session.Topic);
            var sideStr = (participant.Side == DebateSide.PRO || participant.Side == DebateSide.Affirmative) ? "pro" : "con";

            DebateRound? targetRound = null;
            Argument? targetArgument = null;

            if (request.ArgumentId.HasValue)
            {
                var found = session.DebateRounds
                    .SelectMany(r => r.Arguments.Select(a => new { Round = r, Argument = a }))
                    .FirstOrDefault(x => x.Argument.ArgumentId == request.ArgumentId.Value);

                if (found == null)
                {
                    return new HintTargetResult(false, "Argument not found in this debate session.", null, 1, motion, sideStr, "opening", string.Empty, null);
                }

                if (found.Argument.ParticipantId != participant.ParticipantId)
                {
                    return new HintTargetResult(false, "You can only request AI Hint for your own argument.", null, 1, motion, sideStr, "opening", string.Empty, null);
                }

                targetRound = found.Round;
                targetArgument = found.Argument;
            }
            else if (request.RoundNumber.HasValue)
            {
                targetRound = session.DebateRounds.FirstOrDefault(r => r.RoundNumber == request.RoundNumber.Value);
                if (string.IsNullOrWhiteSpace(request.DraftText) && targetRound != null)
                {
                    targetArgument = targetRound.Arguments
                        .Where(a => a.ParticipantId == participant.ParticipantId)
                        .OrderByDescending(a => a.SubmittedAt)
                        .ThenByDescending(a => a.ArgumentId)
                        .FirstOrDefault();
                }
            }
            else if (!string.IsNullOrWhiteSpace(request.DraftText))
            {
                targetRound = currentRound;
            }
            else
            {
                targetRound = currentRound;

                var latest = session.DebateRounds
                    .OrderByDescending(r => r.RoundNumber)
                    .SelectMany(r => r.Arguments
                        .Where(a => a.ParticipantId == participant.ParticipantId)
                        .OrderByDescending(a => a.SubmittedAt)
                        .ThenByDescending(a => a.ArgumentId)
                        .Select(a => new { Round = r, Argument = a }))
                    .FirstOrDefault();

                if (latest != null)
                {
                    targetRound ??= latest.Round;
                    targetArgument = latest.Argument;
                }
            }

            int roundNumber = targetRound?.RoundNumber ?? request.RoundNumber ?? 1;
            var roundType = targetRound?.RoundType ?? (roundNumber == 2
                ? RoundType.REBUTTAL
                : roundNumber >= 3
                    ? RoundType.CLOSING
                    : RoundType.OPENING);
            var stageStr = roundType switch
            {
                RoundType.OPENING => "opening",
                RoundType.REBUTTAL => "rebuttal",
                RoundType.CLOSING => "closing",
                _ => "rebuttal"
            };

            var argumentText = targetArgument?.Content ?? request.DraftText?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(argumentText) && stageStr == "rebuttal")
            {
                // Auto-hint at the start of a Rebuttal round: fall back to the participant's previous speech or motion context.
                var ownPrevArg = session.DebateRounds
                    .Where(r => r.RoundNumber < roundNumber)
                    .OrderByDescending(r => r.RoundNumber)
                    .SelectMany(r => r.Arguments
                        .Where(a => a.ParticipantId == participant.ParticipantId)
                        .OrderByDescending(a => a.SubmittedAt))
                    .FirstOrDefault();

                argumentText = !string.IsNullOrWhiteSpace(ownPrevArg?.Content)
                    ? ownPrevArg.Content
                    : $"Chuẩn bị lập luận phản biện ({sideStr}) cho chủ đề: {motion}";
            }

            if (string.IsNullOrWhiteSpace(argumentText))
            {
                return new HintTargetResult(
                    false,
                    "Vui lòng nhập nội dung lập luận (draftText) hoặc chọn một lập luận đã gửi (argumentId) để nhận gợi ý AI.",
                    null, roundNumber, motion, sideStr, stageStr, string.Empty, null);
            }

            Argument? opponentArg = null;
            if (targetRound != null)
            {
                var cutoff = targetArgument?.SubmittedAt ?? DateTime.UtcNow;
                opponentArg = targetRound.Arguments
                    .Where(a => a.SubmittedAt < cutoff && a.Participant != null && a.Participant.Side != participant.Side)
                    .OrderByDescending(a => a.SubmittedAt)
                    .FirstOrDefault();
            }

            if (opponentArg == null)
            {
                var prevRound = session.DebateRounds
                    .Where(r => r.RoundNumber < roundNumber)
                    .OrderByDescending(r => r.RoundNumber)
                    .FirstOrDefault();
                opponentArg = prevRound?.Arguments
                    .Where(a => a.Participant != null && a.Participant.Side != participant.Side)
                    .OrderByDescending(a => a.SubmittedAt)
                    .FirstOrDefault();
            }

            return new HintTargetResult(
                true,
                null,
                targetArgument?.ArgumentId,
                roundNumber,
                motion,
                sideStr,
                stageStr,
                argumentText,
                opponentArg?.Content);
        }
    }
}
