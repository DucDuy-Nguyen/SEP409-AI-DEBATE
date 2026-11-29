using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SystemService.DAL.Context;

#nullable disable

namespace SystemService.DAL.Migrations
{
    /// <summary>
    /// Idempotent migration introducing ServicePackages, UserPackageEntitlements,
    /// PackageUsageTransactions, and extending PaymentTransactions for package & custom pass payments.
    /// Preserves all legacy Wallets, WalletTransactions, CreditPackages, CreditRules, and PaymentTransactions data.
    /// </summary>
    [DbContext(typeof(SystemDbContext))]
    [Migration("20261128120000_RefactorPaymentToPackagesAndEntitlements")]
    public class RefactorPaymentToPackagesAndEntitlements : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. ServicePackages
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[ServicePackages]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[ServicePackages] (
        [PackageId] INT IDENTITY(1,1) NOT NULL,
        [PackageCode] NVARCHAR(50) NOT NULL,
        [PackageName] NVARCHAR(150) NOT NULL,
        [PackageType] NVARCHAR(30) NOT NULL,
        [PriceVnd] DECIMAL(18,2) NOT NULL,
        [GrantedUses] INT NOT NULL,
        [CompetitionScale] NVARCHAR(20) NULL,
        [IsActive] BIT NOT NULL CONSTRAINT [DF_ServicePackages_IsActive] DEFAULT (1),
        [CreatedAt] DATETIME2 NOT NULL CONSTRAINT [DF_ServicePackages_CreatedAt] DEFAULT (GETDATE()),
        [UpdatedAt] DATETIME2 NULL,
        CONSTRAINT [PK_ServicePackages] PRIMARY KEY ([PackageId])
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_ServicePackages_PackageCode' AND object_id = OBJECT_ID('dbo.ServicePackages'))
    CREATE UNIQUE INDEX [UQ_ServicePackages_PackageCode] ON [dbo].[ServicePackages] ([PackageCode]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ServicePackages_Type_IsActive' AND object_id = OBJECT_ID('dbo.ServicePackages'))
    CREATE INDEX [IX_ServicePackages_Type_IsActive] ON [dbo].[ServicePackages] ([PackageType], [IsActive]);
");

            // Seed 3 Debater packages + 3 Organizer packages idempotently
            migrationBuilder.Sql(@"
IF NOT EXISTS (SELECT 1 FROM [dbo].[ServicePackages] WHERE [PackageCode] = N'DEBATER_BASIC')
    INSERT INTO [dbo].[ServicePackages] ([PackageCode], [PackageName], [PackageType], [PriceVnd], [GrantedUses], [CompetitionScale], [IsActive])
    VALUES (N'DEBATER_BASIC', N'Debater Basic (10 lượt AI Debate)', N'DEBATER', 20000.00, 10, NULL, 1);

IF NOT EXISTS (SELECT 1 FROM [dbo].[ServicePackages] WHERE [PackageCode] = N'DEBATER_STANDARD')
    INSERT INTO [dbo].[ServicePackages] ([PackageCode], [PackageName], [PackageType], [PriceVnd], [GrantedUses], [CompetitionScale], [IsActive])
    VALUES (N'DEBATER_STANDARD', N'Debater Standard (30 lượt AI Debate)', N'DEBATER', 50000.00, 30, NULL, 1);

IF NOT EXISTS (SELECT 1 FROM [dbo].[ServicePackages] WHERE [PackageCode] = N'DEBATER_PREMIUM')
    INSERT INTO [dbo].[ServicePackages] ([PackageCode], [PackageName], [PackageType], [PriceVnd], [GrantedUses], [CompetitionScale], [IsActive])
    VALUES (N'DEBATER_PREMIUM', N'Debater Premium (65 lượt AI Debate)', N'DEBATER', 100000.00, 65, NULL, 1);

IF NOT EXISTS (SELECT 1 FROM [dbo].[ServicePackages] WHERE [PackageCode] = N'ORGANIZER_SMALL')
    INSERT INTO [dbo].[ServicePackages] ([PackageCode], [PackageName], [PackageType], [PriceVnd], [GrantedUses], [CompetitionScale], [IsActive])
    VALUES (N'ORGANIZER_SMALL', N'Organizer Small (Tối đa 8 cá nhân / 4 đội)', N'ORGANIZER', 19000.00, 1, N'SMALL', 1);

IF NOT EXISTS (SELECT 1 FROM [dbo].[ServicePackages] WHERE [PackageCode] = N'ORGANIZER_MEDIUM')
    INSERT INTO [dbo].[ServicePackages] ([PackageCode], [PackageName], [PackageType], [PriceVnd], [GrantedUses], [CompetitionScale], [IsActive])
    VALUES (N'ORGANIZER_MEDIUM', N'Organizer Medium (Tối đa 16 cá nhân / 8 đội)', N'ORGANIZER', 49000.00, 1, N'MEDIUM', 1);

IF NOT EXISTS (SELECT 1 FROM [dbo].[ServicePackages] WHERE [PackageCode] = N'ORGANIZER_LARGE')
    INSERT INTO [dbo].[ServicePackages] ([PackageCode], [PackageName], [PackageType], [PriceVnd], [GrantedUses], [CompetitionScale], [IsActive])
    VALUES (N'ORGANIZER_LARGE', N'Organizer Large (Tối đa 32 cá nhân / 16 đội)', N'ORGANIZER', 99000.00, 1, N'LARGE', 1);
");

            // 2. Extend PaymentTransactions safely
            migrationBuilder.Sql(@"
IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.PaymentTransactions') AND name = 'WalletId' AND is_nullable = 0)
    ALTER TABLE [dbo].[PaymentTransactions] ALTER COLUMN [WalletId] INT NULL;

DECLARE @creditCheckName NVARCHAR(128);
SELECT TOP 1 @creditCheckName = cc.name
FROM sys.check_constraints cc
WHERE cc.parent_object_id = OBJECT_ID('dbo.PaymentTransactions')
  AND cc.definition LIKE '%CreditAmount%'
  AND cc.definition NOT LIKE '%>=%';
IF @creditCheckName IS NOT NULL
    EXEC(N'ALTER TABLE [dbo].[PaymentTransactions] DROP CONSTRAINT [' + @creditCheckName + N'];');

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_PaymentTransactions_CreditAmount_NonNegative' AND parent_object_id = OBJECT_ID('dbo.PaymentTransactions'))
    ALTER TABLE [dbo].[PaymentTransactions] ADD CONSTRAINT [CK_PaymentTransactions_CreditAmount_NonNegative] CHECK ([CreditAmount] >= 0);

IF COL_LENGTH('dbo.PaymentTransactions', 'ServicePackageId') IS NULL
    ALTER TABLE [dbo].[PaymentTransactions] ADD [ServicePackageId] INT NULL;

IF COL_LENGTH('dbo.PaymentTransactions', 'PaymentPurpose') IS NULL
    ALTER TABLE [dbo].[PaymentTransactions] ADD [PaymentPurpose] NVARCHAR(40) NULL;

IF COL_LENGTH('dbo.PaymentTransactions', 'PurchasedUses') IS NULL
    ALTER TABLE [dbo].[PaymentTransactions] ADD [PurchasedUses] INT NULL;

IF COL_LENGTH('dbo.PaymentTransactions', 'EntitlementType') IS NULL
    ALTER TABLE [dbo].[PaymentTransactions] ADD [EntitlementType] NVARCHAR(30) NULL;

IF COL_LENGTH('dbo.PaymentTransactions', 'CompetitionScale') IS NULL
    ALTER TABLE [dbo].[PaymentTransactions] ADD [CompetitionScale] NVARCHAR(20) NULL;

IF COL_LENGTH('dbo.PaymentTransactions', 'PriceVndSnapshot') IS NULL
    ALTER TABLE [dbo].[PaymentTransactions] ADD [PriceVndSnapshot] DECIMAL(18,2) NULL;

IF COL_LENGTH('dbo.PaymentTransactions', 'GrantedAt') IS NULL
    ALTER TABLE [dbo].[PaymentTransactions] ADD [GrantedAt] DATETIME2 NULL;

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_PaymentTransactions_ServicePackages_ServicePackageId')
    ALTER TABLE [dbo].[PaymentTransactions]
    ADD CONSTRAINT [FK_PaymentTransactions_ServicePackages_ServicePackageId]
    FOREIGN KEY ([ServicePackageId]) REFERENCES [dbo].[ServicePackages]([PackageId]) ON DELETE NO ACTION;
");

            // 3. UserPackageEntitlements
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[UserPackageEntitlements]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[UserPackageEntitlements] (
        [EntitlementId] BIGINT IDENTITY(1,1) NOT NULL,
        [UserId] INT NOT NULL,
        [PackageId] INT NULL,
        [PaymentId] BIGINT NOT NULL,
        [EntitlementType] NVARCHAR(30) NOT NULL,
        [GrantedUses] INT NOT NULL,
        [RemainingUses] INT NOT NULL,
        [CompetitionScale] NVARCHAR(20) NULL,
        [PurchasedAt] DATETIME2 NOT NULL CONSTRAINT [DF_UserPackageEntitlements_PurchasedAt] DEFAULT (GETDATE()),
        [ExpiresAt] DATETIME2 NULL,
        [RowVersion] ROWVERSION NOT NULL,
        CONSTRAINT [PK_UserPackageEntitlements] PRIMARY KEY ([EntitlementId]),
        CONSTRAINT [CK_UserPackageEntitlements_GrantedUses] CHECK ([GrantedUses] > 0),
        CONSTRAINT [CK_UserPackageEntitlements_RemainingUses] CHECK ([RemainingUses] >= 0 AND [RemainingUses] <= [GrantedUses]),
        CONSTRAINT [FK_UserPackageEntitlements_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users]([UserId]) ON DELETE NO ACTION,
        CONSTRAINT [FK_UserPackageEntitlements_ServicePackages_PackageId] FOREIGN KEY ([PackageId]) REFERENCES [dbo].[ServicePackages]([PackageId]) ON DELETE NO ACTION,
        CONSTRAINT [FK_UserPackageEntitlements_PaymentTransactions_PaymentId] FOREIGN KEY ([PaymentId]) REFERENCES [dbo].[PaymentTransactions]([PaymentId]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_UserPackageEntitlements_Payment' AND object_id = OBJECT_ID('dbo.UserPackageEntitlements'))
    CREATE UNIQUE INDEX [UQ_UserPackageEntitlements_Payment] ON [dbo].[UserPackageEntitlements] ([PaymentId]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_UserPackageEntitlements_User_Type_Remaining' AND object_id = OBJECT_ID('dbo.UserPackageEntitlements'))
    CREATE INDEX [IX_UserPackageEntitlements_User_Type_Remaining] ON [dbo].[UserPackageEntitlements] ([UserId], [EntitlementType], [RemainingUses], [ExpiresAt]);
");

            // 4. PackageUsageTransactions
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[PackageUsageTransactions]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[PackageUsageTransactions] (
        [UsageId] BIGINT IDENTITY(1,1) NOT NULL,
        [EntitlementId] BIGINT NOT NULL,
        [UserId] INT NOT NULL,
        [UsageType] NVARCHAR(30) NOT NULL,
        [ReferenceType] NVARCHAR(50) NOT NULL,
        [ReferenceId] BIGINT NOT NULL,
        [Status] NVARCHAR(20) NOT NULL CONSTRAINT [DF_PackageUsageTransactions_Status] DEFAULT (N'CONSUMED'),
        [CreatedAt] DATETIME2 NOT NULL CONSTRAINT [DF_PackageUsageTransactions_CreatedAt] DEFAULT (GETDATE()),
        [RefundedAt] DATETIME2 NULL,
        CONSTRAINT [PK_PackageUsageTransactions] PRIMARY KEY ([UsageId]),
        CONSTRAINT [FK_PackageUsageTransactions_UserPackageEntitlements_EntitlementId] FOREIGN KEY ([EntitlementId]) REFERENCES [dbo].[UserPackageEntitlements]([EntitlementId]) ON DELETE NO ACTION,
        CONSTRAINT [FK_PackageUsageTransactions_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users]([UserId]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'UQ_PackageUsageTransactions_ActiveReference' AND object_id = OBJECT_ID('dbo.PackageUsageTransactions'))
    CREATE UNIQUE INDEX [UQ_PackageUsageTransactions_ActiveReference]
    ON [dbo].[PackageUsageTransactions] ([UsageType], [ReferenceType], [ReferenceId])
    WHERE [Status] = N'CONSUMED';

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_PackageUsageTransactions_User_CreatedAt' AND object_id = OBJECT_ID('dbo.PackageUsageTransactions'))
    CREATE INDEX [IX_PackageUsageTransactions_User_CreatedAt] ON [dbo].[PackageUsageTransactions] ([UserId], [CreatedAt]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_PackageUsageTransactions_Entitlement' AND object_id = OBJECT_ID('dbo.PackageUsageTransactions'))
    CREATE INDEX [IX_PackageUsageTransactions_Entitlement] ON [dbo].[PackageUsageTransactions] ([EntitlementId]);
");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[PackageUsageTransactions]', N'U') IS NOT NULL
    DROP TABLE [dbo].[PackageUsageTransactions];

IF OBJECT_ID(N'[dbo].[UserPackageEntitlements]', N'U') IS NOT NULL
    DROP TABLE [dbo].[UserPackageEntitlements];

IF EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_PaymentTransactions_ServicePackages_ServicePackageId')
    ALTER TABLE [dbo].[PaymentTransactions] DROP CONSTRAINT [FK_PaymentTransactions_ServicePackages_ServicePackageId];

IF COL_LENGTH('dbo.PaymentTransactions', 'GrantedAt') IS NOT NULL
    ALTER TABLE [dbo].[PaymentTransactions] DROP COLUMN [GrantedAt];

IF COL_LENGTH('dbo.PaymentTransactions', 'PriceVndSnapshot') IS NOT NULL
    ALTER TABLE [dbo].[PaymentTransactions] DROP COLUMN [PriceVndSnapshot];

IF COL_LENGTH('dbo.PaymentTransactions', 'CompetitionScale') IS NOT NULL
    ALTER TABLE [dbo].[PaymentTransactions] DROP COLUMN [CompetitionScale];

IF COL_LENGTH('dbo.PaymentTransactions', 'EntitlementType') IS NOT NULL
    ALTER TABLE [dbo].[PaymentTransactions] DROP COLUMN [EntitlementType];

IF COL_LENGTH('dbo.PaymentTransactions', 'PurchasedUses') IS NOT NULL
    ALTER TABLE [dbo].[PaymentTransactions] DROP COLUMN [PurchasedUses];

IF COL_LENGTH('dbo.PaymentTransactions', 'PaymentPurpose') IS NOT NULL
    ALTER TABLE [dbo].[PaymentTransactions] DROP COLUMN [PaymentPurpose];

IF COL_LENGTH('dbo.PaymentTransactions', 'ServicePackageId') IS NOT NULL
    ALTER TABLE [dbo].[PaymentTransactions] DROP COLUMN [ServicePackageId];

IF OBJECT_ID(N'[dbo].[ServicePackages]', N'U') IS NOT NULL
    DROP TABLE [dbo].[ServicePackages];
");
        }
    }
}
