using System;
using System.Collections.Generic;

namespace SystemService.DAL.Entities.Payment
{
    public class ServicePackage
    {
        public int PackageId { get; set; }
        public string PackageCode { get; set; } = null!;
        public string PackageName { get; set; } = null!;
        public string PackageType { get; set; } = null!; // DEBATER | ORGANIZER
        public decimal PriceVnd { get; set; }
        public int GrantedUses { get; set; }
        public string? CompetitionScale { get; set; } // SMALL | MEDIUM | LARGE | null
        public bool IsActive { get; set; } = true;
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }

        public ICollection<UserPackageEntitlement> UserEntitlements { get; set; } = new List<UserPackageEntitlement>();
        public ICollection<PaymentTransaction> PaymentTransactions { get; set; } = new List<PaymentTransaction>();
    }
}
