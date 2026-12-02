/*
    Competition review: an organizer submits a competition (with its documents) and an admin approves or rejects it.
    Registration opens only for Approved competitions. Existing competitions get ApprovalStatus = 'Approved', so nothing
    already running is affected. Documents are files in IMediaStorage (MediaStorage:RootPath); the table keeps their
    metadata. Safe to run more than once. SchemaBootstrap runs the same statements at startup.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF COL_LENGTH('dbo.Competitions', 'ApprovalStatus') IS NULL
    ALTER TABLE dbo.Competitions ADD ApprovalStatus NVARCHAR(20) NOT NULL
        CONSTRAINT DF_Competitions_ApprovalStatus DEFAULT ('Approved');
GO
IF COL_LENGTH('dbo.Competitions', 'SubmittedForReviewAt') IS NULL
    ALTER TABLE dbo.Competitions ADD SubmittedForReviewAt DATETIME2 NULL;
GO
IF COL_LENGTH('dbo.Competitions', 'ExpectedReviewBy') IS NULL
    ALTER TABLE dbo.Competitions ADD ExpectedReviewBy DATETIME2 NULL;
GO
IF COL_LENGTH('dbo.Competitions', 'ReviewRequestNote') IS NULL
    ALTER TABLE dbo.Competitions ADD ReviewRequestNote NVARCHAR(1000) NULL;
GO
IF COL_LENGTH('dbo.Competitions', 'ReviewedAt') IS NULL
    ALTER TABLE dbo.Competitions ADD ReviewedAt DATETIME2 NULL;
GO
IF COL_LENGTH('dbo.Competitions', 'ReviewedBy') IS NULL
    ALTER TABLE dbo.Competitions ADD ReviewedBy INT NULL;
GO
IF COL_LENGTH('dbo.Competitions', 'ReviewNote') IS NULL
    ALTER TABLE dbo.Competitions ADD ReviewNote NVARCHAR(1000) NULL;
GO
-- Admin moderation: hide from the public lists, or block (hide and freeze)
IF COL_LENGTH('dbo.Competitions', 'IsHidden') IS NULL
    ALTER TABLE dbo.Competitions ADD IsHidden BIT NOT NULL CONSTRAINT DF_Competitions_IsHidden DEFAULT (0);
GO
IF COL_LENGTH('dbo.Competitions', 'HiddenAt') IS NULL
    ALTER TABLE dbo.Competitions ADD HiddenAt DATETIME2 NULL, HiddenBy INT NULL, HiddenReason NVARCHAR(500) NULL;
GO
IF COL_LENGTH('dbo.Competitions', 'IsBlocked') IS NULL
    ALTER TABLE dbo.Competitions ADD IsBlocked BIT NOT NULL CONSTRAINT DF_Competitions_IsBlocked DEFAULT (0);
GO
IF COL_LENGTH('dbo.Competitions', 'BlockedAt') IS NULL
    ALTER TABLE dbo.Competitions ADD BlockedAt DATETIME2 NULL, BlockedBy INT NULL, BlockReason NVARCHAR(1000) NULL;
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Competitions_ApprovalStatus_ExpectedReviewBy' AND object_id = OBJECT_ID('dbo.Competitions'))
    CREATE INDEX IX_Competitions_ApprovalStatus_ExpectedReviewBy ON dbo.Competitions (ApprovalStatus, ExpectedReviewBy);
GO
IF OBJECT_ID('dbo.CompetitionDocuments', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.CompetitionDocuments (
        CompetitionDocumentId BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_CompetitionDocuments PRIMARY KEY,
        CompetitionId INT            NOT NULL,
        UploadedBy    INT            NOT NULL,
        DocumentType  NVARCHAR(50)   NOT NULL,
        FileName      NVARCHAR(255)  NOT NULL,
        ContentType   NVARCHAR(100)  NOT NULL,
        SizeBytes     BIGINT         NOT NULL,
        StorageKey    NVARCHAR(300)  NOT NULL,
        Note          NVARCHAR(500)  NULL,
        UploadedAt    DATETIME2      NOT NULL,
        CONSTRAINT FK_CompetitionDocuments_Competitions_CompetitionId FOREIGN KEY (CompetitionId) REFERENCES dbo.Competitions (CompetitionId) ON DELETE CASCADE,
        CONSTRAINT FK_CompetitionDocuments_Users_UploadedBy FOREIGN KEY (UploadedBy) REFERENCES dbo.Users (UserId)
    );
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_CompetitionDocuments_CompetitionId' AND object_id = OBJECT_ID('dbo.CompetitionDocuments'))
    CREATE INDEX IX_CompetitionDocuments_CompetitionId ON dbo.CompetitionDocuments (CompetitionId);
GO
