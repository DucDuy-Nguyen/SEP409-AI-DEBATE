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
            @"IF COL_LENGTH('dbo.CompetitionDocuments', 'RecipientUserId') IS NULL
    ALTER TABLE dbo.CompetitionDocuments ADD RecipientUserId INT NULL
        CONSTRAINT FK_CompetitionDocuments_Users_RecipientUserId FOREIGN KEY REFERENCES dbo.Users (UserId);",
            @"IF COL_LENGTH('dbo.CompetitionDocuments', 'Achievement') IS NULL
    ALTER TABLE dbo.CompetitionDocuments ADD Achievement NVARCHAR(50) NULL;",
            @"IF COL_LENGTH('dbo.CompetitionDocuments', 'IsPublished') IS NULL
    ALTER TABLE dbo.CompetitionDocuments ADD IsPublished BIT NOT NULL CONSTRAINT DF_CompetitionDocuments_IsPublished DEFAULT (0),
        PublishedAt DATETIME2 NULL;",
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

        /// <summary>Scripts/SQL/20261203_MatchTiming.sql.</summary>
        private static readonly string[] MatchTiming =
        {
            @"IF COL_LENGTH('dbo.Competitions', 'MatchPrepSeconds') IS NULL
    ALTER TABLE dbo.Competitions ADD
        MatchPrepSeconds INT NOT NULL CONSTRAINT DF_Competitions_MatchPrepSeconds DEFAULT (300),
        MatchTurnSeconds INT NOT NULL CONSTRAINT DF_Competitions_MatchTurnSeconds DEFAULT (180);",
            @"IF COL_LENGTH('dbo.CompetitionMatches', 'PrepSeconds') IS NULL
    ALTER TABLE dbo.CompetitionMatches ADD PrepSeconds INT NULL, TurnSeconds INT NULL;",
            @"IF COL_LENGTH('dbo.DebateSessions', 'RoundDurationSeconds') IS NULL
    ALTER TABLE dbo.DebateSessions ADD RoundDurationSeconds INT NULL;",
            // Scripts/SQL/20261203_TurnPrepTiming.sql
            @"IF COL_LENGTH('dbo.Competitions', 'MatchTurnPrepSeconds') IS NULL
    ALTER TABLE dbo.Competitions ADD MatchTurnPrepSeconds INT NOT NULL CONSTRAINT DF_Competitions_MatchTurnPrepSeconds DEFAULT (60);",
            @"IF COL_LENGTH('dbo.CompetitionMatches', 'TurnPrepSeconds') IS NULL
    ALTER TABLE dbo.CompetitionMatches ADD TurnPrepSeconds INT NULL;",
            @"IF COL_LENGTH('dbo.DebateSessions', 'TurnPrepSeconds') IS NULL
    ALTER TABLE dbo.DebateSessions ADD TurnPrepSeconds INT NULL;",
        };

        /// <summary>Scripts/SQL/20261204_CompetitionImage.sql.</summary>
        private static readonly string[] CompetitionImage =
        {
            @"IF COL_LENGTH('dbo.Competitions', 'ImageKey') IS NULL
    ALTER TABLE dbo.Competitions ADD ImageKey NVARCHAR(300) NULL;",
            @"IF COL_LENGTH('dbo.Competitions', 'ImageContentType') IS NULL
    ALTER TABLE dbo.Competitions ADD ImageContentType NVARCHAR(100) NULL;",
            @"IF COL_LENGTH('dbo.Competitions', 'ImageUpdatedAt') IS NULL
    ALTER TABLE dbo.Competitions ADD ImageUpdatedAt DATETIME2 NULL;",
            @"IF COL_LENGTH('dbo.Competitions', 'ImageStorageKey') IS NOT NULL
    EXEC(N'UPDATE dbo.Competitions SET ImageKey = ImageStorageKey WHERE ImageKey IS NULL AND ImageStorageKey IS NOT NULL;');",
        };

        /// <summary>Scripts/SQL/20261204_CompetitionCriteriaWeights.sql.</summary>
        private static readonly string[] CompetitionCriteriaWeights =
        {
            @"IF OBJECT_ID(N'dbo.CompetitionCriteriaWeights', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[CompetitionCriteriaWeights] (
        [CompetitionId] INT          NOT NULL,
        [CriteriaId]    INT          NOT NULL,
        [WeightPercent] DECIMAL(5,2) NOT NULL,
        [UpdatedAt]     DATETIME2    NOT NULL,
        CONSTRAINT [PK_CompetitionCriteriaWeights] PRIMARY KEY ([CompetitionId], [CriteriaId]),
        CONSTRAINT [FK_CompetitionCriteriaWeights_Competitions_CompetitionId] FOREIGN KEY ([CompetitionId]) REFERENCES [dbo].[Competitions]([CompetitionId]) ON DELETE CASCADE,
        CONSTRAINT [FK_CompetitionCriteriaWeights_DebateScoreWeight_CriteriaId] FOREIGN KEY ([CriteriaId]) REFERENCES [dbo].[DebateScoreWeight]([CriteriaId]),
        CONSTRAINT [CK_CompetitionCriteriaWeights_WeightPercent] CHECK ([WeightPercent] >= 0 AND [WeightPercent] <= 100)
    );
