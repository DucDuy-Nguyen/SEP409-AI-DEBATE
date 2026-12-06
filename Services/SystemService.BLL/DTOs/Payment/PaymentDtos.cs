using System;
using System.Collections.Generic;

namespace SystemService.BLL.DTOs.Payment
{
    public class WalletResponse
    {
        public int WalletId { get; set; }
        public long Balance { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }

    public class WalletTransactionResponse
    {
        public long WalletTransactionId { get; set; }
        public string TransactionType { get; set; } = null!;
        public string SourceType { get; set; } = null!;
        public long Amount { get; set; }
        public long BalanceBefore { get; set; }
        public long BalanceAfter { get; set; }
        public string? ReferenceType { get; set; }
        public long? ReferenceId { get; set; }
        public string? Description { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    public class CreditPackageResponse
    {
        public int PackageId { get; set; }
        public string PackageCode { get; set; } = null!;
        public string PackageName { get; set; } = null!;
        public decimal Price { get; set; }
        public string Currency { get; set; } = "VND";
        public long CreditAmount { get; set; }
        public long BonusCredit { get; set; }
    }

    public class CreditPackageAdminResponse
    {
        public int PackageId { get; set; }
        public string PackageCode { get; set; } = null!;
        public string PackageName { get; set; } = null!;
        public decimal Price { get; set; }
        public string Currency { get; set; } = "VND";
        public long CreditAmount { get; set; }
        public long BonusCredit { get; set; }
        public bool IsActive { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
    }

    public class CreateCreditPackageRequest
    {
        public string PackageCode { get; set; } = null!;
        public string PackageName { get; set; } = null!;
        public decimal Price { get; set; }
        public string Currency { get; set; } = "VND";
        public long CreditAmount { get; set; }
        public long BonusCredit { get; set; } = 0;
        public bool IsActive { get; set; } = true;
    }

    public class PatchCreditPackageRequest
    {
        private string? _packageCode;
        private bool _hasPackageCode;
        public string? PackageCode
        {
            get => _packageCode;
            set { _packageCode = value; _hasPackageCode = true; }
        }
        public bool HasPackageCode => _hasPackageCode;

        private string? _packageName;
        private bool _hasPackageName;
        public string? PackageName
        {
            get => _packageName;
            set { _packageName = value; _hasPackageName = true; }
        }
        public bool HasPackageName => _hasPackageName;

        private decimal? _price;
        private bool _hasPrice;
        public decimal? Price
        {
            get => _price;
            set { _price = value; _hasPrice = true; }
        }
        public bool HasPrice => _hasPrice;

        private string? _currency;
        private bool _hasCurrency;
        public string? Currency
        {
            get => _currency;
            set { _currency = value; _hasCurrency = true; }
        }
        public bool HasCurrency => _hasCurrency;

        private long? _creditAmount;
        private bool _hasCreditAmount;
        public long? CreditAmount
        {
            get => _creditAmount;
            set { _creditAmount = value; _hasCreditAmount = true; }
        }
        public bool HasCreditAmount => _hasCreditAmount;

        private long? _bonusCredit;
        private bool _hasBonusCredit;
        public long? BonusCredit
        {
            get => _bonusCredit;
            set { _bonusCredit = value; _hasBonusCredit = true; }
        }
        public bool HasBonusCredit => _hasBonusCredit;

        private bool? _isActive;
        private bool _hasIsActive;
        public bool? IsActive
        {
            get => _isActive;
            set { _isActive = value; _hasIsActive = true; }
        }
        public bool HasIsActive => _hasIsActive;

        public bool IsEmpty() =>
            !_hasPackageCode &&
            !_hasPackageName &&
            !_hasPrice &&
            !_hasCurrency &&
            !_hasCreditAmount &&
            !_hasBonusCredit &&
            !_hasIsActive;
    }
    public class TopUpRequest
    {
        public int PackageId { get; set; }
        public string? FrontendOrigin { get; set; }
    }

    public class CustomTopUpRequest
    {
        public long CreditAmount { get; set; }
        public string? FrontendOrigin { get; set; }
    }

    public class CustomTopUpQuoteResponse
    {
        public long CreditAmount { get; set; }
        public decimal UnitPriceVnd { get; set; }
        public decimal TotalAmountVnd { get; set; }
        public string Currency { get; set; } = "VND";
        public long MinCredits { get; set; }
        public long MaxCredits { get; set; }
    }

    public class PaymentLinkResponse
    {
        public long PaymentId { get; set; }
        public long ProviderOrderCode { get; set; }
        public decimal Amount { get; set; }
        public decimal? PriceVndSnapshot { get; set; }
        public string Currency { get; set; } = "VND";
        public long CreditAmount { get; set; }
        public int? PurchasedUses { get; set; }
        public string? PaymentPurpose { get; set; }
        public string? EntitlementType { get; set; }
        public string? PackageCode { get; set; }
        public string? PackageName { get; set; }
        public string? CompetitionScale { get; set; }
        public string Provider { get; set; } = "PayOS";
        public string TopUpType { get; set; } = "Package";
        public decimal? UnitPriceVnd { get; set; }
        public string Status { get; set; } = "Pending";
        public string? CheckoutUrl { get; set; }
        public string? PaymentUrl => CheckoutUrl;
        public string? QrCode { get; set; }
        public string? PaymentCode { get; set; }
        public string? BankCode { get; set; }
        public string? AccountNumber { get; set; }
        public string? AccountName { get; set; }
        public string? TransferContent { get; set; }
        public DateTime? ExpiredAt { get; set; }
        public int? ExpirationMinutes { get; set; }
    }

    public class PaymentProvidersResponse
    {
        public PaymentProviderStatusDto PayOS { get; set; } = new() { Enabled = true };
        public PaymentProviderStatusDto SePay { get; set; } = new() { Enabled = false };
    }

    public class PaymentProviderStatusDto
    {
        public bool Enabled { get; set; }
        public string? BankCode { get; set; }
    }

    public class PaymentStatusResponse
    {
        public long PaymentId { get; set; }
        public string TopUpType { get; set; } = "Package";
        public string? PaymentPurpose { get; set; }
        public string? PackageCode { get; set; }
        public string? PackageName { get; set; }
        public decimal Amount { get; set; }
        public decimal? PriceVndSnapshot { get; set; }
        public string Currency { get; set; } = "VND";
        public long CreditAmount { get; set; }
        public int? PurchasedUses { get; set; }
        public string? EntitlementType { get; set; }
        public string? CompetitionScale { get; set; }
        public string Provider { get; set; } = "PayOS";
        public long ProviderOrderCode { get; set; }
        public string Status { get; set; } = "Pending";
        public bool IsCompleted => string.Equals(Status, "Paid", StringComparison.OrdinalIgnoreCase);
        public bool IsCancelled => string.Equals(Status, "Cancelled", StringComparison.OrdinalIgnoreCase);
        public DateTime CreatedAt { get; set; }
        public DateTime? PaidAt { get; set; }
        public DateTime? GrantedAt { get; set; }
        public DateTime? CancelledAt { get; set; }
        public DateTime? ExpiredAt { get; set; }
    }

    public class PaymentHistoryItemDto
    {
        public long PaymentId { get; set; }
        public long ProviderOrderCode { get; set; }
        public string? ProviderTransactionId { get; set; }
        public string Provider { get; set; } = "PayOS";
        public string Status { get; set; } = "Pending";
        public string? PaymentPurpose { get; set; }
        public string? PackageCode { get; set; }
        public string? PackageName { get; set; }
        public string? EntitlementType { get; set; }
        public string? CompetitionScale { get; set; }
        public int? PurchasedUses { get; set; }
        public long CreditAmount { get; set; }
        public decimal Amount { get; set; }
        public decimal? PriceVndSnapshot { get; set; }
        public string Currency { get; set; } = "VND";
        public long? EntitlementId { get; set; }
        public int? GrantedUses { get; set; }
        public int? RemainingUses { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? PaidAt { get; set; }
        public DateTime? GrantedAt { get; set; }
        public DateTime? CancelledAt { get; set; }
        public DateTime? ExpiredAt { get; set; }
    }

    public class PagedPaymentHistoryResponse
    {
        public List<PaymentHistoryItemDto> Items { get; set; } = new();
        public int Page { get; set; }
        public int PageSize { get; set; }
        public int TotalCount { get; set; }
        public int TotalPages { get; set; }
    }

    public class DailyRewardStepDto
    {
        public int Day { get; set; }
        public long Amount { get; set; }
        public bool Claimed { get; set; }
        public bool IsToday { get; set; }
    }

    public class RewardStatusResponse
    {
        public bool CanClaimDailyLogin { get; set; }
        public long DailyLoginAmount { get; set; }
        public bool CanClaimFirstLogin { get; set; }
        public long FirstLoginAmount { get; set; }
        public long RedeemDebatePassCost { get; set; } = 200;
        public int CurrentStreak { get; set; }
        public int StreakDayInWeek { get; set; } = 1;
        public List<DailyRewardStepDto> WeeklySteps { get; set; } = new();
    }

    public class RedeemDebatePassRequest
    {
        public int Quantity { get; set; } = 1;
    }

    public class RedeemDebatePassResponse
    {
        public int PassesGranted { get; set; }
        public long PointsSpent { get; set; }
        public long NewRewardBalance { get; set; }
        public int TotalRemainingPasses { get; set; }
        public DateTime RedeemedAt { get; set; }
    }

    public class RewardClaimResponse
    {
        public long RewardClaimId { get; set; }
        public string RuleCode { get; set; } = null!;
        public long CreditAmount { get; set; }
        public long NewBalance { get; set; }
        public DateTime ClaimedAt { get; set; }
    }
}
