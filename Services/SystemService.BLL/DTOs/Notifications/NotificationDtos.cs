using System;
using System.Collections.Generic;
using System.Text.Json;

namespace SystemService.BLL.DTOs.Notifications
{
    /// <summary>A notification as the bell and GET api/notifications show it, and as "NotificationCreated" pushes it.</summary>
    public class NotificationDto
    {
        public long NotificationId { get; set; }
        public string Type { get; set; } = null!;
        public string Title { get; set; } = null!;
        public string Message { get; set; } = null!;
        public string? Link { get; set; }
        /// <summary>Ids the front end may need (competitionId, matchId, sessionId...); null when there are none.</summary>
        public JsonElement? Data { get; set; }
        public bool IsRead { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? ReadAt { get; set; }
    }

    public class NotificationListResponse
    {
        public List<NotificationDto> Items { get; set; } = new();
        public int TotalCount { get; set; }
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int UnreadCount { get; set; }
        public bool HasNextPage => Page * PageSize < TotalCount;
    }

    public class UnreadCountResponse
    {
        public int UnreadCount { get; set; }
    }

    public class MarkAllReadResponse
    {
        public int Updated { get; set; }
        public int UnreadCount { get; set; }
    }

    /// <summary>What to tell a user: built by Notices, stored by INotificationService.</summary>
    public sealed record NotificationMessage(string Type, string Title, string Message, string? Link = null, object? Data = null);
}
