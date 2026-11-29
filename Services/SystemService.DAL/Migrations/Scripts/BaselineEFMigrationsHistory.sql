-- ============================================================================
-- Safe EF Core __EFMigrationsHistory Baseline Script
-- For databases created manually from SQL V0.10 without __EFMigrationsHistory.
-- Does NOT drop, recreate, or modify any existing tables or user data.
-- ============================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;

IF OBJECT_ID(N'[dbo].[__EFMigrationsHistory]', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[__EFMigrationsHistory] (
        [MigrationId] NVARCHAR(150) NOT NULL,
        [ProductVersion] NVARCHAR(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;

-- Baseline migrations whose schema already exists from SQL V0.10
DECLARE @baseline TABLE ([MigrationId] NVARCHAR(150) NOT NULL);

IF OBJECT_ID(N'[dbo].[Users]', N'U') IS NOT NULL
    INSERT INTO @baseline VALUES (N'20260924093714_InitialCreate');

IF OBJECT_ID(N'[dbo].[DebateSessions]', N'U') IS NOT NULL
    INSERT INTO @baseline VALUES (N'20260926062549_AddDebateCoreDomain');

IF OBJECT_ID(N'[dbo].[DebateChallenges]', N'U') IS NOT NULL
    INSERT INTO @baseline VALUES (N'20260926064027_AddDirect1v1AndConstraints');

IF COL_LENGTH('dbo.DebateSessions', 'Difficulty') IS NOT NULL
    INSERT INTO @baseline VALUES (N'20261103120000_AddSessionDifficulty');

IF COL_LENGTH('dbo.CompetitionMatches', 'EvaluationStatus') IS NOT NULL
    INSERT INTO @baseline VALUES (N'20261115000000_AddRoundRubricScoresAndEvaluationStatus');

IF COL_LENGTH('dbo.DebateSessions', 'EnableRag') IS NOT NULL
    INSERT INTO @baseline VALUES (N'20261123130000_AddSessionEnableRag');

IF COL_LENGTH('dbo.Topics', 'ProGuide') IS NOT NULL
    INSERT INTO @baseline VALUES (N'20261125000000_AddTopicSideGuides');

IF EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID('dbo.PaymentTransactions') AND name = 'PackageId' AND is_nullable = 1)
    INSERT INTO @baseline VALUES (N'20261125120000_AllowNullablePackageIdForCustomTopUp');

IF COL_LENGTH('dbo.DebateSessions', 'RoomCode') IS NOT NULL
    INSERT INTO @baseline VALUES (N'20261127000000_AddDebateSessionRoomCode');

IF OBJECT_ID(N'[dbo].[ServicePackages]', N'U') IS NOT NULL
   AND OBJECT_ID(N'[dbo].[UserPackageEntitlements]', N'U') IS NOT NULL
   AND OBJECT_ID(N'[dbo].[PackageUsageTransactions]', N'U') IS NOT NULL
    INSERT INTO @baseline VALUES (N'20261128120000_RefactorPaymentToPackagesAndEntitlements');

INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
SELECT b.[MigrationId], N'8.0.17'
FROM @baseline b
WHERE NOT EXISTS (
    SELECT 1 FROM [dbo].[__EFMigrationsHistory] h WHERE h.[MigrationId] = b.[MigrationId]
);

SELECT [MigrationId], [ProductVersion] FROM [dbo].[__EFMigrationsHistory] ORDER BY [MigrationId];
