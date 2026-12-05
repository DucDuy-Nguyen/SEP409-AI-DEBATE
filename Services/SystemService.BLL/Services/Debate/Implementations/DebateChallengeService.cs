using SystemService.DAL.Entities.Identity;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Repositories.Debate.Interfaces;
using SystemService.DAL.Repositories.Identity.Interfaces;

namespace SystemService.BLL.Services.Debate.Implementations
{
    public class DebateChallengeService : IDebateChallengeService
    {
        private readonly IDebateChallengeRepository _challengeRepository;
        private readonly IDebateRepository _debateRepository;
        private readonly IUserRepository _userRepository;
        private readonly INotificationService? _notifications;
        private readonly IDebateRealtimeNotifier? _realtimeNotifier;
        private readonly TimeSpan _waitingRoomExpiry;

        public DebateChallengeService(
            IDebateChallengeRepository challengeRepository,
            IDebateRepository debateRepository,
            IUserRepository userRepository,
            INotificationService? notifications = null,
            IDebateRealtimeNotifier? realtimeNotifier = null,
            Microsoft.Extensions.Configuration.IConfiguration? configuration = null)
        {
            _challengeRepository = challengeRepository;
            _debateRepository = debateRepository;
            _userRepository = userRepository;
            _notifications = notifications;
            _realtimeNotifier = realtimeNotifier;
            var expiryMins = 30;
            if (configuration != null &&
                int.TryParse(configuration["Debate:P2pWaitingExpiryMinutes"], out var parsed) &&
                parsed >= 1 && parsed <= 1440)
            {
                expiryMins = parsed;
            }
            _waitingRoomExpiry = TimeSpan.FromMinutes(expiryMins);
        }

        public async Task<ApiResponse<ChallengeResponse>> CreateChallengeAsync(
            int challengerUserId, CreateChallengeRequest request, CancellationToken cancellationToken = default)
        {
            if (UserCodes.Normalize(request.ChallengedUserCode) is string challengedCode)
            {
                var byCode = await _userRepository.GetByUserCodeAsync(challengedCode, cancellationToken);
                if (byCode == null)
                {
                    return ApiResponse<ChallengeResponse>.FailureResponse("Không tìm thấy người dùng có ID này.");
                }
                request.ChallengedUserId = byCode.UserId;
            }

            if (challengerUserId == request.ChallengedUserId)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse("You cannot challenge yourself.");
            }

            var challenger = await _userRepository.GetByIdAsync(challengerUserId, cancellationToken);
            var challenged = await _userRepository.GetByIdAsync(request.ChallengedUserId, cancellationToken);

            if (challenger == null || challenged == null)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse("Challenger or challenged user not found.");
            }

            var hasPending = await _challengeRepository.HasPendingChallengeBetweenUsersAsync(
                challengerUserId, request.ChallengedUserId, cancellationToken);

