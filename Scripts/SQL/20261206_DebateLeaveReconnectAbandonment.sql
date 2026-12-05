-- Migration script: Debate Leave, Disconnect, Reconnect & Abandonment Tracking (1v1 & 2v2)
-- Idempotent for SQL Server

IF COL_LENGTH('dbo.DebateSessions', 'IsPaused') IS NULL
    ALTER TABLE dbo.DebateSessions ADD IsPaused BIT NOT NULL CONSTRAINT DF_DebateSessions_IsPaused DEFAULT (0);
GO

IF COL_LENGTH('dbo.DebateSessions', 'PausedAtUtc') IS NULL
    ALTER TABLE dbo.DebateSessions ADD PausedAtUtc DATETIME2 NULL;
GO

IF COL_LENGTH('dbo.DebateSessions', 'AbandonmentType') IS NULL
    ALTER TABLE dbo.DebateSessions ADD AbandonmentType NVARCHAR(40) NOT NULL CONSTRAINT DF_DebateSessions_AbandonmentType DEFAULT (N'None');
GO

IF COL_LENGTH('dbo.DebateSessions', 'AbandonmentDeadlineUtc') IS NULL
    ALTER TABLE dbo.DebateSessions ADD AbandonmentDeadlineUtc DATETIME2 NULL;
GO

IF COL_LENGTH('dbo.DebateSessions', 'AbandonmentTargetSide') IS NULL
    ALTER TABLE dbo.DebateSessions ADD AbandonmentTargetSide NVARCHAR(10) NULL;
GO

IF COL_LENGTH('dbo.DebateSessions', 'CompletionReason') IS NULL
    ALTER TABLE dbo.DebateSessions ADD CompletionReason NVARCHAR(40) NOT NULL CONSTRAINT DF_DebateSessions_CompletionReason DEFAULT (N'None');
GO

IF COL_LENGTH('dbo.DebateSessions', 'WinnerSide') IS NULL
    ALTER TABLE dbo.DebateSessions ADD WinnerSide NVARCHAR(10) NULL;
GO

IF COL_LENGTH('dbo.DebateSessions', 'EndReason') IS NULL
    ALTER TABLE dbo.DebateSessions ADD EndReason NVARCHAR(500) NULL;
GO

IF COL_LENGTH('dbo.DebateParticipants', 'ConnectionStatus') IS NULL
    ALTER TABLE dbo.DebateParticipants ADD ConnectionStatus NVARCHAR(20) NOT NULL CONSTRAINT DF_DebateParticipants_ConnectionStatus DEFAULT (N'Connected');
GO

IF COL_LENGTH('dbo.DebateParticipants', 'DisconnectReason') IS NULL
    ALTER TABLE dbo.DebateParticipants ADD DisconnectReason NVARCHAR(30) NOT NULL CONSTRAINT DF_DebateParticipants_DisconnectReason DEFAULT (N'None');
GO

IF COL_LENGTH('dbo.DebateParticipants', 'AbsentSinceUtc') IS NULL
    ALTER TABLE dbo.DebateParticipants ADD AbsentSinceUtc DATETIME2 NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DebateSessions_AbandonmentDeadlineUtc' AND object_id = OBJECT_ID(N'dbo.DebateSessions'))
    CREATE INDEX [IX_DebateSessions_AbandonmentDeadlineUtc]
        ON [dbo].[DebateSessions] ([Status], [AbandonmentDeadlineUtc])
        WHERE [AbandonmentDeadlineUtc] IS NOT NULL;
GO

