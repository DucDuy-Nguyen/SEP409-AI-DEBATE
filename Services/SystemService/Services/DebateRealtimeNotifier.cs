using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.Hubs;

namespace SystemService.Services
{
    public class DebateRealtimeNotifier : IDebateRealtimeNotifier
    {
        private readonly IHubContext<DebateHub> _hubContext;
        private readonly ILogger<DebateRealtimeNotifier> _logger;

        public DebateRealtimeNotifier(IHubContext<DebateHub> hubContext, ILogger<DebateRealtimeNotifier> logger)
        {
            _hubContext = hubContext;
            _logger = logger;
        }

        public async Task NotifyUserJoinedAsync(int sessionId, int userId, string fullName, string side, CancellationToken cancellationToken = default)
        {
            try
            {
                var groupName = DebateHub.GetGroupName(sessionId);
                await _hubContext.Clients.Group(groupName).SendAsync("ParticipantJoined", new
                {
                    SessionId = sessionId,
                    UserId = userId,
                    FullName = fullName,
                    Side = side,
                    Timestamp = DateTime.UtcNow
                }, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to broadcast NotifyUserJoinedAsync for session {SessionId}", sessionId);
            }
        }

        public async Task NotifyUserLeftAsync(int sessionId, int userId, string fullName, CancellationToken cancellationToken = default)
        {
            try
            {
                var groupName = DebateHub.GetGroupName(sessionId);
                await _hubContext.Clients.Group(groupName).SendAsync("ParticipantLeft", new
                {
                    SessionId = sessionId,
                    UserId = userId,
                    FullName = fullName,
                    Timestamp = DateTime.UtcNow
                }, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to broadcast NotifyUserLeftAsync for session {SessionId}", sessionId);
            }
        }

        public async Task NotifyParticipantKickedAsync(
            int sessionId,
            int targetUserId,
            string targetFullName,
            int hostUserId,
            string hostFullName,
            string reason,
            CancellationToken cancellationToken = default)
        {
            try
            {
                var groupName = DebateHub.GetGroupName(sessionId);
                await _hubContext.Clients.Group(groupName).SendAsync("ParticipantKicked", new
                {
                    SessionId = sessionId,
                    TargetUserId = targetUserId,
                    TargetFullName = targetFullName,
                    HostUserId = hostUserId,
                    HostFullName = hostFullName,
                    Reason = reason,
                    Timestamp = DateTime.UtcNow
                }, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to broadcast NotifyParticipantKickedAsync for session {SessionId}", sessionId);
            }
        }

        public async Task NotifyArgumentSubmittedAsync(int sessionId, object argumentData, object? turnData, CancellationToken cancellationToken = default)
        {
            try
            {
                var groupName = DebateHub.GetGroupName(sessionId);
                await _hubContext.Clients.Group(groupName).SendAsync("ArgumentSubmitted", new
                {
                    SessionId = sessionId,
                    Argument = argumentData,
                    Turn = turnData,
                    Timestamp = DateTime.UtcNow
                }, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to broadcast NotifyArgumentSubmittedAsync for session {SessionId}", sessionId);
            }
        }

        public async Task NotifySessionStartedAsync(int sessionId, object sessionData, CancellationToken cancellationToken = default)
        {
            try
            {
                var groupName = DebateHub.GetGroupName(sessionId);
                await _hubContext.Clients.Group(groupName).SendAsync("SessionStarted", new
                {
                    SessionId = sessionId,
                    Session = sessionData,
                    Timestamp = DateTime.UtcNow
                }, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to broadcast NotifySessionStartedAsync for session {SessionId}", sessionId);
            }
        }

        public async Task NotifyRoundStartedAsync(int sessionId, object roundData, CancellationToken cancellationToken = default)
        {
            try
            {
                await _hubContext.Clients.Group(DebateHub.GetGroupName(sessionId)).SendAsync("RoundStarted", roundData, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to broadcast NotifyRoundStartedAsync for session {SessionId}", sessionId);
            }
        }

        public async Task NotifyPublicRoomsChangedAsync(int sessionId, string action, CancellationToken cancellationToken = default)
        {
            try
            {
                await _hubContext.Clients.Group(DebateHub.PublicRoomsGroup).SendAsync("PublicRoomsChanged", new
                {
                    SessionId = sessionId,
                    Action = action,
                    Timestamp = DateTime.UtcNow
                }, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to broadcast NotifyPublicRoomsChangedAsync for session {SessionId}", sessionId);
            }
        }

        public void ScheduleTeamCallEnd(int sessionId, int roundNumber, DateTime endsAtUtc)
        {
            // IHubContext and the logger outlive this scoped notifier; a restart loses the timer, and then the
            // browsers still hang up on their own at PreparationEndsAt
            var hubContext = _hubContext;
            var logger = _logger;
            var delay = endsAtUtc - DateTime.UtcNow;
            _ = Task.Run(async () =>
            {
                try
                {
                    if (delay > TimeSpan.Zero)
                    {
                        await Task.Delay(delay);
                    }
                    await hubContext.Clients.Group(DebateHub.GetGroupName(sessionId)).SendAsync("TeamCallEnded", new
                    {
                        SessionId = sessionId,
                        RoundNumber = roundNumber,
                        EndedAt = DateTime.UtcNow
                    });
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Failed to broadcast TeamCallEnded for session {SessionId}", sessionId);
                }
            });
        }

        public async Task NotifySessionStatusChangedAsync(int sessionId, string status, string? reason = null, CancellationToken cancellationToken = default)
        {
            try
            {
                var groupName = DebateHub.GetGroupName(sessionId);
                await _hubContext.Clients.Group(groupName).SendAsync("SessionStatusChanged", new
                {
                    SessionId = sessionId,
                    Status = status,
                    Reason = reason,
                    Timestamp = DateTime.UtcNow
                }, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to broadcast NotifySessionStatusChangedAsync for session {SessionId}", sessionId);
            }
        }

        public async Task NotifyChallengeUpdatedAsync(
            IEnumerable<int> targetUserIds,
            object challengePayload,
            string action,
            CancellationToken cancellationToken = default)
        {
            var distinctUsers = targetUserIds?.Where(id => id > 0).Distinct().ToList();
            if (distinctUsers == null || distinctUsers.Count == 0) return;

            var payload = new
            {
                Action = action,
                Challenge = challengePayload,
                Timestamp = DateTime.UtcNow
            };

            foreach (var uid in distinctUsers)
            {
                try
                {
                    await _hubContext.Clients.Group($"user_{uid}").SendAsync("ChallengeUpdated", payload, cancellationToken);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to push ChallengeUpdated ({Action}) to user_{UserId}", action, uid);
                }
            }
        }

        private async Task SendToRoomAsync(int sessionId, string eventName, object payload, CancellationToken cancellationToken)
        {
            try
            {
                await _hubContext.Clients.Group(DebateHub.GetGroupName(sessionId)).SendAsync(eventName, payload, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to broadcast {EventName} for session {SessionId}", eventName, sessionId);
            }
        }

        public Task NotifyPlayerDisconnectedAsync(int sessionId, object payload, CancellationToken cancellationToken = default)
            => SendToRoomAsync(sessionId, "PlayerDisconnected", payload, cancellationToken);

        public Task NotifyPlayerReconnectedAsync(int sessionId, object payload, CancellationToken cancellationToken = default)
            => SendToRoomAsync(sessionId, "PlayerReconnected", payload, cancellationToken);

        public Task NotifyPlayerLeftMatchAsync(int sessionId, object payload, CancellationToken cancellationToken = default)
            => SendToRoomAsync(sessionId, "PlayerLeft", payload, cancellationToken);

        public Task NotifyRoomHostChangedAsync(int sessionId, object payload, CancellationToken cancellationToken = default)
            => SendToRoomAsync(sessionId, "RoomHostChanged", payload, cancellationToken);

        public Task NotifyAbandonmentCountdownUpdatedAsync(int sessionId, object payload, CancellationToken cancellationToken = default)
            => SendToRoomAsync(sessionId, "AbandonmentCountdownUpdated", payload, cancellationToken);

        public Task NotifyMatchPausedAsync(int sessionId, object payload, CancellationToken cancellationToken = default)
            => SendToRoomAsync(sessionId, "MatchPaused", payload, cancellationToken);

        public Task NotifyMatchResumedAsync(int sessionId, object payload, CancellationToken cancellationToken = default)
            => SendToRoomAsync(sessionId, "MatchResumed", payload, cancellationToken);

        public Task NotifyMatchForfeitedAsync(int sessionId, object payload, CancellationToken cancellationToken = default)
            => SendToRoomAsync(sessionId, "MatchForfeited", payload, cancellationToken);

        public Task NotifyMatchCancelledAsync(int sessionId, object payload, CancellationToken cancellationToken = default)
            => SendToRoomAsync(sessionId, "MatchCancelled", payload, cancellationToken);
    }
}