            if (hasPending)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse("A pending challenge already exists between these users.");
            }

            // The topic picked from the list; free text only with a category (no catch-all "General" topic)
            Topic? topic;
            if (request.TopicId.HasValue)
            {
                topic = await _debateRepository.GetTopicByIdAsync(request.TopicId.Value, cancellationToken);
                if (topic == null || !topic.IsActive)
                {
                    return ApiResponse<ChallengeResponse>.FailureResponse("Debate topic not found or no longer active.");
                }
            }
            else
            {
                var category = TopicCategories.Normalize(request.Category);
                if (category == null)
                {
                    return ApiResponse<ChallengeResponse>.FailureResponse(TopicCategories.InvalidMessage);
                }
                topic = await _debateRepository.GetOrCreateTopicAsync(
                    request.Topic.Trim(), null, category, "Medium", challengerUserId, cancellationToken);
            }

            var challenge = new DebateChallenge
            {
                ChallengerUserId = challengerUserId,
                ChallengedUserId = request.ChallengedUserId,
                TopicId = topic.TopicId,
                PreferredSide = request.ChallengerPreferredSide,
                TurnTimeLimitSeconds = request.TurnTimeLimitSeconds,
                Status = ChallengeStatus.Pending,
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = request.ExpiresAt ?? DateTime.UtcNow.AddDays(1)
            };

            await _challengeRepository.AddChallengeAsync(challenge, cancellationToken);

            var fullChallenge = await _challengeRepository.GetChallengeWithDetailsAsync(challenge.ChallengeId, cancellationToken);
            var dto = BuildChallengeResponse(fullChallenge!);
            if (_notifications != null)
                await _notifications.NotifyAsync(challenge.ChallengedUserId,
                    Notices.ChallengeReceived(challenge.ChallengeId, challenger.FullName, topic.Title, challenger.UserId, challenger.AvatarUrl, "1v1"), cancellationToken);
            if (_realtimeNotifier != null)
                await _realtimeNotifier.NotifyChallengeUpdatedAsync(
                    new[] { challenge.ChallengerUserId, challenge.ChallengedUserId }, dto, "Created", cancellationToken);
            return ApiResponse<ChallengeResponse>.SuccessResponse(dto, "Đã gửi lời mời thách đấu thành công.");
        }

        public async Task<ApiResponse<List<ChallengeResponse>>> GetReceivedChallengesAsync(int userId, CancellationToken cancellationToken = default)
        {
            var challenges = await _challengeRepository.GetReceivedChallengesAsync(userId, cancellationToken);
            await SyncAndExpireChallengesAsync(challenges, cancellationToken);

            var responses = challenges.Select(BuildChallengeResponse).ToList();
            return ApiResponse<List<ChallengeResponse>>.SuccessResponse(responses, "Received challenges retrieved.");
        }

        public async Task<ApiResponse<List<ChallengeResponse>>> GetSentChallengesAsync(int userId, CancellationToken cancellationToken = default)
        {
            var challenges = await _challengeRepository.GetSentChallengesAsync(userId, cancellationToken);
            await SyncAndExpireChallengesAsync(challenges, cancellationToken);

            var responses = challenges.Select(BuildChallengeResponse).ToList();
            return ApiResponse<List<ChallengeResponse>>.SuccessResponse(responses, "Sent challenges retrieved.");
        }

        public async Task<ApiResponse<ChallengeResponse>> GetChallengeByIdAsync(int userId, int challengeId, CancellationToken cancellationToken = default)
        {
            var challenge = await _challengeRepository.GetChallengeWithDetailsAsync(challengeId, cancellationToken);
            if (challenge == null)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse("Không tìm thấy lời mời thách đấu.");
            }

            if (challenge.ChallengerUserId != userId && challenge.ChallengedUserId != userId)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse("Bạn không có quyền xem lời mời thách đấu này.");
            }

            await SyncAndExpireChallengeAsync(challenge, cancellationToken);

            return ApiResponse<ChallengeResponse>.SuccessResponse(BuildChallengeResponse(challenge), "Challenge retrieved.");
        }

        public async Task<ApiResponse<ChallengeResponse>> AcceptChallengeAsync(
            int userId, int challengeId, CancellationToken cancellationToken = default)
        {
            using var transaction = await _debateRepository.BeginTransactionAsync(cancellationToken);
            try
            {
                var challenge = await _challengeRepository.GetChallengeWithDetailsAsync(challengeId, cancellationToken);
                if (challenge == null)
                {
                    return ApiResponse<ChallengeResponse>.FailureResponse("Challenge not found.");
                }

                if (challenge.ChallengedUserId != userId)
                {
                    return ApiResponse<ChallengeResponse>.FailureResponse("Only the challenged user can accept this challenge.");
                }

                await SyncAndExpireChallengeAsync(challenge, cancellationToken);

                if (challenge.Status != ChallengeStatus.Pending)
                {
                    return ApiResponse<ChallengeResponse>.FailureResponse($"Không thể chấp nhận lời mời vì trạng thái hiện tại là '{challenge.Status}'.");
                }

                var challengedSide = (challenge.PreferredSide == DebateSide.PRO || challenge.PreferredSide == DebateSide.Affirmative)
                    ? DebateSide.CON : DebateSide.PRO;

                var format = await _debateRepository.GetFormatByNameAsync("1 vs 1", cancellationToken)
                    ?? await _debateRepository.GetFormatByIdAsync(2, cancellationToken)
                    ?? new DebateFormat { FormatId = 2, FormatName = "1 vs 1" };

                var session = new DebateSession
                {
                    TopicId = challenge.TopicId,
                    FormatId = format.FormatId,
                    Status = SessionStatus.InProgress,
                    CreatedBy = challenge.ChallengerUserId,
                    CreatedAt = DateTime.UtcNow,
                    StartTime = DateTime.UtcNow
                };

                session.Participants.Add(new DebateParticipant
                {
                    UserId = challenge.ChallengerUserId,
                    ParticipantType = ParticipantType.USER,
                    Side = challenge.PreferredSide,
                    JoinedAt = DateTime.UtcNow
                });

                session.Participants.Add(new DebateParticipant
                {
                    UserId = challenge.ChallengedUserId,
                    ParticipantType = ParticipantType.USER,
                    Side = challengedSide,
                    JoinedAt = DateTime.UtcNow
                });

                CreateStandardRounds(session);
                if (challenge.TurnTimeLimitSeconds >= 30 && challenge.TurnTimeLimitSeconds <= 360)
                {
                    session.RoundDurationSeconds = challenge.TurnTimeLimitSeconds;
                }

                await _debateRepository.AddSessionAsync(session, cancellationToken);

                challenge.Status = ChallengeStatus.Accepted;
                challenge.DebateSessionId = session.DebateSessionId;
                challenge.RespondedAt = DateTime.UtcNow;

                await _challengeRepository.UpdateChallengeAsync(challenge, cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                if (_notifications != null)
                    await _notifications.NotifyAsync(challenge.ChallengerUserId,
                        Notices.ChallengeAccepted(challenge.ChallengeId, session.DebateSessionId, challenge.ChallengedUser?.FullName, challenge.ChallengedUserId, challenge.ChallengedUser?.AvatarUrl, session.RoomCode, "1v1"), cancellationToken);

                var updatedChallenge = await _challengeRepository.GetChallengeWithDetailsAsync(challengeId, cancellationToken);
                var dto = BuildChallengeResponse(updatedChallenge!);
                if (_realtimeNotifier != null)
                    await _realtimeNotifier.NotifyChallengeUpdatedAsync(
                        new[] { challenge.ChallengerUserId, challenge.ChallengedUserId }, dto, "Accepted", cancellationToken);
                return ApiResponse<ChallengeResponse>.SuccessResponse(dto, "Đã chấp nhận thách đấu và tạo phòng tranh biện 1v1!");
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync(cancellationToken);
                return ApiResponse<ChallengeResponse>.FailureResponse($"Failed to accept challenge: {ex.Message}");
            }
        }

        public async Task<ApiResponse<ChallengeResponse>> RejectChallengeAsync(
            int userId, int challengeId, CancellationToken cancellationToken = default)
        {
            var challenge = await _challengeRepository.GetChallengeWithDetailsAsync(challengeId, cancellationToken);
            if (challenge == null)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse("Challenge not found.");
            }

            if (challenge.ChallengedUserId != userId)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse("Only the challenged user can reject this challenge.");
            }

            await SyncAndExpireChallengeAsync(challenge, cancellationToken);

            if (challenge.Status != ChallengeStatus.Pending)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse($"Không thể từ chối lời mời vì trạng thái hiện tại là '{challenge.Status}'.");
            }

            challenge.Status = ChallengeStatus.Rejected;
            challenge.RespondedAt = DateTime.UtcNow;

            await _challengeRepository.UpdateChallengeAsync(challenge, cancellationToken);
            var dto = BuildChallengeResponse(challenge);
            if (_notifications != null)
                await _notifications.NotifyAsync(challenge.ChallengerUserId,
                    Notices.ChallengeDeclined(challenge.ChallengeId, challenge.ChallengedUser?.FullName, challenge.ChallengedUserId, challenge.ChallengedUser?.AvatarUrl, "1v1"), cancellationToken);
            if (_realtimeNotifier != null)
                await _realtimeNotifier.NotifyChallengeUpdatedAsync(
                    new[] { challenge.ChallengerUserId, challenge.ChallengedUserId }, dto, "Rejected", cancellationToken);

            return ApiResponse<ChallengeResponse>.SuccessResponse(dto, "Đã từ chối lời mời thách đấu.");
        }

        public async Task<ApiResponse<ChallengeResponse>> CancelChallengeAsync(
            int userId, int challengeId, CancellationToken cancellationToken = default)
        {
            var challenge = await _challengeRepository.GetChallengeWithDetailsAsync(challengeId, cancellationToken);
            if (challenge == null)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse("Không tìm thấy lời mời thách đấu.");
            }

            if (challenge.ChallengerUserId != userId)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse("Chỉ người gửi mới có thể hủy lời mời này.");
            }

            await SyncAndExpireChallengeAsync(challenge, cancellationToken);

            if (challenge.Status != ChallengeStatus.Pending)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse($"Không thể hủy lời mời vì trạng thái hiện tại là '{challenge.Status}'.");
            }

            challenge.Status = ChallengeStatus.Cancelled;
            challenge.RespondedAt = DateTime.UtcNow;

            await _challengeRepository.UpdateChallengeAsync(challenge, cancellationToken);
            var dto = BuildChallengeResponse(challenge);
            if (_notifications != null)
                await _notifications.NotifyAsync(challenge.ChallengedUserId,
                    Notices.ChallengeCancelled(challenge.ChallengeId, challenge.ChallengerUser?.FullName), cancellationToken);
            if (_realtimeNotifier != null)
                await _realtimeNotifier.NotifyChallengeUpdatedAsync(
                    new[] { challenge.ChallengerUserId, challenge.ChallengedUserId }, dto, "Cancelled", cancellationToken);

            return ApiResponse<ChallengeResponse>.SuccessResponse(dto, "Đã hủy lời mời thách đấu.");
        }

        #region Helpers

        private async Task SyncAndExpireChallengeAsync(DebateChallenge challenge, CancellationToken cancellationToken)
        {
            var now = DateTime.UtcNow;

            // 1. Pending challenge past ExpiresAt -> Expired
            if (challenge.Status == ChallengeStatus.Pending && challenge.ExpiresAt.HasValue && challenge.ExpiresAt.Value <= now)
            {
                challenge.Status = ChallengeStatus.Expired;
                await _challengeRepository.UpdateChallengeAsync(challenge, cancellationToken);
                if (_realtimeNotifier != null)
                {
                    await _realtimeNotifier.NotifyChallengeUpdatedAsync(
                        new[] { challenge.ChallengerUserId, challenge.ChallengedUserId },
                        BuildChallengeResponse(challenge),
                        "Expired",
                        cancellationToken);
                }
                return;
            }

            // 2. Legacy / out-of-sync Accepted challenge whose DebateSession is already Cancelled -> sync to Cancelled
            if (challenge.Status == ChallengeStatus.Accepted &&
                challenge.DebateSession != null &&
                challenge.DebateSession.Status == SessionStatus.Cancelled)
            {
                challenge.Status = ChallengeStatus.Cancelled;
                await _challengeRepository.UpdateChallengeAsync(challenge, cancellationToken);
                return;
            }

            // 3. Accepted P2P challenge whose session is still Waiting beyond configured expiry window -> expire both
            if (challenge.Status == ChallengeStatus.Accepted &&
                challenge.DebateSession != null &&
                challenge.DebateSession.Status == SessionStatus.Waiting)
            {
                var refTime = challenge.RespondedAt ?? challenge.DebateSession.CreatedAt;
                if (now - refTime > _waitingRoomExpiry)
                {
                    challenge.DebateSession.Status = SessionStatus.Cancelled;
                    challenge.DebateSession.EndTime = now;
                    challenge.DebateSession.UpdatedAt = now;
                    await _debateRepository.UpdateSessionAsync(challenge.DebateSession, cancellationToken);

                    challenge.Status = ChallengeStatus.Expired;
                    await _challengeRepository.UpdateChallengeAsync(challenge, cancellationToken);

                    if (_realtimeNotifier != null)
                    {
                        await _realtimeNotifier.NotifySessionStatusChangedAsync(
                            challenge.DebateSession.DebateSessionId,
                            SessionStatus.Cancelled.ToString(),
                            "Phòng chờ đã hết thời gian hợp lệ.",
                            cancellationToken);
                        await _realtimeNotifier.NotifyChallengeUpdatedAsync(
                            new[] { challenge.ChallengerUserId, challenge.ChallengedUserId },
                            BuildChallengeResponse(challenge),
                            "Expired",
                            cancellationToken);
                    }
                }
            }
        }

        private async Task SyncAndExpireChallengesAsync(List<DebateChallenge> challenges, CancellationToken cancellationToken)
        {
            foreach (var c in challenges)
            {
                await SyncAndExpireChallengeAsync(c, cancellationToken);
            }
        }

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
                    // the accepted challenge starts at once: Round 1 after the preparation minute
                    StartTime = roundNumber == 1 ? DebatePreparation.RoundStart(DateTime.UtcNow) : null
                });
            }
        }

        public static ChallengeResponse BuildChallengeResponse(DebateChallenge c)
        {
            var sessionStatus = c.DebateSession?.Status;
            var effectiveChallengeStatus = c.Status;
            string effectiveStatus;
            bool canEnterRoom = false;
            bool canRematch = false;

            if (c.Status == ChallengeStatus.Accepted)
            {
                if (sessionStatus == SessionStatus.Cancelled || !c.DebateSessionId.HasValue)
                {
                    effectiveChallengeStatus = ChallengeStatus.Cancelled;
                    effectiveStatus = "Cancelled";
                    canRematch = true;
                }
                else if (sessionStatus == SessionStatus.Completed)
                {
                    effectiveStatus = "Completed";
                }
                else if (sessionStatus == SessionStatus.Waiting)
                {
                    effectiveStatus = "Waiting";
                    canEnterRoom = true;
                }
                else if (sessionStatus == SessionStatus.InProgress)
                {
                    effectiveStatus = "InProgress";
                    canEnterRoom = true;
                }
                else
                {
                    effectiveStatus = "Accepted";
                    canEnterRoom = c.DebateSessionId.HasValue;
                }
            }
            else if (c.Status == ChallengeStatus.Expired)
            {
                effectiveStatus = "Expired";
                canRematch = true;
            }
            else if (c.Status == ChallengeStatus.Cancelled)
            {
                effectiveStatus = "Cancelled";
                canRematch = true;
            }
            else if (c.Status == ChallengeStatus.Rejected)
            {
                effectiveStatus = "Rejected";
                canRematch = true;
            }
            else
            {
                effectiveStatus = "Pending";
            }

            return new ChallengeResponse
            {
                ChallengeId = c.ChallengeId,
                Challenger = new ChallengeUserSummaryDto
                {
                    UserId = c.ChallengerUserId,
                    UserCode = c.ChallengerUser?.UserCode,
                    FullName = c.ChallengerUser?.FullName ?? "User " + c.ChallengerUserId,
                    Email = c.ChallengerUser?.Email ?? string.Empty
                },
                Challenged = new ChallengeUserSummaryDto
                {
                    UserId = c.ChallengedUserId,
                    UserCode = c.ChallengedUser?.UserCode,
                    FullName = c.ChallengedUser?.FullName ?? "User " + c.ChallengedUserId,
                    Email = c.ChallengedUser?.Email ?? string.Empty
                },
                TopicId = c.TopicId,
                Topic = c.Topic?.Title ?? string.Empty,
                ChallengerPreferredSide = c.PreferredSide,
                TurnTimeLimitSeconds = c.TurnTimeLimitSeconds,
                Status = effectiveChallengeStatus,
                DebateSessionId = c.DebateSessionId,
                SessionStatus = sessionStatus,
                EffectiveStatus = effectiveStatus,
                CanEnterRoom = canEnterRoom,
                CanRematch = canRematch,
                CreatedAt = c.CreatedAt,
                RespondedAt = c.RespondedAt,
                ExpiresAt = c.ExpiresAt
            };
        }

        private ChallengeResponse MapToChallengeResponse(DebateChallenge c) => BuildChallengeResponse(c);

        #endregion
    }
}
