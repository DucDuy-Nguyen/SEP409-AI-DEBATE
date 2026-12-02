using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.Services.Notifications.Implementations;
using SystemService.BLL.Services.Notifications.Interfaces;

namespace SystemService.Controllers
{
    /// <summary>
    /// The bell, for every signed-in user: their own notifications only. New ones are also pushed live on the debate
    /// hub as "NotificationCreated" (payload: the notification, as in the list).
    /// </summary>
    [ApiController]
    [Route("api/notifications")]
    [Authorize]
    public class NotificationsController : ControllerBase
    {
        private readonly INotificationService _service;

        public NotificationsController(INotificationService service)
        {
            _service = service;
        }

        /// <summary>Newest first: ?page=1&amp;pageSize=20&amp;unreadOnly=false (pageSize at most 50). Includes the unread count.</summary>
        [HttpGet]
        public async Task<IActionResult> List(
            [FromQuery] int page = 1, [FromQuery] int pageSize = 20, [FromQuery] bool unreadOnly = false, CancellationToken ct = default)
        {
            if (CurrentUserId is not int userId) return NoUser();
            return Map(await _service.ListAsync(userId, page, pageSize, unreadOnly, ct));
        }

        [HttpGet("unread-count")]
        public async Task<IActionResult> UnreadCount(CancellationToken ct)
        {
            if (CurrentUserId is not int userId) return NoUser();
            return Map(await _service.GetUnreadCountAsync(userId, ct));
        }

        [HttpPatch("{notificationId:long}/read")]
        public async Task<IActionResult> MarkRead(long notificationId, CancellationToken ct)
        {
            if (CurrentUserId is not int userId) return NoUser();
            return Map(await _service.MarkReadAsync(userId, notificationId, ct));
        }

        [HttpPatch("read-all")]
        public async Task<IActionResult> MarkAllRead(CancellationToken ct)
        {
            if (CurrentUserId is not int userId) return NoUser();
            return Map(await _service.MarkAllReadAsync(userId, ct));
        }

        [HttpDelete("{notificationId:long}")]
        public async Task<IActionResult> Delete(long notificationId, CancellationToken ct)
        {
            if (CurrentUserId is not int userId) return NoUser();
            return Map(await _service.DeleteAsync(userId, notificationId, ct));
        }

        private int? CurrentUserId =>
            int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;

        private IActionResult NoUser() => Unauthorized(ApiResponse<object>.FailureResponse("Unauthorized access."));

        private IActionResult Map<T>(ApiResponse<T> result)
        {
            if (result.Success) return Ok(result);
            return result.Code == NotificationService.NotFoundCode ? NotFound(result) : BadRequest(result);
        }
    }
}
