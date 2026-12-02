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

        public DebateChallengeService(
            IDebateChallengeRepository challengeRepository,
            IDebateRepository debateRepository,
            IUserRepository userRepository,
            INotificationService? notifications = null)
        {
            _challengeRepository = challengeRepository;
            _debateRepository = debateRepository;
            _userRepository = userRepository;
            _notifications = notifications;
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
            if (_notifications != null)
                await _notifications.NotifyAsync(challenge.ChallengedUserId,
                    Notices.ChallengeReceived(challenge.ChallengeId, challenger.FullName, topic.Title), cancellationToken);
            return ApiResponse<ChallengeResponse>.SuccessResponse(MapToChallengeResponse(fullChallenge!), "Challenge sent successfully.");
        }

        public async Task<ApiResponse<List<ChallengeResponse>>> GetReceivedChallengesAsync(int userId, CancellationToken cancellationToken = default)
        {
            var challenges = await _challengeRepository.GetReceivedChallengesAsync(userId, cancellationToken);
            CheckAndUpdateLazyExpirations(challenges);

            var responses = challenges.Select(MapToChallengeResponse).ToList();
            return ApiResponse<List<ChallengeResponse>>.SuccessResponse(responses, "Received challenges retrieved.");
        }

        public async Task<ApiResponse<List<ChallengeResponse>>> GetSentChallengesAsync(int userId, CancellationToken cancellationToken = default)
        {
            var challenges = await _challengeRepository.GetSentChallengesAsync(userId, cancellationToken);
            CheckAndUpdateLazyExpirations(challenges);

            var responses = challenges.Select(MapToChallengeResponse).ToList();
            return ApiResponse<List<ChallengeResponse>>.SuccessResponse(responses, "Sent challenges retrieved.");
        }

        public async Task<ApiResponse<ChallengeResponse>> GetChallengeByIdAsync(int userId, int challengeId, CancellationToken cancellationToken = default)
        {
            var challenge = await _challengeRepository.GetChallengeWithDetailsAsync(challengeId, cancellationToken);
            if (challenge == null)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse("Challenge not found.");
            }

            if (challenge.ChallengerUserId != userId && challenge.ChallengedUserId != userId)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse("You are not authorized to view this challenge.");
            }

            CheckAndUpdateLazyExpiration(challenge);

            return ApiResponse<ChallengeResponse>.SuccessResponse(MapToChallengeResponse(challenge), "Challenge retrieved.");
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

                CheckAndUpdateLazyExpiration(challenge);

                if (challenge.Status != ChallengeStatus.Pending)
                {
                    return ApiResponse<ChallengeResponse>.FailureResponse($"Cannot accept challenge because it is currently '{challenge.Status}'.");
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

                await _debateRepository.AddSessionAsync(session, cancellationToken);
                if (challenge.TurnTimeLimitSeconds >= 30 && challenge.TurnTimeLimitSeconds <= 360)
                {
                    DebateService.SessionRoundDurationSeconds[session.DebateSessionId] = challenge.TurnTimeLimitSeconds;
                }

                challenge.Status = ChallengeStatus.Accepted;
                challenge.DebateSessionId = session.DebateSessionId;
                challenge.RespondedAt = DateTime.UtcNow;

                await _challengeRepository.UpdateChallengeAsync(challenge, cancellationToken);
                await transaction.CommitAsync(cancellationToken);

                if (_notifications != null)
                    await _notifications.NotifyAsync(challenge.ChallengerUserId,
                        Notices.ChallengeAccepted(challenge.ChallengeId, session.DebateSessionId, challenge.ChallengedUser?.FullName), cancellationToken);

                var updatedChallenge = await _challengeRepository.GetChallengeWithDetailsAsync(challengeId, cancellationToken);
                return ApiResponse<ChallengeResponse>.SuccessResponse(MapToChallengeResponse(updatedChallenge!), "Challenge accepted and 1v1 debate session created!");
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

            CheckAndUpdateLazyExpiration(challenge);

            if (challenge.Status != ChallengeStatus.Pending)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse($"Cannot reject challenge because it is currently '{challenge.Status}'.");
            }

            challenge.Status = ChallengeStatus.Rejected;
            challenge.RespondedAt = DateTime.UtcNow;

            await _challengeRepository.UpdateChallengeAsync(challenge, cancellationToken);
            if (_notifications != null)
                await _notifications.NotifyAsync(challenge.ChallengerUserId,
                    Notices.ChallengeDeclined(challenge.ChallengeId, challenge.ChallengedUser?.FullName), cancellationToken);

            return ApiResponse<ChallengeResponse>.SuccessResponse(MapToChallengeResponse(challenge), "Challenge rejected.");
        }

        public async Task<ApiResponse<ChallengeResponse>> CancelChallengeAsync(
            int userId, int challengeId, CancellationToken cancellationToken = default)
        {
            var challenge = await _challengeRepository.GetChallengeWithDetailsAsync(challengeId, cancellationToken);
            if (challenge == null)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse("Challenge not found.");
            }

            if (challenge.ChallengerUserId != userId)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse("Only the challenger can cancel this challenge.");
            }

            CheckAndUpdateLazyExpiration(challenge);

            if (challenge.Status != ChallengeStatus.Pending)
            {
                return ApiResponse<ChallengeResponse>.FailureResponse($"Cannot cancel challenge because it is currently '{challenge.Status}'.");
            }

            challenge.Status = ChallengeStatus.Cancelled;
            challenge.RespondedAt = DateTime.UtcNow;

            await _challengeRepository.UpdateChallengeAsync(challenge, cancellationToken);
            if (_notifications != null)
                await _notifications.NotifyAsync(challenge.ChallengedUserId,
                    Notices.ChallengeCancelled(challenge.ChallengeId, challenge.ChallengerUser?.FullName), cancellationToken);

            return ApiResponse<ChallengeResponse>.SuccessResponse(MapToChallengeResponse(challenge), "Challenge cancelled.");
        }

        #region Helpers

        private void CheckAndUpdateLazyExpiration(DebateChallenge challenge)
        {
            if (challenge.Status == ChallengeStatus.Pending && challenge.ExpiresAt.HasValue && challenge.ExpiresAt.Value <= DateTime.UtcNow)
            {
                challenge.Status = ChallengeStatus.Expired;
                _challengeRepository.UpdateChallengeAsync(challenge).Wait();
            }
        }

        private void CheckAndUpdateLazyExpirations(List<DebateChallenge> challenges)
        {
            foreach (var c in challenges)
            {
                CheckAndUpdateLazyExpiration(c);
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

        private ChallengeResponse MapToChallengeResponse(DebateChallenge c)
        {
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
                Topic = c.Topic?.Title ?? string.Empty,
                ChallengerPreferredSide = c.PreferredSide,
                TurnTimeLimitSeconds = c.TurnTimeLimitSeconds,
                Status = c.Status,
                DebateSessionId = c.DebateSessionId,
                CreatedAt = c.CreatedAt,
                RespondedAt = c.RespondedAt,
                ExpiresAt = c.ExpiresAt
            };
        }

        #endregion
    }
}