END",
        };

        /// <summary>Scripts/SQL/20261203_TournamentCertificates.sql, without its GO separators.</summary>
        private static readonly string[] TournamentCertificates =
        {
            @"IF OBJECT_ID(N'dbo.TournamentCertificates', N'U') IS NULL
BEGIN
    CREATE TABLE [dbo].[TournamentCertificates] (
        [Id]                  BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT [PK_TournamentCertificates] PRIMARY KEY,
        [CertificateCode]     NVARCHAR(40)         NOT NULL,
        [UserId]              INT                  NOT NULL,
        [TournamentId]        INT                  NOT NULL,
        [OrganizerId]         INT                  NOT NULL,
        [TeamId]              INT                  NULL,
        [RecipientName]       NVARCHAR(200)        NOT NULL,
        [TournamentName]      NVARCHAR(250)        NOT NULL,
        [OrganizerName]       NVARCHAR(250)        NOT NULL,
        [RepresentativeName]  NVARCHAR(200)        NOT NULL,
        [RepresentativeTitle] NVARCHAR(150)        NOT NULL CONSTRAINT [DF_TournamentCertificates_RepTitle] DEFAULT (N'TRƯỞNG BAN TỔ CHỨC'),
        [Achievement]         NVARCHAR(50)         NOT NULL,
        [AchievementLabel]    NVARCHAR(150)        NOT NULL,
        [Citation]            NVARCHAR(600)        NOT NULL,
        [OrganizerLogoUrl]    NVARCHAR(500)        NULL,
        [SignatureUrl]        NVARCHAR(500)        NULL,
        [TournamentStartDate] DATETIME2            NOT NULL,
        [TournamentEndDate]   DATETIME2            NOT NULL,
        [IssuedAt]            DATETIME2            NOT NULL,
        [IssuedBy]            INT                  NOT NULL,
        [Status]              NVARCHAR(20)         NOT NULL CONSTRAINT [DF_TournamentCertificates_Status] DEFAULT (N'Valid'),
        [RevokedAt]           DATETIME2            NULL,
        [RevokedBy]           INT                  NULL,
        [RevocationReason]    NVARCHAR(1000)       NULL,
        [CreatedAt]           DATETIME2            NOT NULL,
        CONSTRAINT [FK_TournamentCertificates_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users]([UserId]),
        CONSTRAINT [FK_TournamentCertificates_Competitions_TournamentId] FOREIGN KEY ([TournamentId]) REFERENCES [dbo].[Competitions]([CompetitionId]),
        CONSTRAINT [FK_TournamentCertificates_Users_OrganizerId] FOREIGN KEY ([OrganizerId]) REFERENCES [dbo].[Users]([UserId]),
        CONSTRAINT [FK_TournamentCertificates_Users_IssuedBy] FOREIGN KEY ([IssuedBy]) REFERENCES [dbo].[Users]([UserId]),
        CONSTRAINT [FK_TournamentCertificates_Users_RevokedBy] FOREIGN KEY ([RevokedBy]) REFERENCES [dbo].[Users]([UserId])
    );
END",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_TournamentCertificates_CertificateCode' AND object_id = OBJECT_ID(N'dbo.TournamentCertificates'))
    CREATE UNIQUE INDEX [UQ_TournamentCertificates_CertificateCode] ON [dbo].[TournamentCertificates] ([CertificateCode]);",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_TournamentCertificates_Active_User_Tournament_Achievement' AND object_id = OBJECT_ID(N'dbo.TournamentCertificates'))
    CREATE UNIQUE INDEX [UQ_TournamentCertificates_Active_User_Tournament_Achievement] ON [dbo].[TournamentCertificates] ([UserId], [TournamentId], [Achievement]) WHERE [Status] = N'Valid';",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_TournamentCertificates_TournamentId' AND object_id = OBJECT_ID(N'dbo.TournamentCertificates'))
    CREATE INDEX [IX_TournamentCertificates_TournamentId] ON [dbo].[TournamentCertificates] ([TournamentId]);",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_TournamentCertificates_UserId' AND object_id = OBJECT_ID(N'dbo.TournamentCertificates'))
    CREATE INDEX [IX_TournamentCertificates_UserId] ON [dbo].[TournamentCertificates] ([UserId]);",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_TournamentCertificates_Status_IssuedAt' AND object_id = OBJECT_ID(N'dbo.TournamentCertificates'))
    CREATE INDEX [IX_TournamentCertificates_Status_IssuedAt] ON [dbo].[TournamentCertificates] ([Status], [IssuedAt]);",
        };

        /// <summary>Scripts/SQL/20261203_AiHintUsages.sql.</summary>
        private static readonly string[] AiHintUsages =
        {
            @"IF OBJECT_ID('dbo.AiHintUsages', 'U') IS NULL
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
END",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_AiHintUsages_DebateSessionId_UserId' AND object_id = OBJECT_ID('dbo.AiHintUsages'))
    CREATE UNIQUE INDEX IX_AiHintUsages_DebateSessionId_UserId ON dbo.AiHintUsages (DebateSessionId, UserId);",
        };

        /// <summary>Scripts/SQL/20261204_SingleRolePerUser.sql.</summary>
        private static readonly string[] SingleRolePerUser =
        {
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_UserRoles_UserId' AND object_id = OBJECT_ID(N'dbo.UserRoles'))
BEGIN
    ;WITH RankedRoles AS (
        SELECT
            ur.UserId,
            ur.RoleId,
            ROW_NUMBER() OVER (
                PARTITION BY ur.UserId
                ORDER BY
                    CASE LOWER(ISNULL(r.RoleName, ''))
                        WHEN 'admin' THEN 1
                        WHEN 'administrator' THEN 1
                        WHEN 'organizer' THEN 2
                        WHEN 'debater' THEN 3
                        ELSE 4
                    END ASC,
                    ur.AssignedAt ASC,
                    ur.RoleId ASC
            ) AS rn
        FROM dbo.UserRoles ur
        LEFT JOIN dbo.Roles r ON r.RoleId = ur.RoleId
    )
    DELETE ur
    FROM dbo.UserRoles ur
    INNER JOIN RankedRoles rr
        ON rr.UserId = ur.UserId AND rr.RoleId = ur.RoleId
    WHERE rr.rn > 1;

    CREATE UNIQUE INDEX [UQ_UserRoles_UserId] ON [dbo].[UserRoles] ([UserId]);
END",
        };

        /// <summary>Scripts/SQL/20261205_OrganizerVerification.sql.</summary>
        private static readonly string[] OrganizerVerification =
        {
            @"IF COL_LENGTH('dbo.Users', 'OrganizerVerificationStatus') IS NULL
BEGIN
    ALTER TABLE dbo.Users ADD
        OrganizerVerificationStatus NVARCHAR(20) NOT NULL CONSTRAINT DF_Users_OrganizerVerificationStatus DEFAULT (N'None'),
        OrganizerVerifiedAt DATETIME2 NULL,
        CanJudgeMatches BIT NOT NULL CONSTRAINT DF_Users_CanJudgeMatches DEFAULT (0);
END",
            @"UPDATE u
SET u.OrganizerVerificationStatus = N'Verified',
    u.CanJudgeMatches = 1,
    u.OrganizerVerifiedAt = ISNULL(u.OrganizerVerifiedAt, GETUTCDATE())
FROM dbo.Users u
INNER JOIN dbo.UserRoles ur ON ur.UserId = u.UserId
INNER JOIN dbo.Roles r ON r.RoleId = ur.RoleId
WHERE LOWER(r.RoleName) = 'organizer'
  AND u.OrganizerVerificationStatus = N'None';",
            @"IF OBJECT_ID('dbo.OrganizerVerificationRequests', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.OrganizerVerificationRequests (
        RequestId                   BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_OrganizerVerificationRequests PRIMARY KEY,
        UserId                      INT            NOT NULL,
        OrganizationType            NVARCHAR(30)   NOT NULL,
        OrganizationName            NVARCHAR(200)  NULL,
        RepresentativeName          NVARCHAR(150)  NOT NULL,
        RepresentativeRole          NVARCHAR(100)  NULL,
        ContactPhone                NVARCHAR(30)   NOT NULL,
        OrganizationTaxOrCode       NVARCHAR(100)  NULL,
        OfficialLinkUrl             NVARCHAR(500)  NULL,
        RequestJudgingAuthority     BIT            NOT NULL CONSTRAINT DF_OrgVerifReq_ReqJudge DEFAULT (0),
        JudgingExperienceSummary    NVARCHAR(2000) NULL,
        LegalDeclarationAcceptedAt  DATETIME2      NOT NULL,
        CodeOfConductAcceptedAt     DATETIME2      NULL,
        Status                      NVARCHAR(20)   NOT NULL CONSTRAINT DF_OrgVerifReq_Status DEFAULT (N'Pending'),
        ApprovedJudgingAuthority    BIT            NOT NULL CONSTRAINT DF_OrgVerifReq_AppJudge DEFAULT (0),
        SubmittedAt                 DATETIME2      NOT NULL,
        ReviewedBy                  INT            NULL,
        ReviewedAt                  DATETIME2      NULL,
        ReviewNote                  NVARCHAR(1000) NULL,
        CONSTRAINT FK_OrgVerifReq_Users FOREIGN KEY (UserId) REFERENCES dbo.Users(UserId),
        CONSTRAINT FK_OrgVerifReq_Reviewer FOREIGN KEY (ReviewedBy) REFERENCES dbo.Users(UserId)
    );
