using System;
using SystemService.DAL.Entities.Identity;

namespace SystemService.DAL.Entities.Notifications
{
    /// <summary>
    /// A notification kept for its user (the bell), so it can still be read after the realtime push was missed
    /// (user offline). Type is one of NotificationTypes (BLL); Link is a front-end path to open.
    /// </summary>
    public class Notification
    {
        public long NotificationId { get; set; }
        public int UserId { get; set; }
        public string Type { get; set; } = null!;
        public string Title { get; set; } = null!;
        public string Message { get; set; } = null!;
        public string? Link { get; set; }
        /// <summary>Ids the front end may need (competitionId, matchId, sessionId...), as JSON.</summary>
        public string? DataJson { get; set; }
        public bool IsRead { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? ReadAt { get; set; }

        public User User { get; set; } = null!;
    }
}
