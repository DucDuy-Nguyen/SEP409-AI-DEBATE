using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SystemService.DAL.Context;

#nullable disable

namespace SystemService.DAL.Migrations
{
    /// <summary>
    /// Idempotent migration allowing nullable PaymentId on UserPackageEntitlements,
    /// adding GrantSource (PAYOS | ADMIN_GRANT), and creating AdminEntitlementGrants audit table.
    /// </summary>
    [DbContext(typeof(SystemDbContext))]
    [Migration("20261128140000_AddAdminGrantDebatePasses")]
    public class AddAdminGrantDebatePasses : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

-- 1. Make UserPackageEntitlements.PaymentId nullable and replace unique index with filtered unique index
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

-- 2. Create AdminEntitlementGrants audit & idempotency table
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
");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'[dbo].[AdminEntitlementGrants]', N'U') IS NOT NULL
    DROP TABLE [dbo].[AdminEntitlementGrants];

IF COL_LENGTH('dbo.UserPackageEntitlements', 'GrantSource') IS NOT NULL
BEGIN
    IF EXISTS (SELECT 1 FROM sys.default_constraints WHERE name = 'DF_UserPackageEntitlements_GrantSource' AND parent_object_id = OBJECT_ID('dbo.UserPackageEntitlements'))
        ALTER TABLE [dbo].[UserPackageEntitlements] DROP CONSTRAINT [DF_UserPackageEntitlements_GrantSource];
    ALTER TABLE [dbo].[UserPackageEntitlements] DROP COLUMN [GrantSource];
END;
");
        }
    }
}
