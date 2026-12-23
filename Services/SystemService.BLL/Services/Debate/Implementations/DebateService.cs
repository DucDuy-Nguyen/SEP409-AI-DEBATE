using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.AI;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.Services.AI.Interfaces;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Entities.Payment;
using SystemService.DAL.Repositories.Debate.Interfaces;
using SystemService.DAL.Repositories.Identity.Interfaces;
using SystemService.DAL.Repositories.Payment.Interfaces;
using System.Data;

namespace SystemService.BLL.Services.Debate.Implementations
{
    public class DebateService : IDebateService, SystemService.BLL.Services.Competition.Interfaces.ICompetitionMatchStarter
    {
        private static readonly ConcurrentDictionary<string, SideSwapRequestModel> _pendingSwapRequests = new();
        private static readonly ConcurrentDictionary<int, DeliveryAnalyticsDto> _argumentDeliveryAnalytics = new();

        // User arguments have no length limit today; this caps AI speeches (~500 words) with generous headroom.
        private const int MaxAiArgumentLength = 10000;

        // Round length chosen for a room. Stored in DebateSession.RoundDurationSeconds; this cache only covers rooms
        // made before that column (it is lost on restart).
        internal static readonly ConcurrentDictionary<int, int> SessionRoundDurationSeconds = new();

        /// <summary>Round length of a room: the stored one, else the cached one, else the format's (180 s by default).</summary>
        private static int RoundDurationOf(DebateSession session) =>
            session.RoundDurationSeconds is > 0 ? session.RoundDurationSeconds.Value
            : SessionRoundDurationSeconds.TryGetValue(session.DebateSessionId, out var configured) && configured > 0 ? configured
            : session.Format?.RoundDurationSeconds ?? (session.TurnTimeLimitSeconds > 0 ? session.TurnTimeLimitSeconds : 180);

        // Public vs Private visibility per P2P (1v1 / 2v2) session.
        internal static readonly ConcurrentDictionary<int, bool> SessionIsPublicMap = new();

        private void NotifyPublicRoomsIfApplicable(int sessionId, string action)
        {
            if (_realtimeNotifier != null && SessionIsPublicMap.TryGetValue(sessionId, out var isPublic) && isPublic)
            {
                _ = _realtimeNotifier.NotifyPublicRoomsChangedAsync(sessionId, action, CancellationToken.None);
            }
        }

        private readonly IDebateRepository _debateRepository;
        private readonly IUserRepository _userRepository;
        private readonly IAiEvaluatorClient? _aiEvaluatorClient;
        private readonly ILogger<DebateService>? _logger;
        private readonly DebateEvaluationCoordinator _evaluationCoordinator;
        private readonly IDebateRealtimeNotifier? _realtimeNotifier;
        private readonly IWalletRepository? _walletRepository;
        private readonly ICreditService? _creditService;
        private readonly ICreditRealtimeNotifier? _creditNotifier;
        private readonly IEntitlementService? _entitlementService;
        private readonly INotificationService? _notifications;
        private readonly ICustomMotionValidator? _customMotionValidator;
        private readonly IDebateChallengeRepository? _challengeRepository;
        private readonly SystemService.BLL.Services.Competition.Interfaces.IDebateRoomPresence? _roomPresence;

        public DebateService(
            IDebateRepository debateRepository,
            IUserRepository userRepository,
            IAiEvaluatorClient? aiEvaluatorClient = null,
            ILogger<DebateService>? logger = null,
            DebateEvaluationCoordinator? evaluationCoordinator = null,
            IDebateRealtimeNotifier? realtimeNotifier = null,
            IWalletRepository? walletRepository = null,
            ICreditService? creditService = null,
            ICreditRealtimeNotifier? creditNotifier = null,
            IEntitlementService? entitlementService = null,
            SystemService.BLL.Services.Competition.Interfaces.ICompetitionRealtimeNotifier? competitionNotifier = null,
            SystemService.BLL.Services.Competition.Interfaces.ICompetitionTournamentService? competitionTournament = null,
            INotificationService? notifications = null,
            ICustomMotionValidator? customMotionValidator = null,
            IDebateChallengeRepository? challengeRepository = null,
            SystemService.BLL.Services.Competition.Interfaces.IDebateRoomPresence? roomPresence = null)
        {
            _notifications = notifications;
            _customMotionValidator = customMotionValidator;
            _challengeRepository = challengeRepository;
            _roomPresence = roomPresence;
            _competitionNotifier = competitionNotifier;
            _competitionTournament = competitionTournament;
            _debateRepository = debateRepository;
            _userRepository = userRepository;
            _aiEvaluatorClient = aiEvaluatorClient;
            _logger = logger;
            _realtimeNotifier = realtimeNotifier;
            _walletRepository = walletRepository;
            _creditService = creditService;
            _creditNotifier = creditNotifier;
            _entitlementService = entitlementService;
            // The API registers one singleton; without it the per-session lock only covers this service's own calls
            if (evaluationCoordinator == null && aiEvaluatorClient != null)
            {
                _logger?.LogWarning("DebateEvaluationCoordinator is not registered: concurrent requests may evaluate the same debate twice.");
            }
            _evaluationCoordinator = evaluationCoordinator ?? new DebateEvaluationCoordinator();
        }

        private readonly SystemService.BLL.Services.Competition.Interfaces.ICompetitionRealtimeNotifier? _competitionNotifier;
        // Competition match: a player leaving a running debate forfeits it
        private readonly SystemService.BLL.Services.Competition.Interfaces.ICompetitionTournamentService? _competitionTournament;

        /// <summary>
        /// Competition room: tells the players, the organizer and the judges the match's new state
        /// ("CompetitionMatchStatusChanged"). Best effort, never throws; no-op for practice rooms.
        /// </summary>
        private async Task NotifyCompetitionMatchStatusAsync(int sessionId)
        {
            if (_competitionNotifier == null) return;
            try
            {
                var match = await _debateRepository.GetCompetitionMatchAudienceAsync(sessionId, CancellationToken.None);
                if (match == null) return;
                await _competitionNotifier.NotifyMatchEventAsync("CompetitionMatchStatusChanged", new
                {
                    competitionId = match.CompetitionId,
                    matchId = match.MatchId,
                    debateSessionId = sessionId,
                    status = match.Status,
                    evaluationStatus = match.EvaluationStatus,
                    winnerUserId = match.WinnerUserId,
                    winnerTeamId = match.WinnerTeamId,
                }, match.UserIds, CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Failed to send CompetitionMatchStatusChanged for session {SessionId}", sessionId);
            }
        }

        // Refuses an AI session up front when the learner has no pass left, so no room is created that
        // could never start. Start still checks and consumes the pass: this check does not reserve one.
        private async Task<ApiResponse<DebateSessionResponse>?> RequireDebatePassAsync(
            int userId, CancellationToken cancellationToken)
        {
            if (_entitlementService == null)
            {
                return null;
            }

            int availablePasses = await _entitlementService.GetAvailableDebatePassCountAsync(userId, cancellationToken);
            return availablePasses > 0
                ? null
                : ApiResponse<DebateSessionResponse>.InsufficientDebatePassesResponse(1, availablePasses);
        }

        public async Task<ApiResponse<DebateSessionResponse>> CreateAiPracticeSessionAsync(
            int userId, CreateAiPracticeSessionRequest request, CancellationToken cancellationToken = default)
        {
            var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
            if (user == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("User not found.");
            }

            if (await RequireDebatePassAsync(userId, cancellationToken) is { } noPass)
            {
                return noPass;
            }

            // Looking a known topic up by text creates a duplicate whenever the text differs from its description.
            Topic? topic;
            if (request.TopicId.HasValue)
            {
                topic = await _debateRepository.GetTopicByIdAsync(request.TopicId.Value, cancellationToken);
                if (topic == null || !topic.IsActive)
                {
                    return ApiResponse<DebateSessionResponse>.FailureResponse("Debate topic not found or no longer active.");
                }
            }
            else
            {
                var category = TopicCategories.Normalize(request.Category);
                if (category == null)
                {
                    return ApiResponse<DebateSessionResponse>.FailureResponse(TopicCategories.InvalidMessage);
                }
                if (_customMotionValidator != null)
                {
                    var motionToCheck = !string.IsNullOrWhiteSpace(request.Topic) ? request.Topic : request.Title;
                    var validation = await _customMotionValidator.ValidateAsync(motionToCheck, category, cancellationToken);
                    if (!validation.IsValid)
                    {
                        return ApiResponse<DebateSessionResponse>.FailureResponse(
                            validation.ErrorMessage ?? "Kiến nghị tranh biện chưa hợp lệ.");
                    }
                }
                topic = await _debateRepository.GetOrCreateTopicAsync(
                    request.Title.Trim(), request.Topic.Trim(), category, request.Difficulty ?? "Medium", userId, cancellationToken);
            }

            var isAi = request.IsAI;
            // Only AI practice keeps a preset: a 1v1 room made from this endpoint ignores the field
            var scoringPreset = isAi ? ScoringPresets.Normalize(request.ScoringPreset) : ScoringPresets.Balanced;
            if (scoringPreset == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse(ScoringPresets.InvalidMessage);
            }
            var formatName = isAi ? "User vs AI" : "1 vs 1";
            var formatId = isAi ? 1 : 2;

            var format = await _debateRepository.GetFormatByNameAsync(formatName, cancellationToken)
                ?? await _debateRepository.GetFormatByIdAsync(formatId, cancellationToken)
                ?? new DebateFormat { FormatId = formatId, FormatName = formatName };

            int timeLimit = request.TurnTimeLimitSeconds;
            if (timeLimit < 30 || timeLimit > 360)
            {
                timeLimit = 180;
            }

            using var transaction = await _debateRepository.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            try
            {
                var session = new DebateSession
                {
                    TopicId = topic.TopicId,
                    FormatId = format.FormatId,
                    CreatedBy = userId,
                    Difficulty = isAi && !string.IsNullOrWhiteSpace(request.Difficulty) ? request.Difficulty.Trim() : null,
                    ScoringPreset = isAi && scoringPreset != ScoringPresets.Balanced ? scoringPreset : null,
                    EnableRag = request.EnableRag ?? true,
                    TurnTimeLimitSeconds = timeLimit,
                    RoundDurationSeconds = timeLimit > 0 ? timeLimit : null,
                    Status = SessionStatus.Waiting,
                    StartTime = null,
                    CreatedAt = DateTime.UtcNow
                };

                session.Participants.Add(new DebateParticipant
                {
                    UserId = userId,
                    ParticipantType = ParticipantType.USER,
                    Side = request.UserSide,
                    JoinedAt = DateTime.UtcNow
                });

                if (isAi)
                {
                    var aiSide = request.UserSide == DebateSide.PRO ? DebateSide.CON : DebateSide.PRO;
                    session.Participants.Add(new DebateParticipant
                    {
                        UserId = null,
                        ParticipantType = ParticipantType.AI,
                        Side = aiSide,
                        JoinedAt = DateTime.UtcNow
                    });
                }

                CreateStandardRounds(session);

                await _debateRepository.AddSessionAsync(session, cancellationToken);
                SessionRoundDurationSeconds[session.DebateSessionId] = timeLimit;
                await transaction.CommitAsync(cancellationToken);

                var fullSession = await _debateRepository.GetSessionWithDetailsAsync(session.DebateSessionId, cancellationToken);
                var message = isAi ? "AI practice debate session created. Waiting to start." : "P2P debate session created. Waiting for opponent to join.";
                var responseDto = MapToSessionResponse(fullSession!, userId);
                return ApiResponse<DebateSessionResponse>.SuccessResponse(responseDto, message);
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(cancellationToken);
                _logger?.LogError(ex, "Failed to create AI practice session for user {UserId}", userId);
                return ApiResponse<DebateSessionResponse>.FailureResponse($"Failed to create AI practice session: {ex.Message}");
            }
        }

        private const string RoomCodeAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        private const int RoomCodeLength = 6;

        private async Task<string> GenerateUniqueRoomCodeAsync(CancellationToken cancellationToken)
        {
            for (int attempt = 0; attempt < 15; attempt++)
            {
                var chars = new char[RoomCodeLength];
                for (int i = 0; i < RoomCodeLength; i++)
                {
                    chars[i] = RoomCodeAlphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(RoomCodeAlphabet.Length)];
                }

                var candidate = new string(chars);
                if (!await _debateRepository.RoomCodeExistsAsync(candidate, cancellationToken))
                {
                    return candidate;
                }
            }

            throw new InvalidOperationException("Unable to generate a unique room code. Please try again.");
        }

        private async Task<int?> ResolveSessionIdFromCodeAsync(string roomCode, CancellationToken cancellationToken)
        {
            var normalized = (roomCode ?? string.Empty).Trim().TrimStart('#').ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(normalized))
            {
                return null;
            }

            var byCode = await _debateRepository.GetSessionByRoomCodeAsync(normalized, cancellationToken);
            if (byCode != null)
            {
                return byCode.DebateSessionId;
            }

            if (int.TryParse(normalized, out int numericId) && numericId > 0)
            {
                return numericId;
            }

            return null;
        }

        public async Task<ApiResponse<DebateSessionResponse>> JoinP2pSessionByCodeAsync(
            int userId, string roomCode, JoinSessionRequest request, CancellationToken cancellationToken = default)
        {
            var sessionId = await ResolveSessionIdFromCodeAsync(roomCode, cancellationToken);
            if (!sessionId.HasValue)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Không tìm thấy phòng tranh biện với mã phòng này.");
            }

