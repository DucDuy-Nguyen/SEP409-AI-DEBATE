using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Notifications;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Notifications;

namespace SystemService.BLL.Services.Notifications.Implementations
{
    public class NotificationService : INotificationService
    {
        public const int MaxPageSize = 50;
        public const string NotFoundCode = "NOTIFICATION_NOT_FOUND";
        private const int TitleMax = 200;
        private const int MessageMax = 1000;
        private const int LinkMax = 500;

        private static readonly JsonSerializerOptions CamelJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

        private readonly SystemDbContext _db;
        private readonly IServiceScopeFactory? _scopeFactory;
        private readonly INotificationRealtimePusher? _pusher;
        private readonly ILogger<NotificationService>? _logger;

        /// <param name="scopeFactory">
        /// The API passes it: notifications are then saved on a DbContext of their own scope, never on the caller's
        /// (which may hold a failed or in-flight change). Without it (unit tests) they are saved on <paramref name="db"/>.
        /// </param>
        public NotificationService(
            SystemDbContext db,
            IServiceScopeFactory? scopeFactory = null,
            INotificationRealtimePusher? pusher = null,
            ILogger<NotificationService>? logger = null)
        {
            _db = db;
            _scopeFactory = scopeFactory;
            _pusher = pusher;
            _logger = logger;
        }

        // ---------------------------------------------------------------- sending

        public Task NotifyAsync(int userId, NotificationMessage message, CancellationToken ct = default)
            => NotifyAsync(new[] { userId }, message, ct);

        public Task NotifyAsync(IEnumerable<int> userIds, NotificationMessage message, CancellationToken ct = default)
        {
            var ids = userIds?.ToList() ?? new List<int>();
            return SendAsync(_ => Task.FromResult(ids), () => message);
        }

        public Task NotifyMatchPlayersAsync(int matchId, NotificationMessage message, CancellationToken ct = default)
            => SendAsync(db => CompetitionStaff.MatchUserIdsAsync(db, matchId, CancellationToken.None), () => message);

        public async Task NotifyMatchAiReviewReadyAsync(int matchId, CancellationToken ct = default)
        {
            // The text needs the competition: look it up on the same own-scope context as the recipients
            NotificationMessage? message = null;
            await SendAsync(async db =>
            {
                var match = await db.CompetitionMatches.AsNoTracking()
                    .Where(m => m.CompetitionMatchId == matchId)
                    .Select(m => new { m.CompetitionId, m.AssignedJudgeUserId, m.Competition.Title, m.Competition.CreatedBy })
                    .SingleOrDefaultAsync();
                if (match == null) return new List<int>();
                message = Notices.MatchAiReviewReady(match.CompetitionId, matchId, match.Title);
                var ids = new List<int> { match.CreatedBy };
                if (match.AssignedJudgeUserId.HasValue) ids.Add(match.AssignedJudgeUserId.Value);
                return ids;
            }, () => message!);
        }

        public Task NotifyTeamAsync(int teamId, NotificationMessage message, CancellationToken ct = default, int? exceptUserId = null)
            => SendAsync(async db =>
            {
                var captain = await db.CompetitionTeams.Where(t => t.TeamId == teamId).Select(t => t.CaptainUserId).ToListAsync();
                var members = await db.CompetitionTeamMembers.Where(m => m.TeamId == teamId).Select(m => m.UserId).ToListAsync();
                return captain.Concat(members).Where(id => id != exceptUserId).ToList();
            }, () => message);

        /// <summary>
        /// Stores one row per recipient, then pushes each. The caller's token is not used: the change being reported is
        /// already committed, so a request that is cancelled now must not lose its notification. The message is read
        /// after the recipients are found (they may build it).
        /// </summary>
        private async Task SendAsync(Func<SystemDbContext, Task<List<int>>> recipients, Func<NotificationMessage> message)
        {
            string type = "?";
            List<Notification> rows;
            try
            {
                if (_scopeFactory != null)
                {
                    await using var scope = _scopeFactory.CreateAsyncScope();
                    rows = await SaveAsync(scope.ServiceProvider.GetRequiredService<SystemDbContext>(), recipients, message, t => type = t);
                }
                else
                {
                    rows = await SaveAsync(_db, recipients, message, t => type = t);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogWarning(ex, "Failed to store notification {Type}", type);
                return;
            }

            if (_pusher == null) return;
            foreach (var row in rows)
            {
                try
                {
                    await _pusher.PushCreatedAsync(row.UserId, ToDto(row), CancellationToken.None);
                }
                catch (Exception ex)
                {
                    _logger?.LogWarning(ex, "Failed to push notification {NotificationId} to user {UserId}", row.NotificationId, row.UserId);
                }
            }
        }

        private static async Task<List<Notification>> SaveAsync(
            SystemDbContext db, Func<SystemDbContext, Task<List<int>>> recipients, Func<NotificationMessage> buildMessage, Action<string> onType)
        {
            var userIds = (await recipients(db)).Where(id => id > 0).Distinct().ToList();
            if (userIds.Count == 0) return new List<Notification>();
            var message = buildMessage();
            onType(message.Type);

            var dataJson = message.Data == null ? null : JsonSerializer.Serialize(message.Data, CamelJson);
            var now = DateTime.UtcNow;
            var rows = userIds.Select(userId => new Notification
            {
                UserId = userId,
                Type = message.Type,
                Title = Clip(message.Title, TitleMax),
                Message = Clip(message.Message, MessageMax),
                Link = string.IsNullOrWhiteSpace(message.Link) || message.Link.Length > LinkMax ? null : message.Link,
                DataJson = dataJson,
                IsRead = false,
                CreatedAt = now,
            }).ToList();
            db.Notifications.AddRange(rows);
            await db.SaveChangesAsync(CancellationToken.None);
            return rows;
        }

        private static string Clip(string text, int max)
        {
            text = (text ?? string.Empty).Trim();
            return text.Length <= max ? text : text[..(max - 1)] + "…";
        }

        // ---------------------------------------------------------------- the bell

        public async Task<ApiResponse<NotificationListResponse>> ListAsync(int userId, int page, int pageSize, bool unreadOnly, CancellationToken ct = default)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 1, MaxPageSize);

