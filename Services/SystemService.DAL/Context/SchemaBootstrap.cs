using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace SystemService.DAL.Context
{
    /// <summary>
    /// Tables the app creates itself at startup when they are missing, so a database that has not run the matching
    /// script in Scripts/SQL still works. Each statement is idempotent (same as the script); existing tables and
    /// data are never changed. SQL Server only.
    /// </summary>
    public static class SchemaBootstrap
    {
        /// <summary>Scripts/SQL/20261202_Notifications.sql, without its GO separators.</summary>
        private static readonly string[] Notifications =
        {
            @"IF OBJECT_ID('dbo.Notifications', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.Notifications (
        NotificationId BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Notifications PRIMARY KEY,
        UserId         INT             NOT NULL,
        Type           NVARCHAR(50)    NOT NULL,
        Title          NVARCHAR(200)   NOT NULL,
        Message        NVARCHAR(1000)  NOT NULL,
        Link           NVARCHAR(500)   NULL,
        DataJson       NVARCHAR(MAX)   NULL,
        IsRead         BIT             NOT NULL CONSTRAINT DF_Notifications_IsRead DEFAULT (0),
        CreatedAt      DATETIME2       NOT NULL,
        ReadAt         DATETIME2       NULL,
        CONSTRAINT FK_Notifications_Users_UserId FOREIGN KEY (UserId) REFERENCES dbo.Users (UserId) ON DELETE CASCADE
    );
END",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Notifications_UserId_IsRead_CreatedAt' AND object_id = OBJECT_ID('dbo.Notifications'))
    CREATE INDEX IX_Notifications_UserId_IsRead_CreatedAt ON dbo.Notifications (UserId, IsRead, CreatedAt);",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Notifications_UserId_CreatedAt' AND object_id = OBJECT_ID('dbo.Notifications'))
    CREATE INDEX IX_Notifications_UserId_CreatedAt ON dbo.Notifications (UserId, CreatedAt);",
        };

        /// <summary>Scripts/SQL/20261202_AuditAndMonitoring.sql, without its GO separators.</summary>
        private static readonly string[] AuditAndMonitoring =
        {
            @"IF OBJECT_ID(N'dbo.AuditLogs', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AuditLogs (
        AuditLogId   BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AuditLogs PRIMARY KEY,
        ActorUserId  INT                  NULL,
        ActorEmail   NVARCHAR(255)        NULL,
        ActorRole    NVARCHAR(100)        NULL,
        Action       NVARCHAR(80)         NOT NULL,
        EntityType   NVARCHAR(80)         NOT NULL,
        EntityId     NVARCHAR(100)        NOT NULL,
        Summary      NVARCHAR(500)        NOT NULL,
        DetailsJson  NVARCHAR(MAX)        NULL,
        CreatedAt    DATETIME2            NOT NULL,
        CONSTRAINT FK_AuditLogs_Users_ActorUserId FOREIGN KEY (ActorUserId) REFERENCES dbo.Users (UserId) ON DELETE SET NULL
    );
END",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLogs_CreatedAt' AND object_id = OBJECT_ID(N'dbo.AuditLogs'))
    CREATE INDEX IX_AuditLogs_CreatedAt ON dbo.AuditLogs (CreatedAt);",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLogs_Action_CreatedAt' AND object_id = OBJECT_ID(N'dbo.AuditLogs'))
    CREATE INDEX IX_AuditLogs_Action_CreatedAt ON dbo.AuditLogs (Action, CreatedAt);",
            @"IF OBJECT_ID(N'dbo.MonitoringEvents', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MonitoringEvents (
        MonitoringEventId BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_MonitoringEvents PRIMARY KEY,
        Source            NVARCHAR(50)         NOT NULL,
        EventType         NVARCHAR(80)         NOT NULL,
        ErrorCode         NVARCHAR(80)         NOT NULL,
        HttpStatus        INT                  NULL,
        CorrelationId     NVARCHAR(100)        NULL,
        Message           NVARCHAR(300)        NOT NULL,
        CreatedAt         DATETIME2            NOT NULL
    );
