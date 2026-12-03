/*
    AI Hint usage: the free AI Hint of a debater in a debate is given once (one row per debate and user), and kept so
    asking again returns the same hint. Safe to run more than once; SchemaBootstrap runs the same statements at startup.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID('dbo.AiHintUsages', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.AiHintUsages (
        AiHintUsageId   BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AiHintUsages PRIMARY KEY,
        DebateSessionId INT            NOT NULL,
        UserId          INT            NOT NULL,
        RequestId       NVARCHAR(100)  NOT NULL,
        Status          NVARCHAR(20)   NOT NULL,
        ResponseJson    NVARCHAR(MAX)  NULL,
        CreatedAt       DATETIME2      NOT NULL,
        CompletedAt     DATETIME2      NULL
    );
END

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_AiHintUsages_DebateSessionId_UserId' AND object_id = OBJECT_ID('dbo.AiHintUsages'))
    CREATE UNIQUE INDEX IX_AiHintUsages_DebateSessionId_UserId ON dbo.AiHintUsages (DebateSessionId, UserId);
