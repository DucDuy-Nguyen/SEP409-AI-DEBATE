using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SystemService.BLL.Services.Debate.Interfaces
{
    public interface IDebateRealtimeNotifier
    {
        Task NotifyUserJoinedAsync(int sessionId, int userId, string fullName, string side, CancellationToken cancellationToken = default);
        Task NotifyUserLeftAsync(int sessionId, int userId, string fullName, CancellationToken cancellationToken = default);
        Task NotifyParticipantKickedAsync(int sessionId, int targetUserId, string targetFullName, int hostUserId, string hostFullName, string reason, CancellationToken cancellationToken = default);
        Task NotifyArgumentSubmittedAsync(int sessionId, object argumentData, object? turnData, CancellationToken cancellationToken = default);
        Task NotifySessionStartedAsync(int sessionId, object sessionData, CancellationToken cancellationToken = default);
        Task NotifySessionStatusChangedAsync(int sessionId, string status, string? reason = null, CancellationToken cancellationToken = default);
        Task NotifyRoundStartedAsync(int sessionId, object roundData, CancellationToken cancellationToken = default);
        Task NotifyPublicRoomsChangedAsync(int sessionId, string action, CancellationToken cancellationToken = default);

        /// <summary>
        /// Pushes a targeted P2P challenge lifecycle update only to the challenger and challenged user groups.
        /// </summary>
        Task NotifyChallengeUpdatedAsync(IEnumerable<int> targetUserIds, object challengePayload, string action, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        /// <summary>
        /// At <paramref name="endsAtUtc"/> (the end of this round's preparation minute) tells the room "TeamCallEnded",
        /// so both teammates hang up together whatever their own clocks say.
        /// </summary>
        void ScheduleTeamCallEnd(int sessionId, int roundNumber, DateTime endsAtUtc);

        Task NotifyPlayerDisconnectedAsync(int sessionId, object payload, CancellationToken cancellationToken = default) => Task.CompletedTask;
        Task NotifyPlayerReconnectedAsync(int sessionId, object payload, CancellationToken cancellationToken = default) => Task.CompletedTask;
        Task NotifyPlayerLeftMatchAsync(int sessionId, object payload, CancellationToken cancellationToken = default) => Task.CompletedTask;
        Task NotifyRoomHostChangedAsync(int sessionId, object payload, CancellationToken cancellationToken = default) => Task.CompletedTask;
        Task NotifyAbandonmentCountdownUpdatedAsync(int sessionId, object payload, CancellationToken cancellationToken = default) => Task.CompletedTask;
        Task NotifyMatchPausedAsync(int sessionId, object payload, CancellationToken cancellationToken = default) => Task.CompletedTask;
        Task NotifyMatchResumedAsync(int sessionId, object payload, CancellationToken cancellationToken = default) => Task.CompletedTask;
        Task NotifyMatchForfeitedAsync(int sessionId, object payload, CancellationToken cancellationToken = default) => Task.CompletedTask;
        Task NotifyMatchCancelledAsync(int sessionId, object payload, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}

