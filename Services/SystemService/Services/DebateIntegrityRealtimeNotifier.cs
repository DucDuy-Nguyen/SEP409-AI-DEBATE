using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.Hubs;

namespace SystemService.Services
{
    public sealed class DebateIntegrityRealtimeNotifier : IDebateIntegrityRealtimeNotifier
    {
        private readonly IHubContext<DebateHub> _hubContext;
        private readonly ILogger<DebateIntegrityRealtimeNotifier> _logger;

        public DebateIntegrityRealtimeNotifier(
            IHubContext<DebateHub> hubContext,
            ILogger<DebateIntegrityRealtimeNotifier> logger)
        {
            _hubContext = hubContext;
            _logger = logger;
        }

        public async Task NotifyJudgesAsync(
            IEnumerable<int> targetUserIds,
            DebateIntegrityEventResponse integrityEvent,
            CancellationToken cancellationToken = default)
        {
            var distinctIds = targetUserIds.Where(id => id > 0).Distinct().ToList();
            if (distinctIds.Count == 0) return;

            foreach (var uid in distinctIds)
            {
                try
                {
                    await _hubContext.Clients.Group($"user_{uid}")
                        .SendAsync("IntegrityEventRecorded", integrityEvent, cancellationToken);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Failed to send IntegrityEventRecorded to user {UserId}", uid);
                }
            }
        }
    }
}