END",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OrganizerVerificationRequests_UserId_SubmittedAt' AND object_id = OBJECT_ID(N'dbo.OrganizerVerificationRequests'))
    CREATE INDEX [IX_OrganizerVerificationRequests_UserId_SubmittedAt] ON [dbo].[OrganizerVerificationRequests] ([UserId], [SubmittedAt]);",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OrganizerVerificationRequests_Status_SubmittedAt' AND object_id = OBJECT_ID(N'dbo.OrganizerVerificationRequests'))
    CREATE INDEX [IX_OrganizerVerificationRequests_Status_SubmittedAt] ON [dbo].[OrganizerVerificationRequests] ([Status], [SubmittedAt]);",
            @"IF OBJECT_ID('dbo.OrganizerVerificationDocuments', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.OrganizerVerificationDocuments (
        DocumentId    BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_OrganizerVerificationDocuments PRIMARY KEY,
        RequestId     BIGINT         NOT NULL,
        DocType       NVARCHAR(40)   NOT NULL,
        FileName      NVARCHAR(255)  NOT NULL,
        ContentType   NVARCHAR(100)  NOT NULL,
        FileSizeBytes BIGINT         NOT NULL,
        StorageKey    NVARCHAR(500)  NOT NULL,
        UploadedAt    DATETIME2      NOT NULL,
        CONSTRAINT FK_OrgVerifDoc_Request FOREIGN KEY (RequestId) REFERENCES dbo.OrganizerVerificationRequests(RequestId) ON DELETE CASCADE
    );
