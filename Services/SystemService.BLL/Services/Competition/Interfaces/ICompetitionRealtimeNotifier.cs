using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SystemService.BLL.Services.Competition.Interfaces
{
    /// <summary>Realtime events of a competition, sent to the users concerned (SignalR group user_{id}).</summary>
    public interface ICompetitionRealtimeNotifier
    {
        /// <summary>"CompetitionStarted": the organiser started it (possibly earlier than planned).</summary>
        Task NotifyCompetitionStartedAsync(int competitionId, string title, DateTime plannedStartDate, DateTime startedAt,
            IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default);

        /// <summary>
        /// A match event for its players: "CompetitionMatchReady" (debate prepared, room can be opened) or
        /// "CompetitionMatchScheduled" (time set or changed). Best effort, never throws.
        /// </summary>
        Task NotifyMatchEventAsync(string eventName, object payload, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default);

        /// <summary>
        /// Broadcasts "CompetitionListChanged" to connected clients whenever a competition is published,
        /// opens/closes registration, starts, completes, is cancelled, or changes visibility/moderation state.
        /// </summary>
        Task NotifyCompetitionListChangedAsync(int competitionId, string reason, string? status = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        /// <summary>
        /// Broadcasts "CompetitionUpdated" to connected clients viewing a specific competition
        /// (kind: "bracket" | "slots" | "judges" | "cancelled" | "status").
        /// </summary>
        Task NotifyCompetitionUpdatedAsync(int competitionId, string kind, object? payload = null, CancellationToken cancellationToken = default)
            => Task.CompletedTask;
    }
}
