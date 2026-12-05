using System;
using System.Collections.Generic;

namespace SystemService.BLL.DTOs.Payment
{
    public class ServicePackageResponse
    {
        public int PackageId { get; set; }
        public string PackageCode { get; set; } = null!;
        public string PackageName { get; set; } = null!;
        public string PackageType { get; set; } = null!;
        public decimal PriceVnd { get; set; }
        public string Currency { get; set; } = "VND";
        public int GrantedUses { get; set; }
        public string? CompetitionScale { get; set; }
        public bool IsActive { get; set; }
    }

    public class ServicePackageAdminResponse : ServicePackageResponse
    {
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }

    public class CreateServicePackageRequest
    {
        public string PackageCode { get; set; } = null!;
        public string PackageName { get; set; } = null!;
        public string PackageType { get; set; } = null!; // DEBATER | ORGANIZER
        public decimal PriceVnd { get; set; }
        public int GrantedUses { get; set; }
        public string? CompetitionScale { get; set; } // SMALL | MEDIUM | LARGE | null
        public bool IsActive { get; set; } = true;
    }

    public class PatchServicePackageRequest
    {
        public string? PackageCode { get; set; }
        public string? PackageName { get; set; }
        public string? PackageType { get; set; }
        public decimal? PriceVnd { get; set; }
        public int? GrantedUses { get; set; }
        public string? CompetitionScale { get; set; }
        public bool? IsActive { get; set; }
    }

    public class DeleteServicePackageResponse
    {
        public int PackageId { get; set; }
        public string PackageCode { get; set; } = null!;
        public bool Deleted { get; set; }
        public bool DeactivatedOnly { get; set; }
    }

    public class PackagePurchaseRequest
    {
        public string PackageCode { get; set; } = null!;
        public string? FrontendOrigin { get; set; }
        public string? Provider { get; set; }
    }

    public class CustomDebatePassesRequest
    {
        public decimal AmountVnd { get; set; }
        public string? FrontendOrigin { get; set; }
        public string? Provider { get; set; }
    }

    public class CustomDebatePassesQuoteResponse
    {
        public decimal AmountVnd { get; set; }
        public decimal UnitPriceVnd { get; set; }
        public int GrantedPasses { get; set; }
        public string Currency { get; set; } = "VND";
        public decimal MinAmountVnd { get; set; }
        public decimal MaxAmountVnd { get; set; }
        public decimal StepAmountVnd { get; set; }
        public int MinPasses { get; set; }
        public int MaxPasses { get; set; }
    }

    public class UserEntitlementItemDto
    {
        public long EntitlementId { get; set; }
        public int? PackageId { get; set; }
        public string? PackageCode { get; set; }
        public string? PackageName { get; set; }
        public long? PaymentId { get; set; }
        public string GrantSource { get; set; } = "PAYOS";
        public string EntitlementType { get; set; } = null!;
        public int GrantedUses { get; set; }
        public int RemainingUses { get; set; }
        public string? CompetitionScale { get; set; }
        public DateTime PurchasedAt { get; set; }
        public DateTime? ExpiresAt { get; set; }
    }

    public class AdminGrantDebatePassesRequest
    {
        public int? TargetUserId { get; set; }
        public string? TargetEmail { get; set; }
        public int Amount { get; set; }
        public string Reason { get; set; } = null!;
        public string? RequestId { get; set; }
    }

    public class AdminEntitlementGrantResponse
    {
        public long GrantId { get; set; }
        public int AdminUserId { get; set; }
        public int TargetUserId { get; set; }
        public string? TargetEmail { get; set; }
        public long EntitlementId { get; set; }
        public string EntitlementType { get; set; } = null!;
        public int Amount { get; set; }
        public string Reason { get; set; } = null!;
        public string RequestId { get; set; } = null!;
        public DateTime GrantedAt { get; set; }
        public bool AlreadyGranted { get; set; }
        public int TargetTotalRemainingPasses { get; set; }
    }

    public class DebatePassesSummaryResponse
    {
        public int TotalRemainingPasses { get; set; }
        public int TotalGrantedPasses { get; set; }
        public int TotalUsedPasses { get; set; }
        public int TotalPurchasedPasses { get; set; }
        public int TotalAdminGrantedPasses { get; set; }
        public int ExpiringSoonPasses { get; set; }
        public int ActiveEntitlementsCount { get; set; }
        public List<UserEntitlementItemDto> Entitlements { get; set; } = new();
    }

    public class OrganizerEntitlementsSummaryResponse
    {
        public int TotalRemainingRights { get; set; }
        public int TotalGrantedRights { get; set; }
        public int TotalUsedRights { get; set; }
        public Dictionary<string, int> RemainingByScale { get; set; } = new();
        public Dictionary<string, int> GrantedByScale { get; set; } = new();
        public Dictionary<string, int> UsedByScale { get; set; } = new();
        public List<UserEntitlementItemDto> Entitlements { get; set; } = new();
    }

    public class PackageUsageHistoryItemDto
    {
        public long UsageId { get; set; }
        public long EntitlementId { get; set; }
        public string? PackageCode { get; set; }
        public string? PackageName { get; set; }
        public string? CompetitionScale { get; set; }
        public string UsageType { get; set; } = null!;
        public string ReferenceType { get; set; } = null!;
        public long ReferenceId { get; set; }
        public string Status { get; set; } = null!;
        public DateTime CreatedAt { get; set; }
        public DateTime? RefundedAt { get; set; }
    }
}