END",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_MonitoringEvents_CreatedAt' AND object_id = OBJECT_ID(N'dbo.MonitoringEvents'))
    CREATE INDEX IX_MonitoringEvents_CreatedAt ON dbo.MonitoringEvents (CreatedAt);",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_MonitoringEvents_Source_CreatedAt' AND object_id = OBJECT_ID(N'dbo.MonitoringEvents'))
    CREATE INDEX IX_MonitoringEvents_Source_CreatedAt ON dbo.MonitoringEvents (Source, CreatedAt);",
        };

        /// <summary>Scripts/SQL/20261202_CompetitionReview.sql, without its GO separators.</summary>
        private static readonly string[] CompetitionReview =
        {
            @"IF COL_LENGTH('dbo.Competitions', 'ApprovalStatus') IS NULL
    ALTER TABLE dbo.Competitions ADD ApprovalStatus NVARCHAR(20) NOT NULL
        CONSTRAINT DF_Competitions_ApprovalStatus DEFAULT ('Approved');",
            @"IF COL_LENGTH('dbo.Competitions', 'SubmittedForReviewAt') IS NULL
    ALTER TABLE dbo.Competitions ADD SubmittedForReviewAt DATETIME2 NULL;",
            @"IF COL_LENGTH('dbo.Competitions', 'ExpectedReviewBy') IS NULL
    ALTER TABLE dbo.Competitions ADD ExpectedReviewBy DATETIME2 NULL;",
            @"IF COL_LENGTH('dbo.Competitions', 'ReviewRequestNote') IS NULL
    ALTER TABLE dbo.Competitions ADD ReviewRequestNote NVARCHAR(1000) NULL;",
            @"IF COL_LENGTH('dbo.Competitions', 'ReviewedAt') IS NULL
    ALTER TABLE dbo.Competitions ADD ReviewedAt DATETIME2 NULL;",
            @"IF COL_LENGTH('dbo.Competitions', 'ReviewedBy') IS NULL
    ALTER TABLE dbo.Competitions ADD ReviewedBy INT NULL;",
            @"IF COL_LENGTH('dbo.Competitions', 'ReviewNote') IS NULL
    ALTER TABLE dbo.Competitions ADD ReviewNote NVARCHAR(1000) NULL;",
            @"IF COL_LENGTH('dbo.Competitions', 'IsHidden') IS NULL
    ALTER TABLE dbo.Competitions ADD IsHidden BIT NOT NULL CONSTRAINT DF_Competitions_IsHidden DEFAULT (0);",
            @"IF COL_LENGTH('dbo.Competitions', 'HiddenAt') IS NULL
    ALTER TABLE dbo.Competitions ADD HiddenAt DATETIME2 NULL, HiddenBy INT NULL, HiddenReason NVARCHAR(500) NULL;",
            @"IF COL_LENGTH('dbo.Competitions', 'IsBlocked') IS NULL
    ALTER TABLE dbo.Competitions ADD IsBlocked BIT NOT NULL CONSTRAINT DF_Competitions_IsBlocked DEFAULT (0);",
            @"IF COL_LENGTH('dbo.Competitions', 'BlockedAt') IS NULL
    ALTER TABLE dbo.Competitions ADD BlockedAt DATETIME2 NULL, BlockedBy INT NULL, BlockReason NVARCHAR(1000) NULL;",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Competitions_ApprovalStatus_ExpectedReviewBy' AND object_id = OBJECT_ID('dbo.Competitions'))
    CREATE INDEX IX_Competitions_ApprovalStatus_ExpectedReviewBy ON dbo.Competitions (ApprovalStatus, ExpectedReviewBy);",
            @"IF OBJECT_ID('dbo.CompetitionDocuments', 'U') IS NULL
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
END",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_CompetitionDocuments_CompetitionId' AND object_id = OBJECT_ID('dbo.CompetitionDocuments'))
    CREATE INDEX IX_CompetitionDocuments_CompetitionId ON dbo.CompetitionDocuments (CompetitionId);",
        };

        /// <summary>Scripts/SQL/20261202_CompetitionTopics.sql, without its GO separators.</summary>
        private static readonly string[] CompetitionTopics =
        {
            @"IF COL_LENGTH('dbo.Topics', 'CompetitionId') IS NULL
    ALTER TABLE dbo.Topics ADD CompetitionId INT NULL
        CONSTRAINT FK_Topics_Competitions_CompetitionId FOREIGN KEY REFERENCES dbo.Competitions (CompetitionId);",
            @"IF COL_LENGTH('dbo.Topics', 'RoundNumber') IS NULL
    ALTER TABLE dbo.Topics ADD RoundNumber INT NULL, PolicyAcceptedAt DATETIME2 NULL, PolicyAcceptedBy INT NULL;",
            @"IF COL_LENGTH('dbo.Topics', 'IsBlockedByAdmin') IS NULL
    ALTER TABLE dbo.Topics ADD IsBlockedByAdmin BIT NOT NULL CONSTRAINT DF_Topics_IsBlockedByAdmin DEFAULT (0),
        AdminBlockReason NVARCHAR(500) NULL, AdminBlockedAt DATETIME2 NULL, AdminBlockedBy INT NULL;",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Topics_CompetitionId' AND object_id = OBJECT_ID('dbo.Topics'))
    CREATE INDEX IX_Topics_CompetitionId ON dbo.Topics (CompetitionId);",
        };

        /// <summary>Scripts/SQL/20261202_TermsAcceptances.sql, without its GO separators.</summary>
        private static readonly string[] TermsAcceptances =
        {
            @"IF OBJECT_ID('dbo.TermsAcceptances', 'U') IS NULL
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
END",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_TermsAcceptances_UserId_TermsType_Version_CompetitionId' AND object_id = OBJECT_ID('dbo.TermsAcceptances'))
    CREATE INDEX IX_TermsAcceptances_UserId_TermsType_Version_CompetitionId ON dbo.TermsAcceptances (UserId, TermsType, Version, CompetitionId);",
        };

        public static async Task EnsureAsync(SystemDbContext db, CancellationToken ct = default)
        {
            if (!db.Database.IsSqlServer()) return;
            foreach (var sql in Notifications)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            foreach (var sql in AuditAndMonitoring)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            foreach (var sql in CompetitionReview)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            foreach (var sql in CompetitionTopics)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            foreach (var sql in TermsAcceptances)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
        }
    }
}
