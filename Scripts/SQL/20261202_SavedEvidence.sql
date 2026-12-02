/*
    SavedEvidence: evidence a learner saved from the evidence bank (Ngân hàng dẫn chứng).
    FactId is fact_card.id in the AI Evaluator fact base (Postgres); the content is copied so the saved list
    keeps working if the fact is later edited or removed there. Safe to run more than once.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID('dbo.SavedEvidence', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.SavedEvidence (
        SavedEvidenceId INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_SavedEvidence PRIMARY KEY,
        UserId          INT              NOT NULL,
        FactId          UNIQUEIDENTIFIER NOT NULL,
        Topic           NVARCHAR(30)     NOT NULL,
        Content         NVARCHAR(MAX)    NOT NULL,
        Citation        NVARCHAR(500)    NULL,
        Publisher       NVARCHAR(200)    NULL,
        Url             NVARCHAR(1000)   NULL,
        PublishedDate   DATE             NULL,
        SavedAt         DATETIME2        NOT NULL,
        CONSTRAINT FK_SavedEvidence_Users_UserId FOREIGN KEY (UserId) REFERENCES dbo.Users (UserId) ON DELETE CASCADE
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_SavedEvidence_UserId_FactId' AND object_id = OBJECT_ID('dbo.SavedEvidence'))
    CREATE UNIQUE INDEX IX_SavedEvidence_UserId_FactId ON dbo.SavedEvidence (UserId, FactId);
GO
