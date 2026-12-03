using System;
using SystemService.DAL.Entities.Identity;

namespace SystemService.DAL.Entities.Admin
{
    /// <summary>
    /// Immutable audit trail for sensitive administrative and competition-finalization actions.
    /// </summary>
    public class AuditLog
    {
        public long AuditLogId { get; set; }
        public int? ActorUserId { get; set; }
        public string? ActorEmail { get; set; }
        public string? ActorRole { get; set; }
        public string Action { get; set; } = null!;
        public string EntityType { get; set; } = null!;
        public string EntityId { get; set; } = null!;
        public string Summary { get; set; } = null!;
        public string? DetailsJson { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public User? ActorUser { get; set; }
    }
}
