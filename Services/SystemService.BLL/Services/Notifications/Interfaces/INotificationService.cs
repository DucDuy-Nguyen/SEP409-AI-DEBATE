using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Notifications;

namespace SystemService.BLL.Services.Notifications.Interfaces
{
    /// <summary>
    /// The bell. Notify* store a notification for each recipient and push "NotificationCreated" to them. They are
    /// best effort: call them after the change they report is committed; they never throw and never touch the
    /// caller's DbContext (they save on their own), so a failure can neither undo nor break the caller's work.
    /// </summary>
    public interface INotificationService
    {
        Task NotifyAsync(IEnumerable<int> userIds, NotificationMessage message, CancellationToken ct = default);

        Task NotifyAsync(int userId, NotificationMessage message, CancellationToken ct = default);

        /// <summary>The players of a competition match (individual players, or both members of each team).</summary>
        Task NotifyMatchPlayersAsync(int matchId, NotificationMessage message, CancellationToken ct = default);

        /// <summary>
        /// The organizer of the match's competition and the judge assigned to it: the AI scored the match and its
        /// result waits for their review.
        /// </summary>
        Task NotifyMatchAiReviewReadyAsync(int matchId, CancellationToken ct = default);

        /// <summary>The captain and the members of a 2v2 team, but <paramref name="exceptUserId"/> (who did it).</summary>
        Task NotifyTeamAsync(int teamId, NotificationMessage message, CancellationToken ct = default, int? exceptUserId = null);

        Task<ApiResponse<NotificationListResponse>> ListAsync(int userId, int page, int pageSize, bool unreadOnly, CancellationToken ct = default);

        Task<ApiResponse<UnreadCountResponse>> GetUnreadCountAsync(int userId, CancellationToken ct = default);

        Task<ApiResponse<NotificationDto>> MarkReadAsync(int userId, long notificationId, CancellationToken ct = default);

        Task<ApiResponse<MarkAllReadResponse>> MarkAllReadAsync(int userId, CancellationToken ct = default);

        Task<ApiResponse<object>> DeleteAsync(int userId, long notificationId, CancellationToken ct = default);
    }
}
