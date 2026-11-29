-- ============================================================================
-- Manual SQL Script: Admin Grant AI Debate Passes (Transaction + Idempotent)
-- Compatible with schema after 20261128140000_AddAdminGrantDebatePasses.
-- Does NOT create fake PaymentTransactions or modify Wallets / Reward Points.
-- ============================================================================

SET XACT_ABORT ON;
SET NOCOUNT ON;

DECLARE @AdminEmail NVARCHAR(256) = N'nguyenphilong226@gmail.com';
DECLARE @TargetEmail NVARCHAR(256) = N'longphivo2004@gmail.com';
DECLARE @Amount INT = 100;
DECLARE @Reason NVARCHAR(500) = N'Cấp 100 lượt AI Debate thử nghiệm cho tài khoản kiểm thử';
DECLARE @RequestId NVARCHAR(100) = N'ADMIN_GRANT_LONGPHIVO2004_100_PASSES_001';

BEGIN TRANSACTION;

DECLARE @AdminUserId INT;
DECLARE @TargetUserId INT;

SELECT TOP 1 @AdminUserId = u.UserId
FROM [dbo].[Users] u
INNER JOIN [dbo].[UserRoles] ur ON ur.UserId = u.UserId
INNER JOIN [dbo].[Roles] r ON r.RoleId = ur.RoleId
WHERE u.Email = @AdminEmail AND u.IsActive = 1 AND r.RoleName = N'Admin';

IF @AdminUserId IS NULL
    THROW 50001, 'Admin user not found or does not have Admin role.', 1;

SELECT TOP 1 @TargetUserId = u.UserId
FROM [dbo].[Users] u
WHERE u.Email = @TargetEmail AND u.IsActive = 1;

IF @TargetUserId IS NULL
    THROW 50002, 'Target user not found or inactive.', 1;

IF @Amount <= 0
    THROW 50003, 'Amount must be greater than 0.', 1;

-- Idempotency check under lock
IF EXISTS (SELECT 1 FROM [dbo].[AdminEntitlementGrants] WITH (UPDLOCK, HOLDLOCK) WHERE [RequestId] = @RequestId)
BEGIN
    SELECT g.GrantId, g.AdminUserId, g.TargetUserId, g.EntitlementId, g.Amount, g.Reason, g.RequestId, g.GrantedAt,
           N'ALREADY_GRANTED_IDEMPOTENT' AS Status
    FROM [dbo].[AdminEntitlementGrants] g
    WHERE g.RequestId = @RequestId;
    COMMIT TRANSACTION;
    RETURN;
END;

DECLARE @NowUtc DATETIME2 = SYSUTCDATETIME();
DECLARE @NewEntitlementId BIGINT;

INSERT INTO [dbo].[UserPackageEntitlements] (
    [UserId], [PackageId], [PaymentId], [GrantSource], [EntitlementType],
    [GrantedUses], [RemainingUses], [CompetitionScale], [PurchasedAt], [ExpiresAt]
)
VALUES (
    @TargetUserId, NULL, NULL, N'ADMIN_GRANT', N'DEBATE_PASS',
    @Amount, @Amount, NULL, @NowUtc, NULL
);

SET @NewEntitlementId = SCOPE_IDENTITY();

INSERT INTO [dbo].[AdminEntitlementGrants] (
    [AdminUserId], [TargetUserId], [EntitlementId], [EntitlementType],
    [Amount], [CompetitionScale], [Reason], [RequestId], [GrantedAt]
)
VALUES (
    @AdminUserId, @TargetUserId, @NewEntitlementId, N'DEBATE_PASS',
    @Amount, NULL, @Reason, @RequestId, @NowUtc
);

COMMIT TRANSACTION;

SELECT @TargetUserId AS TargetUserId, @NewEntitlementId AS EntitlementId, @Amount AS GrantedUses, N'GRANTED' AS Status;