            return await JoinP2pSessionAsync(userId, sessionId.Value, request, cancellationToken);
        }

        public async Task<ApiResponse<DebateSessionResponse>> Join2v2SessionByCodeAsync(
            int userId, string roomCode, Join2v2SessionRequest request, CancellationToken cancellationToken = default)
        {
            var sessionId = await ResolveSessionIdFromCodeAsync(roomCode, cancellationToken);
            if (!sessionId.HasValue)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Không tìm thấy phòng tranh biện 2 vs 2 với mã phòng này.");
            }

            return await Join2v2SessionAsync(userId, sessionId.Value, request, cancellationToken);
        }

        public async Task<ApiResponse<DebateSessionResponse>> CreateP2pSessionAsync(
            int userId, CreateP2pSessionRequest request, CancellationToken cancellationToken = default)
        {
            var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
            if (user == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("User not found.");
            }

            if (await RequireDebatePassAsync(userId, cancellationToken) is { } noPass)
            {
                return noPass;
            }

            var (topic, topicError) = await ResolveTopicAsync(request.TopicId, request.Title, request.Topic, request.Category, userId, cancellationToken);
            if (topic == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse(topicError!);
            }

            var isAi = request.IsAI;
            var formatName = isAi ? "User vs AI" : "1 vs 1";
            var formatId = isAi ? 1 : 2;

            var format = await _debateRepository.GetFormatByNameAsync(formatName, cancellationToken)
                ?? await _debateRepository.GetFormatByIdAsync(formatId, cancellationToken)
                ?? new DebateFormat { FormatId = formatId, FormatName = formatName };

            int timeLimit = request.TurnTimeLimitSeconds;
            if (timeLimit < 30 || timeLimit > 360)
            {
                timeLimit = 180;
            }

            var roomCode = isAi ? null : await GenerateUniqueRoomCodeAsync(cancellationToken);

            var session = new DebateSession
            {
                RoomCode = roomCode,
                TopicId = topic.TopicId,
                FormatId = format.FormatId,
                CreatedBy = userId,
                TurnTimeLimitSeconds = timeLimit,
                RoundDurationSeconds = timeLimit > 0 ? timeLimit : null,
                Status = SessionStatus.Waiting,
                StartTime = null,
                CreatedAt = DateTime.UtcNow
            };

            session.Participants.Add(new DebateParticipant
            {
                UserId = userId,
                ParticipantType = ParticipantType.USER,
                Side = request.UserSide,
                JoinedAt = DateTime.UtcNow
            });

            if (isAi)
            {
                var aiSide = request.UserSide == DebateSide.PRO ? DebateSide.CON : DebateSide.PRO;
                session.Participants.Add(new DebateParticipant
                {
                    UserId = null,
                    ParticipantType = ParticipantType.AI,
                    Side = aiSide,
                    JoinedAt = DateTime.UtcNow
                });
            }

            CreateStandardRounds(session);

            await _debateRepository.AddSessionAsync(session, cancellationToken);
            SessionRoundDurationSeconds[session.DebateSessionId] = timeLimit;
            SessionIsPublicMap[session.DebateSessionId] = !isAi && request.IsPublic;
            NotifyPublicRoomsIfApplicable(session.DebateSessionId, "created");

            var fullSession = await _debateRepository.GetSessionWithDetailsAsync(session.DebateSessionId, cancellationToken);
            var message = isAi ? "Debate session created with AI opponent. Waiting to start." : "P2P debate session created. Waiting for opponent to join.";
            return ApiResponse<DebateSessionResponse>.SuccessResponse(MapToSessionResponse(fullSession!, userId), message);
        }

        public async Task<ApiResponse<DebateSessionResponse>> JoinP2pSessionAsync(
            int userId, int sessionId, JoinSessionRequest request, CancellationToken cancellationToken = default)
        {
            var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
            if (user == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("User not found.");
            }

            // Same lock as leaving: saving a session loaded before a leave would overwrite Cancelled with Waiting.
            using var transaction = await _debateRepository.BeginTransactionAsync(cancellationToken);
            await _debateRepository.LockSessionForUpdateAsync(sessionId, cancellationToken);

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session not found.");
            }

            var isCompetition = await _debateRepository.IsSessionInCompetitionAsync(sessionId, cancellationToken);
            if (isCompetition)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Phiên tranh biện này thuộc giải đấu. Người tham gia đã được chỉ định tự động.");
            }

            if (session.Status != SessionStatus.Waiting)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse($"Debate session is not open for joining (Status: {session.Status}).");
            }

            if (session.Participants.Count >= 2)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session is already full.");
            }

            if (session.CreatedBy == userId)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Room creator cannot join as the second participant.");
            }

            if (session.Participants.Any(p => p.UserId == userId))
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("User is already a participant in this session.");
            }

            if (await RequireDebatePassAsync(userId, cancellationToken) is { } joinNoPass)
            {
                await transaction.RollbackAsync(cancellationToken);
                return joinNoPass;
            }

            var existingParticipant = session.Participants.First();
            var assignedSide = existingParticipant.Side == DebateSide.PRO ? DebateSide.CON : DebateSide.PRO;

            var newParticipant = new DebateParticipant
            {
                DebateSessionId = sessionId,
                UserId = userId,
                ParticipantType = ParticipantType.USER,
                Side = assignedSide,
                JoinedAt = DateTime.UtcNow
            };

            await _debateRepository.AddParticipantAsync(newParticipant, cancellationToken);

            // Session remains in Waiting status until the room creator starts it.
            await _debateRepository.UpdateSessionAsync(session, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            var updatedSession = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (_realtimeNotifier != null)
            {
                _ = _realtimeNotifier.NotifyUserJoinedAsync(sessionId, userId, user.FullName, assignedSide.ToString(), CancellationToken.None);
                NotifyPublicRoomsIfApplicable(sessionId, "joined");
            }
            if (_notifications != null && updatedSession != null)
            {
                var hostId = updatedSession.CreatedBy;
                if (hostId > 0 && hostId != userId)
                {
                    await _notifications.NotifyAsync(
                        hostId,
                        Notices.P2pRoomJoined(sessionId, updatedSession.RoomCode, "1v1", userId, user.FullName, user.AvatarUrl),
                        CancellationToken.None);
                }
                if (updatedSession.Participants.Count >= 2)
                {
                    var allPlayerIds = updatedSession.Participants
                        .Where(p => p.ParticipantType == ParticipantType.USER && p.UserId.HasValue)
                        .Select(p => p.UserId!.Value)
                        .Distinct()
                        .ToList();
                    await _notifications.NotifyAsync(
                        allPlayerIds,
                        Notices.P2pRoomReady(sessionId, updatedSession.RoomCode, "1v1"),
                        CancellationToken.None);
                }
            }
            return ApiResponse<DebateSessionResponse>.SuccessResponse(MapToSessionResponse(updatedSession!, userId), "Joined P2P debate session successfully.");
        }

        public async Task<ApiResponse<DebateSessionResponse>> GetSessionDetailsAsync(int userId, int sessionId, CancellationToken cancellationToken = default)
        {
            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session not found.");
            }
            if (!await _debateRepository.CanWatchSessionAsync(sessionId, userId, cancellationToken))
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Bạn không có quyền xem trận đấu này.", new ApiErrorDetail(DebateErrorCodes.NotParticipant));
            }
            if (await _debateRepository.GetEndedMatchForPlayerAsync(sessionId, userId, cancellationToken) is { } ended)
                return CompetitionMatchEnded<DebateSessionResponse>(ended);

            bool isParticipant = session.Participants.Any(p => p.UserId == userId);
            if (!isParticipant)
            {
                int maxParticipants = GetMaxArgsPerRound(session);
                bool isFullOrActive =
                    session.Participants.Count >= maxParticipants ||
                    session.Status == SessionStatus.InProgress;

                if (isFullOrActive)
                {
                    var requester = await _userRepository.GetByIdAsync(userId, cancellationToken);
                    bool isPrivileged = requester?.UserRoles?.Any(ur =>
                        ur.Role != null &&
                        (string.Equals(ur.Role.RoleName, "Admin", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(ur.Role.RoleName, "Organizer", StringComparison.OrdinalIgnoreCase))) == true;
                    bool isCompetition = await _debateRepository.IsSessionInCompetitionAsync(sessionId, cancellationToken);

                    if (!isPrivileged && !isCompetition)
                    {
                        return ApiResponse<DebateSessionResponse>.FailureResponse(
                            "Phòng tranh biện đã đầy hoặc đang diễn ra. Bạn không có quyền truy cập vào phòng này.",
                            new ApiErrorDetail(DebateErrorCodes.NotParticipant));
                    }
                }
            }

            var competitionView = await _debateRepository.GetCompetitionTopicViewAsync(sessionId, userId, cancellationToken);
            // Before the reveal only the organizer, the judges and the admins see the topic
            var response = MapToSessionResponse(session, userId, revealTopic: competitionView is { TopicHidden: false });
            if (competitionView is { } view)
            {
                response.CompetitionId = view.CompetitionId;
                response.CompetitionMatchId = view.CompetitionMatchId;
            }
            return ApiResponse<DebateSessionResponse>.SuccessResponse(response, "Session details retrieved.");
        }

        public async Task<ApiResponse<DebateSessionResponse>> SubmitArgumentAsync(
            int userId, int sessionId, SubmitArgumentRequest request, CancellationToken cancellationToken = default)
        {
            using var transaction = await _debateRepository.BeginTransactionAsync(cancellationToken);
            try
            {
                await _debateRepository.LockSessionForUpdateAsync(sessionId, cancellationToken);

                var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
                if (session == null)
                {
                    return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session not found.", new ApiErrorDetail(DebateErrorCodes.SessionNotFound));
                }

                if (session.Status != SessionStatus.InProgress)
                {
                    return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session is not currently in progress.", new ApiErrorDetail(DebateErrorCodes.SessionNotInProgress));
                }

                var participant = session.Participants.FirstOrDefault(p => p.UserId == userId);
                if (participant == null)
                {
                    return ApiResponse<DebateSessionResponse>.FailureResponse("You are not a participant in this debate session.", new ApiErrorDetail(DebateErrorCodes.NotParticipant));
                }

                if (session.IsPaused)
                {
                    return ApiResponse<DebateSessionResponse>.FailureResponse(
                        "Trận đấu đang tạm dừng để chờ người chơi quay lại.",
                        new ApiErrorDetail(DebateErrorCodes.SessionPaused));
                }

                if (DebatePreparation.IsPreparing(session, DateTime.UtcNow))
                {
                    return ApiResponse<DebateSessionResponse>.FailureResponse(DebatePreparation.InProgressMessage, new ApiErrorDetail(DebateErrorCodes.PreparationInProgress));
                }

                // 2v2 has 4 speakers per round and does not follow DebateTurnOrder; keep its original logic.
                if (!IsOneVsOne(session))
                {
                    return await SubmitTeamArgumentAsync(userId, sessionId, session, participant, request, transaction, cancellationToken);
                }

                int submittedCount = CountArguments(session);
                var nextTurn = DebateTurnOrder.GetNextTurn(submittedCount);
                if (nextTurn == null)
                {
                    session.Status = SessionStatus.Completed;
                    if (session.CompletionReason == MatchCompletionReason.None)
                        session.CompletionReason = MatchCompletionReason.NormalCompletion;
                    session.EndTime = DateTime.UtcNow;
                    await _debateRepository.UpdateSessionAsync(session, cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    return ApiResponse<DebateSessionResponse>.FailureResponse(
                        $"All {DebateTurnOrder.TotalTurns} turns in this debate session have already been completed.",
                        new ApiErrorDetail(DebateErrorCodes.SessionCompleted));
                }

                if (participant.Side != nextTurn.Side)
                {
                    return ApiResponse<DebateSessionResponse>.FailureResponse(
                        $"It is not your turn to submit an argument. Current turn belongs to {SideName(nextTurn.Side)}.",
                        new ApiErrorDetail(DebateErrorCodes.NotYourTurn));
                }

                string trimmedContent = request.Content?.Trim() ?? string.Empty;
                if (trimmedContent.Length == 0)
                {
                    trimmedContent = "(Thí sinh không đưa ra phát biểu - Hết thời gian)";
                }

                var argument = await AddTurnArgumentAsync(
                    session, participant, nextTurn, submittedCount, trimmedContent, isTimed: true,
                    cancellationToken, request.DurationSeconds, request.DeliveryAnalytics);
                if (argument == null)
                {
                    return ApiResponse<DebateSessionResponse>.FailureResponse($"Round {nextTurn.RoundNumber} is missing for this debate session.");
                }

                bool isSessionCompleted = session.Status == SessionStatus.Completed;
                await transaction.CommitAsync(cancellationToken);

                var updatedSession = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
                var mappedResponse = MapToSessionResponse(updatedSession!, userId);

                // The debate is over: it is graded in the background (own DI scope), the response does not wait for it.
                // GET /evaluation awaits that same evaluation, or starts a new one if it failed.
                if (isSessionCompleted && _aiEvaluatorClient != null)
                {
                    StartBackgroundEvaluation(sessionId);
                }

                if (_realtimeNotifier != null)
                {
                    var lastArgDto = new
                    {
                        ArgumentId = argument.ArgumentId,
                        RoundNumber = nextTurn.RoundNumber,
                        Side = participant.Side.ToString(),
                        UserId = participant.UserId,
                        SpeakerName = participant.ParticipantType == ParticipantType.AI ? "AI Opponent" : (participant.User?.FullName ?? "Thí sinh"),
                        IsAI = participant.ParticipantType == ParticipantType.AI,
                        Content = argument.Content,
                        WordCount = argument.WordCount,
                        DurationSeconds = argument.DurationSeconds,
                        SubmittedAt = argument.SubmittedAt
                    };
                    _ = _realtimeNotifier.NotifyArgumentSubmittedAsync(sessionId, lastArgDto, mappedResponse.CurrentTurn, CancellationToken.None);
                    if (isSessionCompleted)
                    {
                        _ = _realtimeNotifier.NotifySessionStatusChangedAsync(sessionId, "Completed", "All rounds completed", CancellationToken.None);
                        await NotifyCompetitionMatchStatusAsync(sessionId);
                        await NotifyLinkedChallengeStatusAsync(sessionId, "SessionCompleted");
                    }
                }

                // a new round, or the next speaker's preparation minute in this round
                if (!isSessionCompleted && (mappedResponse.CurrentTurn?.TurnOrder > nextTurn.RoundNumber || mappedResponse.IsPreparing))
                {
                    NotifyRoundStarted(mappedResponse);
                }

                mappedResponse.LastSubmittedArgumentId = argument.ArgumentId;
                return ApiResponse<DebateSessionResponse>.SuccessResponse(mappedResponse, "Argument submitted successfully.");
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync(cancellationToken);
                return ApiResponse<DebateSessionResponse>.FailureResponse("An argument for this turn has already been submitted or a concurrent submission occurred.", new ApiErrorDetail(DebateErrorCodes.ConcurrentSubmission));
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(cancellationToken);
                return ApiResponse<DebateSessionResponse>.FailureResponse($"Failed to submit argument: {ex.Message}");
            }
        }

        public async Task<ApiResponse<SubmitAiArgumentResponse>> SubmitAiArgumentAsync(
            int userId, int sessionId, SubmitAiArgumentRequest request, CancellationToken cancellationToken = default)
        {
            string content = request?.Content?.Trim() ?? string.Empty;
            if (content.Length == 0)
            {
                return AiArgumentFailure("AI argument content must not be empty.", DebateErrorCodes.InvalidRequest);
            }

            if (content.Length > MaxAiArgumentLength)
            {
                return AiArgumentFailure($"AI argument content must not exceed {MaxAiArgumentLength} characters.", DebateErrorCodes.InvalidRequest);
            }

            var turn = request!.TurnIndex.HasValue ? DebateTurnOrder.GetTurn(request.TurnIndex.Value) : null;
            if (turn == null)
            {
                return AiArgumentFailure($"turnIndex is required and must be between 0 and {DebateTurnOrder.TotalTurns - 1}.", DebateErrorCodes.InvalidRequest);
            }

            using var transaction = await _debateRepository.BeginTransactionAsync(cancellationToken);
            try
            {
                // Serializes concurrent retries for the same turn so the idempotency check below sees the first insert.
                await _debateRepository.LockSessionForUpdateAsync(sessionId, cancellationToken);

                var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
                if (session == null)
                {
                    return AiArgumentFailure("Debate session not found.", DebateErrorCodes.SessionNotFound);
                }

                var participant = session.Participants.FirstOrDefault(p => p.UserId == userId && p.ParticipantType == ParticipantType.USER);
                if (participant == null)
                {
                    return AiArgumentFailure("You are not a participant in this debate session.", DebateErrorCodes.NotParticipant);
                }

                var aiParticipant = IsOneVsOne(session)
                    ? session.Participants.FirstOrDefault(p => p.ParticipantType == ParticipantType.AI)
                    : null;
                if (aiParticipant == null)
                {
                    return AiArgumentFailure("AI arguments can only be recorded for 1v1 AI practice sessions.", DebateErrorCodes.NotAiSession);
                }

                if (turn.Side != aiParticipant.Side)
                {
                    return AiArgumentFailure(
                        $"Turn {turn.TurnIndex} belongs to {SideName(turn.Side)}, not to the AI ({SideName(aiParticipant.Side)}).",
                        DebateErrorCodes.NotAiTurn);
                }

                var orderedArguments = GetOrderedArguments(session);

                // Idempotent retry: the AI argument for this turn already exists, return it unchanged.
                // Checked before the status check so a retry of the final turn still succeeds after the session completed.
                if (turn.TurnIndex < orderedArguments.Count)
                {
                    var existing = orderedArguments[turn.TurnIndex];
                    if (existing.ParticipantId != aiParticipant.ParticipantId)
                    {
                        return AiArgumentFailure($"Turn {turn.TurnIndex} is already recorded for another participant.", DebateErrorCodes.TurnOutOfOrder);
                    }

                    var existingRound = session.DebateRounds.First(r => r.RoundId == existing.RoundId);
                    return await AiArgumentSuccessAsync(userId, sessionId, turn.TurnIndex, existing, existingRound, aiParticipant,
                        alreadyRecorded: true, "AI argument for this turn was already recorded.", cancellationToken);
                }

                if (session.Status != SessionStatus.InProgress)
                {
                    return AiArgumentFailure("Debate session is not currently in progress.", DebateErrorCodes.SessionNotInProgress);
                }

                // Between rounds the minute is the learner's: the AI may open the round meanwhile (e.g. learner PRO, the
                // AI's rebuttal then its closing back to back), and the learner still waits for the round's StartTime.
                // Before Round 1 nobody speaks.
                if (DebatePreparation.IsPreparing(session, DateTime.UtcNow) && !(DebatePreparation.CurrentRound(session)?.RoundNumber > 1))
                {
                    return AiArgumentFailure(DebatePreparation.InProgressMessage, DebateErrorCodes.PreparationInProgress);
                }

                if (turn.TurnIndex > orderedArguments.Count)
                {
                    var expectedTurn = DebateTurnOrder.GetNextTurn(orderedArguments.Count)!;
                    return AiArgumentFailure(
                        $"Turn {turn.TurnIndex} is not the next turn. Expected turn {expectedTurn.TurnIndex} ({SideName(expectedTurn.Side)}).",
                        DebateErrorCodes.TurnOutOfOrder);
                }

                var argument = await AddTurnArgumentAsync(session, aiParticipant, turn, orderedArguments.Count, content, isTimed: false, cancellationToken);
                if (argument == null)
                {
                    return AiArgumentFailure($"Round {turn.RoundNumber} is missing for this debate session.", DebateErrorCodes.InvalidRequest);
                }

                bool isSessionCompleted = session.Status == SessionStatus.Completed;
                await transaction.CommitAsync(cancellationToken);

                var round = session.DebateRounds.First(r => r.RoundNumber == turn.RoundNumber);
                var response = await AiArgumentSuccessAsync(userId, sessionId, turn.TurnIndex, argument, round, aiParticipant,
                    alreadyRecorded: false, "AI argument recorded successfully.", cancellationToken);

                var mappedSession = response.Data?.Session;
                if (!isSessionCompleted && (mappedSession?.CurrentTurn?.TurnOrder > turn.RoundNumber || mappedSession?.IsPreparing == true))
                {
                    NotifyRoundStarted(mappedSession);
                }

                // The debate is over: it is graded in the background (own DI scope), the response does not wait for it.
                // GET /evaluation awaits that same evaluation, or starts a new one if it failed.
                if (isSessionCompleted && _aiEvaluatorClient != null)
                {
                    StartBackgroundEvaluation(sessionId);
                }

                return response;
            }
            catch (DbUpdateException)
            {
                await transaction.RollbackAsync(cancellationToken);
                return AiArgumentFailure("A concurrent submission occurred for this turn. Retry the request.", DebateErrorCodes.ConcurrentSubmission);
            }
            // Other exceptions propagate to ExceptionMiddleware (logged, 500, message hidden outside Development);
            // the undisposed transaction is rolled back when it is disposed.
        }

        // Any participant leaving cancels the session for everyone, 2v2 and a host leaving a waiting room included.
        public async Task<ApiResponse<DebateSessionResponse>> KickParticipantAsync(
            int hostUserId,
            int sessionId,
            KickParticipantRequest request,
            CancellationToken cancellationToken = default)
        {
            if (request == null || request.TargetUserId <= 0)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Người tham gia cần kick không hợp lệ.");
            }

            var trimmedReason = request.Reason?.Trim();
            if (string.IsNullOrWhiteSpace(trimmedReason))
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Vui lòng nhập lý do trước khi kick người tham gia.");
            }

            if (trimmedReason.Length > 500)
            {
                trimmedReason = trimmedReason.Substring(0, 500);
            }

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Không tìm thấy phòng tranh biện.");
            }

            if (session.Status != SessionStatus.Waiting)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Chỉ có thể kick người tham gia khi trận đấu chưa bắt đầu.");
            }

            if (session.CreatedBy != hostUserId)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Chỉ chủ phòng mới có quyền kick người tham gia.");
            }

            if (request.TargetUserId == hostUserId)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Chủ phòng không thể tự kick chính mình.");
            }

            var targetParticipant = session.Participants.FirstOrDefault(
                p => p.UserId == request.TargetUserId && p.ParticipantType != ParticipantType.AI);
            if (targetParticipant == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Không tìm thấy người tham gia này trong phòng.");
            }

            var hostParticipant = session.Participants.FirstOrDefault(p => p.UserId == hostUserId);
            var hostFullName = hostParticipant?.User?.FullName ?? "Chủ phòng";
            var targetFullName = targetParticipant.User?.FullName ?? "Người tham gia";

            await _debateRepository.RemoveParticipantAsync(targetParticipant, cancellationToken);
            session.Participants.Remove(targetParticipant);
            session.UpdatedAt = DateTime.UtcNow;
            await _debateRepository.UpdateSessionAsync(session, cancellationToken);

            await _realtimeNotifier.NotifyParticipantKickedAsync(
                sessionId,
                request.TargetUserId,
                targetFullName,
                hostUserId,
                hostFullName,
                trimmedReason,
                cancellationToken);
            NotifyPublicRoomsIfApplicable(sessionId, "kicked");

            var response = MapToSessionResponse(session, hostUserId);
            return ApiResponse<DebateSessionResponse>.SuccessResponse(response, $"Đã mời {targetFullName} ra khỏi phòng.");
        }

        public async Task<ApiResponse<DebateSessionResponse>> LeaveSessionAsync(
            int userId, int sessionId, CancellationToken cancellationToken = default)
        {
            using var transaction = await _debateRepository.BeginTransactionAsync(cancellationToken);

            // Same lock as submitting a turn, so the final turn and a leave cannot both win.
            await _debateRepository.LockSessionForUpdateAsync(sessionId, cancellationToken);

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session not found.", new ApiErrorDetail(DebateErrorCodes.SessionNotFound));
            }

            if (!session.Participants.Any(p => p.UserId == userId))
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("You are not a participant in this debate session.", new ApiErrorDetail(DebateErrorCodes.NotParticipant));
            }

            if (session.Status == SessionStatus.Completed)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session is already completed and cannot be left.", new ApiErrorDetail(DebateErrorCodes.SessionCompleted));
            }

            if (session.Status == SessionStatus.Cancelled)
            {
                return ApiResponse<DebateSessionResponse>.SuccessResponse(MapToSessionResponse(session, userId), "Debate session was already cancelled.");
            }

            bool isCompetitionSession = await _debateRepository.IsSessionInCompetitionAsync(sessionId, cancellationToken);

            // Competition match being played: leaving is a forfeit, the debate is not replayed
            if (session.Status == SessionStatus.InProgress && _competitionTournament != null && isCompetitionSession)
            {
                // The forfeit takes the competition lock in its own transaction
                await transaction.RollbackAsync(cancellationToken);
                _debateRepository.ClearChangeTracker(); // the forfeit reloads the session under its own lock
                return await ForfeitByLeavingAsync(userId, sessionId, cancellationToken);
            }

            // Competition match not started yet: the players are fixed by the bracket, leaving the room changes nothing
            // (an absent side forfeits by the no-show rule)
            if (session.Status == SessionStatus.Waiting && isCompetitionSession)
            {
                await transaction.RollbackAsync(cancellationToken);
                return ApiResponse<DebateSessionResponse>.SuccessResponse(MapToSessionResponse(session, userId),
                    "Bạn đã rời phòng chờ. Hãy quay lại và bấm Sẵn sàng trước hạn check-in.");
            }

            // Check if this session was created from a direct 1v1 P2P Challenge invitation
            DebateChallenge? linkedChallenge = _challengeRepository != null
                ? await _challengeRepository.GetByDebateSessionIdAsync(sessionId, cancellationToken)
                : null;

            // Non-AI, non-competition P2P (1v1 & 2v2) rooms:
            // 1. In Waiting (Lobby): remove the leaving participant; if host leaves and others remain, transfer host
            //    to the earliest-joined currently connected member (fallback: earliest-joined member) and NEVER cancel.
            //    Only if no human participants remain does the waiting room cancel.
            // 2. In InProgress: treat host and non-host identically — mark VoluntaryLeave, pause debate timer,
            //    evaluate abandonment countdown (60s / 30s / 15s), and allow rejoin before deadline.
            bool isAiSession = session.Participants.Any(p => p.ParticipantType == ParticipantType.AI);
            if (!isAiSession && !isCompetitionSession && session.Status == SessionStatus.Waiting)
            {
                int countBeforeLeave = session.Participants.Count;
                var leavingParticipant = session.Participants.FirstOrDefault(p => p.UserId == userId);
                var leavingSide = leavingParticipant?.Side;
                var remainingHumans = session.Participants
                    .Where(p => p.ParticipantType == ParticipantType.USER && p.UserId.HasValue && p.UserId.Value != userId)
                    .ToList();

                if (remainingHumans.Count > 0)
                {
                    if (leavingParticipant != null)
                    {
                        await _debateRepository.RemoveParticipantAsync(leavingParticipant, cancellationToken);
                        session.Participants.Remove(leavingParticipant);
                    }

                    bool hostTransferred = false;
                    int previousHostUserId = session.CreatedBy;
                    DebateParticipant? newHost = null;

                    if (session.CreatedBy == userId)
                    {
                        var onlineIds = _roomPresence?.OnlineUserIds(sessionId) ?? Array.Empty<int>();
                        var onlineSet = new HashSet<int>(onlineIds);
                        newHost = remainingHumans
                            .Where(p => p.UserId.HasValue && onlineSet.Contains(p.UserId.Value))
                            .OrderBy(p => p.JoinedAt)
                            .ThenBy(p => p.ParticipantId)
                            .FirstOrDefault()
                            ?? remainingHumans
                                .OrderBy(p => p.JoinedAt)
                                .ThenBy(p => p.ParticipantId)
                                .First();

                        session.CreatedBy = newHost.UserId!.Value;
                        hostTransferred = true;
                    }

                    session.UpdatedAt = DateTime.UtcNow;
                    await _debateRepository.UpdateSessionAsync(session, cancellationToken);
                    await transaction.CommitAsync(cancellationToken);

                    var leavingUser = (_realtimeNotifier != null || _notifications != null)
                        ? await _userRepository.GetByIdAsync(userId, cancellationToken)
                        : null;
                    var leaverName = leavingUser?.FullName ?? "Thí sinh";

                    if (_realtimeNotifier != null)
                    {
                        _ = _realtimeNotifier.NotifyUserLeftAsync(sessionId, userId, leaverName, CancellationToken.None);
                        if (hostTransferred && newHost != null)
                        {
                            var newHostUser = newHost.User ?? await _userRepository.GetByIdAsync(newHost.UserId!.Value, cancellationToken);
                            var newHostName = newHostUser?.FullName ?? "Thí sinh";
                            _ = _realtimeNotifier.NotifyRoomHostChangedAsync(sessionId, new
                            {
                                DebateSessionId = sessionId,
                                PreviousHostUserId = previousHostUserId,
                                NewHostUserId = newHost.UserId!.Value,
                                NewHostName = newHostName,
                                ServerTimeUtc = DateTime.UtcNow
                            }, CancellationToken.None);
                        }
                        NotifyPublicRoomsIfApplicable(sessionId, hostTransferred ? "host_changed" : "left");
                    }

                    if (_notifications != null)
                    {
                        var leaveMode = IsTwoVsTwoMode(session, countBeforeLeave) ? "2v2" : "1v1";
                        if (leaveMode == "1v1")
                        {
                            var allIds = remainingHumans.Select(p => p.UserId!.Value).Distinct().ToList();
                            await _notifications.NotifyAsync(
                                allIds,
                                Notices.P2pPlayerLeft1v1(sessionId, session.RoomCode, userId, leaverName, leavingUser?.AvatarUrl),
                                CancellationToken.None);
                        }
                        else
                        {
                            var teammateIds = remainingHumans
                                .Where(p => leavingSide.HasValue && p.Side == leavingSide.Value)
                                .Select(p => p.UserId!.Value)
                                .Distinct()
                                .ToList();
                            if (teammateIds.Count > 0)
                            {
                                await _notifications.NotifyAsync(
                                    teammateIds,
                                    Notices.P2pTeammateLeft2v2(sessionId, session.RoomCode, userId, leaverName, leavingUser?.AvatarUrl),
                                    CancellationToken.None);
                            }

                            var opponentIds = remainingHumans
                                .Where(p => !leavingSide.HasValue || p.Side != leavingSide.Value)
                                .Select(p => p.UserId!.Value)
                                .Distinct()
                                .ToList();
                            if (opponentIds.Count > 0)
                            {
                                await _notifications.NotifyAsync(
                                    opponentIds,
                                    Notices.P2pOpponentLeft2v2(sessionId, session.RoomCode, userId, leaverName, leavingUser?.AvatarUrl),
                                    CancellationToken.None);
                            }
                        }
                    }

                    return ApiResponse<DebateSessionResponse>.SuccessResponse(
                        MapToSessionResponse(session, userId),
                        hostTransferred
                            ? "Đã rời phòng chờ. Quyền chủ phòng đã được chuyển cho thành viên còn lại."
                            : "Đã rời khỏi phòng chờ.");
                }
                // No human participants remain in the Waiting lobby -> fall through to cancel the empty room.
            }

            if (!isAiSession && !isCompetitionSession && session.Status == SessionStatus.InProgress)
            {
                var nowUtc = DateTime.UtcNow;
                var leavingParticipant = session.Participants.First(p => p.UserId == userId);

                bool alreadyLeft = leavingParticipant.ConnectionStatus == PlayerConnectionStatus.LeftMatch
                    && leavingParticipant.DisconnectReason == PlayerDisconnectReason.VoluntaryLeave;

                if (!alreadyLeft)
                {
                    leavingParticipant.ConnectionStatus = PlayerConnectionStatus.LeftMatch;
                    leavingParticipant.DisconnectReason = PlayerDisconnectReason.VoluntaryLeave;
                    leavingParticipant.AbsentSinceUtc ??= nowUtc;
                    await _debateRepository.UpdateParticipantAsync(leavingParticipant, cancellationToken);
                }

                var eval = DebateAbandonmentEvaluator.Evaluate(
                    session.Participants,
                    session.AbandonmentType,
                    session.AbandonmentDeadlineUtc,
                    session.AbandonmentTargetSide,
                    nowUtc);

                bool newlyPaused = !session.IsPaused && eval.ShouldPause;
                if (eval.ShouldPause)
                {
                    session.IsPaused = true;
                    session.PausedAtUtc ??= nowUtc;
                }

                session.AbandonmentType = eval.ConditionType;
                session.AbandonmentDeadlineUtc = eval.DeadlineUtc;
                session.AbandonmentTargetSide = eval.TargetForfeitSide;
                session.UpdatedAt = nowUtc;
                await _debateRepository.UpdateSessionAsync(session, cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                var leavingUser = leavingParticipant.User ?? await _userRepository.GetByIdAsync(userId, cancellationToken);
                var leaverName = leavingUser?.FullName ?? "Thí sinh";

                if (!alreadyLeft && _realtimeNotifier != null)
                {
                    var payload = BuildConnectionPayload(
                        session,
                        leavingParticipant,
                        leaverName,
                        leavingUser?.AvatarUrl,
                        nowUtc,
                        $"{leaverName} đã rời trận đấu. Đang chờ người chơi quay lại.");

                    _ = _realtimeNotifier.NotifyPlayerLeftMatchAsync(sessionId, payload, CancellationToken.None);
                    if (newlyPaused)
                    {
                        _ = _realtimeNotifier.NotifyMatchPausedAsync(sessionId, payload, CancellationToken.None);
                    }
                    _ = _realtimeNotifier.NotifyAbandonmentCountdownUpdatedAsync(sessionId, payload, CancellationToken.None);
                }

                return ApiResponse<DebateSessionResponse>.SuccessResponse(
                    MapToSessionResponse(session, userId),
                    "Bạn đã rời trận đấu. Bạn có thể quay lại trước khi hết thời gian chờ.");
            }

            // Determine if any speech turn was submitted (used for post-commit pass/credit refund)
            bool noArgumentsSubmitted = session.DebateRounds.All(r => r.Arguments == null || r.Arguments.Count == 0);

            (long newBalance, long oldBalance, long refundAmt, WalletTransaction refundTx)? refundInfo = null;

            if (noArgumentsSubmitted && _walletRepository != null)
            {
                try
                {
                    var wallet = await _walletRepository.GetByUserIdForUpdateAsync(userId, cancellationToken);
                    if (wallet != null)
                    {
                        var debitTx = await _walletRepository.GetTransactionByReferenceAsync(
                            wallet.WalletId, "Debit", "AiUsage", "DebateSession", sessionId, cancellationToken);
                        var alreadyRefunded = await _walletRepository.GetTransactionByReferenceAsync(
                            wallet.WalletId, "Credit", "Refund", "DebateSession", sessionId, cancellationToken);

                        if (debitTx != null && alreadyRefunded == null && debitTx.Amount > 0)
                        {
                            long refundAmount = debitTx.Amount;
                            long balanceBefore = wallet.Balance;
                            long balanceAfter = balanceBefore + refundAmount;
                            wallet.Balance = balanceAfter;
                            wallet.UpdatedAt = DateTime.UtcNow;
                            await _walletRepository.UpdateWalletAsync(wallet, cancellationToken);

                            var refundTx = new WalletTransaction
                            {
                                WalletId = wallet.WalletId,
                                TransactionType = "Credit",
                                SourceType = "Refund",
                                Amount = refundAmount,
                                BalanceBefore = balanceBefore,
                                BalanceAfter = balanceAfter,
                                ReferenceType = "DebateSession",
                                ReferenceId = sessionId,
                                Description = $"Refund AI Practice debate session #{sessionId} due to cancellation before turn",
                                CreatedAt = DateTime.UtcNow
                            };
                            await _walletRepository.AddTransactionAsync(refundTx, cancellationToken);
                            refundInfo = (balanceAfter, balanceBefore, refundAmount, refundTx);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Non-fatal wallet refund error while cancelling session {SessionId}", sessionId);
                }
            }

            bool wasInProgressBeforeCancel = session.Status == SessionStatus.InProgress;
            session.Status = SessionStatus.Cancelled;
            session.EndTime = DateTime.UtcNow;
            session.UpdatedAt = session.EndTime;
            await _debateRepository.UpdateSessionAsync(session, cancellationToken);
            await _debateRepository.ResetLinkedMatchOnSessionCancelAsync(sessionId, session.EndTime.Value, cancellationToken);

            // Sync linked P2P Challenge invitation atomically in the same transaction
            if (_challengeRepository != null && linkedChallenge != null && linkedChallenge.Status == ChallengeStatus.Accepted)
            {
                linkedChallenge.Status = ChallengeStatus.Cancelled;
                await _challengeRepository.UpdateChallengeAsync(linkedChallenge, cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);

            // Best-effort Debate Pass refund after cancellation is safely committed so a missing/failed entitlement
            // table can never roll back session cancellation.
            if (noArgumentsSubmitted && _entitlementService != null)
            {
                try
                {
                    await _entitlementService.RefundDebatePassAsync(userId, sessionId, cancellationToken);
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Non-fatal entitlement pass refund error after cancelling session {SessionId}", sessionId);
                }

                // Also refund per-participant P2P Debate Passes (1v1 / 2v2) for every human participant charged in this session.
                foreach (var participant in session.Participants.Where(p => p.ParticipantType == ParticipantType.USER && p.UserId.HasValue))
                {
                    try
                    {
                        await _entitlementService.RefundParticipantDebatePassAsync(participant.UserId!.Value, participant.ParticipantId, cancellationToken);
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogWarning(ex, "Non-fatal P2P pass refund error for participant {ParticipantId} in session {SessionId}", participant.ParticipantId, sessionId);
                    }
                }
            }

            if (refundInfo.HasValue && _creditNotifier != null)
            {
                var (newBal, oldBal, refAmt, rTx) = refundInfo.Value;
                _ = _creditNotifier.NotifyCreditBalanceUpdatedAsync(
                    userId, newBal, oldBal, refAmt, rTx.WalletTransactionId, sessionId.ToString(), "REFUND_CANCELLED_SESSION", CancellationToken.None);
                _ = _creditNotifier.NotifyCreditTransactionCreatedAsync(
                    userId,
                    new
                    {
                        transactionId = rTx.WalletTransactionId,
                        walletId = rTx.WalletId,
                        amount = refAmt,
                        type = "Credit",
                        sourceType = "Refund",
                        balanceAfter = newBal,
                        description = rTx.Description,
                        createdAt = rTx.CreatedAt
                    },
                    CancellationToken.None);
            }

            var cancellingUser = await _userRepository.GetByIdAsync(userId, cancellationToken);
            if (_realtimeNotifier != null)
            {
                _ = _realtimeNotifier.NotifyUserLeftAsync(sessionId, userId, cancellingUser?.FullName ?? "Thí sinh", CancellationToken.None);
                _ = _realtimeNotifier.NotifySessionStatusChangedAsync(sessionId, "Cancelled", "A participant left the session.", CancellationToken.None);
                NotifyPublicRoomsIfApplicable(sessionId, "cancelled");
                SessionIsPublicMap.TryRemove(sessionId, out _);
                if (linkedChallenge != null)
                {
                    var challengeDto = DebateChallengeService.BuildChallengeResponse(linkedChallenge);
                    _ = _realtimeNotifier.NotifyChallengeUpdatedAsync(
                        new[] { linkedChallenge.ChallengerUserId, linkedChallenge.ChallengedUserId },
                        challengeDto,
                        "SessionCancelled",
                        CancellationToken.None);
                }
            }
            if (_notifications != null && !isAiSession && !isCompetitionSession)
            {
                var otherMemberIds = session.Participants
                    .Where(p => p.ParticipantType == ParticipantType.USER && p.UserId.HasValue && p.UserId.Value != userId)
                    .Select(p => p.UserId!.Value)
                    .Distinct()
                    .ToList();
                if (otherMemberIds.Count > 0)
                {
                    var cancelMode = IsTwoVsTwoMode(session) ? "2v2" : "1v1";
                    var notice = wasInProgressBeforeCancel
                        ? Notices.P2pPlayerForfeited(sessionId, session.RoomCode, cancelMode, userId, cancellingUser?.FullName, cancellingUser?.AvatarUrl, sessionCancelled: true)
                        : Notices.P2pRoomCancelled(sessionId, session.RoomCode, cancelMode, userId, cancellingUser?.FullName, cancellingUser?.AvatarUrl, hostLeft: session.CreatedBy == userId);
                    await _notifications.NotifyAsync(
                        otherMemberIds,
                        notice,
                        CancellationToken.None);
                }
            }
            await NotifyCompetitionMatchStatusAsync(sessionId);

            var resp = MapToSessionResponse(session, userId);
            if (refundInfo.HasValue)
            {
                resp.CurrentUserBalance = refundInfo.Value.newBalance;
            }
            return ApiResponse<DebateSessionResponse>.SuccessResponse(resp, "Left the debate session. It has been cancelled.");
        }

        private static object BuildConnectionPayload(
            DebateSession session,
            DebateParticipant participant,
            string playerName,
            string? avatarUrl,
            DateTime serverTimeUtc,
            string message)
        {
            return new
            {
                DebateSessionId = session.DebateSessionId,
                UserId = participant.UserId,
                PlayerName = playerName,
                AvatarUrl = avatarUrl,
                TeamSide = participant.Side.ToString(),
                ConnectionStatus = participant.ConnectionStatus.ToString(),
                DisconnectReason = participant.DisconnectReason.ToString(),
                ServerTimeUtc = DateTime.SpecifyKind(serverTimeUtc, DateTimeKind.Utc),
                DeadlineUtc = DebatePreparation.AsUtc(session.AbandonmentDeadlineUtc),
                MatchStatus = session.Status.ToString(),
                AbandonmentType = session.AbandonmentType.ToString(),
                AbandonmentTargetSide = session.AbandonmentTargetSide?.ToString(),
                IsPaused = session.IsPaused,
                PausedAtUtc = DebatePreparation.AsUtc(session.PausedAtUtc),
                Message = message
            };
        }

        public async Task<ApiResponse<DebateSessionResponse>> RejoinSessionAsync(
            int userId, int sessionId, CancellationToken cancellationToken = default)
        {
            using var transaction = await _debateRepository.BeginTransactionAsync(cancellationToken);
            await _debateRepository.LockSessionForUpdateAsync(sessionId, cancellationToken);

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session not found.", new ApiErrorDetail(DebateErrorCodes.SessionNotFound));
            }

            var participant = session.Participants.FirstOrDefault(p => p.UserId == userId);
            if (participant == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("You are not a participant in this debate session.", new ApiErrorDetail(DebateErrorCodes.NotParticipant));
            }

            if (session.Status == SessionStatus.Completed)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Trận đấu đã kết thúc, không thể quay lại.", new ApiErrorDetail(DebateErrorCodes.SessionCompleted));
            }

            if (session.Status == SessionStatus.Cancelled)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Trận đấu đã bị hủy, không thể quay lại.", new ApiErrorDetail(DebateErrorCodes.SessionCancelled));
            }

            var nowUtc = DateTime.UtcNow;
            var (changed, resumed) = await ApplyParticipantReconnectedAsync(session, participant, nowUtc, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            if (changed && _realtimeNotifier != null)
            {
                await BroadcastReconnectedAsync(session, participant, nowUtc, resumed, cancellationToken);
            }

            return ApiResponse<DebateSessionResponse>.SuccessResponse(
                MapToSessionResponse(session, userId),
                "Đã quay lại trận đấu thành công.");
        }

        public async Task HandlePlayerDisconnectedAsync(
            int sessionId, int userId, DateTime? disconnectedAtUtc = null, CancellationToken cancellationToken = default)
        {
            using var transaction = await _debateRepository.BeginTransactionAsync(cancellationToken);
            await _debateRepository.LockSessionForUpdateAsync(sessionId, cancellationToken);

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null || session.Status != SessionStatus.InProgress)
            {
                return;
            }

            bool isAiSession = session.Participants.Any(p => p.ParticipantType == ParticipantType.AI);
            bool isCompetitionSession = await _debateRepository.IsSessionInCompetitionAsync(sessionId, cancellationToken);
            if (isAiSession || isCompetitionSession)
            {
                return;
            }

            var participant = session.Participants.FirstOrDefault(p => p.UserId == userId);
            if (participant == null)
            {
                return;
            }

            // Never downgrade VoluntaryLeave to UnexpectedDisconnect, and never emit duplicate disconnect events.
            if (participant.ConnectionStatus == PlayerConnectionStatus.LeftMatch
                || participant.ConnectionStatus == PlayerConnectionStatus.Disconnected)
            {
                return;
            }

            var nowUtc = disconnectedAtUtc.HasValue
                ? DateTime.SpecifyKind(disconnectedAtUtc.Value, DateTimeKind.Utc)
                : DateTime.UtcNow;

            participant.ConnectionStatus = PlayerConnectionStatus.Disconnected;
            participant.DisconnectReason = PlayerDisconnectReason.UnexpectedDisconnect;
            participant.AbsentSinceUtc ??= nowUtc;
            await _debateRepository.UpdateParticipantAsync(participant, cancellationToken);

            var eval = DebateAbandonmentEvaluator.Evaluate(
                session.Participants,
                session.AbandonmentType,
                session.AbandonmentDeadlineUtc,
                session.AbandonmentTargetSide,
                nowUtc);

            bool newlyPaused = !session.IsPaused && eval.ShouldPause;
            if (eval.ShouldPause)
            {
                session.IsPaused = true;
                session.PausedAtUtc ??= nowUtc;
            }

            session.AbandonmentType = eval.ConditionType;
            session.AbandonmentDeadlineUtc = eval.DeadlineUtc;
            session.AbandonmentTargetSide = eval.TargetForfeitSide;
            session.UpdatedAt = nowUtc;
            await _debateRepository.UpdateSessionAsync(session, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            if (_realtimeNotifier != null)
            {
                var user = participant.User ?? await _userRepository.GetByIdAsync(userId, cancellationToken);
                var playerName = user?.FullName ?? "Thí sinh";
                var payload = BuildConnectionPayload(
                    session,
                    participant,
                    playerName,
                    user?.AvatarUrl,
                    nowUtc,
                    $"{playerName} đã mất kết nối. Đang chờ người chơi kết nối lại.");

                _ = _realtimeNotifier.NotifyPlayerDisconnectedAsync(sessionId, payload, CancellationToken.None);
                if (newlyPaused)
                {
                    _ = _realtimeNotifier.NotifyMatchPausedAsync(sessionId, payload, CancellationToken.None);
                }
                _ = _realtimeNotifier.NotifyAbandonmentCountdownUpdatedAsync(sessionId, payload, CancellationToken.None);
            }
        }

        public async Task HandlePlayerReconnectedAsync(
            int sessionId, int userId, DateTime? reconnectedAtUtc = null, CancellationToken cancellationToken = default)
        {
            using var transaction = await _debateRepository.BeginTransactionAsync(cancellationToken);
            await _debateRepository.LockSessionForUpdateAsync(sessionId, cancellationToken);

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null || session.Status != SessionStatus.InProgress)
            {
                return;
            }

            var participant = session.Participants.FirstOrDefault(p => p.UserId == userId);
            if (participant == null || participant.ConnectionStatus == PlayerConnectionStatus.Connected)
            {
                return;
            }

            var nowUtc = reconnectedAtUtc.HasValue
                ? DateTime.SpecifyKind(reconnectedAtUtc.Value, DateTimeKind.Utc)
                : DateTime.UtcNow;

            var (changed, resumed) = await ApplyParticipantReconnectedAsync(session, participant, nowUtc, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            if (changed && _realtimeNotifier != null)
            {
                await BroadcastReconnectedAsync(session, participant, nowUtc, resumed, cancellationToken);
            }
        }

        private async Task<(bool Changed, bool Resumed)> ApplyParticipantReconnectedAsync(
            DebateSession session,
            DebateParticipant participant,
            DateTime nowUtc,
            CancellationToken cancellationToken)
        {
            bool changed = participant.ConnectionStatus != PlayerConnectionStatus.Connected
                || participant.DisconnectReason != PlayerDisconnectReason.None
                || participant.AbsentSinceUtc != null;

            participant.ConnectionStatus = PlayerConnectionStatus.Connected;
            participant.DisconnectReason = PlayerDisconnectReason.None;
            participant.AbsentSinceUtc = null;
            await _debateRepository.UpdateParticipantAsync(participant, cancellationToken);

            var eval = DebateAbandonmentEvaluator.Evaluate(
                session.Participants,
                session.AbandonmentType,
                session.AbandonmentDeadlineUtc,
                session.AbandonmentTargetSide,
                nowUtc);

            bool resumed = false;
            session.AbandonmentType = eval.ConditionType;
            session.AbandonmentDeadlineUtc = eval.DeadlineUtc;
            session.AbandonmentTargetSide = eval.TargetForfeitSide;

            if (!eval.ShouldPause && session.IsPaused)
            {
                // Shift current round's StartTime forward by exact pause duration so speaking/prep time resumes without reset.
                if (session.PausedAtUtc.HasValue)
                {
                    var pauseElapsed = nowUtc - DateTime.SpecifyKind(session.PausedAtUtc.Value, DateTimeKind.Utc);
                    if (pauseElapsed > TimeSpan.Zero)
                    {
                        var currentRound = DebatePreparation.CurrentRound(session);
                        if (currentRound?.StartTime != null)
                        {
                            currentRound.StartTime = DateTime.SpecifyKind(currentRound.StartTime.Value, DateTimeKind.Utc).Add(pauseElapsed);
                            await _debateRepository.UpdateRoundAsync(currentRound, cancellationToken);
                        }
                    }
                }

                session.IsPaused = false;
                session.PausedAtUtc = null;
                resumed = true;
            }

            session.UpdatedAt = nowUtc;
            await _debateRepository.UpdateSessionAsync(session, cancellationToken);
            return (changed, resumed);
        }

        private async Task BroadcastReconnectedAsync(
            DebateSession session,
            DebateParticipant participant,
            DateTime nowUtc,
            bool resumed,
            CancellationToken cancellationToken)
        {
            if (_realtimeNotifier == null) return;
            var user = participant.User ?? (participant.UserId.HasValue
                ? await _userRepository.GetByIdAsync(participant.UserId.Value, cancellationToken)
                : null);
            var playerName = user?.FullName ?? "Thí sinh";

            var reconnectPayload = BuildConnectionPayload(
                session,
                participant,
                playerName,
                user?.AvatarUrl,
                nowUtc,
                $"{playerName} đã kết nối lại.");

            _ = _realtimeNotifier.NotifyPlayerReconnectedAsync(session.DebateSessionId, reconnectPayload, CancellationToken.None);
            _ = _realtimeNotifier.NotifyAbandonmentCountdownUpdatedAsync(session.DebateSessionId, reconnectPayload, CancellationToken.None);

            if (resumed)
            {
                var resumePayload = BuildConnectionPayload(
                    session,
                    participant,
                    playerName,
                    user?.AvatarUrl,
                    nowUtc,
                    "Tất cả người chơi đã kết nối lại. Trận đấu sẽ tiếp tục ngay bây giờ.");
                _ = _realtimeNotifier.NotifyMatchResumedAsync(session.DebateSessionId, resumePayload, CancellationToken.None);
            }
        }

        public async Task<int> ProcessAllExpiredAbandonmentsAsync(DateTime nowUtc, CancellationToken cancellationToken = default)
        {
            var expiredIds = await _debateRepository.GetExpiredAbandonmentSessionIdsAsync(nowUtc, cancellationToken);
            int processed = 0;
            foreach (var sessionId in expiredIds)
            {
                if (await ProcessExpiredAbandonmentAsync(sessionId, nowUtc, cancellationToken))
                {
                    processed++;
                }
            }
            return processed;
        }

        public async Task<bool> ProcessExpiredAbandonmentAsync(int sessionId, DateTime nowUtc, CancellationToken cancellationToken = default)
        {
            using var transaction = await _debateRepository.BeginTransactionAsync(cancellationToken);
            await _debateRepository.LockSessionForUpdateAsync(sessionId, cancellationToken);

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null || session.Status != SessionStatus.InProgress)
            {
                return false;
            }

            var utcNow = DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc);
            var eval = DebateAbandonmentEvaluator.Evaluate(
                session.Participants,
                session.AbandonmentType,
                session.AbandonmentDeadlineUtc,
                session.AbandonmentTargetSide,
                utcNow);

            // Race condition guard: everyone reconnected right before timeout fired.
            if (eval.ConditionType == AbandonmentConditionType.None)
            {
                if (session.IsPaused || session.AbandonmentDeadlineUtc.HasValue)
                {
                    session.IsPaused = false;
                    session.PausedAtUtc = null;
                    session.AbandonmentType = AbandonmentConditionType.None;
                    session.AbandonmentDeadlineUtc = null;
                    session.AbandonmentTargetSide = null;
                    session.UpdatedAt = utcNow;
                    await _debateRepository.UpdateSessionAsync(session, cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                }
                return false;
            }

            if (!session.AbandonmentDeadlineUtc.HasValue)
            {
                return false;
            }

            var deadlineUtc = DateTime.SpecifyKind(session.AbandonmentDeadlineUtc.Value, DateTimeKind.Utc);
            if (deadlineUtc > utcNow)
            {
                return false;
            }

            // Cancel the match when any abandonment countdown expires (no winner/loser, no AI scoring).
            session.Status = SessionStatus.Cancelled;
            session.CompletionReason = MatchCompletionReason.CancelledDueToAbandonment;
            session.WinnerSide = null;
            session.EndReason = "Trận đấu đã bị hủy do có người chơi rời trận hoặc mất kết nối quá thời gian chờ.";
            session.EndTime = utcNow;
            session.IsPaused = false;
            session.PausedAtUtc = null;
            session.AbandonmentDeadlineUtc = null;
            session.UpdatedAt = utcNow;

            await _debateRepository.UpdateSessionAsync(session, cancellationToken);

            // Sync linked P2P Challenge invitation atomically when abandonment cancels the session
            if (_challengeRepository != null)
            {
                var linkedChallenge = await _challengeRepository.GetByDebateSessionIdAsync(sessionId, cancellationToken);
                if (linkedChallenge != null && linkedChallenge.Status == ChallengeStatus.Accepted)
                {
                    linkedChallenge.Status = ChallengeStatus.Cancelled;
                    await _challengeRepository.UpdateChallengeAsync(linkedChallenge, cancellationToken);
                }
            }

            bool noArgumentsSubmitted = session.DebateRounds.All(r => r.Arguments == null || r.Arguments.Count == 0);

            await transaction.CommitAsync(cancellationToken);

            // Best-effort P2P Debate Pass refund if session was cancelled due to abandonment before any argument was submitted.
            if (noArgumentsSubmitted && _entitlementService != null)
            {
                foreach (var participant in session.Participants.Where(p => p.ParticipantType == ParticipantType.USER && p.UserId.HasValue))
                {
                    try
                    {
                        await _entitlementService.RefundParticipantDebatePassAsync(
                            participant.UserId!.Value, participant.ParticipantId, cancellationToken);
                    }
                    catch (Exception ex)
                    {
                        _logger?.LogWarning(ex, "Non-fatal P2P pass refund error after abandonment cancellation for participant {ParticipantId} in session {SessionId}", participant.ParticipantId, sessionId);
                    }
                }
            }

            if (_realtimeNotifier != null)
            {
                var payload = new
                {
                    DebateSessionId = sessionId,
                    MatchStatus = SessionStatus.Cancelled.ToString(),
                    CompletionReason = MatchCompletionReason.CancelledDueToAbandonment.ToString(),
                    AbandonmentType = eval.ConditionType.ToString(),
                    ServerTimeUtc = utcNow,
                    Reason = session.EndReason
                };
                _ = _realtimeNotifier.NotifyMatchCancelledAsync(sessionId, payload, CancellationToken.None);
                _ = _realtimeNotifier.NotifySessionStatusChangedAsync(sessionId, "Cancelled", session.EndReason, CancellationToken.None);
            }
            await NotifyLinkedChallengeStatusAsync(sessionId, "SessionCancelled");
            return true;
        }

        public const string LeftCompetitionMatchMessage = "Bạn đã rời trận đấu khi đang thi đấu nên bị xử thua.";

        private async Task NotifyLinkedChallengeStatusAsync(int sessionId, string action)
        {
            if (_challengeRepository == null || _realtimeNotifier == null) return;
            try
            {
                var linked = await _challengeRepository.GetByDebateSessionIdAsync(sessionId, CancellationToken.None);
                if (linked == null) return;
                var dto = DebateChallengeService.BuildChallengeResponse(linked);
                await _realtimeNotifier.NotifyChallengeUpdatedAsync(
                    new[] { linked.ChallengerUserId, linked.ChallengedUserId },
                    dto,
                    action,
                    CancellationToken.None);
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Non-fatal error pushing ChallengeUpdated ({Action}) for session {SessionId}", action, sessionId);
            }
        }

        private async Task<ApiResponse<DebateSessionResponse>> ForfeitByLeavingAsync(int userId, int sessionId, CancellationToken cancellationToken)
        {
            var forfeit = await _competitionTournament!.ForfeitLeavingPlayerAsync(sessionId, userId, cancellationToken);
            _debateRepository.ClearChangeTracker();
            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (!forfeit.Success)
            {
                // The last turn ended the debate first: it is judged as usual
                if (session?.Status == SessionStatus.Completed)
                    return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session is already completed and cannot be left.", new ApiErrorDetail(DebateErrorCodes.SessionCompleted));
                return ApiResponse<DebateSessionResponse>.FailureResponse(forfeit.Message, new ApiErrorDetail(DebateErrorCodes.SessionNotInProgress));
            }

            if (_realtimeNotifier != null)
            {
                var leavingUser = await _userRepository.GetByIdAsync(userId, cancellationToken);
                _ = _realtimeNotifier.NotifyUserLeftAsync(sessionId, userId, leavingUser?.FullName ?? "Thí sinh", CancellationToken.None);
                _ = _realtimeNotifier.NotifySessionStatusChangedAsync(sessionId, "Cancelled",
                    $"{leavingUser?.FullName ?? "Một thí sinh"} đã rời trận đấu và bị xử thua.", CancellationToken.None);
            }
            return ApiResponse<DebateSessionResponse>.SuccessResponse(MapToSessionResponse(session!, userId), LeftCompetitionMatchMessage);
        }

        // Tracks explicit 2v2 mic handoff ("Nhường mic cho đồng đội") per (SessionId, RoundNumber, Side) -> mandatory TargetUserId.
        private static readonly ConcurrentDictionary<(int SessionId, int RoundNumber, DebateSide Side), int> TeamTurnHandedOffSpeakers = new();

        // Tracks 2v2 speaker votes during preparation for Round 1 (Opening) and Round 3 (Closing):
        // (SessionId, RoundNumber, Side) -> { VoterUserId: CandidateUserId }.
        private static readonly ConcurrentDictionary<(int SessionId, int RoundNumber, DebateSide Side), ConcurrentDictionary<int, int>> TeamRoundVotes = new();

        // Tracks finalized 2v2 speaker for Round 1 and Round 3: (SessionId, RoundNumber, Side) -> (SpeakerUserId, WasRandom).
        private static readonly ConcurrentDictionary<(int SessionId, int RoundNumber, DebateSide Side), (int UserId, bool WasRandom)> TeamRoundSelectedSpeakers = new();

        public static void SetTeamTurnHandedOffSpeaker(int sessionId, int roundNumber, DebateSide side, int targetUserId)
        {
            TeamTurnHandedOffSpeakers[(sessionId, roundNumber, side)] = targetUserId;
        }

        public static bool TryGetTeamTurnHandedOffSpeaker(int sessionId, int roundNumber, DebateSide side, out int targetUserId)
        {
            return TeamTurnHandedOffSpeakers.TryGetValue((sessionId, roundNumber, side), out targetUserId);
        }

        public static void ClearTeamTurnHandedOffSpeakers(int sessionId)
        {
            foreach (var key in TeamTurnHandedOffSpeakers.Keys.Where(k => k.SessionId == sessionId).ToList())
            {
                TeamTurnHandedOffSpeakers.TryRemove(key, out _);
            }
            foreach (var key in TeamRoundVotes.Keys.Where(k => k.SessionId == sessionId).ToList())
            {
                TeamRoundVotes.TryRemove(key, out _);
            }
            foreach (var key in TeamRoundSelectedSpeakers.Keys.Where(k => k.SessionId == sessionId).ToList())
            {
                TeamRoundSelectedSpeakers.TryRemove(key, out _);
            }
        }

        public static (Dictionary<int, int> Votes, int? SelectedSpeakerUserId, bool WasRandom) RecordRoundSpeakerVote(
            int sessionId, int roundNumber, DebateSide side, int voterUserId, int candidateUserId, int teamSize)
        {
            var votes = TeamRoundVotes.GetOrAdd((sessionId, roundNumber, side), _ => new ConcurrentDictionary<int, int>());

            // Toggle off (unvote) if the voter clicks the same candidate they already selected (or passes <= 0).
            if (candidateUserId <= 0 || (votes.TryGetValue(voterUserId, out var existing) && existing == candidateUserId))
            {
                votes.TryRemove(voterUserId, out _);
            }
            else
            {
                votes[voterUserId] = candidateUserId;
            }

            var snapshot = votes.ToDictionary(kv => kv.Key, kv => kv.Value);

            // If all teammates (e.g. 2/2) voted for the exact same candidate, lock in consensus immediately.
            int requiredConsensus = Math.Max(1, teamSize);
            if (snapshot.Count >= requiredConsensus && snapshot.Values.Distinct().Count() == 1)
            {
                int consensusId = snapshot.Values.First();
                TeamRoundSelectedSpeakers[(sessionId, roundNumber, side)] = (consensusId, false);
                return (snapshot, consensusId, false);
            }

            // If votes diverged or someone unvoted while still in prep, unlock so they can re-align or let the system randomize.
            TeamRoundSelectedSpeakers.TryRemove((sessionId, roundNumber, side), out _);
            return (snapshot, null, false);
        }

        public static (int? UserId, string? SpeakerName) GetFinalizedRoundSpeaker(DebateSession session, int roundNumber, DebateSide side)
        {
            if (!TeamRoundSelectedSpeakers.TryGetValue((session.DebateSessionId, roundNumber, side), out var selected))
            {
                return (null, null);
            }
            var member = session.Participants.FirstOrDefault(p => p.UserId == selected.UserId);
            return (selected.UserId, member?.User?.FullName ?? "Thí sinh");
        }

        public static Dictionary<int, int>? GetRoundVotesSnapshot(int sessionId, int roundNumber, DebateSide side)
        {
            return TeamRoundVotes.TryGetValue((sessionId, roundNumber, side), out var votes)
                ? votes.ToDictionary(kv => kv.Key, kv => kv.Value)
                : null;
        }

        /// <summary>
        /// Finalizes voted speakers for BOTH PRO and CON sides right before Round 1 or Round 3 starts.
        /// If a side reached consensus (or cast 1 unique vote), keeps that speaker;
        /// otherwise randomly selects 1 of the 2 teammates and locks them in as that side's speaker.
        /// </summary>
        public static List<(DebateSide Side, int SpeakerUserId, string SpeakerName, bool WasRandom)> FinalizeRoundSpeakersForAllSides(
            DebateSession session, int roundNumber)
        {
            var results = new List<(DebateSide, int, string, bool)>();
            foreach (var side in new[] { DebateSide.PRO, DebateSide.CON })
            {
                var sideMembers = session.Participants
                    .Where(p => p.Side == side && p.ParticipantType != ParticipantType.AI && p.UserId.HasValue)
                    .OrderBy(p => p.JoinedAt)
                    .ThenBy(p => p.ParticipantId)
                    .ToList();

                if (sideMembers.Count == 0) continue;

                var finalized = TeamRoundSelectedSpeakers.GetOrAdd((session.DebateSessionId, roundNumber, side), _ =>
                {
                    if (TeamRoundVotes.TryGetValue((session.DebateSessionId, roundNumber, side), out var votes) && votes.Count > 0)
                    {
                        var distinctCandidates = votes.Values.Distinct().ToList();
                        if (distinctCandidates.Count == 1 && sideMembers.Any(m => m.UserId == distinctCandidates[0]))
                        {
                            return (distinctCandidates[0], false);
                        }
                    }

                    var randomMember = sideMembers[Random.Shared.Next(sideMembers.Count)];
                    return (randomMember.UserId!.Value, true);
                });

                var member = sideMembers.FirstOrDefault(m => m.UserId == finalized.UserId) ?? sideMembers[0];
                results.Add((side, finalized.UserId, member.User?.FullName ?? "Thí sinh", finalized.WasRandom));
            }
            return results;
        }

        /// <summary>
        /// Resolves the mandatory speaker for a 2v2 turn:
        /// - Round 1 (Opening) & Round 3 (Closing): chosen by team vote during the 1-minute preparation;
        ///   if prep ends without a unanimous/single vote, randomly picks 1 of the 2 teammates and locks that choice.
        /// - Round 2 (Rebuttal): the teammate who did NOT speak in Round 1 is mandatory.
        /// </summary>
        public static (int? UserId, string? SpeakerName, bool IsHandedOff, bool WasRandom) ResolveExpected2v2Speaker(
            DebateSession session, int roundNumber, DebateSide side)
        {
            var sideMembers = session.Participants
                .Where(p => p.Side == side && p.ParticipantType != ParticipantType.AI && p.UserId.HasValue)
                .OrderBy(p => p.JoinedAt)
                .ThenBy(p => p.ParticipantId)
                .ToList();

            if (sideMembers.Count == 0)
            {
                return (null, null, false, false);
            }

            if (roundNumber == 2)
            {
                var round1 = session.DebateRounds.FirstOrDefault(r => r.RoundNumber == 1);
                var round1SpeakerId = round1?.Arguments
                    .OrderBy(a => a.SubmittedAt)
                    .ThenBy(a => a.ArgumentId)
                    .FirstOrDefault(a => a.Participant != null && a.Participant.Side == side)
                    ?.Participant?.UserId;

                if (!round1SpeakerId.HasValue
                    && TeamRoundSelectedSpeakers.TryGetValue((session.DebateSessionId, 1, side), out var r1Selected))
                {
                    round1SpeakerId = r1Selected.UserId;
                }

                if (!round1SpeakerId.HasValue)
                {
                    return (null, null, false, false);
                }

                var other = sideMembers.FirstOrDefault(p => p.UserId != round1SpeakerId.Value) ?? sideMembers[0];
                return (other.UserId, other.User?.FullName ?? "Thí sinh", false, false);
            }

            if (session.Status != SessionStatus.InProgress)
            {
                return (null, null, false, false);
            }

            // Round 1 (Opening) or Round 3 (Closing): use voted consensus if already locked in
            if (TeamRoundSelectedSpeakers.TryGetValue((session.DebateSessionId, roundNumber, side), out var locked))
            {
                var chosen = sideMembers.FirstOrDefault(p => p.UserId == locked.UserId) ?? sideMembers[0];
                return (chosen.UserId, chosen.User?.FullName ?? "Thí sinh", false, locked.WasRandom);
            }

            // While still inside the opening preparation before this round starts (no speech yet in this round), keep voting open
            var roundObj = session.DebateRounds.FirstOrDefault(r => r.RoundNumber == roundNumber);
            bool isOpeningPrep = (roundObj == null || roundObj.Arguments.Count == 0) && DebatePreparation.IsPreparing(session, DateTime.UtcNow);
            if (isOpeningPrep)
            {
                return (null, null, false, false);
            }

            // Preparation ended: finalize speaker (1 vote -> use it; 0 votes or 1-1 tie -> random 1 of 2)
            var finalized = TeamRoundSelectedSpeakers.GetOrAdd((session.DebateSessionId, roundNumber, side), _ =>
            {
                if (TeamRoundVotes.TryGetValue((session.DebateSessionId, roundNumber, side), out var votes) && votes.Count > 0)
                {
                    var distinctCandidates = votes.Values.Distinct().ToList();
                    if (distinctCandidates.Count == 1 && sideMembers.Any(m => m.UserId == distinctCandidates[0]))
                    {
                        return (distinctCandidates[0], false);
                    }
                }

                var randomMember = sideMembers[Random.Shared.Next(sideMembers.Count)];
                return (randomMember.UserId!.Value, true);
            });

            var finalMember = sideMembers.FirstOrDefault(p => p.UserId == finalized.UserId) ?? sideMembers[0];
            return (finalMember.UserId, finalMember.User?.FullName ?? "Thí sinh", false, finalized.WasRandom);
        }

        private static DebateSide Get2v2StartingSide(int roundNumber)
            => roundNumber == 3 ? DebateSide.CON : DebateSide.PRO;

        private async Task<ApiResponse<DebateSessionResponse>> SubmitTeamArgumentAsync(
            int userId, int sessionId, DebateSession session, DebateParticipant participant, SubmitArgumentRequest request,
            IDbContextTransaction transaction, CancellationToken cancellationToken)
        {
            // 2v2 uses 3 rounds x 2 turns per round (Opening & Rebuttal: PRO -> CON; Closing: CON -> PRO) = 6 turns total.
            const int argsPerRound = 2;

            var currentRound = session.DebateRounds
                .OrderBy(r => r.RoundNumber)
                .FirstOrDefault(r => r.Arguments.Count < argsPerRound);

            if (currentRound == null)
            {
                session.Status = SessionStatus.Completed;
                if (session.CompletionReason == MatchCompletionReason.None)
                    session.CompletionReason = MatchCompletionReason.NormalCompletion;
                session.EndTime = DateTime.UtcNow;
                ClearTeamTurnHandedOffSpeakers(sessionId);
                await _debateRepository.UpdateSessionAsync(session, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return ApiResponse<DebateSessionResponse>.FailureResponse("All rounds in this debate session have already been completed.");
            }

            var expectedTurnSide = Get2v2StartingSide(currentRound.RoundNumber);
            if (currentRound.Arguments.Any())
            {
                var lastSubmittedSide = currentRound.Arguments.Last().Participant.Side;
                expectedTurnSide = lastSubmittedSide == DebateSide.PRO ? DebateSide.CON : DebateSide.PRO;
            }

            if (participant.Side != expectedTurnSide)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse($"It is not your turn to submit an argument. Current turn belongs to {expectedTurnSide}.");
            }

            if (currentRound.Arguments.Any(a => a.Participant != null && a.Participant.Side == participant.Side))
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Phe của bạn đã hoàn thành lượt phát biểu trong vòng này.");
            }

            var (expectedSpeakerUserId, expectedSpeakerName, _, _) = ResolveExpected2v2Speaker(session, currentRound.RoundNumber, expectedTurnSide);
            if (expectedSpeakerUserId.HasValue && participant.UserId != expectedSpeakerUserId.Value)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse(
                    $"Lượt phát biểu này thuộc về đồng đội {expectedSpeakerName ?? "của bạn"}.",
                    new ApiErrorDetail(DebateErrorCodes.NotYourTurn));
            }

            string trimmedContent = string.IsNullOrWhiteSpace(request.Content)
                ? "(Thí sinh không đưa ra phát biểu - Hết thời gian)"
                : request.Content.Trim();
            int wordCount = trimmedContent.Split(new[] { ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries).Length;

            int durationSeconds = request.DurationSeconds is > 0 ? request.DurationSeconds.Value : 30;
            if (!request.DurationSeconds.HasValue && currentRound.StartTime.HasValue)
            {
                durationSeconds = (int)Math.Max(1, (DateTime.UtcNow - currentRound.StartTime.Value).TotalSeconds);
            }

            var argument = new Argument
            {
                RoundId = currentRound.RoundId,
                ParticipantId = participant.ParticipantId,
                Content = trimmedContent,
                WordCount = wordCount,
                DurationSeconds = durationSeconds,
                DeliveryAnalyticsJson = SerializeDeliveryAnalytics(request.DeliveryAnalytics),
                SubmittedAt = DateTime.UtcNow
            };

            await _debateRepository.AddArgumentAsync(argument, cancellationToken);
            if (request.DeliveryAnalytics != null && argument.ArgumentId > 0)
            {
                _argumentDeliveryAnalytics[argument.ArgumentId] = request.DeliveryAnalytics;
            }

            // Ensure argument is counted even if navigation fixup is not active (e.g. In-Memory / mock)
            if (!currentRound.Arguments.Contains(argument))
            {
                currentRound.Arguments.Add(argument);
            }

            TeamTurnHandedOffSpeakers.TryRemove((sessionId, currentRound.RoundNumber, participant.Side), out _);

            if (currentRound.Arguments.Count < argsPerRound)
            {
                // The next speaker of this round (the other side) gets their own preparation minute
                var nextSide = participant.Side == DebateSide.PRO ? DebateSide.CON : DebateSide.PRO;
                if (!IsAiSide(session, nextSide))
                {
                    currentRound.StartTime = DebatePreparation.RoundStart(session, DateTime.UtcNow);
                    await _debateRepository.UpdateRoundAsync(currentRound, cancellationToken);
                }
            }
            else
            {
                currentRound.EndTime = DateTime.UtcNow;
                await _debateRepository.UpdateRoundAsync(currentRound, cancellationToken);

                var nextRound = session.DebateRounds.FirstOrDefault(r => r.RoundNumber == currentRound.RoundNumber + 1);
                if (nextRound != null)
                {
                    // the next round opens with its preparation minute
                    nextRound.StartTime = DebatePreparation.RoundStart(session, DateTime.UtcNow);
                    await _debateRepository.UpdateRoundAsync(nextRound, cancellationToken);
                }
                else
                {
                    var completedAt = DateTime.UtcNow;
                    session.Status = SessionStatus.Completed;
                    if (session.CompletionReason == MatchCompletionReason.None)
                        session.CompletionReason = MatchCompletionReason.NormalCompletion;
                    session.EndTime = completedAt;
                    ClearTeamTurnHandedOffSpeakers(sessionId);
                    await _debateRepository.UpdateLinkedMatchStatusOnSessionCompleteAsync(sessionId, completedAt, cancellationToken);
                    await _debateRepository.UpdateSessionAsync(session, cancellationToken);
                }
            }

            bool isSessionCompleted = session.Status == SessionStatus.Completed;
            await transaction.CommitAsync(cancellationToken);

            var updatedSession = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            var mappedResponse = MapToSessionResponse(updatedSession!, userId);

            // The debate is over: it is graded in the background (own DI scope), the response does not wait for it.
            // GET /evaluation awaits that same evaluation, or starts a new one if it failed.
            if (isSessionCompleted && _aiEvaluatorClient != null)
            {
                StartBackgroundEvaluation(sessionId);
            }

            if (_realtimeNotifier != null)
            {
                var lastArgDto = new
                {
                    ArgumentId = argument.ArgumentId,
                    RoundNumber = currentRound.RoundNumber,
                    Side = participant.Side.ToString(),
                    UserId = participant.UserId,
                    SpeakerName = participant.ParticipantType == ParticipantType.AI ? "AI Opponent" : (participant.User?.FullName ?? "Thí sinh"),
                    IsAI = participant.ParticipantType == ParticipantType.AI,
                    Content = argument.Content,
                    WordCount = argument.WordCount,
                    DurationSeconds = argument.DurationSeconds,
                    SubmittedAt = argument.SubmittedAt
                };
                _ = _realtimeNotifier.NotifyArgumentSubmittedAsync(sessionId, lastArgDto, mappedResponse.CurrentTurn, CancellationToken.None);
                if (isSessionCompleted)
                {
                    _ = _realtimeNotifier.NotifySessionStatusChangedAsync(sessionId, "Completed", "All rounds completed", CancellationToken.None);
                    await NotifyCompetitionMatchStatusAsync(sessionId);
                    await NotifyLinkedChallengeStatusAsync(sessionId, "SessionCompleted");
                }
            }

            if (!isSessionCompleted && (mappedResponse.CurrentTurn?.TurnOrder > currentRound.RoundNumber || mappedResponse.IsPreparing))
            {
                NotifyRoundStarted(mappedResponse);
            }

            mappedResponse.LastSubmittedArgumentId = argument.ArgumentId;

            return ApiResponse<DebateSessionResponse>.SuccessResponse(mappedResponse, "Argument submitted successfully.");
        }

        public async Task<ApiResponse<DebateSessionResponse>> Create2v2SessionAsync(
            int userId, Create2v2SessionRequest request, CancellationToken cancellationToken = default)
        {
            var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
            if (user == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("User not found.");
            }

            if (await RequireDebatePassAsync(userId, cancellationToken) is { } noPass2v2)
            {
                return noPass2v2;
            }

            var (topic, topicError) = await ResolveTopicAsync(request.TopicId, request.Title, request.Topic, request.Category, userId, cancellationToken);
            if (topic == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse(topicError!);
            }

            var formatName = "2 vs 2";
            var format = await _debateRepository.GetOrCreateFormatAsync(
                formatName, maxParticipants: 4, totalRounds: 3, roundDurationSeconds: request.TurnTimeLimitSeconds, cancellationToken);

            int timeLimit = request.TurnTimeLimitSeconds;
            if (timeLimit < 30 || timeLimit > 360)
            {
                timeLimit = 180;
            }

            var isAi = request.IsAI;

            var roomCode = isAi ? null : await GenerateUniqueRoomCodeAsync(cancellationToken);

            var session = new DebateSession
            {
                RoomCode = roomCode,
                TopicId = topic.TopicId,
                FormatId = format.FormatId,
                CreatedBy = userId,
                TurnTimeLimitSeconds = timeLimit,
                RoundDurationSeconds = timeLimit > 0 ? timeLimit : null,
                Status = SessionStatus.Waiting,
                StartTime = null,
                CreatedAt = DateTime.UtcNow
            };

            session.Participants.Add(new DebateParticipant
            {
                UserId = userId,
                ParticipantType = ParticipantType.USER,
                Side = request.UserSide,
                JoinedAt = DateTime.UtcNow
            });

            if (isAi)
            {
                var opponentSide = request.UserSide == DebateSide.PRO ? DebateSide.CON : DebateSide.PRO;

                session.Participants.Add(new DebateParticipant
                {
                    UserId = null,
                    ParticipantType = ParticipantType.AI,
                    Side = opponentSide,
                    JoinedAt = DateTime.UtcNow
                });

                session.Participants.Add(new DebateParticipant
                {
                    UserId = null,
                    ParticipantType = ParticipantType.AI,
                    Side = opponentSide,
                    JoinedAt = DateTime.UtcNow
                });
            }

            CreateStandardRounds(session);

            await _debateRepository.AddSessionAsync(session, cancellationToken);
            SessionRoundDurationSeconds[session.DebateSessionId] = timeLimit;
            SessionIsPublicMap[session.DebateSessionId] = !isAi && request.IsPublic;
            NotifyPublicRoomsIfApplicable(session.DebateSessionId, "created");

            var fullSession = await _debateRepository.GetSessionWithDetailsAsync(session.DebateSessionId, cancellationToken);
            var message = isAi ? "2v2 AI debate session created. Waiting for human teammate to join or start." : "2v2 P2P debate session created. Waiting for other participants to join.";
            return ApiResponse<DebateSessionResponse>.SuccessResponse(MapToSessionResponse(fullSession!, userId), message);
        }

        public async Task<ApiResponse<DebateSessionResponse>> Join2v2SessionAsync(
            int userId, int sessionId, Join2v2SessionRequest request, CancellationToken cancellationToken = default)
        {
            var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
            if (user == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("User not found.");
            }

            // Same lock as leaving: saving a session loaded before a leave would overwrite Cancelled with Waiting.
            using var transaction = await _debateRepository.BeginTransactionAsync(cancellationToken);
            await _debateRepository.LockSessionForUpdateAsync(sessionId, cancellationToken);

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session not found.");
            }

            var isCompetition = await _debateRepository.IsSessionInCompetitionAsync(sessionId, cancellationToken);
            if (isCompetition)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Phiên tranh biện này thuộc giải đấu. Người tham gia đã được chỉ định tự động.");
            }

            if (session.Status != SessionStatus.Waiting)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse($"Debate session is not open for joining (Status: {session.Status}).");
            }

            int maxParticipants = 4;
            if (session.Format != null && session.Format.MaxParticipants > 0 && !session.Format.FormatName.Contains("Solo"))
            {
                maxParticipants = Math.Max(4, session.Format.MaxParticipants);
            }

            if (session.Participants.Count >= maxParticipants)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session is already full.");
            }

            if (session.Participants.Any(p => p.UserId == userId))
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("User is already a participant in this session.");
            }

            if (await RequireDebatePassAsync(userId, cancellationToken) is { } join2v2NoPass)
            {
                await transaction.RollbackAsync(cancellationToken);
                return join2v2NoPass;
            }

            var proCount = session.Participants.Count(p => p.Side == DebateSide.PRO);
            var conCount = session.Participants.Count(p => p.Side == DebateSide.CON);

            DebateSide assignedSide;
            if (request.PreferredSide.HasValue)
            {
                if (request.PreferredSide.Value == DebateSide.PRO && proCount < 2)
                    assignedSide = DebateSide.PRO;
                else if (request.PreferredSide.Value == DebateSide.CON && conCount < 2)
                    assignedSide = DebateSide.CON;
                else
                    assignedSide = proCount <= conCount ? DebateSide.PRO : DebateSide.CON;
            }
            else
            {
                assignedSide = proCount <= conCount ? DebateSide.PRO : DebateSide.CON;
            }

            var newParticipant = new DebateParticipant
            {
                DebateSessionId = sessionId,
                UserId = userId,
                ParticipantType = ParticipantType.USER,
                Side = assignedSide,
                JoinedAt = DateTime.UtcNow
            };

            await _debateRepository.AddParticipantAsync(newParticipant, cancellationToken);

            // Session remains in Waiting status until the room creator starts it.
            await _debateRepository.UpdateSessionAsync(session, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            var updatedSession = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (_realtimeNotifier != null)
            {
                _ = _realtimeNotifier.NotifyUserJoinedAsync(sessionId, userId, user.FullName, assignedSide.ToString(), CancellationToken.None);
                NotifyPublicRoomsIfApplicable(sessionId, "joined");
            }
            if (_notifications != null && updatedSession != null)
            {
                var existingMemberIds = updatedSession.Participants
                    .Where(p => p.ParticipantType == ParticipantType.USER && p.UserId.HasValue && p.UserId.Value != userId)
                    .Select(p => p.UserId!.Value)
                    .Distinct()
                    .ToList();
                if (existingMemberIds.Count > 0)
                {
                    await _notifications.NotifyAsync(
                        existingMemberIds,
                        Notices.P2pRoomJoined(sessionId, updatedSession.RoomCode, "2v2", userId, user.FullName, user.AvatarUrl),
                        CancellationToken.None);
                }
                if (updatedSession.Participants.Count >= 4)
                {
                    var allMemberIds = updatedSession.Participants
                        .Where(p => p.ParticipantType == ParticipantType.USER && p.UserId.HasValue)
                        .Select(p => p.UserId!.Value)
                        .Distinct()
                        .ToList();
                    await _notifications.NotifyAsync(
                        allMemberIds,
                        Notices.P2pRoomReady(sessionId, updatedSession.RoomCode, "2v2"),
                        CancellationToken.None);
                }
            }
            return ApiResponse<DebateSessionResponse>.SuccessResponse(MapToSessionResponse(updatedSession!, userId), "Joined 2v2 debate session successfully.");
        }

        public async Task<ApiResponse<DebateTranscriptResponse>> GetTranscriptAsync(int userId, int sessionId, CancellationToken cancellationToken = default)
        {
            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<DebateTranscriptResponse>.FailureResponse("Debate session not found.");
            }
            if (!await _debateRepository.CanWatchSessionAsync(sessionId, userId, cancellationToken))
            {
                return ApiResponse<DebateTranscriptResponse>.FailureResponse("Bạn không có quyền xem trận đấu này.", new ApiErrorDetail(DebateErrorCodes.NotParticipant));
            }

            bool topicHidden = (await _debateRepository.GetCompetitionTopicViewAsync(sessionId, userId, cancellationToken))?.TopicHidden == true;
            var transcript = new DebateTranscriptResponse
            {
                SessionId = session.DebateSessionId,
                Title = topicHidden ? "Trận đấu giải" : session.Topic?.Title ?? "Debate Session",
                Topic = topicHidden ? string.Empty : session.Topic?.Description ?? session.Topic?.Title ?? string.Empty,
                Status = session.Status,
                Arguments = session.DebateRounds
                    .SelectMany(r => r.Arguments.Select(a => new ArgumentDetailDto
                    {
                        ArgumentId = a.ArgumentId,
                        TurnOrder = r.RoundNumber,
                        Stage = MapRoundTypeToStage(r.RoundType),
                        Side = a.Participant.Side,
                        UserId = a.Participant.UserId,
                        SpeakerName = a.Participant.ParticipantType == ParticipantType.AI ? "AI Opponent" : (a.Participant.User?.FullName ?? "Unknown User"),
                        IsAI = a.Participant.ParticipantType == ParticipantType.AI,
                        Content = a.Content,
                        WordCount = a.WordCount,
                        DurationSeconds = a.DurationSeconds,
                        DeliveryAnalytics = DeserializeDeliveryAnalytics(a.DeliveryAnalyticsJson)
                            ?? (_argumentDeliveryAnalytics.TryGetValue(a.ArgumentId, out var da) ? da : null),
                        SubmittedAt = a.SubmittedAt
                    }))
                    .OrderBy(a => a.TurnOrder)
                    .ThenBy(a => a.SubmittedAt)
                    .ToList()
            };

            return ApiResponse<DebateTranscriptResponse>.SuccessResponse(transcript, "Transcript retrieved successfully.");
        }

        public async Task<ApiResponse<List<PublicDebateRoomDto>>> GetPublicRoomsAsync(
            string? mode = null,
            CancellationToken cancellationToken = default)
        {
            var waitingSessions = await _debateRepository.GetWaitingP2pSessionsAsync(cancellationToken);
            var normalizedMode = mode?.Trim().ToLowerInvariant();

            var rooms = new List<PublicDebateRoomDto>();
            foreach (var session in waitingSessions)
            {
                if (!SessionIsPublicMap.TryGetValue(session.DebateSessionId, out var isPublic) || !isPublic)
                {
                    continue;
                }

                if (session.Participants.Any(p => p.ParticipantType == ParticipantType.AI))
                {
                    continue;
                }

                int maxParticipants = GetMaxArgsPerRound(session);
                bool isTeamDebate = maxParticipants > 2;
                string roomMode = isTeamDebate ? "2v2" : "1v1";

                if (!string.IsNullOrEmpty(normalizedMode) && normalizedMode != "all" && normalizedMode != roomMode)
                {
                    continue;
                }

                int proCount = session.Participants.Count(p => p.Side == DebateSide.PRO);
                int conCount = session.Participants.Count(p => p.Side == DebateSide.CON);
                int roundDurationSeconds = RoundDurationOf(session);
                int perTurnSeconds = Math.Max(15, roundDurationSeconds / 2);

                var hostParticipant = session.Participants.FirstOrDefault(p => p.UserId == session.CreatedBy);
                var hostName = hostParticipant?.User?.FullName
                    ?? session.CreatedByUser?.FullName
                    ?? "Chủ phòng";

                rooms.Add(new PublicDebateRoomDto
                {
                    SessionId = session.DebateSessionId,
                    RoomCode = session.RoomCode,
                    Title = session.Topic?.Title ?? $"Phòng tranh biện #{session.DebateSessionId}",
                    Topic = session.Topic?.Description ?? session.Topic?.Title ?? string.Empty,
                    Category = session.Topic?.Category,
                    Difficulty = session.Difficulty ?? session.Topic?.Difficulty,
                    Mode = roomMode,
                    IsTeamDebate = isTeamDebate,
                    IsPublic = true,
                    MaxParticipants = maxParticipants,
                    ParticipantCount = session.Participants.Count,
                    ProCount = proCount,
                    ConCount = conCount,
                    SeatsPerSide = Math.Max(1, maxParticipants / 2),
                    RoundDurationSeconds = roundDurationSeconds,
                    TurnTimeLimitSeconds = perTurnSeconds,
                    Status = session.Status.ToString(),
                    HostUserId = session.CreatedBy,
                    HostName = hostName,
                    HostUserCode = hostParticipant?.User?.UserCode ?? session.CreatedByUser?.UserCode,
                    CreatedAt = session.CreatedAt
                });
            }

            return ApiResponse<List<PublicDebateRoomDto>>.SuccessResponse(rooms);
        }

        public async Task<ApiResponse<List<DebateHistoryItemDto>>> GetUserHistoryAsync(int userId, CancellationToken cancellationToken = default)
        {
            var sessions = await _debateRepository.GetUserSessionsAsync(userId, cancellationToken);
            // A competition match whose topic is not revealed yet
            var hiddenTopics = await _debateRepository.GetHiddenTopicSessionIdsAsync(
                sessions.Where(x => x.Status == SessionStatus.Waiting).Select(x => x.DebateSessionId).ToList(), userId, cancellationToken);
            var competitionSessionIds = await _debateRepository.GetCompetitionSessionIdsAsync(
                sessions.Select(x => x.DebateSessionId).ToList(), cancellationToken);

            var now = DateTime.UtcNow;
            var history = sessions.Select(s =>
            {
                var myParticipant = s.Participants.FirstOrDefault(p => p.UserId == userId);
                var mySide = myParticipant?.Side ?? DebateSide.PRO;
                var mySideNorm = (mySide == DebateSide.PRO || mySide == DebateSide.Affirmative) ? "PRO" : "CON";
                var maxParticipants = GetMaxArgsPerRound(s);
                bool topicHidden = hiddenTopics.Contains(s.DebateSessionId);
                bool isCompetition = competitionSessionIds.Contains(s.DebateSessionId);

                var humanParticipants = s.Participants
                    .Where(p => p.ParticipantType == ParticipantType.USER && p.UserId.HasValue)
                    .OrderBy(p => p.JoinedAt)
                    .GroupBy(p => p.UserId!.Value)
                    .Select(g => g.First())
                    .Select(p =>
                    {
                        var teamSide = (p.Side == DebateSide.PRO || p.Side == DebateSide.Affirmative) ? "PRO" : "CON";
                        var displayName = !string.IsNullOrWhiteSpace(p.User?.FullName)
                            ? p.User!.FullName
                            : (!string.IsNullOrWhiteSpace(p.User?.Email) ? p.User!.Email : $"Người dùng #{p.UserId}");
                        return new DebateHistoryParticipantDto
                        {
                            UserId = p.UserId!.Value,
                            DisplayName = displayName,
                            AvatarUrl = p.User?.AvatarUrl,
                            UserCode = p.User?.UserCode,
                            TeamSide = teamSide,
                            IsCurrentUser = p.UserId!.Value == userId
                        };
                    })
                    .ToList();

                var proTeam = humanParticipants.Where(p => p.TeamSide == "PRO").Take(2).ToList();
                var conTeam = humanParticipants.Where(p => p.TeamSide == "CON").Take(2).ToList();
                var teammates = humanParticipants
                    .Where(p => !p.IsCurrentUser && p.TeamSide == mySideNorm)
                    .Take(maxParticipants > 2 ? 1 : 0)
                    .ToList();
                var opponents = humanParticipants
                    .Where(p => !p.IsCurrentUser && p.TeamSide != mySideNorm)
                    .Take(maxParticipants > 2 ? 2 : 1)
                    .ToList();

                var opponentUserCode = opponents.Count == 1 ? opponents[0].UserCode : null;
                var debateType = InferDebateType(s);

                var latestJudgement = s.AIJudgements?
                    .OrderByDescending(j => j.CreatedAt)
                    .FirstOrDefault();
                var argCount = s.DebateRounds?.Sum(r => r.Arguments?.Count ?? 0) ?? 0;

                string? cancelReason = null;
                if (s.Status == SessionStatus.Cancelled)
                {
                    cancelReason = argCount > 0
                        ? "Trận đấu bị dừng giữa chừng do có thành viên rời phòng."
                        : "Phòng đã bị hủy trước khi bắt đầu tranh biện.";
                }

                return new DebateHistoryItemDto
                {
                    SessionId = s.DebateSessionId,
                    RoomCode = s.RoomCode,
                    TopicId = s.TopicId,
                    Title = topicHidden ? "Trận đấu giải" : s.Topic?.Title ?? "Debate Session",
                    Topic = topicHidden ? string.Empty : s.Topic?.Description ?? s.Topic?.Title ?? string.Empty,
                    FormatId = s.FormatId,
                    FormatName = s.Format?.FormatName,
                    DebateType = debateType,
                    Status = s.Status,
                    UserSide = mySide,
                    MaxParticipants = maxParticipants,
                    ParticipantCount = s.Participants.Count,
                    IsTeamDebate = maxParticipants > 2,
                    IsCompetition = isCompetition,
                    RoundDurationSeconds = s.RoundDurationSeconds,
                    TeammateNames = teammates.Select(t => t.DisplayName).ToList(),
                    OpponentNames = opponents.Select(o => o.DisplayName).ToList(),
                    OpponentUserCode = opponentUserCode,
                    Teammates = teammates,
                    Opponents = opponents,
                    ProTeam = proTeam,
                    ConTeam = conTeam,
                    WinnerSide = latestJudgement?.SuggestedWinnerSide,
                    ProScore = latestJudgement?.OverallScorePro,
                    ConScore = latestJudgement?.OverallScoreCon,
                    AiSummary = latestJudgement?.Summary ?? latestJudgement?.OverallFeedback,
                    CancelReason = cancelReason,
                    CreatedAt = s.CreatedAt,
                    StartedAt = s.StartTime,
                    EndedAt = s.EndTime,
                    Difficulty = topicHidden ? null : s.Topic?.Difficulty,
                    SessionDifficulty = debateType == DebateType.AiPractice ? s.Difficulty : null,
                    IsPreparing = s.Status == SessionStatus.InProgress && DebatePreparation.IsPreparing(s, now),
                    HasEvaluation = latestJudgement != null,
                    ArgumentCount = argCount
                };
            }).ToList();

            return ApiResponse<List<DebateHistoryItemDto>>.SuccessResponse(history, "User debate history retrieved successfully.");
        }

        #region Helper Methods

        private void CreateStandardRounds(DebateSession session)
        {
            var roundTypes = new[] { RoundType.OPENING, RoundType.REBUTTAL, RoundType.CLOSING };
            for (int i = 0; i < roundTypes.Length; i++)
            {
                int roundNumber = i + 1;
                session.DebateRounds.Add(new DebateRound
                {
                    RoundNumber = roundNumber,
                    RoundType = roundTypes[i],
                    CreatedAt = DateTime.UtcNow,
                    StartTime = roundNumber == 1 && session.Status == SessionStatus.InProgress
                        ? DebatePreparation.RoundStart(DateTime.UtcNow)
                        : null
                });
            }
        }

        private DebateStage MapRoundTypeToStage(RoundType roundType)
        {
            return roundType switch
            {
                RoundType.OPENING => DebateStage.Opening,
                RoundType.REBUTTAL => DebateStage.Rebuttal,
                RoundType.CLOSING => DebateStage.Closing,
                _ => DebateStage.Opening
            };
        }

        private static int GetMaxArgsPerRound(DebateSession session)
        {
            return session.Format?.MaxParticipants > 0 ? session.Format.MaxParticipants : 2;
        }

        private static bool IsTwoVsTwoMode(DebateSession session, int? participantCountOverride = null)
        {
            if (session.Format?.MaxParticipants > 2) return true;
            int count = participantCountOverride ?? session.Participants?.Count ?? 0;
            if (count > 2) return true;
            if (!string.IsNullOrWhiteSpace(session.Topic?.Title) && session.Topic.Title.Contains("[2v2]", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // 1v1 sessions (User vs AI, P2P 1v1, Direct1v1) follow DebateTurnOrder; 2v2 does not.
        private static bool IsOneVsOne(DebateSession session)
        {
            return GetMaxArgsPerRound(session) == 2 && session.Participants.Count <= 2;
        }

        // DebateSession has no column for its type, so it is derived. 2v2 has no enum value and reports P2pMatch,
        // even with AI participants. Direct1v1 is not distinguished yet and also reports P2pMatch.
        private DebateType InferDebateType(DebateSession session)
        {
            if (_debateRepository.IsSessionInCompetition(session.DebateSessionId))
            {
                return DebateType.Competition;
            }

            return IsOneVsOne(session) && session.Participants.Any(p => p.ParticipantType == ParticipantType.AI)
                ? DebateType.AiPractice
                : DebateType.P2pMatch;
        }

        private static int CountArguments(DebateSession session)
        {
            return session.DebateRounds.Sum(r => r.Arguments.Count);
        }

        private static List<Argument> GetOrderedArguments(DebateSession session)
        {
            return session.DebateRounds
                .OrderBy(r => r.RoundNumber)
                .SelectMany(r => r.Arguments.OrderBy(a => a.SubmittedAt).ThenBy(a => a.ArgumentId))
                .ToList();
        }

        /// <summary>Only the AI speaks for this side (AI practice): its turns need no preparation minute.</summary>
        private static bool IsAiSide(DebateSession session, DebateSide side)
        {
            bool isPro = side == DebateSide.PRO || side == DebateSide.Affirmative;
            var speakers = session.Participants.Where(p => isPro
                ? p.Side == DebateSide.PRO || p.Side == DebateSide.Affirmative
                : p.Side == DebateSide.CON || p.Side == DebateSide.Negative).ToList();
            return speakers.Count > 0 && speakers.All(p => p.ParticipantType == ParticipantType.AI);
        }

        // DebateSide has duplicate values (PRO/Affirmative, CON/Negative), so ToString() is ambiguous.
        private static string SideName(DebateSide side)
        {
            return side == DebateSide.CON ? "CON" : "PRO";
        }

        /// <summary>
        /// Saves the argument for <paramref name="turn"/> and advances round/session state.
        /// <paramref name="submittedCount"/> is the argument count before this insert; it is used instead of
        /// round.Arguments.Count because EF fixup may already have added the new argument to that collection.
        /// Returns null if the round for this turn does not exist.
        /// </summary>
        private async Task<Argument?> AddTurnArgumentAsync(
            DebateSession session, DebateParticipant participant, DebateTurnSlot turn, int submittedCount,
            string content, bool isTimed, CancellationToken cancellationToken,
            int? explicitDurationSeconds = null, DeliveryAnalyticsDto? deliveryAnalytics = null)
        {
            var round = session.DebateRounds.FirstOrDefault(r => r.RoundNumber == turn.RoundNumber);
            if (round == null)
            {
                return null;
            }

            int wordCount = content.Split(new[] { ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries).Length;

            int? durationSeconds = explicitDurationSeconds is > 0 ? explicitDurationSeconds : null;
            if (!durationSeconds.HasValue && isTimed)
            {
                durationSeconds = 30;
                if (round.StartTime.HasValue)
                {
                    durationSeconds = (int)Math.Max(1, (DateTime.UtcNow - round.StartTime.Value).TotalSeconds);
                }
            }

            var argument = new Argument
            {
                RoundId = round.RoundId,
                ParticipantId = participant.ParticipantId,
                Content = content,
                WordCount = wordCount,
                DurationSeconds = durationSeconds,
                DeliveryAnalyticsJson = SerializeDeliveryAnalytics(deliveryAnalytics),
                SubmittedAt = DateTime.UtcNow
            };

            await _debateRepository.AddArgumentAsync(argument, cancellationToken);
            if (deliveryAnalytics != null && argument.ArgumentId > 0)
            {
                _argumentDeliveryAnalytics[argument.ArgumentId] = deliveryAnalytics;
            }

            var followingTurn = DebateTurnOrder.GetNextTurn(submittedCount + 1);
            var now = DateTime.UtcNow;
            if (followingTurn != null && followingTurn.RoundNumber == turn.RoundNumber)
            {
                // The next speaker of this round gets their own preparation minute (the AI speaks at once)
                if (!IsAiSide(session, followingTurn.Side))
                {
                    round.StartTime = DebatePreparation.RoundStart(session, now);
                    await _debateRepository.UpdateRoundAsync(round, cancellationToken);
                }
                return argument;
            }

            round.EndTime = now;
            await _debateRepository.UpdateRoundAsync(round, cancellationToken);

            var nextRound = followingTurn == null
                ? null
                : session.DebateRounds.FirstOrDefault(r => r.RoundNumber == followingTurn.RoundNumber);

            if (nextRound != null)
            {
                // the next round opens with its first speaker's preparation minute; the AI speaks at once
                nextRound.StartTime = IsAiSide(session, followingTurn!.Side) ? now : DebatePreparation.RoundStart(session, now);
                await _debateRepository.UpdateRoundAsync(nextRound, cancellationToken);
            }
            else
            {
                session.Status = SessionStatus.Completed;
                if (session.CompletionReason == MatchCompletionReason.None)
                    session.CompletionReason = MatchCompletionReason.NormalCompletion;
                session.EndTime = now;
                await _debateRepository.UpdateLinkedMatchStatusOnSessionCompleteAsync(session.DebateSessionId, now, cancellationToken);
                await _debateRepository.UpdateSessionAsync(session, cancellationToken);
            }

            return argument;
        }

        private ArgumentDetailDto MapToArgumentDetail(Argument argument, DebateRound round, DebateParticipant participant)
        {
            return new ArgumentDetailDto
            {
                ArgumentId = argument.ArgumentId,
                TurnOrder = round.RoundNumber,
                Stage = MapRoundTypeToStage(round.RoundType),
                Side = participant.Side,
                UserId = participant.UserId,
                SpeakerName = participant.ParticipantType == ParticipantType.AI ? "AI Opponent" : (participant.User?.FullName ?? "Unknown User"),
                IsAI = participant.ParticipantType == ParticipantType.AI,
                Content = argument.Content,
                WordCount = argument.WordCount,
                DurationSeconds = argument.DurationSeconds,
                DeliveryAnalytics = _argumentDeliveryAnalytics.TryGetValue(argument.ArgumentId, out var da) ? da : null,
                SubmittedAt = argument.SubmittedAt
            };
        }

        private static ApiResponse<SubmitAiArgumentResponse> AiArgumentFailure(string message, string code)
        {
            return ApiResponse<SubmitAiArgumentResponse>.FailureResponse(message, new ApiErrorDetail(code));
        }

        private async Task<ApiResponse<SubmitAiArgumentResponse>> AiArgumentSuccessAsync(
            int userId, int sessionId, int turnIndex, Argument argument, DebateRound round, DebateParticipant aiParticipant,
            bool alreadyRecorded, string message, CancellationToken cancellationToken)
        {
            var updatedSession = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            var response = new SubmitAiArgumentResponse
            {
                TurnIndex = turnIndex,
                AlreadyRecorded = alreadyRecorded,
                Argument = MapToArgumentDetail(argument, round, aiParticipant),
                Session = MapToSessionResponse(updatedSession!, userId)
            };
            return ApiResponse<SubmitAiArgumentResponse>.SuccessResponse(response, message);
        }

        /// <summary>Length of the current preparation (DebatePreparation.CurrentSeconds).</summary>
        private static int PreparationSecondsOf(DebateSession session) => DebatePreparation.CurrentSeconds(session);

        /// <summary>Before the reveal a competition room shows neither the topic nor the side guides to the players and spectators.</summary>
        private static void HideTopic(DebateSessionResponse response)
        {
            response.Title = "Trận đấu giải";
            response.Topic = string.Empty;
            response.Motion = string.Empty;
            response.EvidenceTopic = null;
            response.ProGuide = string.Empty;
            response.ConGuide = string.Empty;
            response.IsTopicHidden = true;
        }

        /// <param name="revealTopic">A competition match not started yet shows no topic (HideTopic) unless the caller
        /// checked that this viewer is staff (GetSessionDetailsAsync): every other response is safe by default.</param>
        private DebateSessionResponse MapToSessionResponse(DebateSession session, int currentUserId, bool revealTopic = false)
        {
            DebateRound? currentRound;
            var currentTurnSide = DebateSide.PRO;
            int? currentTurnIndex = null;

            int? expectedSpeakerUserId = null;
            string? expectedSpeakerName = null;
            bool isMicHandedOff = false;
            bool round3WasRandom = false;
            Dictionary<int, int>? round3Votes = null;
            int? round3ProUserId = null;
            string? round3ProName = null;
            int? round3ConUserId = null;
            string? round3ConName = null;

            if (IsOneVsOne(session))
            {
                var nextTurn = DebateTurnOrder.GetNextTurn(CountArguments(session));
                currentRound = nextTurn == null ? null : session.DebateRounds.FirstOrDefault(r => r.RoundNumber == nextTurn.RoundNumber);
                if (nextTurn != null)
                {
                    currentTurnSide = nextTurn.Side;
                    currentTurnIndex = nextTurn.TurnIndex;
                }
            }
            else
            {
                // 2v2: 2 turns per round (Opening & Rebuttal: PRO -> CON; Closing: CON -> PRO) x 3 rounds = 6 turns total.
                const int teamArgsPerRound = 2;
                currentRound = session.DebateRounds.OrderBy(r => r.RoundNumber).FirstOrDefault(r => r.Arguments.Count < teamArgsPerRound);

                if (currentRound != null)
                {
                    currentTurnSide = Get2v2StartingSide(currentRound.RoundNumber);
                    if (currentRound.Arguments.Any())
                    {
                        var lastSubmittedSide = currentRound.Arguments.Last().Participant.Side;
                        currentTurnSide = lastSubmittedSide == DebateSide.PRO ? DebateSide.CON : DebateSide.PRO;
                    }
                    currentTurnIndex = CountArguments(session);
                    if (session.Status == SessionStatus.InProgress
                        && (currentRound.RoundNumber == 1 || currentRound.RoundNumber == 3)
                        && !DebatePreparation.IsPreparing(session, DateTime.UtcNow))
                    {
                        FinalizeRoundSpeakersForAllSides(session, currentRound.RoundNumber);
                    }
                    (expectedSpeakerUserId, expectedSpeakerName, isMicHandedOff, round3WasRandom) = ResolveExpected2v2Speaker(session, currentRound.RoundNumber, currentTurnSide);
                    if (currentRound.RoundNumber == 1 || currentRound.RoundNumber == 3)
                    {
                        var mySide = session.Participants.FirstOrDefault(p => p.UserId == currentUserId)?.Side ?? currentTurnSide;
                        round3Votes = GetRoundVotesSnapshot(session.DebateSessionId, currentRound.RoundNumber, mySide);
                        (round3ProUserId, round3ProName) = GetFinalizedRoundSpeaker(session, currentRound.RoundNumber, DebateSide.PRO);
                        (round3ConUserId, round3ConName) = GetFinalizedRoundSpeaker(session, currentRound.RoundNumber, DebateSide.CON);
                    }
                }
            }

            var now = DateTime.UtcNow;
            var effectiveClock = session.IsPaused && session.PausedAtUtc.HasValue
                ? DebatePreparation.AsUtc(session.PausedAtUtc)!.Value
                : now;
            bool isPreparing = DebatePreparation.IsPreparing(session, effectiveClock);
            var debateType = InferDebateType(session);
            int maxArgsPerRound = GetMaxArgsPerRound(session);
            int roundDurationSeconds = RoundDurationOf(session);
            // Split each round 50/50 between the two sides (PRO and CON) in all modes (1v1, 2v2, AI):
            // e.g. 4-minute round (240s) => 2m00s (120s), 5-minute round (300s) => 2m30s (150s) per side turn.
            int perTurnTimeLimitSeconds = Math.Max(15, roundDurationSeconds / 2);

            DateTime? currentTurnStartedAt = null;
            if (currentRound != null)
            {
                var roundStartUtc = DebatePreparation.AsUtc(currentRound.StartTime);
                var lastArgInRoundUtc = currentRound.Arguments.Any()
                    ? DebatePreparation.AsUtc(currentRound.Arguments.Max(a => a.SubmittedAt))
                    : null;
                currentTurnStartedAt = lastArgInRoundUtc.HasValue && (!roundStartUtc.HasValue || lastArgInRoundUtc.Value > roundStartUtc.Value)
                    ? lastArgInRoundUtc
                    : roundStartUtc;
            }

            var response = new DebateSessionResponse
            {
                SessionId = session.DebateSessionId,
                RoomCode = session.RoomCode,
                IsPublic = SessionIsPublicMap.TryGetValue(session.DebateSessionId, out var isPublicRoom) && isPublicRoom,
                Title = session.Topic?.Title ?? "Debate Session",
                Topic = session.Topic?.Description ?? session.Topic?.Title ?? string.Empty,
                Motion = DebateSideGuide.ResolveMotion(session.Topic),
                EvidenceTopic = MapEvidenceTopic(session.Topic?.Category),
                ProGuide = DebateSideGuide.For(session.Topic, DebateSide.PRO),
                ConGuide = DebateSideGuide.For(session.Topic, DebateSide.CON),
                DebateType = debateType,
                MaxParticipants = maxArgsPerRound,
                IsTeamDebate = maxArgsPerRound > 2,
                Difficulty = session.Difficulty ?? session.Topic?.Difficulty,
                ScoringPreset = session.ScoringPreset ?? ScoringPresets.Balanced,
                EnableRag = session.EnableRag ?? true,
                CurrentStage = currentRound != null ? MapRoundTypeToStage(currentRound.RoundType) : DebateStage.Closing,
                CurrentTurnSide = currentTurnSide,
                Status = session.Status,
                CreatedByUserId = session.CreatedBy,
                CreatedAt = session.CreatedAt,
                StartedAt = DebatePreparation.AsUtc(session.StartTime),
                EndedAt = DebatePreparation.AsUtc(session.EndTime),
                IsPaused = session.IsPaused,
                PausedAtUtc = DebatePreparation.AsUtc(session.PausedAtUtc),
                AbandonmentType = session.AbandonmentType.ToString(),
                AbandonmentDeadlineUtc = DebatePreparation.AsUtc(session.AbandonmentDeadlineUtc),
                AbandonmentTargetSide = session.AbandonmentTargetSide?.ToString(),
                CompletionReason = session.CompletionReason.ToString(),
                WinnerSide = session.WinnerSide?.ToString(),
                EndReason = session.EndReason,
                CanRejoin = session.Status == SessionStatus.InProgress
                    && session.Participants.Any(p => p.UserId == currentUserId && DebateAbandonmentEvaluator.IsAbsent(p)),
                PreparationSeconds = PreparationSecondsOf(session),
                PreparationEndsAt = DebatePreparation.EndsAt(session),
                IsPreparing = isPreparing,
                CanSkipPreparation = isPreparing && debateType == DebateType.AiPractice,
                TotalRounds = session.DebateRounds.Count,
                ServerTime = now,
                Participants = session.Participants.Select(p => new ParticipantDto
                {
                    ParticipantId = p.ParticipantId,
                    UserId = p.UserId,
                    UserCode = p.ParticipantType == ParticipantType.AI ? null : p.User?.UserCode,
                    SpeakerName = p.ParticipantType == ParticipantType.AI ? "AI Opponent" : (p.User?.FullName ?? "Unknown User"),
                    IsAI = p.ParticipantType == ParticipantType.AI,
                    Side = p.Side,
                    JoinedAt = p.JoinedAt,
                    AvatarUrl = p.ParticipantType == ParticipantType.AI ? null : p.User?.AvatarUrl,
                    ConnectionStatus = p.ConnectionStatus.ToString(),
                    DisconnectReason = p.DisconnectReason.ToString(),
                    AbsentSinceUtc = DebatePreparation.AsUtc(p.AbsentSinceUtc)
                }).ToList(),
                CurrentTurn = currentRound == null ? null : new TurnDto
                {
                    TurnId = currentRound.RoundId,
                    Stage = MapRoundTypeToStage(currentRound.RoundType),
                    Side = currentTurnSide,
                    TurnOrder = currentRound.RoundNumber,
                    TurnIndex = currentTurnIndex,
                    RoundLabel = DebatePreparation.RoundLabel(currentRound.RoundNumber),
                    TimeLimitSeconds = perTurnTimeLimitSeconds,
                    Status = session.Status == SessionStatus.InProgress && !isPreparing ? TurnStatus.Active : TurnStatus.Pending,
                    StartedAt = currentTurnStartedAt,
                    ExpectedSpeakerUserId = expectedSpeakerUserId,
                    ExpectedSpeakerName = expectedSpeakerName,
                    IsMicHandedOff = isMicHandedOff,
                    Round3Votes = round3Votes,
                    Round3SpeakerWasRandom = round3WasRandom,
                    Round3ProSpeakerUserId = round3ProUserId,
                    Round3ProSpeakerName = round3ProName,
                    Round3ConSpeakerUserId = round3ConUserId,
                    Round3ConSpeakerName = round3ConName
                }
            };
            if (debateType == DebateType.Competition && session.Status == SessionStatus.Waiting && !revealTopic)
            {
                HideTopic(response);
            }
            return response;
        }

        #endregion

        #region 2v2 Side Switching & Swap Requests

        public async Task<ApiResponse<DebateSessionResponse>> SwitchSideAsync(int userId, int sessionId, CancellationToken cancellationToken = default)
        {
            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session not found.");
            }

            var isCompetition = await _debateRepository.IsSessionInCompetitionAsync(sessionId, cancellationToken);
            if (isCompetition)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Không thể đổi phe trong phiên tranh biện thuộc giải đấu.");
            }

            if (session.Status == SessionStatus.Completed || session.Status == SessionStatus.Cancelled)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Cannot switch sides in a completed or cancelled debate.");
            }

            bool hasArguments = session.DebateRounds.Any(r => r.Arguments.Any());
            if (hasArguments)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Cannot switch sides once the debate has started submitting arguments.");
            }

            var participant = session.Participants.FirstOrDefault(p => p.UserId == userId);
            if (participant == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("You are not a participant in this debate session.");
            }

            var currentSide = participant.Side;
            var targetSide = (currentSide == DebateSide.PRO || currentSide == DebateSide.Affirmative) ? DebateSide.CON : DebateSide.PRO;

            int maxPerSide = (session.Format?.MaxParticipants > 0 ? session.Format.MaxParticipants : 4) / 2;
            var targetSideCount = session.Participants.Count(p => p.Side == targetSide);
            if (targetSideCount >= maxPerSide)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse($"Phe đối diện ({targetSide}) đã đủ {maxPerSide} người. Vui lòng gửi yêu cầu tráo phe (swap request) với một người chơi bên phe đó.");
            }

            participant.Side = targetSide;
            await _debateRepository.UpdateParticipantAsync(participant, cancellationToken);

            var updatedSession = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            return ApiResponse<DebateSessionResponse>.SuccessResponse(MapToSessionResponse(updatedSession ?? session, userId), $"Đổi phe sang {targetSide} thành công.");
        }

        public async Task<ApiResponse<bool>> SendSwapSideRequestAsync(int userId, int sessionId, SendSwapSideRequest request, CancellationToken cancellationToken = default)
        {
            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<bool>.FailureResponse("Debate session not found.");
            }

            var isCompetition = await _debateRepository.IsSessionInCompetitionAsync(sessionId, cancellationToken);
            if (isCompetition)
            {
                return ApiResponse<bool>.FailureResponse("Không thể đổi phe trong phiên tranh biện thuộc giải đấu.");
            }

            if (session.Status == SessionStatus.Completed || session.Status == SessionStatus.Cancelled)
            {
                return ApiResponse<bool>.FailureResponse("Cannot swap sides in a completed or cancelled debate.");
            }

            bool hasArguments = session.DebateRounds.Any(r => r.Arguments.Any());
            if (hasArguments)
            {
                return ApiResponse<bool>.FailureResponse("Cannot swap sides once the debate has started submitting arguments.");
            }

            if (userId == request.TargetUserId)
            {
                return ApiResponse<bool>.FailureResponse("Cannot send swap request to yourself.");
            }

            var requesterParticipant = session.Participants.FirstOrDefault(p => p.UserId == userId);
            if (requesterParticipant == null)
            {
                return ApiResponse<bool>.FailureResponse("You are not a participant in this debate session.");
            }

            var targetParticipant = session.Participants.FirstOrDefault(p => p.UserId == request.TargetUserId);
            if (targetParticipant == null)
            {
                return ApiResponse<bool>.FailureResponse("Target user is not a participant in this debate session.");
            }

            if (targetParticipant.ParticipantType == ParticipantType.AI)
            {
                return ApiResponse<bool>.FailureResponse("Cannot send swap request to an AI participant.");
            }

            bool isRequesterPro = requesterParticipant.Side == DebateSide.PRO || requesterParticipant.Side == DebateSide.Affirmative;
            bool isTargetPro = targetParticipant.Side == DebateSide.PRO || targetParticipant.Side == DebateSide.Affirmative;

            if (isRequesterPro == isTargetPro)
            {
                return ApiResponse<bool>.FailureResponse("You can only swap sides with a participant on the opposite side.");
            }

            string key = $"{sessionId}_{userId}_{request.TargetUserId}";
            var swapModel = new SideSwapRequestModel
            {
                SessionId = sessionId,
                RequesterUserId = userId,
                RequesterName = requesterParticipant.User?.FullName ?? $"User {userId}",
                RequesterSide = requesterParticipant.Side,
                TargetUserId = request.TargetUserId,
                TargetName = targetParticipant.User?.FullName ?? $"User {request.TargetUserId}",
                TargetSide = targetParticipant.Side,
                CreatedAt = DateTime.UtcNow
            };

            _pendingSwapRequests[key] = swapModel;
            return ApiResponse<bool>.SuccessResponse(true, "Yêu cầu đổi phe đã được gửi tới đối phương. Đang chờ phản hồi.");
        }

        public async Task<ApiResponse<DebateSessionResponse>> RespondSwapSideRequestAsync(int userId, int sessionId, RespondSwapSideRequest request, CancellationToken cancellationToken = default)
        {
            var isCompetition = await _debateRepository.IsSessionInCompetitionAsync(sessionId, cancellationToken);
            if (isCompetition)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Không thể đổi phe trong phiên tranh biện thuộc giải đấu.");
            }

            string key = $"{sessionId}_{request.RequesterUserId}_{userId}";
            if (!_pendingSwapRequests.TryGetValue(key, out var swapModel))
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Không tìm thấy yêu cầu đổi phe nào từ người chơi này hoặc yêu cầu đã hết hạn.");
            }

            if ((DateTime.UtcNow - swapModel.CreatedAt).TotalSeconds > 60)
            {
                _pendingSwapRequests.TryRemove(key, out _);
                return ApiResponse<DebateSessionResponse>.FailureResponse("Yêu cầu đổi phe đã hết hạn (quá 60 giây).");
            }

            _pendingSwapRequests.TryRemove(key, out _);

            if (!request.Accept)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Bạn đã từ chối yêu cầu đổi phe.");
            }

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session not found.");
            }

            bool hasArguments = session.DebateRounds.Any(r => r.Arguments.Any());
            if (hasArguments)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Cannot swap sides once the debate has started submitting arguments.");
            }

            var requesterParticipant = session.Participants.FirstOrDefault(p => p.UserId == request.RequesterUserId);
            var targetParticipant = session.Participants.FirstOrDefault(p => p.UserId == userId);

            if (requesterParticipant == null || targetParticipant == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("One of the participants is no longer in this session.");
            }

            using var transaction = await _debateRepository.BeginTransactionAsync(cancellationToken);
            try
            {
                var tempSide = requesterParticipant.Side;
                requesterParticipant.Side = targetParticipant.Side;
                targetParticipant.Side = tempSide;

                await _debateRepository.UpdateParticipantAsync(requesterParticipant, cancellationToken);
                await _debateRepository.UpdateParticipantAsync(targetParticipant, cancellationToken);

                await transaction.CommitAsync(cancellationToken);
            }
            catch
            {
                await transaction.RollbackAsync(cancellationToken);
                throw;
            }

            var updatedSession = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            return ApiResponse<DebateSessionResponse>.SuccessResponse(MapToSessionResponse(updatedSession ?? session, userId), "Đổi phe giữa 2 người chơi thành công!");
        }

        public async Task<ApiResponse<List<SideSwapRequestResponse>>> GetPendingSwapRequestsAsync(int userId, int sessionId, CancellationToken cancellationToken = default)
        {
            var isCompetition = await _debateRepository.IsSessionInCompetitionAsync(sessionId, cancellationToken);
            if (isCompetition)
            {
                return ApiResponse<List<SideSwapRequestResponse>>.SuccessResponse(new List<SideSwapRequestResponse>());
            }

            var activeRequests = _pendingSwapRequests.Values
                .Where(r => r.SessionId == sessionId && r.TargetUserId == userId && (DateTime.UtcNow - r.CreatedAt).TotalSeconds <= 60)
                .Select(r => new SideSwapRequestResponse
                {
                    SessionId = r.SessionId,
                    RequesterUserId = r.RequesterUserId,
                    RequesterName = r.RequesterName,
                    RequesterSide = r.RequesterSide.ToString(),
                    TargetUserId = r.TargetUserId,
                    TargetName = r.TargetName,
                    TargetSide = r.TargetSide.ToString(),
                    CreatedAt = r.CreatedAt,
                    ExpiresInSeconds = Math.Max(0, 60 - (int)(DateTime.UtcNow - r.CreatedAt).TotalSeconds)
                })
                .ToList();

            return await Task.FromResult(ApiResponse<List<SideSwapRequestResponse>>.SuccessResponse(activeRequests, "Active swap requests retrieved."));
        }

        // An AI practice may end the preparation minute of the current round early: the round starts now.
        public async Task<ApiResponse<DebateSessionResponse>> SkipPreparationAsync(
            int userId, int sessionId, CancellationToken cancellationToken = default)
        {
            using var transaction = await _debateRepository.BeginTransactionAsync(cancellationToken);
            await _debateRepository.LockSessionForUpdateAsync(sessionId, cancellationToken);

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session not found.", new ApiErrorDetail(DebateErrorCodes.SessionNotFound));
            }

            if (!session.Participants.Any(p => p.UserId == userId && p.ParticipantType == ParticipantType.USER))
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("You are not a participant in this debate session.", new ApiErrorDetail(DebateErrorCodes.NotParticipant));
            }

            if (InferDebateType(session) != DebateType.AiPractice)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse(
                    "Chỉ phiên luyện tập với AI mới được bỏ qua thời gian chuẩn bị.", new ApiErrorDetail(DebateErrorCodes.NotAiSession));
            }

            if (session.Status != SessionStatus.InProgress)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session is not currently in progress.", new ApiErrorDetail(DebateErrorCodes.SessionNotInProgress));
            }

            var now = DateTime.UtcNow;
            if (!DebatePreparation.IsPreparing(session, now))
            {
                // Already over (skipped twice, or the minute ran out): nothing to change.
                return ApiResponse<DebateSessionResponse>.SuccessResponse(MapToSessionResponse(session, userId), "Vòng đấu đã bắt đầu.");
            }

            var round = DebatePreparation.CurrentRound(session)!;
            round.StartTime = now;
            await _debateRepository.UpdateRoundAsync(round, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            var updatedSession = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            var mapped = MapToSessionResponse(updatedSession!, userId);
            NotifyRoundStarted(mapped);
            return ApiResponse<DebateSessionResponse>.SuccessResponse(mapped, $"Đã bỏ qua thời gian chuẩn bị, bắt đầu Vòng {round.RoundNumber}.");
        }

        // Ends the current preparation phase early when all human debaters in a P2P/2v2 room have marked themselves ready.
        public async Task<ApiResponse<DebateSessionResponse>> CompletePreparationEarlyAsync(
            int sessionId, CancellationToken cancellationToken = default)
        {
            using var transaction = await _debateRepository.BeginTransactionAsync(cancellationToken);
            await _debateRepository.LockSessionForUpdateAsync(sessionId, cancellationToken);

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session not found.", new ApiErrorDetail(DebateErrorCodes.SessionNotFound));
            }
            if (session.Status != SessionStatus.InProgress)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session is not currently in progress.", new ApiErrorDetail(DebateErrorCodes.SessionNotInProgress));
            }

            var now = DateTime.UtcNow;
            var fallbackUserId = session.Participants.FirstOrDefault(p => p.UserId.HasValue)?.UserId ?? 0;
            if (!DebatePreparation.IsPreparing(session, now))
            {
                return ApiResponse<DebateSessionResponse>.SuccessResponse(MapToSessionResponse(session, fallbackUserId), "Vòng đấu đã bắt đầu.");
            }

            var round = DebatePreparation.CurrentRound(session)!;
            round.StartTime = now;
            await _debateRepository.UpdateRoundAsync(round, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            var updatedSession = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            var mapped = MapToSessionResponse(updatedSession!, fallbackUserId);
            NotifyRoundStarted(mapped);
            return ApiResponse<DebateSessionResponse>.SuccessResponse(mapped, $"Tất cả thí sinh đã sẵn sàng, bắt đầu Vòng {round.RoundNumber}.");
        }

        // The next round's StartTime is written a moment after the AI's argument (same request): margin for that gap
        private const int RestartToleranceSeconds = 5;

        // An AI practice counts the preparation minute from when the AI has finished reading its speech aloud: the
        // minute began when the AI's argument was recorded, while the browser was still reading it (often longer than
        // the minute, so the round may already be under way). Only right after the AI's turns, when the learner speaks
        // next in Round 2 or 3 (the AI ended the previous round and/or opened this one), once per AI turn, and only
        // later: StartTime = now + 60 s (at least the AI's SubmittedAt + 66 s, so it cannot be re-armed).
        // A learner who skipped the preparation may still restart it once: harmless in a practice against the AI.
        public async Task<ApiResponse<DebateSessionResponse>> RestartPreparationAsync(
            int userId, int sessionId, CancellationToken cancellationToken = default)
        {
            using var transaction = await _debateRepository.BeginTransactionAsync(cancellationToken);
            await _debateRepository.LockSessionForUpdateAsync(sessionId, cancellationToken);

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session not found.", new ApiErrorDetail(DebateErrorCodes.SessionNotFound));
            }

            if (!session.Participants.Any(p => p.UserId == userId && p.ParticipantType == ParticipantType.USER))
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("You are not a participant in this debate session.", new ApiErrorDetail(DebateErrorCodes.NotParticipant));
            }

            if (InferDebateType(session) != DebateType.AiPractice)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse(
                    "Chỉ phiên luyện tập với AI mới được tính lại thời gian chuẩn bị.", new ApiErrorDetail(DebateErrorCodes.NotAiSession));
            }

            if (session.Status != SessionStatus.InProgress)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session is not currently in progress.", new ApiErrorDetail(DebateErrorCodes.SessionNotInProgress));
            }

            var now = DateTime.UtcNow;
            var round = DebatePreparation.CurrentRound(session);
            var newStart = DebatePreparation.RoundStart(now);
            var lastArgument = session.DebateRounds
                .SelectMany(r => r.Arguments)
                .OrderByDescending(a => a.ArgumentId) // identity: the order the arguments were recorded in
                .FirstOrDefault();
            var aiParticipantIds = session.Participants
                .Where(p => p.ParticipantType == ParticipantType.AI)
                .Select(p => p.ParticipantId)
                .ToHashSet();
            // Right after the AI's turns: the AI spoke last and the learner has not spoken in this round (the round
            // is empty, or the AI opened it; Round 1 too, where the AI may open after the first minute)
            bool learnerNextAfterTheAi = round is not null && lastArgument != null
                && aiParticipantIds.Contains(lastArgument.ParticipantId)
                && round.Arguments.All(a => aiParticipantIds.Contains(a.ParticipantId));
            // Once per AI turn: the AI's last argument came after StartTime was set (at most its SubmittedAt + 60 s); a
            // restart already done moved it later than that, and the call cannot re-arm the minute again.
            var restartedMark = learnerNextAfterTheAi
                ? DebatePreparation.RoundStart(lastArgument!.SubmittedAt).AddSeconds(RestartToleranceSeconds)
                : DateTime.MinValue;
            bool notRestartedYet = learnerNextAfterTheAi && round!.StartTime <= restartedMark;
            // Called within the tolerance (no reading): still past the mark, so a second call cannot re-arm it
            if (newStart <= restartedMark) newStart = restartedMark.AddSeconds(1);
            if (!notRestartedYet || round!.StartTime >= newStart)
            {
                // Not right after the AI's turn ended a round (Round 1, someone has spoken in this round), already
                // restarted for this AI turn, or the minute already ends later: nothing to change, nothing announced.
                return ApiResponse<DebateSessionResponse>.SuccessResponse(MapToSessionResponse(session, userId), "Không thay đổi thời gian chuẩn bị.");
            }

            round.StartTime = newStart;
            await _debateRepository.UpdateRoundAsync(round, cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            var updatedSession = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            var mapped = MapToSessionResponse(updatedSession!, userId);
            NotifyRoundStarted(mapped);
            return ApiResponse<DebateSessionResponse>.SuccessResponse(mapped, $"Bắt đầu tính thời gian chuẩn bị Vòng {round.RoundNumber}.");
        }

        // SignalR "RoundStarted" to the room when the debate moves to a new round, i.e. its preparation minute begins
        // (IsPreparing true, speaking starts at StartedAt = PreparationEndsAt), and again when an AI practice skips it.
        private void NotifyRoundStarted(DebateSessionResponse session)
        {
            var turn = session.CurrentTurn;
            if (_realtimeNotifier == null || turn == null)
            {
                return;
            }
            _ = _realtimeNotifier.NotifyRoundStartedAsync(session.SessionId, new
            {
                SessionId = session.SessionId,
                RoundNumber = turn.TurnOrder,
                TotalRounds = session.TotalRounds,
                RoundLabel = turn.RoundLabel,
                StartedAt = turn.StartedAt,
                PreparationEndsAt = session.PreparationEndsAt,
                IsPreparing = session.IsPreparing,
                CurrentTurnSide = turn.Side.ToString(),
                Timestamp = DateTime.UtcNow
            }, CancellationToken.None);
            ScheduleTeamCallEnd(session);
        }

        // A side with two humans may call during the preparation minute (DebateTeamCall): end the call with it
        private void ScheduleTeamCallEnd(DebateSessionResponse session)
        {
            if (_realtimeNotifier == null || session.CurrentTurn == null || !session.IsPreparing
                || session.PreparationEndsAt is not { } endsAt || !DebateTeamCall.HasHumanTeam(session))
            {
                return;
            }
            _realtimeNotifier.ScheduleTeamCallEnd(session.SessionId, session.CurrentTurn.TurnOrder, endsAt);
        }

        /// <summary>
        /// Competition match: once its debate is prepared and every player has checked in (pressed Ready), reveals the
        /// topic: the room goes InProgress now and round 1 opens after the match's preparation time; each turn lasts
        /// the match's turn time (both locked from now on). No background job: round 1's StartTime is the end of the
        /// preparation. Idempotent: false when not ready yet, already revealed, or the match is not playable.
        /// Tells the room "SessionStarted" and the players, organizer and judges "MatchTopicRevealed".
        /// </summary>
        public async Task<bool> TryRevealTopicAsync(int debateSessionId, int? judgeUserId = null, CancellationToken cancellationToken = default)
        {
            int prepSeconds, turnSeconds, turnPrepSeconds;
            using (var transaction = await _debateRepository.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken))
            {
                try
                {
                    await _debateRepository.LockSessionForUpdateAsync(debateSessionId, cancellationToken);
                    var session = await _debateRepository.GetSessionWithDetailsAsync(debateSessionId, cancellationToken);
                    var match = await _debateRepository.GetLinkedCompetitionMatchAsync(debateSessionId, cancellationToken);
                    if (session == null || match == null || session.Status != SessionStatus.Waiting || match.Status != "Ready"
                        || match.Competition.Status != "Ongoing" || match.Competition.IsBlocked
                        || !await _debateRepository.AreMatchPlayersCheckedInAsync(match.CompetitionMatchId, cancellationToken))
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return false;
                    }

                    prepSeconds = match.PrepSeconds ?? match.Competition.MatchPrepSeconds;
                    turnSeconds = match.TurnSeconds ?? match.Competition.MatchTurnSeconds;
                    turnPrepSeconds = match.TurnPrepSeconds ?? match.Competition.MatchTurnPrepSeconds;
                    var now = DateTime.UtcNow;
                    // Each speaker turn is half a round (MapToSessionResponse), so a round lasts two turns
                    var claimed = await _debateRepository.ClaimAndStartSessionAsync(debateSessionId, now, now.AddSeconds(prepSeconds),
                        match.CompetitionMatchId, cancellationToken, judgeUserId, roundDurationSeconds: turnSeconds * 2,
                        turnPrepSeconds: turnPrepSeconds);
                    if (!claimed)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        _debateRepository.ClearChangeTracker();
                        return false;
                    }
                    await transaction.CommitAsync(cancellationToken);
                }
                catch (DbUpdateConcurrencyException)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    _debateRepository.ClearChangeTracker();
                    return false;
                }
            }

            _debateRepository.ClearChangeTracker();
            var started = await _debateRepository.GetSessionWithDetailsAsync(debateSessionId, cancellationToken);
            var mapped = MapToSessionResponse(started!, 0);
            if (_realtimeNotifier != null)
            {
                _ = _realtimeNotifier.NotifySessionStartedAsync(debateSessionId, mapped, CancellationToken.None);
            }
            await NotifyCompetitionMatchStatusAsync(debateSessionId);
            ScheduleTeamCallEnd(mapped); // the team call of the preparation ends with it
            if (_competitionNotifier != null)
            {
                try
                {
                    var audience = await _debateRepository.GetCompetitionMatchAudienceAsync(debateSessionId, CancellationToken.None);
                    if (audience != null)
                    {
                        await _competitionNotifier.NotifyMatchEventAsync("MatchTopicRevealed", new
                        {
                            competitionId = audience.CompetitionId,
                            matchId = audience.MatchId,
                            debateSessionId,
                            topicId = started!.TopicId,
                            topicTitle = mapped.Title,
                            motion = mapped.Motion,
                            revealedAt = mapped.StartedAt,
                            preparationEndsAt = mapped.PreparationEndsAt,
                            prepSeconds,
                            turnSeconds,
                            turnPrepSeconds,
                            serverTime = mapped.ServerTime,
                        }, audience.UserIds, CancellationToken.None);
                    }
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Failed to send MatchTopicRevealed for session {SessionId}", debateSessionId);
                }
            }
            return true;
        }

        public async Task<ApiResponse<DebateSessionResponse>> StartDebateSessionAsync(
            int userId, int sessionId, CancellationToken cancellationToken = default)
        {
            var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
            if (user == null)
            {
                return ApiResponse<DebateSessionResponse>.FailureResponse("User not found.");
            }

            using var transaction = await _debateRepository.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
            try
            {
                // Same lock as leaving: starting a session loaded before a leave would overwrite Cancelled with InProgress.
                await _debateRepository.LockSessionForUpdateAsync(sessionId, cancellationToken);

                var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
                if (session == null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return ApiResponse<DebateSessionResponse>.FailureResponse("Debate session not found.");
                }

                // 1. Competition Authorization check vs Standalone check
                var linkedMatch = await _debateRepository.GetLinkedCompetitionMatchAsync(sessionId, cancellationToken);

                if (linkedMatch != null)
                {
                    // Only the organizer or the judge assigned to this match runs it (CompetitionStaff.CanRunMatch)
                    bool canRun = linkedMatch.Competition.CreatedBy == userId || linkedMatch.AssignedJudgeUserId == userId;

                    if (!canRun)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return ApiResponse<DebateSessionResponse>.FailureResponse(
                            "Chỉ Ban tổ chức hoặc giám khảo được phân công cho trận này mới có quyền bắt đầu trận đấu.");
                    }

                    if (linkedMatch.Status != "Ready")
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return ApiResponse<DebateSessionResponse>.FailureResponse(
                            $"Trận đấu không ở trạng thái sẵn sàng để bắt đầu (Hiện tại: {linkedMatch.Status}).");
                    }

                    if (!await _debateRepository.AreMatchPlayersCheckedInAsync(linkedMatch.CompetitionMatchId, cancellationToken))
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return ApiResponse<DebateSessionResponse>.FailureResponse(
                            "Cả hai bên phải check-in (có mặt) trước khi bắt đầu trận đấu.");
                    }

                    // A match starts by itself when its last player is ready (TryRevealTopicAsync). This call only
                    // retries that reveal, e.g. after a failure. It never assigns a judge: the organizer does.
                    await transaction.RollbackAsync(cancellationToken);
                    _debateRepository.ClearChangeTracker();
                    if (!await TryRevealTopicAsync(sessionId, null, cancellationToken))
                    {
                        return ApiResponse<DebateSessionResponse>.FailureResponse(
                            "Trận đấu đã được bắt đầu hoặc không còn ở trạng thái sẵn sàng.");
                    }
                    var revealed = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
                    return ApiResponse<DebateSessionResponse>.SuccessResponse(MapToSessionResponse(revealed!, userId), "Đã công bố đề, bắt đầu thời gian chuẩn bị.");
                }
                else
                {
                    if (session.CreatedBy != userId)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return ApiResponse<DebateSessionResponse>.FailureResponse("Chỉ chủ phòng mới có quyền bắt đầu cuộc tranh biện.");
                    }
                }

                if (session.Status != SessionStatus.Waiting)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return ApiResponse<DebateSessionResponse>.FailureResponse(
                        session.Status == SessionStatus.InProgress
                            ? "Cuộc tranh biện đã bắt đầu từ trước."
                            : $"Không thể bắt đầu cuộc tranh biện đã kết thúc hoặc bị hủy (Trạng thái: {session.Status}).");
                }

                var formatName = session.Format?.FormatName?.ToLower() ?? string.Empty;
                int requiredParticipants = session.Format?.MaxParticipants > 0 ? session.Format.MaxParticipants : 2;
                if (formatName.Contains("2 vs 2") || formatName.Contains("2v2"))
                {
                    requiredParticipants = 4;
                }

                var hasAi = session.Participants.Any(p => p.ParticipantType == ParticipantType.AI);

                // If 2v2 with AI has only 1 human and 2 AI (3 participants), and host starts:
                // automatically backfill the 4th slot with an AI teammate
                if (hasAi && requiredParticipants == 4 && session.Participants.Count == 3)
                {
                    var proCount = session.Participants.Count(p => p.Side == DebateSide.PRO);
                    var emptySide = proCount < 2 ? DebateSide.PRO : DebateSide.CON;

                    var aiTeammate = new DebateParticipant
                    {
                        DebateSessionId = sessionId,
                        UserId = null,
                        ParticipantType = ParticipantType.AI,
                        Side = emptySide,
                        JoinedAt = DateTime.UtcNow
                    };
                    await _debateRepository.AddParticipantAsync(aiTeammate, cancellationToken);
                    session.Participants.Add(aiTeammate);
                }

                if (session.Participants.Count < requiredParticipants)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return ApiResponse<DebateSessionResponse>.FailureResponse(
                        $"Chưa đủ người tham gia ({session.Participants.Count}/{requiredParticipants}). Vui lòng chờ thêm người chơi tham gia để bắt đầu.");
                }

                if (requiredParticipants == 4)
                {
                    var proCount = session.Participants.Count(p => p.Side == DebateSide.PRO);
                    var conCount = session.Participants.Count(p => p.Side == DebateSide.CON);
                    if (proCount != 2 || conCount != 2)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return ApiResponse<DebateSessionResponse>.FailureResponse(
                            $"Hai phe chưa đủ người cân bằng (PRO: {proCount}/2, CON: {conCount}/2).");
                    }
                }
                else if (requiredParticipants == 2)
                {
                    var proCount = session.Participants.Count(p => p.Side == DebateSide.PRO);
                    var conCount = session.Participants.Count(p => p.Side == DebateSide.CON);
                    if (proCount < 1 || conCount < 1)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return ApiResponse<DebateSessionResponse>.FailureResponse(
                            $"Cần ít nhất 1 người bên PRO và 1 người bên CON để bắt đầu.");
                    }
                }

                bool isAiPractice = linkedMatch == null
                    && IsOneVsOne(session)
                    && session.Participants.Any(p => p.ParticipantType == ParticipantType.AI);

                bool isP2pPractice = linkedMatch == null
                    && !isAiPractice
                    && session.Participants.Any(p => p.ParticipantType == ParticipantType.USER);

                var p2pHumanParticipants = isP2pPractice
                    ? session.Participants
                        .Where(p => p.ParticipantType == ParticipantType.USER && p.UserId.HasValue)
                        .ToList()
                    : new List<DebateParticipant>();

                if (isAiPractice && _entitlementService != null)
                {
                    int availablePasses = await _entitlementService.GetAvailableDebatePassCountAsync(userId, cancellationToken);
                    if (availablePasses <= 0)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        return ApiResponse<DebateSessionResponse>.InsufficientDebatePassesResponse(1, 0);
                    }
                }
                else if (isP2pPractice && _entitlementService != null)
                {
                    foreach (var hp in p2pHumanParticipants)
                    {
                        int availablePasses = await _entitlementService.GetAvailableDebatePassCountAsync(hp.UserId!.Value, cancellationToken);
                        if (availablePasses <= 0)
                        {
                            await transaction.RollbackAsync(cancellationToken);
                            if (hp.UserId.Value == userId)
                            {
                                return ApiResponse<DebateSessionResponse>.InsufficientDebatePassesResponse(1, 0);
                            }
                            var lackingUser = hp.User ?? await _userRepository.GetByIdAsync(hp.UserId.Value, cancellationToken);
                            var lackingName = lackingUser?.FullName ?? "Một thí sinh trong phòng";
                            return ApiResponse<DebateSessionResponse>.FailureWithCode(
                                $"{lackingName} đã hết lượt tranh biện. Tất cả người chơi cần có ít nhất 1 lượt để bắt đầu trận.",
                                PackageConstants.ErrorInsufficientDebatePasses);
                        }
                    }
                }

                var now = DateTime.UtcNow;
                // Round 1 starts after the preparation minute (DebatePreparation).
                var claimed = await _debateRepository.ClaimAndStartSessionAsync(
                    sessionId, now, DebatePreparation.RoundStart(now), linkedMatch?.CompetitionMatchId, cancellationToken,
                    judgeUserId: linkedMatch != null ? userId : null);

                if (!claimed)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    _debateRepository.ClearChangeTracker();
                    return ApiResponse<DebateSessionResponse>.FailureResponse(
                        linkedMatch != null
                            ? "Trận đấu đã được bắt đầu hoặc không còn ở trạng thái sẵn sàng."
                            : "Cuộc tranh biện đã được bắt đầu bởi một tiến trình khác.");
                }

                EntitlementConsumptionResult? passConsumption = null;
                var p2pConsumptions = new List<(int UserId, EntitlementConsumptionResult Result)>();

                if (isAiPractice && _entitlementService != null)
                {
                    var consumeResult = await _entitlementService.ConsumeDebatePassAsync(userId, sessionId, cancellationToken);
                    if (!consumeResult.Success)
                    {
                        await transaction.RollbackAsync(cancellationToken);
                        _debateRepository.ClearChangeTracker();
                        return ApiResponse<DebateSessionResponse>.InsufficientDebatePassesResponse(1, 0);
                    }
                    passConsumption = consumeResult.Data;
                }
                else if (isP2pPractice && _entitlementService != null)
                {
                    foreach (var hp in p2pHumanParticipants)
                    {
                        var consumeResult = await _entitlementService.ConsumeParticipantDebatePassAsync(
                            hp.UserId!.Value, hp.ParticipantId, cancellationToken);
                        if (!consumeResult.Success)
                        {
                            await transaction.RollbackAsync(cancellationToken);
                            _debateRepository.ClearChangeTracker();
                            if (hp.UserId.Value == userId)
                            {
                                return ApiResponse<DebateSessionResponse>.InsufficientDebatePassesResponse(1, 0);
                            }
                            var lackingUser = hp.User ?? await _userRepository.GetByIdAsync(hp.UserId.Value, cancellationToken);
                            var lackingName = lackingUser?.FullName ?? "Một thí sinh trong phòng";
                            return ApiResponse<DebateSessionResponse>.FailureWithCode(
                                $"{lackingName} đã hết lượt tranh biện. Tất cả người chơi cần có ít nhất 1 lượt để bắt đầu trận.",
                                PackageConstants.ErrorInsufficientDebatePasses);
                        }
                        if (consumeResult.Data != null)
                        {
                            p2pConsumptions.Add((hp.UserId.Value, consumeResult.Data));
                        }
                    }
                }

                await transaction.CommitAsync(cancellationToken);

                if (passConsumption != null && !passConsumption.AlreadyConsumed && _creditNotifier != null)
                {
                    _ = _creditNotifier.NotifyEntitlementUpdatedAsync(
                        userId,
                        PackageConstants.EntitlementTypeDebatePass,
                        -1,
                        null,
                        null,
                        "START_AI_DEBATE",
                        CancellationToken.None);
                }
                if (p2pConsumptions.Count > 0 && _creditNotifier != null)
                {
                    foreach (var (pUserId, pResult) in p2pConsumptions)
                    {
                        if (!pResult.AlreadyConsumed)
                        {
                            _ = _creditNotifier.NotifyEntitlementUpdatedAsync(
                                pUserId,
                                PackageConstants.EntitlementTypeDebatePass,
                                -1,
                                null,
                                null,
                                "START_P2P_DEBATE",
                                CancellationToken.None);
                        }
                    }
                }

                // ExecuteUpdate bypasses the change tracker, so reload a consistent response.
                _debateRepository.ClearChangeTracker();
                var updatedSession = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
                var mapped = MapToSessionResponse(updatedSession!, userId);
                if (_walletRepository != null)
                {
                    var userWallet = await _walletRepository.GetByUserIdAsync(userId, cancellationToken);
                    if (userWallet != null)
                    {
                        mapped.CurrentUserBalance = userWallet.Balance;
                    }
                }
                if (_realtimeNotifier != null)
                {
                    _ = _realtimeNotifier.NotifySessionStartedAsync(sessionId, mapped, CancellationToken.None);
                    NotifyPublicRoomsIfApplicable(sessionId, "started");
                }
                await NotifyCompetitionMatchStatusAsync(sessionId);
                ScheduleTeamCallEnd(mapped); // Round 1's preparation minute
                return ApiResponse<DebateSessionResponse>.SuccessResponse(mapped, "Bắt đầu cuộc tranh biện thành công.");
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync(cancellationToken);
                _debateRepository.ClearChangeTracker();
                return ApiResponse<DebateSessionResponse>.FailureResponse("Trận đấu đã được bắt đầu bởi một tiến trình khác.");
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(cancellationToken);
                _debateRepository.ClearChangeTracker();
                return ApiResponse<DebateSessionResponse>.FailureResponse($"Lỗi khi bắt đầu cuộc tranh biện: {ex.Message}");
            }
        }

        #endregion

        #region AI Evaluation & Analysis

        public async Task<ApiResponse<DebateEvaluationResponse>> EvaluateSessionAsync(
            int userId, int sessionId, CancellationToken cancellationToken = default)
        {
            if (_aiEvaluatorClient == null)
            {
                return ApiResponse<DebateEvaluationResponse>.FailureResponse("AI Evaluator service is not configured.");
            }

            var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
            if (user == null)
            {
                return ApiResponse<DebateEvaluationResponse>.FailureResponse("User not found.");
            }

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<DebateEvaluationResponse>.FailureResponse("Debate session not found.");
            }

            if (session.Status == SessionStatus.Cancelled
                || session.CompletionReason == MatchCompletionReason.CancelledDueToAbandonment
                || session.CompletionReason == MatchCompletionReason.Forfeit)
            {
                return ApiResponse<DebateEvaluationResponse>.FailureResponse(
                    session.CompletionReason == MatchCompletionReason.Forfeit
                        ? "Trận đấu đã kết thúc do xử thua (Forfeit), không chấm điểm AI cho các lượt chưa diễn ra."
                        : "Trận đấu đã bị hủy do bỏ trận, không tiến hành chấm điểm AI.");
            }

            if (await IsCompetitionResultHiddenAsync(sessionId, userId, cancellationToken))
                return CompetitionResultHidden<DebateEvaluationResponse>();

            bool isParticipant = session.Participants.Any(p => p.UserId == userId);
            bool isCreator = session.CreatedBy == userId;
            var linkedMatch = await _debateRepository.GetLinkedCompetitionMatchAsync(sessionId, cancellationToken);
            bool isMatchJudge = linkedMatch != null && (linkedMatch.Competition?.CreatedBy == userId || linkedMatch.AssignedJudgeUserId == userId);

            if (!isParticipant && !isCreator && !isMatchJudge)
            {
                return ApiResponse<DebateEvaluationResponse>.FailureResponse(NoReportAccessMessage, new ApiErrorDetail(DebateErrorCodes.NotParticipant));
            }

            bool hasArguments = session.DebateRounds.Any(r => r.Arguments.Any());
            if (!hasArguments)
            {
                return ApiResponse<DebateEvaluationResponse>.FailureResponse("Debate session has no submitted arguments to evaluate.");
            }

            try
            {
                var evaluation = await GetOrEvaluateSessionAsync(sessionId, cancellationToken);
                return ApiResponse<DebateEvaluationResponse>.SuccessResponse(evaluation, "Debate session evaluated and analyzed successfully.");
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to evaluate debate session {SessionId}", sessionId);
                return ApiResponse<DebateEvaluationResponse>.FailureResponse($"Failed to evaluate debate session: {ex.Message}");
            }
        }

        /// <summary>Shown to a player who asks for the AI evaluation of a competition match.</summary>
        public const string CompetitionResultHiddenMessage =
            "Cảm ơn bạn đã tham gia trận đấu! Phần chấm điểm do Ban tổ chức đảm nhận, kết quả sẽ được công bố sau.";

        /// <summary>
        /// A competition match's AI evaluation is for the organiser and the judge assigned to that match only.
        /// Everyone else (the players included) gets a thank-you. Practice rooms are not affected.
        /// </summary>
        private async Task<bool> IsCompetitionResultHiddenAsync(int sessionId, int userId, CancellationToken cancellationToken)
        {
            var linked = await _debateRepository.GetLinkedCompetitionMatchAsync(sessionId, cancellationToken);
            if (linked == null) return false;
            return linked.Competition?.CreatedBy != userId && linked.AssignedJudgeUserId != userId;
        }

        public const string NoReportAccessMessage = "Bạn không có quyền xem báo cáo của phiên tranh biện này.";

        /// <summary>
        /// FBK-07: a practice session's report is for its creator and debaters only.
        /// A competition match's report has already been limited to its organiser and judges by IsCompetitionResultHiddenAsync.
        /// </summary>
        private async Task<bool> CanSeeReportAsync(DebateSession session, int userId, CancellationToken cancellationToken)
            => userId > 0 && (session.CreatedBy == userId || session.Participants.Any(p => p.UserId == userId)
                || await _debateRepository.GetLinkedCompetitionMatchAsync(session.DebateSessionId, cancellationToken) != null);

        public const string CompetitionMatchEndedMessage = "Trận đấu đã kết thúc. Bạn có thể xem kết quả khi Ban tổ chức công bố.";

        /// <summary>A player opens the room of a competition match that is over: only the result is offered.</summary>
        private static ApiResponse<T> CompetitionMatchEnded<T>(CompetitionMatch match)
            => ApiResponse<T>.FailureResponse(CompetitionMatchEndedMessage,
                new CompetitionMatchEndedError(match.CompetitionId, match.CompetitionMatchId, match.Status));

        private static ApiResponse<T> CompetitionResultHidden<T>()
            => ApiResponse<T>.FailureResponse(CompetitionResultHiddenMessage, new ApiErrorDetail(DebateErrorCodes.CompetitionResultHidden));

        public async Task<ApiResponse<DebateEvaluationResponse>> GetSessionEvaluationAsync(
            int userId, int sessionId, CancellationToken cancellationToken = default)
        {
            var user = await _userRepository.GetByIdAsync(userId, cancellationToken);
            if (user == null)
            {
                return ApiResponse<DebateEvaluationResponse>.FailureResponse("User not found.");
            }

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<DebateEvaluationResponse>.FailureResponse("Debate session not found.");
            }

            if (session.Status == SessionStatus.Cancelled
                || session.CompletionReason == MatchCompletionReason.CancelledDueToAbandonment
                || session.CompletionReason == MatchCompletionReason.Forfeit)
            {
                return ApiResponse<DebateEvaluationResponse>.FailureResponse(
                    session.CompletionReason == MatchCompletionReason.Forfeit
                        ? "Trận đấu đã kết thúc do xử thua (Forfeit), không chấm điểm AI cho các lượt chưa diễn ra."
                        : "Trận đấu đã bị hủy do bỏ trận, không tiến hành chấm điểm AI.");
            }

            if (await IsCompetitionResultHiddenAsync(sessionId, userId, cancellationToken))
                return CompetitionResultHidden<DebateEvaluationResponse>();

            if (!await CanSeeReportAsync(session, userId, cancellationToken))
                return ApiResponse<DebateEvaluationResponse>.FailureResponse(NoReportAccessMessage, new ApiErrorDetail(DebateErrorCodes.NotParticipant));

            var existingJudgement = session.AIJudgements.OrderByDescending(j => j.CreatedAt).FirstOrDefault();
            if (existingJudgement != null)
            {
                var response = MapJudgementToResponse(existingJudgement, session);
                return ApiResponse<DebateEvaluationResponse>.SuccessResponse(response, "Evaluation details retrieved.");
            }

            if (session.Status == SessionStatus.Completed && _aiEvaluatorClient != null && session.DebateRounds.Any(r => r.Arguments.Any()))
            {
                return await EvaluateSessionAsync(userId, sessionId, cancellationToken);
            }

            return ApiResponse<DebateEvaluationResponse>.FailureResponse("No evaluation found for this debate session. Please trigger evaluation after the debate.");
        }

        public async Task<ApiResponse<SingleArgumentEvaluationResponse>> EvaluateArgumentAsync(
            int userId, int sessionId, int argumentId, CancellationToken cancellationToken = default)
        {
            if (_aiEvaluatorClient == null)
            {
                return ApiResponse<SingleArgumentEvaluationResponse>.FailureResponse("AI Evaluator service is not configured.");
            }

            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                return ApiResponse<SingleArgumentEvaluationResponse>.FailureResponse("Debate session not found.");
            }

            if (await IsCompetitionResultHiddenAsync(sessionId, userId, cancellationToken))
                return CompetitionResultHidden<SingleArgumentEvaluationResponse>();

            if (!await CanSeeReportAsync(session, userId, cancellationToken))
                return ApiResponse<SingleArgumentEvaluationResponse>.FailureResponse(NoReportAccessMessage, new ApiErrorDetail(DebateErrorCodes.NotParticipant));

            var found = session.DebateRounds
                .SelectMany(r => r.Arguments.Select(a => new { Round = r, Argument = a }))
                .FirstOrDefault(x => x.Argument.ArgumentId == argumentId);

            if (found == null)
            {
                return ApiResponse<SingleArgumentEvaluationResponse>.FailureResponse("Argument not found in this debate session.");
            }

            var round = found.Round;
            var arg = found.Argument;
            var participant = arg.Participant;

            var previousArg = round.Arguments
                .Where(a => a.SubmittedAt < arg.SubmittedAt && a.ParticipantId != arg.ParticipantId)
                .OrderByDescending(a => a.SubmittedAt)
                .FirstOrDefault();

            if (previousArg == null)
            {
                var prevRound = session.DebateRounds
                    .Where(r => r.RoundNumber < round.RoundNumber)
                    .OrderByDescending(r => r.RoundNumber)
                    .FirstOrDefault();
                previousArg = prevRound?.Arguments
                    .Where(a => a.Participant.Side != participant.Side)
                    .OrderByDescending(a => a.SubmittedAt)
                    .FirstOrDefault();
            }

            var motion = session.Topic?.Description ?? session.Topic?.Title ?? "Debate motion";
            var sideStr = (participant.Side == DebateSide.PRO || participant.Side == DebateSide.Affirmative) ? "pro" : "con";
            var stageStr = round.RoundType switch
            {
                RoundType.OPENING => "opening",
                RoundType.REBUTTAL => "rebuttal",
                RoundType.CLOSING => "closing",
                _ => "rebuttal"
            };

            var deliveryAnalytics = _argumentDeliveryAnalytics.TryGetValue(arg.ArgumentId, out var storedDa) ? storedDa : null;

            var req = new EvaluateArgumentRequest(
                Motion: motion,
                Side: sideStr,
                Stage: stageStr,
                ArgumentText: arg.Content,
                OpponentArgumentText: previousArg?.Content,
                DeliveryAnalytics: deliveryAnalytics
            );

            try
            {
                var evalResult = await _aiEvaluatorClient.EvaluateArgumentAsync(req, cancellationToken);
                if (evalResult == null)
                {
                    return ApiResponse<SingleArgumentEvaluationResponse>.FailureResponse("AI Evaluator returned an empty response.");
                }

                var response = new SingleArgumentEvaluationResponse
                {
                    ArgumentId = arg.ArgumentId,
                    SessionId = sessionId,
                    RoundNumber = round.RoundNumber,
                    Stage = stageStr,
                    Side = participant.Side.ToString(),
                    SpeakerName = participant.ParticipantType == ParticipantType.AI ? "AI Opponent" : (participant.User?.FullName ?? $"User {participant.UserId}"),
                    OverallScore = evalResult.OverallScore,
                    OverallReasoning = evalResult.OverallReasoning,
                    Criteria = evalResult.Criteria,
                    Strengths = evalResult.Strengths,
                    Weaknesses = evalResult.Weaknesses,
                    Suggestions = evalResult.Suggestions,
                    DeliveryAnalytics = evalResult.DeliveryAnalytics ?? deliveryAnalytics
                };

                return ApiResponse<SingleArgumentEvaluationResponse>.SuccessResponse(response, "Argument evaluated successfully.");
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Failed to evaluate argument {ArgumentId}", argumentId);
                return ApiResponse<SingleArgumentEvaluationResponse>.FailureResponse($"Failed to evaluate argument: {ex.Message}");
            }
        }

        /// <summary>
        /// The ONLY entry point to evaluate a session: returns the stored judgement when there is one, otherwise
        /// evaluates once. Concurrent callers (auto-evaluation of the last turn, GET /evaluation, POST /evaluate) share
        /// the running evaluation, which runs in its own DI scope (see DebateEvaluationCoordinator) and is not cancelled:
        /// <paramref name="cancellationToken"/> only stops this caller from waiting for it.
        /// </summary>
        private Task<DebateEvaluationResponse> GetOrEvaluateSessionAsync(int sessionId, CancellationToken cancellationToken)
        {
            return _evaluationCoordinator.RunOnceAsync(
                sessionId, this, service => service.GetStoredOrEvaluateAsync(sessionId), cancellationToken);
        }

        /// <summary>Auto-evaluation of a debate that just ended: fire and forget, failures are logged.</summary>
        private void StartBackgroundEvaluation(int sessionId)
        {
            _evaluationCoordinator.StartInBackground(
                sessionId, this, service => service.GetStoredOrEvaluateAsync(sessionId), _logger);
        }

        /// <summary>
        /// The topic of a new P2P / 2v2 session: the one picked by id (unknown or inactive → error), otherwise found
        /// or created by its text in the given category (a missing or unknown category → error).
        /// </summary>
        private async Task<(Topic? Topic, string? Error)> ResolveTopicAsync(
            int? topicId, string title, string description, string? category, int userId, CancellationToken cancellationToken)
        {
            if (topicId.HasValue)
            {
                var picked = await _debateRepository.GetTopicByIdAsync(topicId.Value, cancellationToken);
                return picked == null || !picked.IsActive
                    ? (null, "Debate topic not found or no longer active.")
                    : (picked, null);
            }
            var code = TopicCategories.Normalize(category);
            if (code == null)
            {
                return (null, TopicCategories.InvalidMessage);
            }
            if (_customMotionValidator != null)
            {
                var motionToCheck = !string.IsNullOrWhiteSpace(description) ? description : title;
                var validation = await _customMotionValidator.ValidateAsync(motionToCheck, code, cancellationToken);
                if (!validation.IsValid)
                {
                    return (null, validation.ErrorMessage ?? "Kiến nghị tranh biện chưa hợp lệ.");
                }
            }
            var topic = await _debateRepository.GetOrCreateTopicAsync(title.Trim(), description.Trim(), code, "Medium", userId, cancellationToken);
            return (topic, null);
        }

        /// <summary>Runs inside the coordinator, on the service of the evaluation's own scope.</summary>
        private async Task<DebateEvaluationResponse> GetStoredOrEvaluateAsync(int sessionId)
        {
            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, CancellationToken.None)
                ?? throw new InvalidOperationException("Debate session not found.");
            var existing = session.AIJudgements.OrderByDescending(j => j.CreatedAt).FirstOrDefault();
            if (existing != null)
            {
                return MapJudgementToResponse(existing, session);
            }
            return await EvaluateAndStoreSessionInternalAsync(sessionId, CancellationToken.None);
        }

        private static readonly string[] EvaluatedStages = { "opening", "rebuttal", "closing" };

        /// <summary>1-based number of a stage (opening 1, rebuttal 2, closing 3), case-insensitive; 0 if unknown.</summary>
        private static int StageNumber(string? stage)
        {
            return Array.FindIndex(EvaluatedStages, s => string.Equals(s, stage, StringComparison.OrdinalIgnoreCase)) + 1;
        }

        private static List<string> SkippedStages(List<EvaluateRoundResponse> rounds)
        {
            return EvaluatedStages.Where(stage => rounds.All(r => StageNumber(r.Stage) != StageNumber(stage))).ToList();
        }

        private static decimal AverageWithSkipped(List<EvaluateRoundResponse> rounds, List<string> skipped)
        {
            int count = rounds.Count + skipped.Count;
            return rounds.Any() && count > 0 ? rounds.Sum(r => r.RoundScore) / count : 0m;
        }

        private async Task<DebateEvaluationResponse> EvaluateAndStoreSessionInternalAsync(int sessionId, CancellationToken cancellationToken)
        {
            var session = await _debateRepository.GetSessionWithDetailsAsync(sessionId, cancellationToken);
            if (session == null)
            {
                throw new InvalidOperationException("Debate session not found.");
            }

            var linkedMatch = await _debateRepository.GetLinkedCompetitionMatchAsync(sessionId, cancellationToken);
            if (linkedMatch != null)
            {
                await _debateRepository.UpdateMatchEvaluationStartedAsync(linkedMatch.CompetitionMatchId, DateTime.UtcNow, cancellationToken);
            }

            try
            {
                var motion = DebateSideGuide.ResolveMotion(session.Topic);
                bool isRagEnabled = session.EnableRag ?? true;
                var evidenceTopic = isRagEnabled ? MapEvidenceTopic(session.Topic?.Category) : null;
                // Both sides are added up with the same weights, so the preset never favours one side
                var weightPreset = session.ScoringPreset;
                var sortedRounds = session.DebateRounds.OrderBy(r => r.RoundNumber).ToList();

                var proRoundTasks = new List<(DebateRound Round, EvaluateRoundRequest Req, Task<EvaluateRoundResponse?> Task)>();
                var conRoundTasks = new List<(DebateRound Round, EvaluateRoundRequest Req, Task<EvaluateRoundResponse?> Task)>();
                using var roundEvalThrottle = new SemaphoreSlim(3, 3);

                async Task<EvaluateRoundResponse?> EvaluateRoundWithRetryAsync(EvaluateRoundRequest req)
                {
                    await roundEvalThrottle.WaitAsync(cancellationToken);
                    try
                    {
                        for (int attempt = 1; attempt <= 2; attempt++)
                        {
                            try
                            {
                                var res = await _aiEvaluatorClient!.EvaluateRoundAsync(req, cancellationToken);
                                if (res != null) return res;
                                if (attempt == 1)
                                {
                                    await Task.Delay(800, cancellationToken);
                                }
                            }
                            catch (Exception) when (attempt == 1 && !cancellationToken.IsCancellationRequested)
                            {
                                await Task.Delay(800, cancellationToken);
                            }
                        }
                        return null;
                    }
                    finally
                    {
                        roundEvalThrottle.Release();
                    }
                }

                foreach (var round in sortedRounds)
                {
                    var roundArgs = round.Arguments.OrderBy(a => a.SubmittedAt).ToList();
                    if (!roundArgs.Any()) continue;

                    var stageStr = round.RoundType switch
                    {
                        RoundType.OPENING => "opening",
                        RoundType.REBUTTAL => "rebuttal",
                        RoundType.CLOSING => "closing",
                        _ => "rebuttal"
                    };

                    // Formulate turns for PRO evaluation
                    var proTurns = roundArgs.Select(a => new RoundTurnDto(
                        Speaker: (a.Participant.Side == DebateSide.PRO || a.Participant.Side == DebateSide.Affirmative) ? "learner" : "opponent",
                        Text: a.Content,
                        DeliveryAnalytics: _argumentDeliveryAnalytics.TryGetValue(a.ArgumentId, out var pDa) ? pDa : null
                    )).ToList();

                    if (proTurns.Any(t => t.Speaker == "learner"))
                    {
                        var proRoundReq = new EvaluateRoundRequest(
                            Motion: motion, Side: "pro", Stage: stageStr, Turns: proTurns, Topic: evidenceTopic,
                            CheckEvidence: isRagEnabled && !IsAiSide(roundArgs, isPro: true), WeightPreset: weightPreset);
                        proRoundTasks.Add((round, proRoundReq, EvaluateRoundWithRetryAsync(proRoundReq)));
                    }

                    // Formulate turns for CON evaluation
                    var conTurns = roundArgs.Select(a => new RoundTurnDto(
                        Speaker: (a.Participant.Side == DebateSide.CON || a.Participant.Side == DebateSide.Negative) ? "learner" : "opponent",
                        Text: a.Content,
                        DeliveryAnalytics: _argumentDeliveryAnalytics.TryGetValue(a.ArgumentId, out var cDa) ? cDa : null
                    )).ToList();

                    if (conTurns.Any(t => t.Speaker == "learner"))
                    {
                        var conRoundReq = new EvaluateRoundRequest(
                            Motion: motion, Side: "con", Stage: stageStr, Turns: conTurns, Topic: evidenceTopic,
                            CheckEvidence: isRagEnabled && !IsAiSide(roundArgs, isPro: false), WeightPreset: weightPreset);
                        conRoundTasks.Add((round, conRoundReq, EvaluateRoundWithRetryAsync(conRoundReq)));
                    }
                }

                await Task.WhenAll(proRoundTasks.Select(x => x.Task).Concat(conRoundTasks.Select(x => x.Task)));
                var proResults = proRoundTasks.Select(x => (x.Round, Result: x.Task.Result)).Where(x => x.Result != null).ToList();
                var conResults = conRoundTasks.Select(x => (x.Round, Result: x.Task.Result)).Where(x => x.Result != null).ToList();

                var proRounds = proResults.Select(x => x.Result!).ToList();
                var conRounds = conResults.Select(x => x.Result!).ToList();
                LogUnavailableEvidenceChecks(sessionId, "pro", proRounds);
                LogUnavailableEvidenceChecks(sessionId, "con", conRounds);

                var proSkipped = SkippedStages(proRounds);
                var conSkipped = SkippedStages(conRounds);

                var proSessionTask = proRounds.Any()
                    ? _aiEvaluatorClient!.EvaluateSessionAsync(new EvaluateSessionRequest(Motion: motion, Side: "pro", Rounds: proRounds, SkippedStages: proSkipped), cancellationToken)
                    : Task.FromResult<EvaluateSessionResponse?>(null);
                var conSessionTask = conRounds.Any()
                    ? _aiEvaluatorClient!.EvaluateSessionAsync(new EvaluateSessionRequest(Motion: motion, Side: "con", Rounds: conRounds, SkippedStages: conSkipped), cancellationToken)
                    : Task.FromResult<EvaluateSessionResponse?>(null);
                // AI practice with a priority preset: one extra coaching call per learner side, alongside the session call
                var priorityCriterion = linkedMatch == null ? ScoringPresets.PriorityCriterion(weightPreset) : null;
                var proCoachTask = CoachPriorityCriterionAsync(sessionId, priorityCriterion, IsLearnerSide(session, isPro: true),
                    proRoundTasks.Select(x => (x.Req, x.Task.Result)), cancellationToken);
                var conCoachTask = CoachPriorityCriterionAsync(sessionId, priorityCriterion, IsLearnerSide(session, isPro: false),
                    conRoundTasks.Select(x => (x.Req, x.Task.Result)), cancellationToken);
                await Task.WhenAll(proSessionTask, conSessionTask, proCoachTask, conCoachTask);
                var proSessionRes = proSessionTask.Result;
                var conSessionRes = conSessionTask.Result;

                decimal proScore = proSessionRes?.OverallScore ?? AverageWithSkipped(proRounds, proSkipped);
                decimal conScore = conSessionRes?.OverallScore ?? AverageWithSkipped(conRounds, conSkipped);

                string suggestedWinner;
                if (proScore > conScore) suggestedWinner = "PRO";
                else if (conScore > proScore) suggestedWinner = "CON";
                else suggestedWinner = "TIE";

                var winnerParticipant = session.Participants.FirstOrDefault(p =>
                    (suggestedWinner == "PRO" && (p.Side == DebateSide.PRO || p.Side == DebateSide.Affirmative)) ||
                    (suggestedWinner == "CON" && (p.Side == DebateSide.CON || p.Side == DebateSide.Negative))
                );

                decimal scoreDiff = Math.Abs(proScore - conScore);
                decimal confidence = Math.Round(Math.Min(1.0m, 0.50m + (scoreDiff / 20.0m)), 2);

                var winnerText = suggestedWinner == "TIE" ? "Kết quả hòa" : $"Phe {suggestedWinner} thắng";
                var summary = $"{winnerText} với điểm số: PRO {proScore:F1}/10 - CON {conScore:F1}/10.";
                var feedback = proSessionRes?.ProgressTrend ?? conSessionRes?.ProgressTrend ?? summary;

                var rawData = new
                {
                    ProSession = proSessionRes,
                    ConSession = conSessionRes,
                    ProRounds = proRounds,
                    ConRounds = conRounds,
                    ProPriorityCoaching = proCoachTask.Result,
                    ConPriorityCoaching = conCoachTask.Result
                };
                string rawJson = JsonSerializer.Serialize(rawData);

                var judgement = new AIJudgement
                {
                    DebateSessionId = sessionId,
                    WinnerParticipantId = winnerParticipant?.ParticipantId,
                    SuggestedWinnerSide = suggestedWinner,
                    OverallScorePro = proScore,
                    OverallScoreCon = conScore,
                    OverallScore = Math.Max(proScore, conScore),
                    ConfidenceScore = confidence,
                    OverallFeedback = feedback,
                    Summary = summary,
                    AIProvider = "Azure Container Apps - AI Evaluator",
                    AIModel = "Groq / Llama-3.3-70b-versatile",
                    RawResponseJson = rawJson,
                    CreatedAt = DateTime.UtcNow
                };

                if (linkedMatch != null)
                {
                    var activeCriteria = await _debateRepository.GetActiveCriteriaAsync(cancellationToken);
                    var proMatchParticipant = linkedMatch.Participants.FirstOrDefault(p => p.Side == "PRO");
                    var conMatchParticipant = linkedMatch.Participants.FirstOrDefault(p => p.Side == "CON");

                    if (proMatchParticipant == null || conMatchParticipant == null)
                    {
                        throw new InvalidOperationException("Linked competition match must have both PRO and CON participants.");
                    }

                    var aiJudgeScores = new List<JudgeScore>();
                    foreach (var (r, res) in proResults)
                    {
                        aiJudgeScores.AddRange(BuildAndValidateAiRoundScores(res!, r, proMatchParticipant, linkedMatch.CompetitionMatchId, activeCriteria, "PRO"));
                    }
                    foreach (var (r, res) in conResults)
                    {
                        aiJudgeScores.AddRange(BuildAndValidateAiRoundScores(res!, r, conMatchParticipant, linkedMatch.CompetitionMatchId, activeCriteria, "CON"));
                    }

                    await using var tx = await _debateRepository.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                    try
                    {
                        await _debateRepository.DeleteAiJudgeScoresAsync(linkedMatch.CompetitionMatchId, cancellationToken);
                        await _debateRepository.DeleteAIJudgementsBySessionIdAsync(sessionId, cancellationToken);

                        await _debateRepository.AddAIJudgementAsync(judgement, cancellationToken);
                        await _debateRepository.AddJudgeScoresAsync(aiJudgeScores, cancellationToken);
                        await _debateRepository.UpdateMatchEvaluationStatusAsync(linkedMatch.CompetitionMatchId, "Completed", null, cancellationToken);

                        await tx.CommitAsync(cancellationToken);
                    }
                    catch
                    {
                        await tx.RollbackAsync(cancellationToken);
                        _debateRepository.ClearChangeTracker();
                        throw;
                    }
                    await NotifyCompetitionMatchStatusAsync(sessionId); // after the commit
                    // Players learn the official result when it is confirmed; the reviewers are told it is ready
                    if (_notifications != null)
                        await _notifications.NotifyMatchAiReviewReadyAsync(linkedMatch.CompetitionMatchId, CancellationToken.None);
                }
                else
                {
                    await _debateRepository.AddAIJudgementAsync(judgement, cancellationToken);
                    if (_notifications != null)
                    {
                        var players = session.Participants
                            .Where(p => p.ParticipantType == ParticipantType.USER && p.UserId.HasValue)
                            .Select(p => p.UserId!.Value);
                        await _notifications.NotifyAsync(players, Notices.AiReportReady(sessionId, session.Topic?.Title), CancellationToken.None);
                    }
                }

                judgement.DebateSession = session;
                judgement.WinnerParticipant = winnerParticipant;

                return MapJudgementToResponse(judgement, session);
            }
            catch (Exception ex)
            {
                if (linkedMatch != null)
                {
                    await RecordEvaluationFailureAsync(linkedMatch.CompetitionMatchId, ex);
                    await NotifyCompetitionMatchStatusAsync(sessionId);
                }
                throw;
            }
        }

        /// <summary>
        /// Coaching on the priority criterion for one learner side, on the round where that criterion scored lowest
        /// (earliest round on a tie). Null when there is no priority, the side is the AI, or the call fails:
        /// the evaluation itself never fails because of it.
        /// </summary>
        private async Task<CoachingResultDto?> CoachPriorityCriterionAsync(
            int sessionId, string? priorityCriterion, bool isLearnerSide,
            IEnumerable<(EvaluateRoundRequest Req, EvaluateRoundResponse? Result)> rounds, CancellationToken cancellationToken)
        {
            if (priorityCriterion == null || !isLearnerSide) return null;
            var weakest = rounds
                .Where(x => x.Result?.Criteria != null)
                .Select(x => (x.Req, Result: x.Result!, Score: x.Result!.Criteria
                    .FirstOrDefault(c => string.Equals(c.Name, priorityCriterion, StringComparison.OrdinalIgnoreCase))?.Score))
                .Where(x => x.Score.HasValue)
                .OrderBy(x => x.Score)
                .ThenBy(x => StageNumber(x.Result.Stage))
                .FirstOrDefault();
            if (weakest.Req == null) return null;

            try
            {
                // Its own time limit: a slow coach call must not hold up the result
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(PriorityCoachingTimeout);
                var res = await _aiEvaluatorClient!.CoachRoundAsync(new RoundCoachingRequest(weakest.Req, weakest.Result), timeoutCts.Token);
                return res == null ? null : res with { RawModelOutput = null };
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                _logger?.LogWarning(ex, "Priority coaching skipped for session {SessionId} ({Criterion}).", sessionId, priorityCriterion);
                return null;
            }
        }

        private static readonly TimeSpan PriorityCoachingTimeout = TimeSpan.FromSeconds(60);

        private static bool IsLearnerSide(DebateSession session, bool isPro)
        {
            return session.Participants.Any(p => p.ParticipantType == ParticipantType.USER && (isPro
                ? p.Side == DebateSide.PRO || p.Side == DebateSide.Affirmative
                : p.Side == DebateSide.CON || p.Side == DebateSide.Negative));
        }

        private static CoachingResultDto? ReadPriorityCoaching(JsonElement root, string property)
        {
            if (!root.TryGetProperty(property, out var el) || el.ValueKind != JsonValueKind.Object) return null;
            try { return JsonSerializer.Deserialize<CoachingResultDto>(el.GetRawText()); }
            catch (JsonException) { return null; }
        }

        private async Task RecordEvaluationFailureAsync(int matchId, Exception ex)
        {
            string status = (ex is TimeoutException or TaskCanceledException) ? "TimedOut" : "Failed";
            string error = ex.Message;

            try
            {
                if (_evaluationCoordinator?.ScopeFactory != null)
                {
                    await using var scope = _evaluationCoordinator.ScopeFactory.CreateAsyncScope();
                    var freshRepo = scope.ServiceProvider.GetRequiredService<IDebateRepository>();
                    await freshRepo.UpdateMatchEvaluationStatusAsync(matchId, status, error, CancellationToken.None);
                    return;
                }
            }
            catch
            {
                // Ignore and fall back to direct update
            }

            try
            {
                _debateRepository.ClearChangeTracker();
                await _debateRepository.UpdateMatchEvaluationStatusAsync(matchId, status, error, CancellationToken.None);
            }
            catch (Exception dbEx)
            {
                _logger?.LogError(dbEx, "Failed to record evaluation failure status for match {MatchId}.", matchId);
            }
        }

        private static DebateCriteria? ResolveCriterion(CriterionScoreDto dto, IReadOnlyList<DebateCriteria> activeCriteria)
        {
            if (!string.IsNullOrWhiteSpace(dto.Code))
            {
                var matchedByCode = activeCriteria.FirstOrDefault(c =>
                    string.Equals(c.CriterionCode, dto.Code.Trim(), StringComparison.OrdinalIgnoreCase));
                if (matchedByCode != null) return matchedByCode;
            }

            if (string.IsNullOrWhiteSpace(dto.Name)) return null;

            var normalized = dto.Name.Trim().ToLowerInvariant();
            string? targetCode = normalized switch
            {
                "logic" => "LOGIC",
                "evidence" => "EVIDENCE",
                "relevance" => "RELEVANCE",
                "structure" => "STRUCTURE",
                "persuasiveness" => "PERSUASIVENESS",
                _ => null
            };

            if (targetCode != null)
            {
                var matchedByTarget = activeCriteria.FirstOrDefault(c =>
                    string.Equals(c.CriterionCode, targetCode, StringComparison.OrdinalIgnoreCase));
                if (matchedByTarget != null) return matchedByTarget;
            }

            return activeCriteria.FirstOrDefault(c =>
                string.Equals(c.CriteriaName, dto.Name.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private static List<JudgeScore> BuildAndValidateAiRoundScores(
            EvaluateRoundResponse roundResponse,
            DebateRound round,
            MatchParticipant participant,
            int matchId,
            IReadOnlyList<DebateCriteria> activeCriteria,
            string side)
        {
            if (roundResponse.Criteria == null || roundResponse.Criteria.Count == 0)
            {
                throw new InvalidOperationException($"AI evaluation returned empty criteria for Round {round.RoundNumber}, Side {side}.");
            }

            var scores = new List<JudgeScore>();
            var usedCriteriaIds = new HashSet<int>();

            foreach (var cDto in roundResponse.Criteria)
            {
                var criterion = ResolveCriterion(cDto, activeCriteria);
                if (criterion == null)
                {
                    throw new InvalidOperationException($"AI evaluation returned unknown criterion '{cDto.Name}' (code: '{cDto.Code}') for Round {round.RoundNumber}, Side {side}.");
                }

                if (!usedCriteriaIds.Add(criterion.CriteriaId))
                {
                    throw new InvalidOperationException($"AI evaluation returned duplicate criterion '{criterion.CriteriaName}' for Round {round.RoundNumber}, Side {side}.");
                }

                if (cDto.Score < 1 || cDto.Score > 5)
                {
                    throw new InvalidOperationException($"AI evaluation returned invalid score {cDto.Score} for criterion '{criterion.CriteriaName}' in Round {round.RoundNumber}, Side {side}. Score must be between 1 and 5.");
                }

                scores.Add(new JudgeScore
                {
                    CompetitionMatchId = matchId,
                    JudgeUserId = null,
                    MatchParticipantId = participant.MatchParticipantId,
                    CriteriaId = criterion.CriteriaId,
                    DebateRoundId = round.RoundId,
                    ScoreSource = "AI",
                    Score = cDto.Score,
                    Feedback = cDto.Reasoning,
                    CreatedAt = DateTime.UtcNow
                });
            }

            if (scores.Count != activeCriteria.Count)
            {
                throw new InvalidOperationException($"AI evaluation returned incomplete criteria set ({scores.Count}/{activeCriteria.Count}) for Round {round.RoundNumber}, Side {side}.");
            }

            return scores;
        }

        private DebateEvaluationResponse MapJudgementToResponse(AIJudgement judgement, DebateSession session)
        {
            var proParticipant = session.Participants.FirstOrDefault(p => p.Side == DebateSide.PRO || p.Side == DebateSide.Affirmative);
            var conParticipant = session.Participants.FirstOrDefault(p => p.Side == DebateSide.CON || p.Side == DebateSide.Negative);
            var winnerParticipant = judgement.WinnerParticipant ?? session.Participants.FirstOrDefault(p => p.ParticipantId == judgement.WinnerParticipantId);

            ParticipantEvaluationDto? proEval = null;
            ParticipantEvaluationDto? conEval = null;

            if (!string.IsNullOrEmpty(judgement.RawResponseJson))
            {
                try
                {
                    using var doc = JsonDocument.Parse(judgement.RawResponseJson);
                    var root = doc.RootElement;

                    if (root.TryGetProperty("ProSession", out var proSessionEl) && proSessionEl.ValueKind == JsonValueKind.Object)
                    {
                        var proSession = JsonSerializer.Deserialize<EvaluateSessionResponse>(proSessionEl.GetRawText());
                        List<EvaluateRoundResponse>? proRounds = null;
                        if (root.TryGetProperty("ProRounds", out var proRoundsEl) && proRoundsEl.ValueKind == JsonValueKind.Array)
                        {
                            proRounds = JsonSerializer.Deserialize<List<EvaluateRoundResponse>>(proRoundsEl.GetRawText());
                        }

                        if (proSession != null)
                        {
                            proEval = new ParticipantEvaluationDto
                            {
                                Side = "PRO",
                                SpeakerName = proParticipant?.ParticipantType == ParticipantType.AI ? "AI Opponent" : (proParticipant?.User?.FullName ?? "User PRO"),
                                OverallScore = proSession.OverallScore,
                                StageBreakdown = proSession.StageBreakdown ?? new(),
                                SkippedStages = proSession.SkippedStages ?? new(),
                                ProgressTrend = proSession.ProgressTrend ?? string.Empty,
                                Strengths = proSession.OverallStrengths ?? new(),
                                Weaknesses = proSession.OverallWeaknesses ?? new(),
                                Suggestions = proSession.OverallSuggestions ?? new(),
                                RoundEvaluations = MapRoundDetails(proRounds),
                                CriteriaSummary = proSession.CriteriaSummary ?? new(),
                                PriorityCoaching = ReadPriorityCoaching(root, "ProPriorityCoaching")
                            };
                        }
                    }

                    if (root.TryGetProperty("ConSession", out var conSessionEl) && conSessionEl.ValueKind == JsonValueKind.Object)
                    {
                        var conSession = JsonSerializer.Deserialize<EvaluateSessionResponse>(conSessionEl.GetRawText());
                        List<EvaluateRoundResponse>? conRounds = null;
                        if (root.TryGetProperty("ConRounds", out var conRoundsEl) && conRoundsEl.ValueKind == JsonValueKind.Array)
                        {
                            conRounds = JsonSerializer.Deserialize<List<EvaluateRoundResponse>>(conRoundsEl.GetRawText());
                        }

                        if (conSession != null)
                        {
                            conEval = new ParticipantEvaluationDto
                            {
                                Side = "CON",
                                SpeakerName = conParticipant?.ParticipantType == ParticipantType.AI ? "AI Opponent" : (conParticipant?.User?.FullName ?? "User CON"),
                                OverallScore = conSession.OverallScore,
                                StageBreakdown = conSession.StageBreakdown ?? new(),
                                SkippedStages = conSession.SkippedStages ?? new(),
                                ProgressTrend = conSession.ProgressTrend ?? string.Empty,
                                Strengths = conSession.OverallStrengths ?? new(),
                                Weaknesses = conSession.OverallWeaknesses ?? new(),
                                Suggestions = conSession.OverallSuggestions ?? new(),
                                RoundEvaluations = MapRoundDetails(conRounds),
                                CriteriaSummary = conSession.CriteriaSummary ?? new(),
                                PriorityCoaching = ReadPriorityCoaching(root, "ConPriorityCoaching")
                            };
                        }
                    }
                }
                catch
                {
                    // Fallback to basic summary if JSON parsing has issues
                }
            }

            return new DebateEvaluationResponse
            {
                JudgementId = judgement.JudgementId,
                SessionId = judgement.DebateSessionId,
                SuggestedWinnerSide = judgement.SuggestedWinnerSide ?? "TIE",
                WinnerParticipantId = judgement.WinnerParticipantId,
                WinnerSpeakerName = winnerParticipant?.ParticipantType == ParticipantType.AI ? "AI Opponent" : (winnerParticipant?.User?.FullName ?? (judgement.WinnerParticipantId.HasValue ? $"User {judgement.WinnerParticipantId}" : null)),
                OverallScorePro = judgement.OverallScorePro,
                OverallScoreCon = judgement.OverallScoreCon,
                OverallScore = judgement.OverallScore,
                ConfidenceScore = judgement.ConfidenceScore,
                Summary = judgement.Summary,
                OverallFeedback = judgement.OverallFeedback,
                AIProvider = judgement.AIProvider,
                AIModel = judgement.AIModel,
                EvaluatedAt = judgement.CreatedAt,
                ProEvaluation = proEval,
                ConEvaluation = conEval
            };
        }

        // Topic.Category -> chu de kho fact cua AI Evaluator; ngoai 3 danh muc (education, technology, society) thi null (evaluator khong kiem chung)
        private static readonly JsonSerializerOptions _deliveryJsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        private static string? SerializeDeliveryAnalytics(DeliveryAnalyticsDto? dto)
        {
            if (dto == null) return null;
            try { return JsonSerializer.Serialize(dto, _deliveryJsonOptions); }
            catch { return null; }
        }

        private static DeliveryAnalyticsDto? DeserializeDeliveryAnalytics(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JsonSerializer.Deserialize<DeliveryAnalyticsDto>(json, _deliveryJsonOptions); }
            catch { return null; }
        }

        public static string? MapEvidenceTopic(string? category)
        {
            return TopicCategories.EvidenceTopic(category);
        }

        // Phe dang cham la AI (AI practice) thi khong kiem chung so lieu cua phe do
        private static bool IsAiSide(IEnumerable<Argument> roundArgs, bool isPro)
        {
            var sideArgs = roundArgs.Where(a => isPro
                ? a.Participant.Side == DebateSide.PRO || a.Participant.Side == DebateSide.Affirmative
                : a.Participant.Side == DebateSide.CON || a.Participant.Side == DebateSide.Negative).ToList();
            return sideArgs.Any() && sideArgs.All(a => a.Participant.ParticipantType == ParticipantType.AI);
        }

        // error cua evidence_check chi giu trong RawResponseJson va log, khong tra ve FE
        private void LogUnavailableEvidenceChecks(int sessionId, string side, List<EvaluateRoundResponse> rounds)
        {
            foreach (var round in rounds)
            {
                foreach (var check in round.EvidenceChecks ?? new())
                {
                    if (check?.EvidenceCheck?.Error != null)
                    {
                        _logger?.LogWarning(
                            "Evidence check unavailable for session {SessionId}, side {Side}, stage {Stage}, turn {TurnIndex}: {Error}",
                            sessionId, side, round.Stage, check.TurnIndex, check.EvidenceCheck.Error);
                    }
                }
            }
        }

        private static List<RoundEvaluationDetailDto> MapRoundDetails(List<EvaluateRoundResponse>? rounds)
        {
            return rounds?.Select((r, idx) => new RoundEvaluationDetailDto
            {
                // By stage, not by position: a side that skipped a stage keeps the other rounds' numbers
                RoundNumber = StageNumber(r.Stage) is var stageNumber && stageNumber > 0 ? stageNumber : idx + 1,
                Stage = r.Stage,
                RoundScore = r.RoundScore,
                ConsistencyNote = r.ConsistencyNote,
                Criteria = r.Criteria ?? new(),
                Strengths = r.Strengths ?? new(),
                Weaknesses = r.Weaknesses ?? new(),
                Suggestions = r.Suggestions ?? new(),
                // Judgement cu khong co evidence_checks -> null; turn thieu evidence_check (JSON hong) bi bo qua
                EvidenceChecks = r.EvidenceChecks?.Where(c => c?.EvidenceCheck != null).Select(MapTurnEvidenceCheck).ToList(),
                EvidenceScoreBefore = r.EvidenceScoreBefore,
                EvidenceScoreAfter = r.EvidenceScoreAfter,
                EvidenceRuleApplied = r.EvidenceRuleApplied
            }).ToList() ?? new();
        }

        // Bo field error (chi nam trong RawResponseJson va log)
        private static TurnEvidenceCheckResponse MapTurnEvidenceCheck(TurnEvidenceCheckDto check)
        {
            var summary = check.EvidenceCheck;
            return new TurnEvidenceCheckResponse
            {
                TurnIndex = check.TurnIndex,
                Excerpt = check.Excerpt ?? string.Empty,
                EvidenceCheck = new EvidenceCheckResponse
                {
                    Status = summary.Status ?? string.Empty,
                    Claims = summary.Claims?.Where(c => c != null).Select(c => new EvidenceClaimResponse
                    {
                        Claim = c.Claim ?? string.Empty,
                        Label = c.Label ?? string.Empty,
                        Reason = c.Reason ?? string.Empty,
                        Citations = c.Citations?.Where(f => f != null).Select(f => new EvidenceCitationResponse
                        {
                            FactId = f.FactId ?? string.Empty,
                            Content = f.Content ?? string.Empty,
                            Citation = f.Citation,
                            Stance = f.Stance
                        }).ToList() ?? new()
                    }).ToList() ?? new(),
                    Counts = summary.Counts ?? new(),
                    EvidenceScoreBefore = summary.EvidenceScoreBefore,
                    EvidenceScoreAfter = summary.EvidenceScoreAfter,
                    RuleApplied = summary.RuleApplied ?? string.Empty,
                    Version = summary.Version
                }
            };
        }

        #endregion
    }

    internal class SideSwapRequestModel
    {
        public int SessionId { get; set; }
        public int RequesterUserId { get; set; }
        public string? RequesterName { get; set; }
        public DebateSide RequesterSide { get; set; }
        public int TargetUserId { get; set; }
        public string? TargetName { get; set; }
        public DebateSide TargetSide { get; set; }
        public DateTime CreatedAt { get; set; }
    }
}
