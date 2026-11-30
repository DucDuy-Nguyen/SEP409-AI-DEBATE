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
    }
}