            var mine = _db.Notifications.AsNoTracking().Where(n => n.UserId == userId);
            var query = unreadOnly ? mine.Where(n => !n.IsRead) : mine;
            var total = await query.CountAsync(ct);
            var rows = await query
                .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.NotificationId)
                .Skip((page - 1) * pageSize).Take(pageSize)
                .ToListAsync(ct);
            var unread = unreadOnly ? total : await mine.CountAsync(n => !n.IsRead, ct);

            return ApiResponse<NotificationListResponse>.SuccessResponse(new NotificationListResponse
            {
                Items = rows.Select(ToDto).ToList(),
                TotalCount = total,
                Page = page,
                PageSize = pageSize,
                UnreadCount = unread,
            });
        }

        public async Task<ApiResponse<UnreadCountResponse>> GetUnreadCountAsync(int userId, CancellationToken ct = default)
        {
            var count = await _db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead, ct);
            return ApiResponse<UnreadCountResponse>.SuccessResponse(new UnreadCountResponse { UnreadCount = count });
        }

        public async Task<ApiResponse<NotificationDto>> MarkReadAsync(int userId, long notificationId, CancellationToken ct = default)
        {
            // Someone else's notification answers like a missing one
            var row = await _db.Notifications.SingleOrDefaultAsync(n => n.NotificationId == notificationId && n.UserId == userId, ct);
            if (row == null) return ApiResponse<NotificationDto>.FailureWithCode("Không tìm thấy thông báo.", NotFoundCode);
            if (!row.IsRead)
            {
                row.IsRead = true;
                row.ReadAt = DateTime.UtcNow;
                await _db.SaveChangesAsync(ct);
            }
            return ApiResponse<NotificationDto>.SuccessResponse(ToDto(row));
        }

        public async Task<ApiResponse<MarkAllReadResponse>> MarkAllReadAsync(int userId, CancellationToken ct = default)
        {
            var unread = await _db.Notifications.Where(n => n.UserId == userId && !n.IsRead).ToListAsync(ct);
            var now = DateTime.UtcNow;
            foreach (var row in unread)
            {
                row.IsRead = true;
                row.ReadAt = now;
            }
            if (unread.Count > 0) await _db.SaveChangesAsync(ct);
            // A notification created meanwhile stays unread
            var left = await _db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead, ct);
            return ApiResponse<MarkAllReadResponse>.SuccessResponse(new MarkAllReadResponse { Updated = unread.Count, UnreadCount = left });
        }

        public async Task<ApiResponse<object>> DeleteAsync(int userId, long notificationId, CancellationToken ct = default)
        {
            var row = await _db.Notifications.SingleOrDefaultAsync(n => n.NotificationId == notificationId && n.UserId == userId, ct);
            if (row == null) return ApiResponse<object>.FailureWithCode("Không tìm thấy thông báo.", NotFoundCode);
            _db.Notifications.Remove(row);
            await _db.SaveChangesAsync(ct);
            return ApiResponse<object>.SuccessResponse(new { notificationId }, "Đã xóa thông báo.");
        }

        private static NotificationDto ToDto(Notification n) => new()
        {
            NotificationId = n.NotificationId,
            Type = n.Type,
            Title = n.Title,
            Message = n.Message,
            Link = n.Link,
            Data = ParseData(n.DataJson),
            IsRead = n.IsRead,
            CreatedAt = n.CreatedAt,
            ReadAt = n.ReadAt,
        };

        private static JsonElement? ParseData(string? json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                return doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
