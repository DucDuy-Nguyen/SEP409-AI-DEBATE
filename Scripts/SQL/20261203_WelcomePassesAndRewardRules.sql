/*
    1. Update CreditRules:
       - DAILY_LOGIN = 100
       - FIRST_LOGIN = 200
       - AI_HINT = 0 (AI Hint is free, auto-triggered in Rebuttal round only)
       - REDEEM_DEBATE_PASS_POINTS = 200 (200 reward points -> 1 AI Debate pass)
    2. Grant 5 welcome AI Debate passes (GrantSource = 'WELCOME_BONUS') to all existing Debater accounts
       that have not yet received a WELCOME_BONUS entitlement.
    Safe to run multiple times (idempotent).
*/
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

-- 1. Upsert CreditRules
IF EXISTS (SELECT 1 FROM dbo.CreditRules WHERE RuleCode = N'DAILY_LOGIN')
    UPDATE dbo.CreditRules SET CreditAmount = 100, Description = N'Điểm thưởng điểm danh đăng nhập hàng ngày', IsActive = 1, UpdatedAt = GETUTCDATE() WHERE RuleCode = N'DAILY_LOGIN';
ELSE
    INSERT INTO dbo.CreditRules (RuleCode, CreditAmount, Description, IsActive, CreatedAt, UpdatedAt)
    VALUES (N'DAILY_LOGIN', 100, N'Điểm thưởng điểm danh đăng nhập hàng ngày', 1, GETUTCDATE(), GETUTCDATE());

IF EXISTS (SELECT 1 FROM dbo.CreditRules WHERE RuleCode = N'FIRST_LOGIN')
    UPDATE dbo.CreditRules SET CreditAmount = 200, Description = N'Điểm thưởng chào mừng đăng nhập lần đầu', IsActive = 1, UpdatedAt = GETUTCDATE() WHERE RuleCode = N'FIRST_LOGIN';
ELSE
    INSERT INTO dbo.CreditRules (RuleCode, CreditAmount, Description, IsActive, CreatedAt, UpdatedAt)
    VALUES (N'FIRST_LOGIN', 200, N'Điểm thưởng chào mừng đăng nhập lần đầu', 1, GETUTCDATE(), GETUTCDATE());

IF EXISTS (SELECT 1 FROM dbo.CreditRules WHERE RuleCode = N'AI_HINT')
    UPDATE dbo.CreditRules SET CreditAmount = 0, Description = N'AI Hint miễn phí (tự động ở vòng Phản biện)', IsActive = 1, UpdatedAt = GETUTCDATE() WHERE RuleCode = N'AI_HINT';
ELSE
    INSERT INTO dbo.CreditRules (RuleCode, CreditAmount, Description, IsActive, CreatedAt, UpdatedAt)
    VALUES (N'AI_HINT', 0, N'AI Hint miễn phí (tự động ở vòng Phản biện)', 1, GETUTCDATE(), GETUTCDATE());

IF EXISTS (SELECT 1 FROM dbo.CreditRules WHERE RuleCode = N'REDEEM_DEBATE_PASS_POINTS')
    UPDATE dbo.CreditRules SET CreditAmount = 200, Description = N'Quy đổi 200 điểm thưởng lấy 1 lượt AI Debate', IsActive = 1, UpdatedAt = GETUTCDATE() WHERE RuleCode = N'REDEEM_DEBATE_PASS_POINTS';
ELSE
    INSERT INTO dbo.CreditRules (RuleCode, CreditAmount, Description, IsActive, CreatedAt, UpdatedAt)
    VALUES (N'REDEEM_DEBATE_PASS_POINTS', 200, N'Quy đổi 200 điểm thưởng lấy 1 lượt AI Debate', 1, GETUTCDATE(), GETUTCDATE());

-- 2. Grant 5 welcome AI Debate passes to all existing Debater accounts without WELCOME_BONUS
INSERT INTO dbo.UserPackageEntitlements
    (UserId, PackageId, PaymentId, GrantSource, EntitlementType, GrantedUses, RemainingUses, CompetitionScale, PurchasedAt, ExpiresAt)
SELECT DISTINCT
    ur.UserId,
    NULL,
    NULL,
    N'WELCOME_BONUS',
    N'DEBATE_PASS',
    5,
    5,
    NULL,
    GETUTCDATE(),
    NULL
FROM dbo.UserRoles ur
INNER JOIN dbo.Roles r ON r.RoleId = ur.RoleId
WHERE r.RoleName = N'Debater'
  AND NOT EXISTS (
      SELECT 1 FROM dbo.UserPackageEntitlements e
      WHERE e.UserId = ur.UserId
        AND e.GrantSource = N'WELCOME_BONUS'
        AND e.EntitlementType = N'DEBATE_PASS'
  );

COMMIT TRANSACTION;
GO