END",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OrganizerVerificationDocuments_RequestId' AND object_id = OBJECT_ID(N'dbo.OrganizerVerificationDocuments'))
    CREATE INDEX [IX_OrganizerVerificationDocuments_RequestId] ON [dbo].[OrganizerVerificationDocuments] ([RequestId]);",
        };

        /// <summary>Scripts/SQL/20261206_DebateLeaveReconnectAbandonment.sql.</summary>
        private static readonly string[] DebateAbandonmentTracking =
        {
            @"IF COL_LENGTH('dbo.DebateSessions', 'IsPaused') IS NULL
    ALTER TABLE dbo.DebateSessions ADD IsPaused BIT NOT NULL CONSTRAINT DF_DebateSessions_IsPaused DEFAULT (0);",
            @"IF COL_LENGTH('dbo.DebateSessions', 'PausedAtUtc') IS NULL
    ALTER TABLE dbo.DebateSessions ADD PausedAtUtc DATETIME2 NULL;",
            @"IF COL_LENGTH('dbo.DebateSessions', 'AbandonmentType') IS NULL
    ALTER TABLE dbo.DebateSessions ADD AbandonmentType NVARCHAR(40) NOT NULL CONSTRAINT DF_DebateSessions_AbandonmentType DEFAULT (N'None');",
            @"IF COL_LENGTH('dbo.DebateSessions', 'AbandonmentDeadlineUtc') IS NULL
    ALTER TABLE dbo.DebateSessions ADD AbandonmentDeadlineUtc DATETIME2 NULL;",
            @"IF COL_LENGTH('dbo.DebateSessions', 'AbandonmentTargetSide') IS NULL
    ALTER TABLE dbo.DebateSessions ADD AbandonmentTargetSide NVARCHAR(10) NULL;",
            @"IF COL_LENGTH('dbo.DebateSessions', 'CompletionReason') IS NULL
    ALTER TABLE dbo.DebateSessions ADD CompletionReason NVARCHAR(40) NOT NULL CONSTRAINT DF_DebateSessions_CompletionReason DEFAULT (N'None');",
            @"IF COL_LENGTH('dbo.DebateSessions', 'WinnerSide') IS NULL
    ALTER TABLE dbo.DebateSessions ADD WinnerSide NVARCHAR(10) NULL;",
            @"IF COL_LENGTH('dbo.DebateSessions', 'EndReason') IS NULL
    ALTER TABLE dbo.DebateSessions ADD EndReason NVARCHAR(500) NULL;",
            @"IF COL_LENGTH('dbo.DebateSessions', 'ScoringPreset') IS NULL
    ALTER TABLE dbo.DebateSessions ADD ScoringPreset NVARCHAR(20) NULL;",
            @"IF COL_LENGTH('dbo.DebateParticipants', 'ConnectionStatus') IS NULL
    ALTER TABLE dbo.DebateParticipants ADD ConnectionStatus NVARCHAR(20) NOT NULL CONSTRAINT DF_DebateParticipants_ConnectionStatus DEFAULT (N'Connected');",
            @"IF COL_LENGTH('dbo.DebateParticipants', 'DisconnectReason') IS NULL
    ALTER TABLE dbo.DebateParticipants ADD DisconnectReason NVARCHAR(30) NOT NULL CONSTRAINT DF_DebateParticipants_DisconnectReason DEFAULT (N'None');",
            @"IF COL_LENGTH('dbo.DebateParticipants', 'AbsentSinceUtc') IS NULL
    ALTER TABLE dbo.DebateParticipants ADD AbsentSinceUtc DATETIME2 NULL;",
            @"IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_DebateSessions_AbandonmentDeadlineUtc' AND object_id = OBJECT_ID(N'dbo.DebateSessions'))
    CREATE INDEX [IX_DebateSessions_AbandonmentDeadlineUtc] ON [dbo].[DebateSessions] ([Status], [AbandonmentDeadlineUtc]) WHERE [AbandonmentDeadlineUtc] IS NOT NULL;",
        };

        /// <summary>Scripts/SQL/20261206_ArgumentDeliveryAnalytics.sql.</summary>
        private static readonly string[] ArgumentDeliveryAnalytics =
        {
            @"IF COL_LENGTH('dbo.Arguments', 'DeliveryAnalyticsJson') IS NULL
    ALTER TABLE dbo.Arguments ADD DeliveryAnalyticsJson NVARCHAR(MAX) NULL;",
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
            foreach (var sql in TournamentCertificates)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            foreach (var sql in MatchTiming)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            foreach (var sql in CompetitionImage)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            foreach (var sql in CompetitionCriteriaWeights)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            foreach (var sql in AiHintUsages)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            foreach (var sql in SingleRolePerUser)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            foreach (var sql in OrganizerVerification)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            foreach (var sql in DebateAbandonmentTracking)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            foreach (var sql in ArgumentDeliveryAnalytics)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
        }
    }
}
