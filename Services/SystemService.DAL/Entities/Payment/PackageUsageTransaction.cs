using System;
using SystemService.DAL.Entities.Identity;

namespace SystemService.DAL.Entities.Payment
{
    public class PackageUsageTransaction
    {
        public long UsageId { get; set; }
        public long EntitlementId { get; set; }
        public int UserId { get; set; }
        public string UsageType { get; set; } = null!; // AI_DEBATE_PASS | CREATE_COMPETITION
        public string ReferenceType { get; set; } = null!; // DebateSession | Competition
        public long ReferenceId { get; set; }
        public string Status { get; set; } = "CONSUMED"; // CONSUMED | REFUNDED
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? RefundedAt { get; set; }

        public UserPackageEntitlement? Entitlement { get; set; }
        public User? User { get; set; }
    }
}
