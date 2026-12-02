/*
    Terms acceptances: who agreed to which version of the participant / organizer terms, and when (a participant agrees
    for each competition they enter). Rows are only added. Safe to run more than once; SchemaBootstrap runs the same
    statements at startup.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID('dbo.TermsAcceptances', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.TermsAcceptances (
        TermsAcceptanceId BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_TermsAcceptances PRIMARY KEY,
        UserId        INT           NOT NULL,
        TermsType     NVARCHAR(20)  NOT NULL,
        Version       NVARCHAR(20)  NOT NULL,
        CompetitionId INT           NULL,
        AcceptedAt    DATETIME2     NOT NULL,
        CONSTRAINT FK_TermsAcceptances_Users_UserId FOREIGN KEY (UserId) REFERENCES dbo.Users (UserId) ON DELETE CASCADE
    );
END
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_TermsAcceptances_UserId_TermsType_Version_CompetitionId' AND object_id = OBJECT_ID('dbo.TermsAcceptances'))
    CREATE INDEX IX_TermsAcceptances_UserId_TermsType_Version_CompetitionId ON dbo.TermsAcceptances (UserId, TermsType, Version, CompetitionId);
GO
