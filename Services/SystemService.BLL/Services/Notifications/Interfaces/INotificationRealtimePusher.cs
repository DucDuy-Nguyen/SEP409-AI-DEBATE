using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.DTOs.Notifications;

namespace SystemService.BLL.Services.Notifications.Interfaces
{
    /// <summary>Pushes "NotificationCreated" to the user's SignalR group (user_{id}). Best effort, never throws.</summary>
    public interface INotificationRealtimePusher
    {
        Task PushCreatedAsync(int userId, NotificationDto notification, CancellationToken ct = default);
    }
}
