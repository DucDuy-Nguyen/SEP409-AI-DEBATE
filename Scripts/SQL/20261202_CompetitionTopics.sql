/*
    Competition topics: a competition's own set of motions, kept in dbo.Topics with CompetitionId set. They never show in
    the public catalogue, practice or search; only the organizer, the judges and admins see them until a match starts.
    The organizer confirms the content policy when saving one; an admin may block a topic. Safe to run more than once.
    SchemaBootstrap runs the same statements at startup.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF COL_LENGTH('dbo.Topics', 'CompetitionId') IS NULL
    ALTER TABLE dbo.Topics ADD CompetitionId INT NULL
        CONSTRAINT FK_Topics_Competitions_CompetitionId FOREIGN KEY REFERENCES dbo.Competitions (CompetitionId);
GO
IF COL_LENGTH('dbo.Topics', 'RoundNumber') IS NULL
    ALTER TABLE dbo.Topics ADD RoundNumber INT NULL, PolicyAcceptedAt DATETIME2 NULL, PolicyAcceptedBy INT NULL;
GO
IF COL_LENGTH('dbo.Topics', 'IsBlockedByAdmin') IS NULL
    ALTER TABLE dbo.Topics ADD IsBlockedByAdmin BIT NOT NULL CONSTRAINT DF_Topics_IsBlockedByAdmin DEFAULT (0),
        AdminBlockReason NVARCHAR(500) NULL, AdminBlockedAt DATETIME2 NULL, AdminBlockedBy INT NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Topics_CompetitionId' AND object_id = OBJECT_ID('dbo.Topics'))
    CREATE INDEX IX_Topics_CompetitionId ON dbo.Topics (CompetitionId);
GO
