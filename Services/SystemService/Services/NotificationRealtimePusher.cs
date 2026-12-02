using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using SystemService.BLL.DTOs.Notifications;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.Hubs;

namespace SystemService.Services
{
    public class NotificationRealtimePusher : INotificationRealtimePusher
    {
        public const string EventName = "NotificationCreated";

        private readonly IHubContext<DebateHub> _hubContext;
        private readonly ILogger<NotificationRealtimePusher> _logger;

        public NotificationRealtimePusher(IHubContext<DebateHub> hubContext, ILogger<NotificationRealtimePusher> logger)
        {
            _hubContext = hubContext;
            _logger = logger;
        }

        public async Task PushCreatedAsync(int userId, NotificationDto notification, CancellationToken ct = default)
        {
            try
            {
                // Group only: every connection of the user joins user_{id}, so Clients.User as well would deliver twice
                await _hubContext.Clients.Group($"user_{userId}").SendAsync(EventName, notification, ct);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to send {EventName} to user {UserId}", EventName, userId);
            }
        }
    }
}
