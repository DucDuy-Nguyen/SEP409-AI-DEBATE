using System;
using SystemService.DAL.Entities.Identity;

namespace SystemService.DAL.Entities.Payment
{
    public class AdminEntitlementGrant
    {
        public long GrantId { get; set; }
        public int AdminUserId { get; set; }
        public int TargetUserId { get; set; }
        public long EntitlementId { get; set; }
        public string EntitlementType { get; set; } = "DEBATE_PASS";
        public int Amount { get; set; }
        public string? CompetitionScale { get; set; }
        public string Reason { get; set; } = null!;
        public string RequestId { get; set; } = null!;
        public DateTime GrantedAt { get; set; } = DateTime.UtcNow;

        public User? AdminUser { get; set; }
        public User? TargetUser { get; set; }
        public UserPackageEntitlement? Entitlement { get; set; }
    }
}
