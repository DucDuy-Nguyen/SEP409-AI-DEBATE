using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.Hubs;

namespace SystemService.Services
{
    public class CompetitionRealtimeNotifier : ICompetitionRealtimeNotifier
    {
        private readonly IHubContext<DebateHub> _hubContext;
        private readonly ILogger<CompetitionRealtimeNotifier> _logger;

        public CompetitionRealtimeNotifier(IHubContext<DebateHub> hubContext, ILogger<CompetitionRealtimeNotifier> logger)
        {
            _hubContext = hubContext;
            _logger = logger;
        }

        public async Task NotifyCompetitionStartedAsync(int competitionId, string title, DateTime plannedStartDate, DateTime startedAt,
            IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default)
        {
            if (userIds.Count == 0) return;
            var payload = new
            {
                competitionId,
                title,
                plannedStartDate = plannedStartDate.ToString("o"),
                startedAt = startedAt.ToString("o"),
                startedEarly = startedAt < plannedStartDate
            };
            try
            {
                // Best effort, after the commit: a failed push never undoes the start
                await _hubContext.Clients.Groups(userIds.Select(id => $"user_{id}").ToList())
                    .SendAsync("CompetitionStarted", payload, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send CompetitionStarted for competition {CompetitionId}", competitionId);
            }
        }

        public async Task NotifyMatchEventAsync(string eventName, object payload, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default)
        {
            if (userIds.Count == 0) return;
            try
            {
                await _hubContext.Clients.Groups(userIds.Select(id => $"user_{id}").ToList()).SendAsync(eventName, payload, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send {EventName}", eventName);
            }
        }

        public async Task NotifyCompetitionListChangedAsync(int competitionId, string reason, string? status = null, CancellationToken cancellationToken = default)
        {
            try
            {
                await _hubContext.Clients.All.SendAsync("CompetitionListChanged", new
                {
                    competitionId,
                    reason,
                    status,
                    occurredAt = DateTime.UtcNow.ToString("o")
                }, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to broadcast CompetitionListChanged for competition {CompetitionId}", competitionId);
            }
        }

        public async Task NotifyCompetitionUpdatedAsync(int competitionId, string kind, object? payload = null, CancellationToken cancellationToken = default)
        {
            try
            {
                await _hubContext.Clients.All.SendAsync("CompetitionUpdated", new
                {
                    competitionId,
                    kind,
                    payload,
                    occurredAt = DateTime.UtcNow.ToString("o")
                }, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to broadcast CompetitionUpdated ({Kind}) for competition {CompetitionId}", kind, competitionId);
            }
        }
    }
}
