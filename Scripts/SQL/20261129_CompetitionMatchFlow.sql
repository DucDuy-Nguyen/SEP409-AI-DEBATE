-- ============================================================================
-- Idempotent script: competition match day flow (branch feat/competition-match-flow)
-- Target: SQL Server (DebatePracticePlatformDB). Safe to run multiple times.
-- Same statements as the EF migrations 20261128000000 .. 20261129000000.
-- Requires the payment scripts in Services/SystemService.DAL/Migrations/Scripts
-- to have been run already (they come from main).
-- ============================================================================
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET NOCOUNT ON;
SET XACT_ABORT ON;
BEGIN TRANSACTION;
GO

-- 1. When a competition actually started / finished
IF COL_LENGTH('dbo.Competitions', 'StartedAt') IS NULL
    ALTER TABLE [dbo].[Competitions] ADD [StartedAt] DATETIME2 NULL;
GO
IF COL_LENGTH('dbo.Competitions', 'CompletedAt') IS NULL
    ALTER TABLE [dbo].[Competitions] ADD [CompletedAt] DATETIME2 NULL;
GO

-- 2. No-show rule and match check-ins
IF COL_LENGTH('dbo.Competitions', 'ForfeitAfterMinutes') IS NULL
    ALTER TABLE [dbo].[Competitions] ADD [ForfeitAfterMinutes] INT NOT NULL
        CONSTRAINT [DF_Competitions_ForfeitAfterMinutes] DEFAULT 10;
GO
IF OBJECT_ID(N'dbo.CompetitionMatchCheckIns', N'U') IS NULL
    CREATE TABLE [dbo].[CompetitionMatchCheckIns] (
        [CheckInId] BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT [PK_CompetitionMatchCheckIns] PRIMARY KEY,
        [CompetitionMatchId] INT NOT NULL CONSTRAINT [FK_CompetitionMatchCheckIns_CompetitionMatches]
            REFERENCES [dbo].[CompetitionMatches]([CompetitionMatchId]) ON DELETE CASCADE,
        [UserId] INT NOT NULL CONSTRAINT [FK_CompetitionMatchCheckIns_Users] REFERENCES [dbo].[Users]([UserId]),
        [CheckedInAt] DATETIME2 NOT NULL
    );
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_CompetitionMatchCheckIns_CompetitionMatchId_UserId')
    CREATE UNIQUE INDEX [IX_CompetitionMatchCheckIns_CompetitionMatchId_UserId]
        ON [dbo].[CompetitionMatchCheckIns] ([CompetitionMatchId], [UserId]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_CompetitionMatchCheckIns_UserId')
    CREATE INDEX [IX_CompetitionMatchCheckIns_UserId] ON [dbo].[CompetitionMatchCheckIns] ([UserId]);
GO

-- 3. Whether spectators may watch a competition's matches
IF COL_LENGTH('dbo.Competitions', 'AllowSpectators') IS NULL
    ALTER TABLE [dbo].[Competitions] ADD [AllowSpectators] BIT NOT NULL
        CONSTRAINT [DF_Competitions_AllowSpectators] DEFAULT 1;
GO

-- 4. Default scoring criteria (only the ones that are missing)
INSERT INTO [dbo].[DebateScoreWeight] (CriteriaName, Description, MaxScore, Weight, IsActive, CreatedAt, CriterionCode)
SELECT v.Name, v.Descr, 5.00, 1.0000, 1, SYSUTCDATETIME(), v.Code
FROM (VALUES
  (N'Logic', N'Logical consistency, reasoning validity, and avoidance of fallacies', N'LOGIC'),
  (N'Evidence', N'Quality, relevance, and credibility of supporting facts and examples', N'EVIDENCE'),
  (N'Relevance', N'Direct address of the core motion and debate clash points', N'RELEVANCE'),
  (N'Structure', N'Clarity, organizational flow, transitions, and time management', N'STRUCTURE'),
  (N'Persuasiveness', N'Rhetorical effectiveness, convincing impact, and audience conviction', N'PERSUASIVENESS')
) v(Name, Descr, Code)
WHERE NOT EXISTS (SELECT 1 FROM [dbo].[DebateScoreWeight] d WHERE d.CriterionCode = v.Code OR d.CriteriaName = v.Name);
GO

-- 5. Audio / video recordings of each turn
IF OBJECT_ID(N'dbo.DebateRecordings', N'U') IS NULL
    CREATE TABLE [dbo].[DebateRecordings] (
        [RecordingId] BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT [PK_DebateRecordings] PRIMARY KEY,
        [DebateSessionId] INT NOT NULL CONSTRAINT [FK_DebateRecordings_DebateSessions]
            REFERENCES [dbo].[DebateSessions]([DebateSessionId]),
        [ArgumentId] INT NOT NULL CONSTRAINT [FK_DebateRecordings_Arguments]
            REFERENCES [dbo].[Arguments]([ArgumentId]) ON DELETE CASCADE,
        [UserId] INT NOT NULL CONSTRAINT [FK_DebateRecordings_Users] REFERENCES [dbo].[Users]([UserId]),
        [Kind] NVARCHAR(10) NOT NULL,
        [ContentType] NVARCHAR(100) NOT NULL,
        [SizeBytes] BIGINT NOT NULL,
        [DurationSeconds] INT NULL,
        [StorageKey] NVARCHAR(300) NOT NULL,
        [CreatedAt] DATETIME2 NOT NULL
    );
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_DebateRecordings_ArgumentId_Kind')
    CREATE UNIQUE INDEX [IX_DebateRecordings_ArgumentId_Kind] ON [dbo].[DebateRecordings] ([ArgumentId], [Kind]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_DebateRecordings_DebateSessionId')
    CREATE INDEX [IX_DebateRecordings_DebateSessionId] ON [dbo].[DebateRecordings] ([DebateSessionId]);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_DebateRecordings_UserId')
    CREATE INDEX [IX_DebateRecordings_UserId] ON [dbo].[DebateRecordings] ([UserId]);
GO

-- 6. Record the EF migrations as applied, if the history table exists
IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NOT NULL
    EXEC(N'
        INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
        SELECT m.Id, N''8.0.17''
        FROM (VALUES
            (N''20261128000000_AddCompetitionStartedCompletedAt''),
            (N''20261128120000_AddMatchCheckInAndForfeitRule''),
            (N''20261128180000_AddCompetitionAllowSpectators''),
            (N''20261128200000_SeedDefaultDebateCriteria''),
            (N''20261129000000_AddDebateRecordings'')
        ) m(Id)
        WHERE NOT EXISTS (SELECT 1 FROM [dbo].[__EFMigrationsHistory] h WHERE h.MigrationId = m.Id);
    ');
GO

COMMIT TRANSACTION;
GO
