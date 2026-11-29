-- ============================================================================
-- Legacy Paid Credit Audit Report (Read-Only)
-- Use this query to identify users who purchased Credits with real money (VND)
-- via PayOS prior to the package/entitlement refactor, so administrators can
-- review and approve an explicit migration/compensation plan.
-- ============================================================================

-- 1. Paid legacy Credit top-up transactions
SELECT
    pt.PaymentId,
    pt.UserId,
    u.Email,
    u.FullName,
    pt.PackageId AS LegacyCreditPackageId,
    cp.PackageCode AS LegacyPackageCode,
    pt.Amount AS PaidVnd,
    pt.CreditAmount AS PurchasedCredits,
    pt.ProviderOrderCode,
    pt.ProviderTransactionId,
    pt.PaidAt
FROM [dbo].[PaymentTransactions] pt
INNER JOIN [dbo].[Users] u ON u.UserId = pt.UserId
LEFT JOIN [dbo].[CreditPackages] cp ON cp.PackageId = pt.PackageId
WHERE pt.Status = N'Paid'
  AND (pt.PaymentPurpose IS NULL OR pt.PaymentPurpose = N'LEGACY_CREDIT_TOPUP')
  AND pt.CreditAmount > 0
ORDER BY pt.PaidAt DESC;

-- 2. Per-user summary: Purchased Credits vs Spent Credits vs Current Wallet Balance
SELECT
    u.UserId,
    u.Email,
    u.FullName,
    w.WalletId,
    w.Balance AS CurrentWalletBalance,
    ISNULL(SUM(CASE WHEN wt.TransactionType = N'Credit' AND wt.SourceType = N'TopUp' THEN wt.Amount ELSE 0 END), 0) AS TotalTopUpCredits,
    ISNULL(SUM(CASE WHEN wt.TransactionType = N'Credit' AND wt.SourceType = N'Reward' THEN wt.Amount ELSE 0 END), 0) AS TotalRewardCredits,
    ISNULL(SUM(CASE WHEN wt.TransactionType = N'Debit' THEN wt.Amount ELSE 0 END), 0) AS TotalSpentCredits,
    ISNULL(SUM(CASE WHEN wt.TransactionType = N'Credit' AND wt.SourceType = N'Refund' THEN wt.Amount ELSE 0 END), 0) AS TotalRefundedCredits,
    ISNULL(paid.TotalPaidVnd, 0) AS TotalPaidVnd
FROM [dbo].[Users] u
INNER JOIN [dbo].[Wallets] w ON w.UserId = u.UserId
LEFT JOIN [dbo].[WalletTransactions] wt ON wt.WalletId = w.WalletId
LEFT JOIN (
    SELECT UserId, SUM(Amount) AS TotalPaidVnd
    FROM [dbo].[PaymentTransactions]
    WHERE Status = N'Paid'
      AND (PaymentPurpose IS NULL OR PaymentPurpose = N'LEGACY_CREDIT_TOPUP')
    GROUP BY UserId
) paid ON paid.UserId = u.UserId
WHERE paid.TotalPaidVnd > 0
GROUP BY u.UserId, u.Email, u.FullName, w.WalletId, w.Balance, paid.TotalPaidVnd
ORDER BY paid.TotalPaidVnd DESC;
