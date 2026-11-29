using System;
using System.Collections.Generic;
using SystemService.DAL.Entities.Identity;

namespace SystemService.DAL.Entities.Payment
{
    public class UserPackageEntitlement
    {
        public long EntitlementId { get; set; }
        public int UserId { get; set; }
        public int? PackageId { get; set; }
        public long? PaymentId { get; set; }
        public string GrantSource { get; set; } = "PAYOS"; // PAYOS | ADMIN_GRANT
        public string EntitlementType { get; set; } = null!; // DEBATE_PASS | ORGANIZER_RIGHT
        public int GrantedUses { get; set; }
        public int RemainingUses { get; set; }
        public string? CompetitionScale { get; set; } // SMALL | MEDIUM | LARGE | null
        public DateTime PurchasedAt { get; set; } = DateTime.UtcNow;
        public DateTime? ExpiresAt { get; set; }
        public byte[] RowVersion { get; set; } = Array.Empty<byte>();

        public User? User { get; set; }
        public ServicePackage? ServicePackage { get; set; }
        public PaymentTransaction? Payment { get; set; }
        public AdminEntitlementGrant? AdminGrant { get; set; }
        public ICollection<PackageUsageTransaction> UsageTransactions { get; set; } = new List<PackageUsageTransaction>();
    }
}
