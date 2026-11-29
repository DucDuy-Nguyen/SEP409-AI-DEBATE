-- ============================================================================
-- Idempotent Migration Script: Admin Grant Debate Passes
-- Makes UserPackageEntitlements.PaymentId nullable, adds GrantSource,
-- and creates AdminEntitlementGrants audit + idempotency table.
-- ============================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;

IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_UserPackageEntitlements_Payment' AND object_id = OBJECT_ID('dbo.UserPackageEntitlements'))
    DROP INDEX [UQ_UserPackageEntitlements_Payment] ON [dbo].[UserPackageEntitlements];

IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.UserPackageEntitlements') AND name = 'PaymentId' AND is_nullable = 0)
    ALTER TABLE [dbo].[UserPackageEntitlements] ALTER COLUMN [PaymentId] BIGINT NULL;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_UserPackageEntitlements_Payment' AND object_id = OBJECT_ID('dbo.UserPackageEntitlements'))
    CREATE UNIQUE INDEX [UQ_UserPackageEntitlements_Payment]
    ON [dbo].[UserPackageEntitlements] ([PaymentId])
    WHERE [PaymentId] IS NOT NULL;

IF COL_LENGTH('dbo.UserPackageEntitlements', 'GrantSource') IS NULL
    ALTER TABLE [dbo].[UserPackageEntitlements] ADD [GrantSource] NVARCHAR(30) NOT NULL CONSTRAINT [DF_UserPackageEntitlements_GrantSource] DEFAULT (N'PAYOS');

IF OBJECT_ID(N'[dbo].[AdminEntitlementGrants]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[AdminEntitlementGrants] (
        [GrantId] BIGINT IDENTITY(1,1) NOT NULL,
        [AdminUserId] INT NOT NULL,
        [TargetUserId] INT NOT NULL,
        [EntitlementId] BIGINT NOT NULL,
        [EntitlementType] NVARCHAR(30) NOT NULL,
        [Amount] INT NOT NULL,
        [CompetitionScale] NVARCHAR(20) NULL,
        [Reason] NVARCHAR(500) NOT NULL,
        [RequestId] NVARCHAR(100) NOT NULL,
        [GrantedAt] DATETIME2 NOT NULL CONSTRAINT [DF_AdminEntitlementGrants_GrantedAt] DEFAULT (GETDATE()),
        CONSTRAINT [PK_AdminEntitlementGrants] PRIMARY KEY ([GrantId]),
        CONSTRAINT [CK_AdminEntitlementGrants_Amount] CHECK ([Amount] > 0),
        CONSTRAINT [FK_AdminEntitlementGrants_AdminUser] FOREIGN KEY ([AdminUserId]) REFERENCES [dbo].[Users]([UserId]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AdminEntitlementGrants_TargetUser] FOREIGN KEY ([TargetUserId]) REFERENCES [dbo].[Users]([UserId]) ON DELETE NO ACTION,
        CONSTRAINT [FK_AdminEntitlementGrants_Entitlement] FOREIGN KEY ([EntitlementId]) REFERENCES [dbo].[UserPackageEntitlements]([EntitlementId]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_AdminEntitlementGrants_RequestId' AND object_id = OBJECT_ID('dbo.AdminEntitlementGrants'))
    CREATE UNIQUE INDEX [UQ_AdminEntitlementGrants_RequestId] ON [dbo].[AdminEntitlementGrants] ([RequestId]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_AdminEntitlementGrants_TargetUser_GrantedAt' AND object_id = OBJECT_ID('dbo.AdminEntitlementGrants'))
    CREATE INDEX [IX_AdminEntitlementGrants_TargetUser_GrantedAt] ON [dbo].[AdminEntitlementGrants] ([TargetUserId], [GrantedAt]);

IF OBJECT_ID(N'[dbo].[__EFMigrationsHistory]', N'U') IS NOT NULL
BEGIN
    EXEC(N'
        IF NOT EXISTS (SELECT 1 FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N''20261128140000_AddAdminGrantDebatePasses'')
        INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
        VALUES (N''20261128140000_AddAdminGrantDebatePasses'', N''8.0.17'');
    ');
END;

COMMIT TRANSACTION;
