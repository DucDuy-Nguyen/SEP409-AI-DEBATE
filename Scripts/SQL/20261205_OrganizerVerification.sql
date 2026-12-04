/*
    Organizer Verification (Tier 1: Organizational Identity + Tier 2: Debate Judging Authority).
    - Adds OrganizerVerificationStatus, OrganizerVerifiedAt, CanJudgeMatches to dbo.Users.
    - Existing Organizer accounts are grandfathered as Verified + CanJudgeMatches = 1 so demo accounts keep working.
    - Creates dbo.OrganizerVerificationRequests and dbo.OrganizerVerificationDocuments.
    Safe to run more than once; SchemaBootstrap runs the same statements at startup.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF COL_LENGTH('dbo.Users', 'OrganizerVerificationStatus') IS NULL
BEGIN
    ALTER TABLE dbo.Users ADD
        OrganizerVerificationStatus NVARCHAR(20) NOT NULL CONSTRAINT DF_Users_OrganizerVerificationStatus DEFAULT (N'None'),
        OrganizerVerifiedAt DATETIME2 NULL,
        CanJudgeMatches BIT NOT NULL CONSTRAINT DF_Users_CanJudgeMatches DEFAULT (0);
END

-- Grandfather existing Organizer accounts that still have default 'None' so demo accounts keep working
UPDATE u
SET u.OrganizerVerificationStatus = N'Verified',
    u.CanJudgeMatches = 1,
    u.OrganizerVerifiedAt = ISNULL(u.OrganizerVerifiedAt, GETUTCDATE())
FROM dbo.Users u
INNER JOIN dbo.UserRoles ur ON ur.UserId = u.UserId
INNER JOIN dbo.Roles r ON r.RoleId = ur.RoleId
WHERE LOWER(r.RoleName) = 'organizer'
  AND u.OrganizerVerificationStatus = N'None';

IF OBJECT_ID('dbo.OrganizerVerificationRequests', 'U') IS NULL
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
END

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OrganizerVerificationRequests_UserId_SubmittedAt' AND object_id = OBJECT_ID(N'dbo.OrganizerVerificationRequests'))
    CREATE INDEX [IX_OrganizerVerificationRequests_UserId_SubmittedAt] ON [dbo].[OrganizerVerificationRequests] ([UserId], [SubmittedAt]);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OrganizerVerificationRequests_Status_SubmittedAt' AND object_id = OBJECT_ID(N'dbo.OrganizerVerificationRequests'))
    CREATE INDEX [IX_OrganizerVerificationRequests_Status_SubmittedAt] ON [dbo].[OrganizerVerificationRequests] ([Status], [SubmittedAt]);

IF OBJECT_ID('dbo.OrganizerVerificationDocuments', 'U') IS NULL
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
END

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_OrganizerVerificationDocuments_RequestId' AND object_id = OBJECT_ID(N'dbo.OrganizerVerificationDocuments'))
    CREATE INDEX [IX_OrganizerVerificationDocuments_RequestId] ON [dbo].[OrganizerVerificationDocuments] ([RequestId]);

