/* ============================================================
   DEBATE PRACTICE PLATFORM (ADPP) - SQL SERVER
   AIDebate Database Schema Version 1.0 (2026-12-05, main @ d7f3f93)

   Dựng một DB mới từ đầu: chỉ cần chạy file này, không cần chạy thêm các script 2026*.sql.
     sqlcmd -S localhost -E -C -f 65001 -i Scripts/SQL/AIDebate-V1.0.sql

   Phần 1  Schema: sinh từ EF model hiện tại (dotnet ef dbcontext script), khớp với
           các entity/configuration trong SystemService.DAL và SchemaBootstrap.
   Phần 2  Default/Check mà các script cũ có nhưng EF model không khai báo.
   Phần 3  Dữ liệu nền: roles, thể thức, tiêu chí chấm, gói dịch vụ, credit rules, topic.
   Phần 4  __EFMigrationsHistory: đánh dấu mọi migration là đã áp dụng.

   Không gồm các bảng cũ code không còn dùng (Achievements, AIFeatures, SubscriptionPlans,
   SkillStatistics, ArgumentScores, UserStatistics, ...).
   Tài khoản demo (mật khẩu Demo@123): tạo ở cuối file này, xem phần TÀI KHOẢN DEMO.
   ============================================================ */

IF DB_ID(N'DebatePracticePlatformDB') IS NULL
    CREATE DATABASE DebatePracticePlatformDB;
GO

USE DebatePracticePlatformDB;
GO

SET ANSI_NULLS ON;
GO
SET QUOTED_IDENTIFIER ON;
GO

/* ============================================================
   PHẦN 1. SCHEMA (EF model)
   ============================================================ */

CREATE TABLE [AiHintUsages] (
    [AiHintUsageId] bigint NOT NULL IDENTITY,
    [DebateSessionId] int NOT NULL,
    [UserId] int NOT NULL,
    [RequestId] nvarchar(100) NOT NULL,
    [Status] nvarchar(20) NOT NULL,
    [ResponseJson] nvarchar(max) NULL,
    [CreatedAt] datetime2 NOT NULL,
    [CompletedAt] datetime2 NULL,
    CONSTRAINT [PK_AiHintUsages] PRIMARY KEY ([AiHintUsageId])
);
GO


CREATE TABLE [CreditPackages] (
    [PackageId] int NOT NULL IDENTITY,
    [PackageCode] nvarchar(50) NOT NULL,
    [PackageName] nvarchar(100) NOT NULL,
    [Price] decimal(18,2) NOT NULL,
    [Currency] nvarchar(10) NOT NULL DEFAULT N'VND',
    [CreditAmount] bigint NOT NULL,
    [BonusCredit] bigint NOT NULL DEFAULT CAST(0 AS bigint),
    [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    [UpdatedAt] datetime2 NULL,
    CONSTRAINT [PK_CreditPackages] PRIMARY KEY ([PackageId])
);
GO


CREATE TABLE [CreditRules] (
    [RuleId] int NOT NULL IDENTITY,
    [RuleCode] nvarchar(50) NOT NULL,
    [CreditAmount] bigint NOT NULL,
    [Description] nvarchar(255) NULL,
    [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    [UpdatedAt] datetime2 NULL,
    CONSTRAINT [PK_CreditRules] PRIMARY KEY ([RuleId])
);
GO


CREATE TABLE [DebateFormats] (
    [FormatId] int NOT NULL IDENTITY,
    [FormatName] nvarchar(100) NOT NULL,
    [Description] nvarchar(500) NULL,
    [MaxParticipants] int NOT NULL DEFAULT 2,
    [TotalRounds] int NOT NULL DEFAULT 3,
    [RoundDurationSeconds] int NULL,
    [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    CONSTRAINT [PK_DebateFormats] PRIMARY KEY ([FormatId])
);
GO


CREATE TABLE [DebateScoreWeight] (
    [CriteriaId] int NOT NULL IDENTITY,
    [CriterionCode] nvarchar(50) NOT NULL,
    [CriteriaName] nvarchar(100) NOT NULL,
    [Description] nvarchar(500) NULL,
    [MaxScore] decimal(5,2) NOT NULL DEFAULT 5.0,
    [Weight] decimal(5,4) NOT NULL DEFAULT 1.0,
    [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    CONSTRAINT [PK_DebateScoreWeight] PRIMARY KEY ([CriteriaId])
);
GO


CREATE TABLE [MonitoringEvents] (
    [MonitoringEventId] bigint NOT NULL IDENTITY,
    [Source] nvarchar(50) NOT NULL,
    [EventType] nvarchar(80) NOT NULL,
    [ErrorCode] nvarchar(80) NOT NULL,
    [HttpStatus] int NULL,
    [CorrelationId] nvarchar(100) NULL,
    [Message] nvarchar(300) NOT NULL,
    [CreatedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_MonitoringEvents] PRIMARY KEY ([MonitoringEventId])
);
GO


CREATE TABLE [Roles] (
    [RoleId] int NOT NULL IDENTITY,
    [RoleName] nvarchar(50) NOT NULL,
    [Description] nvarchar(255) NULL,
    [CreatedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_Roles] PRIMARY KEY ([RoleId])
);
GO


CREATE TABLE [ServicePackages] (
    [PackageId] int NOT NULL IDENTITY,
    [PackageCode] nvarchar(50) NOT NULL,
    [PackageName] nvarchar(150) NOT NULL,
    [PackageType] nvarchar(30) NOT NULL,
    [PriceVnd] decimal(18,2) NOT NULL,
    [GrantedUses] int NOT NULL,
    [CompetitionScale] nvarchar(20) NULL,
    [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    [UpdatedAt] datetime2 NULL,
    CONSTRAINT [PK_ServicePackages] PRIMARY KEY ([PackageId])
);
GO


CREATE TABLE [Users] (
    [UserId] int NOT NULL IDENTITY,
    [FullName] nvarchar(150) NOT NULL,
    [UserCode] varchar(10) NULL,
    [Email] nvarchar(255) NOT NULL,
    [PasswordHash] nvarchar(500) NULL,
    [AvatarUrl] nvarchar(500) NULL,
    [DateOfBirth] datetime2 NULL,
    [Gender] nvarchar(20) NULL,
    [PhoneNumber] nvarchar(30) NULL,
    [OrganizationName] nvarchar(200) NULL,
    [OrganizationType] nvarchar(50) NULL,
    [OrganizerVerificationStatus] nvarchar(20) NOT NULL DEFAULT N'None',
    [OrganizerVerifiedAt] datetime2 NULL,
    [CanJudgeMatches] bit NOT NULL DEFAULT CAST(0 AS bit),
    [IsEmailVerified] bit NOT NULL DEFAULT CAST(0 AS bit),
    [IsActive] bit NOT NULL DEFAULT CAST(1 AS bit),
    [CreatedAt] datetime2 NOT NULL,
    [UpdatedAt] datetime2 NULL,
    CONSTRAINT [PK_Users] PRIMARY KEY ([UserId])
);
GO


CREATE TABLE [AuditLogs] (
    [AuditLogId] bigint NOT NULL IDENTITY,
    [ActorUserId] int NULL,
    [ActorEmail] nvarchar(255) NULL,
    [ActorRole] nvarchar(100) NULL,
    [Action] nvarchar(80) NOT NULL,
    [EntityType] nvarchar(80) NOT NULL,
    [EntityId] nvarchar(100) NOT NULL,
    [Summary] nvarchar(500) NOT NULL,
    [DetailsJson] nvarchar(max) NULL,
    [CreatedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_AuditLogs] PRIMARY KEY ([AuditLogId]),
    CONSTRAINT [FK_AuditLogs_Users_ActorUserId] FOREIGN KEY ([ActorUserId]) REFERENCES [Users] ([UserId]) ON DELETE SET NULL
);
GO


CREATE TABLE [Competitions] (
    [CompetitionId] int NOT NULL IDENTITY,
    [Title] nvarchar(200) NOT NULL,
    [Description] nvarchar(max) NULL,
    [CreatedBy] int NOT NULL,
    [CompetitionType] nvarchar(30) NOT NULL,
    [FormatId] int NULL,
    [MaxParticipants] int NULL,
    [RegistrationStart] datetime2 NOT NULL,
    [RegistrationEnd] datetime2 NOT NULL,
    [StartDate] datetime2 NOT NULL,
    [EndDate] datetime2 NULL,
    [StartedAt] datetime2 NULL,
    [CompletedAt] datetime2 NULL,
    [Status] nvarchar(30) NOT NULL DEFAULT N'Draft',
    [IsPublic] bit NOT NULL DEFAULT CAST(1 AS bit),
    [ForfeitAfterMinutes] int NOT NULL DEFAULT 10,
    [AllowSpectators] bit NOT NULL DEFAULT CAST(1 AS bit),
    [MatchPrepSeconds] int NOT NULL,
    [MatchTurnSeconds] int NOT NULL,
    [MatchTurnPrepSeconds] int NOT NULL,
    [ImageKey] nvarchar(300) NULL,
    [ImageContentType] nvarchar(100) NULL,
    [ImageUpdatedAt] datetime2 NULL,
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    [UpdatedAt] datetime2 NULL,
    [ApprovalStatus] nvarchar(20) NOT NULL,
    [SubmittedForReviewAt] datetime2 NULL,
    [ExpectedReviewBy] datetime2 NULL,
    [ReviewRequestNote] nvarchar(1000) NULL,
    [ReviewedAt] datetime2 NULL,
    [ReviewedBy] int NULL,
    [ReviewNote] nvarchar(1000) NULL,
    [IsHidden] bit NOT NULL,
    [HiddenAt] datetime2 NULL,
    [HiddenBy] int NULL,
    [HiddenReason] nvarchar(500) NULL,
    [IsBlocked] bit NOT NULL,
    [BlockedAt] datetime2 NULL,
    [BlockedBy] int NULL,
    [BlockReason] nvarchar(1000) NULL,
    CONSTRAINT [PK_Competitions] PRIMARY KEY ([CompetitionId]),
    CONSTRAINT [FK_Competitions_DebateFormats_FormatId] FOREIGN KEY ([FormatId]) REFERENCES [DebateFormats] ([FormatId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_Competitions_Users_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [Notifications] (
    [NotificationId] bigint NOT NULL IDENTITY,
    [UserId] int NOT NULL,
    [Type] nvarchar(50) NOT NULL,
    [Title] nvarchar(200) NOT NULL,
    [Message] nvarchar(1000) NOT NULL,
    [Link] nvarchar(500) NULL,
    [DataJson] nvarchar(max) NULL,
    [IsRead] bit NOT NULL,
    [CreatedAt] datetime2 NOT NULL,
    [ReadAt] datetime2 NULL,
    CONSTRAINT [PK_Notifications] PRIMARY KEY ([NotificationId]),
    CONSTRAINT [FK_Notifications_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE CASCADE
);
GO


CREATE TABLE [OrganizerVerificationRequests] (
    [RequestId] bigint NOT NULL IDENTITY,
    [UserId] int NOT NULL,
    [OrganizationType] nvarchar(30) NOT NULL,
    [OrganizationName] nvarchar(200) NULL,
    [RepresentativeName] nvarchar(150) NOT NULL,
    [RepresentativeRole] nvarchar(100) NULL,
    [ContactPhone] nvarchar(30) NOT NULL,
    [OrganizationTaxOrCode] nvarchar(100) NULL,
    [OfficialLinkUrl] nvarchar(500) NULL,
    [RequestJudgingAuthority] bit NOT NULL,
    [JudgingExperienceSummary] nvarchar(2000) NULL,
    [LegalDeclarationAcceptedAt] datetime2 NOT NULL,
    [CodeOfConductAcceptedAt] datetime2 NULL,
    [Status] nvarchar(20) NOT NULL DEFAULT N'Pending',
    [ApprovedJudgingAuthority] bit NOT NULL,
    [SubmittedAt] datetime2 NOT NULL,
    [ReviewedBy] int NULL,
    [ReviewedAt] datetime2 NULL,
    [ReviewNote] nvarchar(1000) NULL,
    CONSTRAINT [PK_OrganizerVerificationRequests] PRIMARY KEY ([RequestId]),
    CONSTRAINT [FK_OrganizerVerificationRequests_Users_ReviewedBy] FOREIGN KEY ([ReviewedBy]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_OrganizerVerificationRequests_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [RefreshTokens] (
    [Id] int NOT NULL IDENTITY,
    [UserId] int NOT NULL,
    [Token] nvarchar(256) NOT NULL,
    [ExpiresAt] datetime2 NOT NULL,
    [IsRevoked] bit NOT NULL DEFAULT CAST(0 AS bit),
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETUTCDATE()),
    [ReplacedByToken] nvarchar(256) NULL,
    CONSTRAINT [PK_RefreshTokens] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_RefreshTokens_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE CASCADE
);
GO


CREATE TABLE [RewardClaims] (
    [RewardClaimId] bigint NOT NULL IDENTITY,
    [UserId] int NOT NULL,
    [RuleId] int NOT NULL,
    [ClaimKey] nvarchar(50) NOT NULL,
    [ClaimedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    [ReferenceId] bigint NULL,
    CONSTRAINT [PK_RewardClaims] PRIMARY KEY ([RewardClaimId]),
    CONSTRAINT [FK_RewardClaims_CreditRules_RuleId] FOREIGN KEY ([RuleId]) REFERENCES [CreditRules] ([RuleId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_RewardClaims_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [SavedEvidence] (
    [SavedEvidenceId] int NOT NULL IDENTITY,
    [UserId] int NOT NULL,
    [FactId] uniqueidentifier NOT NULL,
    [Topic] nvarchar(30) NOT NULL,
    [Content] nvarchar(max) NOT NULL,
    [Citation] nvarchar(500) NULL,
    [Publisher] nvarchar(200) NULL,
    [Url] nvarchar(1000) NULL,
    [PublishedDate] date NULL,
    [SavedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_SavedEvidence] PRIMARY KEY ([SavedEvidenceId]),
    CONSTRAINT [FK_SavedEvidence_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE CASCADE
);
GO


CREATE TABLE [TermsAcceptances] (
    [TermsAcceptanceId] bigint NOT NULL IDENTITY,
    [UserId] int NOT NULL,
    [TermsType] nvarchar(20) NOT NULL,
    [Version] nvarchar(20) NOT NULL,
    [CompetitionId] int NULL,
    [AcceptedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_TermsAcceptances] PRIMARY KEY ([TermsAcceptanceId]),
    CONSTRAINT [FK_TermsAcceptances_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE CASCADE
);
GO


CREATE TABLE [UserRoles] (
    [UserId] int NOT NULL,
    [RoleId] int NOT NULL,
    [AssignedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_UserRoles] PRIMARY KEY ([UserId], [RoleId]),
    CONSTRAINT [FK_UserRoles_Roles_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [Roles] ([RoleId]) ON DELETE CASCADE,
    CONSTRAINT [FK_UserRoles_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE CASCADE
);
GO


CREATE TABLE [Wallets] (
    [WalletId] int NOT NULL IDENTITY,
    [UserId] int NOT NULL,
    [Balance] bigint NOT NULL DEFAULT CAST(0 AS bigint),
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    [UpdatedAt] datetime2 NULL,
    CONSTRAINT [PK_Wallets] PRIMARY KEY ([WalletId]),
    CONSTRAINT [CK_Wallets_Balance_NonNegative] CHECK ([Balance] >= 0),
    CONSTRAINT [FK_Wallets_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [CompetitionCriteriaWeights] (
    [CompetitionId] int NOT NULL,
    [CriteriaId] int NOT NULL,
    [WeightPercent] decimal(5,2) NOT NULL,
    [UpdatedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_CompetitionCriteriaWeights] PRIMARY KEY ([CompetitionId], [CriteriaId]),
    CONSTRAINT [FK_CompetitionCriteriaWeights_Competitions_CompetitionId] FOREIGN KEY ([CompetitionId]) REFERENCES [Competitions] ([CompetitionId]) ON DELETE CASCADE,
    CONSTRAINT [FK_CompetitionCriteriaWeights_DebateScoreWeight_CriteriaId] FOREIGN KEY ([CriteriaId]) REFERENCES [DebateScoreWeight] ([CriteriaId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [CompetitionDocuments] (
    [CompetitionDocumentId] bigint NOT NULL IDENTITY,
    [CompetitionId] int NOT NULL,
    [UploadedBy] int NOT NULL,
    [DocumentType] nvarchar(50) NOT NULL,
    [FileName] nvarchar(255) NOT NULL,
    [ContentType] nvarchar(100) NOT NULL,
    [SizeBytes] bigint NOT NULL,
    [StorageKey] nvarchar(300) NOT NULL,
    [Note] nvarchar(500) NULL,
    [UploadedAt] datetime2 NOT NULL,
    [RecipientUserId] int NULL,
    [Achievement] nvarchar(50) NULL,
    [IsPublished] bit NOT NULL CONSTRAINT [DF_CompetitionDocuments_IsPublished] DEFAULT (0),
    [PublishedAt] datetime2 NULL,
    CONSTRAINT [PK_CompetitionDocuments] PRIMARY KEY ([CompetitionDocumentId]),
    CONSTRAINT [FK_CompetitionDocuments_Competitions_CompetitionId] FOREIGN KEY ([CompetitionId]) REFERENCES [Competitions] ([CompetitionId]) ON DELETE CASCADE,
    CONSTRAINT [FK_CompetitionDocuments_Users_UploadedBy] FOREIGN KEY ([UploadedBy]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CompetitionDocuments_Users_RecipientUserId] FOREIGN KEY ([RecipientUserId]) REFERENCES [Users] ([UserId])
);
GO


CREATE TABLE [CompetitionJudges] (
    [CompetitionJudgeId] int NOT NULL IDENTITY,
    [CompetitionId] int NOT NULL,
    [UserId] int NOT NULL,
    [AssignedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    CONSTRAINT [PK_CompetitionJudges] PRIMARY KEY ([CompetitionJudgeId]),
    CONSTRAINT [FK_CompetitionJudges_Competitions_CompetitionId] FOREIGN KEY ([CompetitionId]) REFERENCES [Competitions] ([CompetitionId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CompetitionJudges_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [CompetitionRegistrations] (
    [RegistrationId] bigint NOT NULL IDENTITY,
    [CompetitionId] int NOT NULL,
    [UserId] int NOT NULL,
    [Status] nvarchar(20) NOT NULL DEFAULT N'Pending',
    [Note] nvarchar(500) NULL,
    [RegisteredAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    [ReviewedBy] int NULL,
    [ReviewedAt] datetime2 NULL,
    CONSTRAINT [PK_CompetitionRegistrations] PRIMARY KEY ([RegistrationId]),
    CONSTRAINT [FK_CompetitionRegistrations_Competitions_CompetitionId] FOREIGN KEY ([CompetitionId]) REFERENCES [Competitions] ([CompetitionId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CompetitionRegistrations_Users_ReviewedBy] FOREIGN KEY ([ReviewedBy]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CompetitionRegistrations_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [CompetitionRounds] (
    [CompetitionRoundId] int NOT NULL IDENTITY,
    [CompetitionId] int NOT NULL,
    [RoundNumber] int NOT NULL,
    [RoundName] nvarchar(100) NOT NULL,
    [RoundType] nvarchar(30) NULL,
    [StartDate] datetime2 NULL,
    [EndDate] datetime2 NULL,
    [Status] nvarchar(20) NOT NULL DEFAULT N'Pending',
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    CONSTRAINT [PK_CompetitionRounds] PRIMARY KEY ([CompetitionRoundId]),
    CONSTRAINT [FK_CompetitionRounds_Competitions_CompetitionId] FOREIGN KEY ([CompetitionId]) REFERENCES [Competitions] ([CompetitionId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [CompetitionTeams] (
    [TeamId] int NOT NULL IDENTITY,
    [CompetitionId] int NOT NULL,
    [TeamName] nvarchar(150) NOT NULL,
    [CaptainUserId] int NOT NULL,
    [Status] nvarchar(20) NOT NULL DEFAULT N'Active',
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    CONSTRAINT [PK_CompetitionTeams] PRIMARY KEY ([TeamId]),
    CONSTRAINT [FK_CompetitionTeams_Competitions_CompetitionId] FOREIGN KEY ([CompetitionId]) REFERENCES [Competitions] ([CompetitionId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CompetitionTeams_Users_CaptainUserId] FOREIGN KEY ([CaptainUserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [Topics] (
    [TopicId] int NOT NULL IDENTITY,
    [Title] nvarchar(300) NOT NULL,
    [Description] nvarchar(max) NULL,
    [Category] nvarchar(100) NULL,
    [Difficulty] nvarchar(20) NOT NULL DEFAULT N'Medium',
    [ProGuide] nvarchar(1000) NULL,
    [ConGuide] nvarchar(1000) NULL,
    [CreatedBy] int NULL,
    [IsActive] bit NOT NULL,
    [CreatedAt] datetime2 NOT NULL,
    [UpdatedAt] datetime2 NULL,
    [CompetitionId] int NULL,
    [RoundNumber] int NULL,
    [PolicyAcceptedAt] datetime2 NULL,
    [PolicyAcceptedBy] int NULL,
    [IsBlockedByAdmin] bit NOT NULL,
    [AdminBlockReason] nvarchar(500) NULL,
    [AdminBlockedAt] datetime2 NULL,
    [AdminBlockedBy] int NULL,
    CONSTRAINT [PK_Topics] PRIMARY KEY ([TopicId]),
    CONSTRAINT [FK_Topics_Competitions_CompetitionId] FOREIGN KEY ([CompetitionId]) REFERENCES [Competitions] ([CompetitionId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_Topics_Users_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [TournamentCertificates] (
    [Id] bigint NOT NULL IDENTITY,
    [CertificateCode] nvarchar(40) NOT NULL,
    [UserId] int NOT NULL,
    [TournamentId] int NOT NULL,
    [OrganizerId] int NOT NULL,
    [TeamId] int NULL,
    [RecipientName] nvarchar(200) NOT NULL,
    [TournamentName] nvarchar(250) NOT NULL,
    [OrganizerName] nvarchar(250) NOT NULL,
    [RepresentativeName] nvarchar(200) NOT NULL,
    [RepresentativeTitle] nvarchar(150) NOT NULL,
    [Achievement] nvarchar(50) NOT NULL,
    [AchievementLabel] nvarchar(150) NOT NULL,
    [Citation] nvarchar(600) NOT NULL,
    [OrganizerLogoUrl] nvarchar(500) NULL,
    [SignatureUrl] nvarchar(500) NULL,
    [TournamentStartDate] datetime2 NOT NULL,
    [TournamentEndDate] datetime2 NOT NULL,
    [IssuedAt] datetime2 NOT NULL,
    [IssuedBy] int NOT NULL,
    [Status] nvarchar(20) NOT NULL DEFAULT N'Valid',
    [RevokedAt] datetime2 NULL,
    [RevokedBy] int NULL,
    [RevocationReason] nvarchar(1000) NULL,
    [CreatedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_TournamentCertificates] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_TournamentCertificates_Competitions_TournamentId] FOREIGN KEY ([TournamentId]) REFERENCES [Competitions] ([CompetitionId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_TournamentCertificates_Users_IssuedBy] FOREIGN KEY ([IssuedBy]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_TournamentCertificates_Users_OrganizerId] FOREIGN KEY ([OrganizerId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_TournamentCertificates_Users_RevokedBy] FOREIGN KEY ([RevokedBy]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_TournamentCertificates_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [OrganizerVerificationDocuments] (
    [DocumentId] bigint NOT NULL IDENTITY,
    [RequestId] bigint NOT NULL,
    [DocType] nvarchar(40) NOT NULL,
    [FileName] nvarchar(255) NOT NULL,
    [ContentType] nvarchar(100) NOT NULL,
    [FileSizeBytes] bigint NOT NULL,
    [StorageKey] nvarchar(500) NOT NULL,
    [UploadedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_OrganizerVerificationDocuments] PRIMARY KEY ([DocumentId]),
    CONSTRAINT [FK_OrganizerVerificationDocuments_OrganizerVerificationRequests_RequestId] FOREIGN KEY ([RequestId]) REFERENCES [OrganizerVerificationRequests] ([RequestId]) ON DELETE CASCADE
);
GO


CREATE TABLE [PaymentTransactions] (
    [PaymentId] bigint NOT NULL IDENTITY,
    [UserId] int NOT NULL,
    [WalletId] int NULL,
    [PackageId] int NULL,
    [ServicePackageId] int NULL,
    [PaymentPurpose] nvarchar(40) NULL,
    [PurchasedUses] int NULL,
    [EntitlementType] nvarchar(30) NULL,
    [CompetitionScale] nvarchar(20) NULL,
    [PriceVndSnapshot] decimal(18,2) NULL,
    [Amount] decimal(18,2) NOT NULL,
    [Currency] nvarchar(10) NOT NULL DEFAULT N'VND',
    [CreditAmount] bigint NOT NULL,
    [Provider] nvarchar(50) NOT NULL DEFAULT N'PayOS',
    [ProviderOrderCode] bigint NOT NULL,
    [ProviderTransactionId] nvarchar(255) NULL,
    [Status] nvarchar(30) NOT NULL DEFAULT N'Pending',
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    [PaidAt] datetime2 NULL,
    [GrantedAt] datetime2 NULL,
    [CancelledAt] datetime2 NULL,
    [ExpiredAt] datetime2 NULL,
    CONSTRAINT [PK_PaymentTransactions] PRIMARY KEY ([PaymentId]),
    CONSTRAINT [FK_PaymentTransactions_CreditPackages_PackageId] FOREIGN KEY ([PackageId]) REFERENCES [CreditPackages] ([PackageId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_PaymentTransactions_ServicePackages_ServicePackageId] FOREIGN KEY ([ServicePackageId]) REFERENCES [ServicePackages] ([PackageId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_PaymentTransactions_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_PaymentTransactions_Wallets_WalletId] FOREIGN KEY ([WalletId]) REFERENCES [Wallets] ([WalletId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [WalletTransactions] (
    [WalletTransactionId] bigint NOT NULL IDENTITY,
    [WalletId] int NOT NULL,
    [TransactionType] nvarchar(20) NOT NULL,
    [SourceType] nvarchar(50) NOT NULL,
    [Amount] bigint NOT NULL,
    [BalanceBefore] bigint NOT NULL,
    [BalanceAfter] bigint NOT NULL,
    [ReferenceType] nvarchar(50) NULL,
    [ReferenceId] bigint NULL,
    [Description] nvarchar(500) NULL,
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    CONSTRAINT [PK_WalletTransactions] PRIMARY KEY ([WalletTransactionId]),
    CONSTRAINT [FK_WalletTransactions_Wallets_WalletId] FOREIGN KEY ([WalletId]) REFERENCES [Wallets] ([WalletId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [CompetitionTeamMembers] (
    [TeamMemberId] bigint NOT NULL IDENTITY,
    [TeamId] int NOT NULL,
    [UserId] int NOT NULL,
    [JoinedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    CONSTRAINT [PK_CompetitionTeamMembers] PRIMARY KEY ([TeamMemberId]),
    CONSTRAINT [FK_CompetitionTeamMembers_CompetitionTeams_TeamId] FOREIGN KEY ([TeamId]) REFERENCES [CompetitionTeams] ([TeamId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CompetitionTeamMembers_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [CompetitionTeamRequests] (
    [RequestId] bigint NOT NULL IDENTITY,
    [TeamId] int NOT NULL,
    [UserId] int NOT NULL,
    [CreatedByUserId] int NOT NULL,
    [RequestType] nvarchar(20) NOT NULL,
    [Status] nvarchar(20) NOT NULL DEFAULT N'Pending',
    [Note] nvarchar(500) NULL,
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    [RespondedAt] datetime2 NULL,
    [RespondedByUserId] int NULL,
    CONSTRAINT [PK_CompetitionTeamRequests] PRIMARY KEY ([RequestId]),
    CONSTRAINT [FK_CompetitionTeamRequests_CompetitionTeams_TeamId] FOREIGN KEY ([TeamId]) REFERENCES [CompetitionTeams] ([TeamId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CompetitionTeamRequests_Users_CreatedByUserId] FOREIGN KEY ([CreatedByUserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CompetitionTeamRequests_Users_RespondedByUserId] FOREIGN KEY ([RespondedByUserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CompetitionTeamRequests_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [DebateSessions] (
    [DebateSessionId] int NOT NULL IDENTITY,
    [RoomCode] nvarchar(16) NULL,
    [TopicId] int NOT NULL,
    [FormatId] int NOT NULL,
    [CreatedBy] int NOT NULL,
    [Status] nvarchar(30) NOT NULL,
    [Difficulty] nvarchar(50) NULL,
    [ScoringPreset] nvarchar(20) NULL,
    [EnableRag] bit NULL DEFAULT CAST(1 AS bit),
    [RoundDurationSeconds] int NULL,
    [TurnPrepSeconds] int NULL,
    [StartTime] datetime2 NULL,
    [EndTime] datetime2 NULL,
    [CreatedAt] datetime2 NOT NULL,
    [UpdatedAt] datetime2 NULL,
    [IsPaused] bit NOT NULL CONSTRAINT [DF_DebateSessions_IsPaused] DEFAULT (0),
    [PausedAtUtc] datetime2 NULL,
    [AbandonmentType] nvarchar(40) NOT NULL CONSTRAINT [DF_DebateSessions_AbandonmentType] DEFAULT (N'None'),
    [AbandonmentDeadlineUtc] datetime2 NULL,
    [AbandonmentTargetSide] nvarchar(10) NULL,
    [CompletionReason] nvarchar(40) NOT NULL CONSTRAINT [DF_DebateSessions_CompletionReason] DEFAULT (N'None'),
    [WinnerSide] nvarchar(10) NULL,
    [EndReason] nvarchar(500) NULL,
    CONSTRAINT [PK_DebateSessions] PRIMARY KEY ([DebateSessionId]),
    CONSTRAINT [FK_DebateSessions_DebateFormats_FormatId] FOREIGN KEY ([FormatId]) REFERENCES [DebateFormats] ([FormatId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_DebateSessions_Topics_TopicId] FOREIGN KEY ([TopicId]) REFERENCES [Topics] ([TopicId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_DebateSessions_Users_CreatedBy] FOREIGN KEY ([CreatedBy]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [UserPackageEntitlements] (
    [EntitlementId] bigint NOT NULL IDENTITY,
    [UserId] int NOT NULL,
    [PackageId] int NULL,
    [PaymentId] bigint NULL,
    [GrantSource] nvarchar(30) NOT NULL DEFAULT N'PAYOS',
    [EntitlementType] nvarchar(30) NOT NULL,
    [GrantedUses] int NOT NULL,
    [RemainingUses] int NOT NULL,
    [CompetitionScale] nvarchar(20) NULL,
    [PurchasedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    [ExpiresAt] datetime2 NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [PK_UserPackageEntitlements] PRIMARY KEY ([EntitlementId]),
    CONSTRAINT [CK_UserPackageEntitlements_GrantedUses] CHECK ([GrantedUses] > 0),
    CONSTRAINT [CK_UserPackageEntitlements_RemainingUses] CHECK ([RemainingUses] >= 0 AND [RemainingUses] <= [GrantedUses]),
    CONSTRAINT [FK_UserPackageEntitlements_PaymentTransactions_PaymentId] FOREIGN KEY ([PaymentId]) REFERENCES [PaymentTransactions] ([PaymentId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_UserPackageEntitlements_ServicePackages_PackageId] FOREIGN KEY ([PackageId]) REFERENCES [ServicePackages] ([PackageId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_UserPackageEntitlements_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [CompetitionMatches] (
    [CompetitionMatchId] int NOT NULL IDENTITY,
    [CompetitionId] int NOT NULL,
    [CompetitionRoundId] int NOT NULL,
    [DebateSessionId] int NULL,
    [MatchNumber] int NOT NULL,
    [BracketPosition] int NOT NULL DEFAULT 1,
    [NextMatchId] int NULL,
    [AssignedJudgeUserId] int NULL,
    [ScheduledAt] datetime2 NULL,
    [PrepSeconds] int NULL,
    [TurnSeconds] int NULL,
    [TurnPrepSeconds] int NULL,
    [StartedAt] datetime2 NULL,
    [CompletedAt] datetime2 NULL,
    [Status] nvarchar(30) NOT NULL DEFAULT N'Scheduled',
    [EvaluationStatus] nvarchar(50) NOT NULL DEFAULT N'Pending',
    [EvaluationError] nvarchar(max) NULL,
    [EvaluationStartedAt] datetime2 NULL,
    [DecisionType] nvarchar(50) NULL,
    [DecisionReason] nvarchar(2000) NULL,
    [FinalizedByUserId] int NULL,
    [WinnerUserId] int NULL,
    [WinnerTeamId] int NULL,
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    [UpdatedAt] datetime2 NULL,
    [RowVersion] rowversion NOT NULL,
    CONSTRAINT [PK_CompetitionMatches] PRIMARY KEY ([CompetitionMatchId]),
    CONSTRAINT [FK_CompetitionMatches_CompetitionMatches_NextMatchId] FOREIGN KEY ([NextMatchId]) REFERENCES [CompetitionMatches] ([CompetitionMatchId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CompetitionMatches_CompetitionRounds_CompetitionRoundId] FOREIGN KEY ([CompetitionRoundId]) REFERENCES [CompetitionRounds] ([CompetitionRoundId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CompetitionMatches_CompetitionTeams_WinnerTeamId] FOREIGN KEY ([WinnerTeamId]) REFERENCES [CompetitionTeams] ([TeamId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CompetitionMatches_Competitions_CompetitionId] FOREIGN KEY ([CompetitionId]) REFERENCES [Competitions] ([CompetitionId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CompetitionMatches_DebateSessions_DebateSessionId] FOREIGN KEY ([DebateSessionId]) REFERENCES [DebateSessions] ([DebateSessionId]),
    CONSTRAINT [FK_CompetitionMatches_Users_AssignedJudgeUserId] FOREIGN KEY ([AssignedJudgeUserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CompetitionMatches_Users_FinalizedByUserId] FOREIGN KEY ([FinalizedByUserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_CompetitionMatches_Users_WinnerUserId] FOREIGN KEY ([WinnerUserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [DebateChallenges] (
    [ChallengeId] int NOT NULL IDENTITY,
    [ChallengerUserId] int NOT NULL,
    [ChallengedUserId] int NOT NULL,
    [TopicId] int NOT NULL,
    [PreferredSide] nvarchar(10) NOT NULL,
    [TurnTimeLimitSeconds] int NOT NULL DEFAULT 180,
    [Status] nvarchar(20) NOT NULL,
    [DebateSessionId] int NULL,
    [CreatedAt] datetime2 NOT NULL,
    [RespondedAt] datetime2 NULL,
    [ExpiresAt] datetime2 NULL,
    CONSTRAINT [PK_DebateChallenges] PRIMARY KEY ([ChallengeId]),
    CONSTRAINT [FK_DebateChallenges_DebateSessions_DebateSessionId] FOREIGN KEY ([DebateSessionId]) REFERENCES [DebateSessions] ([DebateSessionId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_DebateChallenges_Topics_TopicId] FOREIGN KEY ([TopicId]) REFERENCES [Topics] ([TopicId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_DebateChallenges_Users_ChallengedUserId] FOREIGN KEY ([ChallengedUserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_DebateChallenges_Users_ChallengerUserId] FOREIGN KEY ([ChallengerUserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [DebateParticipants] (
    [ParticipantId] int NOT NULL IDENTITY,
    [DebateSessionId] int NOT NULL,
    [UserId] int NULL,
    [ParticipantType] nvarchar(20) NOT NULL,
    [Side] nvarchar(10) NOT NULL,
    [JoinedAt] datetime2 NOT NULL,
    [ConnectionStatus] nvarchar(20) NOT NULL CONSTRAINT [DF_DebateParticipants_ConnectionStatus] DEFAULT (N'Connected'),
    [DisconnectReason] nvarchar(30) NOT NULL CONSTRAINT [DF_DebateParticipants_DisconnectReason] DEFAULT (N'None'),
    [AbsentSinceUtc] datetime2 NULL,
    CONSTRAINT [PK_DebateParticipants] PRIMARY KEY ([ParticipantId]),
    CONSTRAINT [FK_DebateParticipants_DebateSessions_DebateSessionId] FOREIGN KEY ([DebateSessionId]) REFERENCES [DebateSessions] ([DebateSessionId]),
    CONSTRAINT [FK_DebateParticipants_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [DebateRounds] (
    [RoundId] int NOT NULL IDENTITY,
    [DebateSessionId] int NOT NULL,
    [RoundNumber] int NOT NULL,
    [RoundType] nvarchar(30) NOT NULL,
    [StartTime] datetime2 NULL,
    [EndTime] datetime2 NULL,
    [CreatedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_DebateRounds] PRIMARY KEY ([RoundId]),
    CONSTRAINT [FK_DebateRounds_DebateSessions_DebateSessionId] FOREIGN KEY ([DebateSessionId]) REFERENCES [DebateSessions] ([DebateSessionId])
);
GO


CREATE TABLE [AdminEntitlementGrants] (
    [GrantId] bigint NOT NULL IDENTITY,
    [AdminUserId] int NOT NULL,
    [TargetUserId] int NOT NULL,
    [EntitlementId] bigint NOT NULL,
    [EntitlementType] nvarchar(30) NOT NULL,
    [Amount] int NOT NULL,
    [CompetitionScale] nvarchar(20) NULL,
    [Reason] nvarchar(500) NOT NULL,
    [RequestId] nvarchar(100) NOT NULL,
    [GrantedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    CONSTRAINT [PK_AdminEntitlementGrants] PRIMARY KEY ([GrantId]),
    CONSTRAINT [CK_AdminEntitlementGrants_Amount] CHECK ([Amount] > 0),
    CONSTRAINT [FK_AdminEntitlementGrants_UserPackageEntitlements_EntitlementId] FOREIGN KEY ([EntitlementId]) REFERENCES [UserPackageEntitlements] ([EntitlementId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_AdminEntitlementGrants_Users_AdminUserId] FOREIGN KEY ([AdminUserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_AdminEntitlementGrants_Users_TargetUserId] FOREIGN KEY ([TargetUserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [PackageUsageTransactions] (
    [UsageId] bigint NOT NULL IDENTITY,
    [EntitlementId] bigint NOT NULL,
    [UserId] int NOT NULL,
    [UsageType] nvarchar(30) NOT NULL,
    [ReferenceType] nvarchar(50) NOT NULL,
    [ReferenceId] bigint NOT NULL,
    [Status] nvarchar(20) NOT NULL DEFAULT N'CONSUMED',
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    [RefundedAt] datetime2 NULL,
    CONSTRAINT [PK_PackageUsageTransactions] PRIMARY KEY ([UsageId]),
    CONSTRAINT [FK_PackageUsageTransactions_UserPackageEntitlements_EntitlementId] FOREIGN KEY ([EntitlementId]) REFERENCES [UserPackageEntitlements] ([EntitlementId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_PackageUsageTransactions_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [CompetitionMatchCheckIns] (
    [CheckInId] bigint NOT NULL IDENTITY,
    [CompetitionMatchId] int NOT NULL,
    [UserId] int NOT NULL,
    [CheckedInAt] datetime2 NOT NULL,
    CONSTRAINT [PK_CompetitionMatchCheckIns] PRIMARY KEY ([CheckInId]),
    CONSTRAINT [FK_CompetitionMatchCheckIns_CompetitionMatches_CompetitionMatchId] FOREIGN KEY ([CompetitionMatchId]) REFERENCES [CompetitionMatches] ([CompetitionMatchId]) ON DELETE CASCADE,
    CONSTRAINT [FK_CompetitionMatchCheckIns_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [MatchParticipants] (
    [MatchParticipantId] bigint NOT NULL IDENTITY,
    [CompetitionMatchId] int NOT NULL,
    [UserId] int NULL,
    [TeamId] int NULL,
    [Side] nvarchar(10) NOT NULL,
    [SeedNumber] int NULL,
    [FinalScore] decimal(5,2) NULL,
    [IsWinner] bit NOT NULL DEFAULT CAST(0 AS bit),
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    CONSTRAINT [PK_MatchParticipants] PRIMARY KEY ([MatchParticipantId]),
    CONSTRAINT [FK_MatchParticipants_CompetitionMatches_CompetitionMatchId] FOREIGN KEY ([CompetitionMatchId]) REFERENCES [CompetitionMatches] ([CompetitionMatchId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_MatchParticipants_CompetitionTeams_TeamId] FOREIGN KEY ([TeamId]) REFERENCES [CompetitionTeams] ([TeamId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_MatchParticipants_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [AIJudgements] (
    [JudgementId] int NOT NULL IDENTITY,
    [DebateSessionId] int NOT NULL,
    [WinnerParticipantId] int NULL,
    [SuggestedWinnerSide] nvarchar(10) NULL,
    [OverallScorePro] decimal(6,2) NULL,
    [OverallScoreCon] decimal(6,2) NULL,
    [OverallScore] decimal(6,2) NULL,
    [ConfidenceScore] decimal(5,4) NULL,
    [OverallFeedback] nvarchar(max) NULL,
    [Summary] nvarchar(max) NULL,
    [AIProvider] nvarchar(100) NULL,
    [AIModel] nvarchar(150) NULL,
    [RawResponseJson] nvarchar(max) NULL,
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    CONSTRAINT [PK_AIJudgements] PRIMARY KEY ([JudgementId]),
    CONSTRAINT [FK_AIJudgements_DebateParticipants_WinnerParticipantId] FOREIGN KEY ([WinnerParticipantId]) REFERENCES [DebateParticipants] ([ParticipantId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_AIJudgements_DebateSessions_DebateSessionId] FOREIGN KEY ([DebateSessionId]) REFERENCES [DebateSessions] ([DebateSessionId])
);
GO


CREATE TABLE [Arguments] (
    [ArgumentId] int NOT NULL IDENTITY,
    [RoundId] int NOT NULL,
    [ParticipantId] int NOT NULL,
    [Content] nvarchar(max) NOT NULL,
    [WordCount] int NULL,
    [DurationSeconds] int NULL,
    [SubmittedAt] datetime2 NOT NULL,
    [DeliveryAnalyticsJson] nvarchar(max) NULL,
    CONSTRAINT [PK_Arguments] PRIMARY KEY ([ArgumentId]),
    CONSTRAINT [FK_Arguments_DebateParticipants_ParticipantId] FOREIGN KEY ([ParticipantId]) REFERENCES [DebateParticipants] ([ParticipantId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_Arguments_DebateRounds_RoundId] FOREIGN KEY ([RoundId]) REFERENCES [DebateRounds] ([RoundId])
);
GO


CREATE TABLE [DebateIntegrityEvents] (
    [EventId] bigint NOT NULL IDENTITY,
    [ClientEventKey] nvarchar(100) NOT NULL,
    [DebateSessionId] int NOT NULL,
    [ParticipantId] int NOT NULL,
    [UserId] int NOT NULL,
    [RoundId] int NOT NULL,
    [EventType] nvarchar(40) NOT NULL,
    [DetectedFaceCount] int NOT NULL,
    [StartedAt] datetime2 NOT NULL,
    [EndedAt] datetime2 NULL,
    [DurationSeconds] int NOT NULL,
    [ReviewStatus] nvarchar(20) NOT NULL DEFAULT N'PENDING',
    [ReviewedBy] int NULL,
    [ReviewedAt] datetime2 NULL,
    [ReviewNote] nvarchar(500) NULL,
    [CreatedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_DebateIntegrityEvents] PRIMARY KEY ([EventId]),
    CONSTRAINT [FK_DebateIntegrityEvents_DebateParticipants_ParticipantId] FOREIGN KEY ([ParticipantId]) REFERENCES [DebateParticipants] ([ParticipantId]),
    CONSTRAINT [FK_DebateIntegrityEvents_DebateSessions_DebateSessionId] FOREIGN KEY ([DebateSessionId]) REFERENCES [DebateSessions] ([DebateSessionId])
);
GO

CREATE INDEX [IX_DebateIntegrityEvents_ParticipantId] ON [DebateIntegrityEvents] ([ParticipantId]);
GO

CREATE INDEX [IX_DebateIntegrityEvents_Session_StartedAt] ON [DebateIntegrityEvents] ([DebateSessionId], [StartedAt]);
GO

CREATE UNIQUE INDEX [UX_DebateIntegrityEvents_Session_Participant_ClientKey] ON [DebateIntegrityEvents] ([DebateSessionId], [ParticipantId], [ClientEventKey]);
GO

CREATE INDEX [IX_DebateSessions_AbandonmentDeadlineUtc] ON [DebateSessions] ([Status], [AbandonmentDeadlineUtc]) WHERE [AbandonmentDeadlineUtc] IS NOT NULL;
GO


CREATE TABLE [JudgeScores] (
    [JudgeScoreId] bigint NOT NULL IDENTITY,
    [CompetitionMatchId] int NOT NULL,
    [JudgeUserId] int NULL,
    [MatchParticipantId] bigint NOT NULL,
    [CriteriaId] int NOT NULL,
    [DebateRoundId] int NULL,
    [ScoreSource] nvarchar(10) NOT NULL DEFAULT N'JUDGE',
    [Score] decimal(5,2) NOT NULL,
    [Feedback] nvarchar(max) NULL,
    [CreatedAt] datetime2 NOT NULL DEFAULT (GETDATE()),
    CONSTRAINT [PK_JudgeScores] PRIMARY KEY ([JudgeScoreId]),
    CONSTRAINT [FK_JudgeScores_CompetitionMatches_CompetitionMatchId] FOREIGN KEY ([CompetitionMatchId]) REFERENCES [CompetitionMatches] ([CompetitionMatchId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_JudgeScores_DebateRounds_DebateRoundId] FOREIGN KEY ([DebateRoundId]) REFERENCES [DebateRounds] ([RoundId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_JudgeScores_DebateScoreWeight_CriteriaId] FOREIGN KEY ([CriteriaId]) REFERENCES [DebateScoreWeight] ([CriteriaId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_JudgeScores_MatchParticipants_MatchParticipantId] FOREIGN KEY ([MatchParticipantId]) REFERENCES [MatchParticipants] ([MatchParticipantId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_JudgeScores_Users_JudgeUserId] FOREIGN KEY ([JudgeUserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE TABLE [DebateRecordings] (
    [RecordingId] bigint NOT NULL IDENTITY,
    [DebateSessionId] int NOT NULL,
    [ArgumentId] int NOT NULL,
    [UserId] int NOT NULL,
    [Kind] nvarchar(10) NOT NULL,
    [ContentType] nvarchar(100) NOT NULL,
    [SizeBytes] bigint NOT NULL,
    [DurationSeconds] int NULL,
    [StorageKey] nvarchar(300) NOT NULL,
    [CreatedAt] datetime2 NOT NULL,
    CONSTRAINT [PK_DebateRecordings] PRIMARY KEY ([RecordingId]),
    CONSTRAINT [FK_DebateRecordings_Arguments_ArgumentId] FOREIGN KEY ([ArgumentId]) REFERENCES [Arguments] ([ArgumentId]) ON DELETE CASCADE,
    CONSTRAINT [FK_DebateRecordings_DebateSessions_DebateSessionId] FOREIGN KEY ([DebateSessionId]) REFERENCES [DebateSessions] ([DebateSessionId]) ON DELETE NO ACTION,
    CONSTRAINT [FK_DebateRecordings_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([UserId]) ON DELETE NO ACTION
);
GO


CREATE INDEX [IX_AdminEntitlementGrants_AdminUserId] ON [AdminEntitlementGrants] ([AdminUserId]);
GO


CREATE UNIQUE INDEX [IX_AdminEntitlementGrants_EntitlementId] ON [AdminEntitlementGrants] ([EntitlementId]);
GO


CREATE INDEX [IX_AdminEntitlementGrants_TargetUser_GrantedAt] ON [AdminEntitlementGrants] ([TargetUserId], [GrantedAt]);
GO


CREATE UNIQUE INDEX [UQ_AdminEntitlementGrants_RequestId] ON [AdminEntitlementGrants] ([RequestId]);
GO


CREATE UNIQUE INDEX [IX_AiHintUsages_DebateSessionId_UserId] ON [AiHintUsages] ([DebateSessionId], [UserId]);
GO


CREATE INDEX [IX_AIJudgements_DebateSessionId] ON [AIJudgements] ([DebateSessionId]);
GO


CREATE INDEX [IX_AIJudgements_WinnerParticipantId] ON [AIJudgements] ([WinnerParticipantId]);
GO


CREATE INDEX [IX_Arguments_ParticipantId] ON [Arguments] ([ParticipantId]);
GO


CREATE INDEX [IX_Arguments_RoundId] ON [Arguments] ([RoundId]);
GO


CREATE INDEX [IX_AuditLogs_Action_CreatedAt] ON [AuditLogs] ([Action], [CreatedAt]);
GO


CREATE INDEX [IX_AuditLogs_ActorUserId] ON [AuditLogs] ([ActorUserId]);
GO


CREATE INDEX [IX_AuditLogs_CreatedAt] ON [AuditLogs] ([CreatedAt]);
GO


CREATE INDEX [IX_CompetitionCriteriaWeights_CriteriaId] ON [CompetitionCriteriaWeights] ([CriteriaId]);
GO


CREATE INDEX [IX_CompetitionDocuments_CompetitionId] ON [CompetitionDocuments] ([CompetitionId]);
GO


CREATE INDEX [IX_CompetitionDocuments_UploadedBy] ON [CompetitionDocuments] ([UploadedBy]);
GO


CREATE INDEX [IX_CompetitionJudges_UserId] ON [CompetitionJudges] ([UserId]);
GO


CREATE UNIQUE INDEX [UQ_CompetitionJudges] ON [CompetitionJudges] ([CompetitionId], [UserId]);
GO


CREATE UNIQUE INDEX [IX_CompetitionMatchCheckIns_CompetitionMatchId_UserId] ON [CompetitionMatchCheckIns] ([CompetitionMatchId], [UserId]);
GO


CREATE INDEX [IX_CompetitionMatchCheckIns_UserId] ON [CompetitionMatchCheckIns] ([UserId]);
GO


CREATE INDEX [IX_CompetitionMatches_AssignedJudgeUserId] ON [CompetitionMatches] ([AssignedJudgeUserId]);
GO


CREATE INDEX [IX_CompetitionMatches_CompetitionId] ON [CompetitionMatches] ([CompetitionId]);
GO


CREATE INDEX [IX_CompetitionMatches_DebateSessionId] ON [CompetitionMatches] ([DebateSessionId]);
GO


CREATE INDEX [IX_CompetitionMatches_FinalizedByUserId] ON [CompetitionMatches] ([FinalizedByUserId]);
GO


CREATE INDEX [IX_CompetitionMatches_NextMatchId] ON [CompetitionMatches] ([NextMatchId]);
GO


CREATE INDEX [IX_CompetitionMatches_WinnerTeamId] ON [CompetitionMatches] ([WinnerTeamId]);
GO


CREATE INDEX [IX_CompetitionMatches_WinnerUserId] ON [CompetitionMatches] ([WinnerUserId]);
GO


CREATE UNIQUE INDEX [UQ_CompetitionMatches] ON [CompetitionMatches] ([CompetitionRoundId], [MatchNumber]);
GO


CREATE UNIQUE INDEX [UQ_CompetitionMatches_Round_Position] ON [CompetitionMatches] ([CompetitionRoundId], [BracketPosition]);
GO


CREATE INDEX [IX_CompetitionRegistrations_ReviewedBy] ON [CompetitionRegistrations] ([ReviewedBy]);
GO


CREATE INDEX [IX_CompetitionRegistrations_UserId] ON [CompetitionRegistrations] ([UserId]);
GO


CREATE UNIQUE INDEX [UQ_CompetitionRegistrations] ON [CompetitionRegistrations] ([CompetitionId], [UserId]);
GO


CREATE UNIQUE INDEX [UQ_CompetitionRounds] ON [CompetitionRounds] ([CompetitionId], [RoundNumber]);
GO


CREATE INDEX [IX_Competitions_ApprovalStatus_ExpectedReviewBy] ON [Competitions] ([ApprovalStatus], [ExpectedReviewBy]);
GO


CREATE INDEX [IX_Competitions_CreatedBy] ON [Competitions] ([CreatedBy]);
GO


CREATE INDEX [IX_Competitions_FormatId] ON [Competitions] ([FormatId]);
GO


CREATE INDEX [IX_CompetitionTeamMembers_UserId] ON [CompetitionTeamMembers] ([UserId]);
GO


CREATE UNIQUE INDEX [UQ_CompetitionTeamMembers] ON [CompetitionTeamMembers] ([TeamId], [UserId]);
GO


CREATE INDEX [IX_CompetitionTeamRequests_CreatedByUserId] ON [CompetitionTeamRequests] ([CreatedByUserId]);
GO


CREATE INDEX [IX_CompetitionTeamRequests_RespondedByUserId] ON [CompetitionTeamRequests] ([RespondedByUserId]);
GO


CREATE INDEX [IX_CompetitionTeamRequests_UserId] ON [CompetitionTeamRequests] ([UserId]);
GO


CREATE UNIQUE INDEX [UQ_CompetitionTeamRequests_Pending] ON [CompetitionTeamRequests] ([TeamId], [UserId]) WHERE [Status] = 'Pending';
GO


CREATE INDEX [IX_CompetitionTeams_CaptainUserId] ON [CompetitionTeams] ([CaptainUserId]);
GO


CREATE UNIQUE INDEX [UQ_CompetitionTeams_Name] ON [CompetitionTeams] ([CompetitionId], [TeamName]);
GO


CREATE INDEX [IX_CreditPackages_IsActive] ON [CreditPackages] ([IsActive]);
GO


CREATE UNIQUE INDEX [IX_CreditPackages_PackageCode] ON [CreditPackages] ([PackageCode]);
GO


CREATE INDEX [IX_CreditRules_IsActive] ON [CreditRules] ([IsActive]);
GO


CREATE UNIQUE INDEX [IX_CreditRules_RuleCode] ON [CreditRules] ([RuleCode]);
GO


CREATE INDEX [IX_DebateChallenges_Challenged] ON [DebateChallenges] ([ChallengedUserId]);
GO


CREATE INDEX [IX_DebateChallenges_Challenger] ON [DebateChallenges] ([ChallengerUserId]);
GO


CREATE INDEX [IX_DebateChallenges_CreatedAt] ON [DebateChallenges] ([CreatedAt]);
GO


CREATE INDEX [IX_DebateChallenges_DebateSession] ON [DebateChallenges] ([DebateSessionId]);
GO


CREATE INDEX [IX_DebateChallenges_Status] ON [DebateChallenges] ([Status]);
GO


CREATE INDEX [IX_DebateChallenges_Topic] ON [DebateChallenges] ([TopicId]);
GO


CREATE UNIQUE INDEX [UQ_DebateChallenges_Pending] ON [DebateChallenges] ([ChallengerUserId], [ChallengedUserId]) WHERE [Status] = 'Pending';
GO


CREATE UNIQUE INDEX [IX_DebateFormats_FormatName] ON [DebateFormats] ([FormatName]);
GO


CREATE INDEX [IX_DebateParticipants_DebateSessionId] ON [DebateParticipants] ([DebateSessionId]);
GO


CREATE INDEX [IX_DebateParticipants_UserId] ON [DebateParticipants] ([UserId]);
GO


CREATE UNIQUE INDEX [IX_DebateRecordings_ArgumentId_Kind] ON [DebateRecordings] ([ArgumentId], [Kind]);
GO


CREATE INDEX [IX_DebateRecordings_DebateSessionId] ON [DebateRecordings] ([DebateSessionId]);
GO


CREATE INDEX [IX_DebateRecordings_UserId] ON [DebateRecordings] ([UserId]);
GO


CREATE UNIQUE INDEX [IX_DebateRounds_DebateSessionId_RoundNumber] ON [DebateRounds] ([DebateSessionId], [RoundNumber]);
GO


CREATE UNIQUE INDEX [UQ_DebateCriteria_Code] ON [DebateScoreWeight] ([CriterionCode]);
GO


CREATE UNIQUE INDEX [UQ_DebateCriteria_Name] ON [DebateScoreWeight] ([CriteriaName]);
GO


CREATE INDEX [IX_DebateSessions_CreatedBy] ON [DebateSessions] ([CreatedBy]);
GO


CREATE INDEX [IX_DebateSessions_FormatId] ON [DebateSessions] ([FormatId]);
GO


CREATE UNIQUE INDEX [IX_DebateSessions_RoomCode] ON [DebateSessions] ([RoomCode]) WHERE [RoomCode] IS NOT NULL;
GO


CREATE INDEX [IX_DebateSessions_TopicId] ON [DebateSessions] ([TopicId]);
GO


CREATE INDEX [IX_JudgeScores_CriteriaId] ON [JudgeScores] ([CriteriaId]);
GO


CREATE INDEX [IX_JudgeScores_DebateRoundId] ON [JudgeScores] ([DebateRoundId]);
GO


CREATE INDEX [IX_JudgeScores_JudgeUserId] ON [JudgeScores] ([JudgeUserId]);
GO


CREATE INDEX [IX_JudgeScores_MatchParticipantId] ON [JudgeScores] ([MatchParticipantId]);
GO


CREATE UNIQUE INDEX [UQ_JudgeScores_AI_PerRound] ON [JudgeScores] ([CompetitionMatchId], [MatchParticipantId], [CriteriaId], [DebateRoundId]) WHERE [ScoreSource] = 'AI' AND [DebateRoundId] IS NOT NULL;
GO


CREATE UNIQUE INDEX [UQ_JudgeScores_Judge_PerRound] ON [JudgeScores] ([CompetitionMatchId], [JudgeUserId], [MatchParticipantId], [CriteriaId], [DebateRoundId]) WHERE [ScoreSource] = 'JUDGE' AND [DebateRoundId] IS NOT NULL;
GO


CREATE UNIQUE INDEX [UQ_JudgeScores_Legacy_MatchLevel] ON [JudgeScores] ([CompetitionMatchId], [JudgeUserId], [MatchParticipantId], [CriteriaId]) WHERE [DebateRoundId] IS NULL;
GO


CREATE INDEX [IX_MatchParticipants_TeamId] ON [MatchParticipants] ([TeamId]);
GO


CREATE INDEX [IX_MatchParticipants_UserId] ON [MatchParticipants] ([UserId]);
GO


CREATE UNIQUE INDEX [UQ_MatchParticipants_Side] ON [MatchParticipants] ([CompetitionMatchId], [Side]);
GO


CREATE INDEX [IX_MonitoringEvents_CreatedAt] ON [MonitoringEvents] ([CreatedAt]);
GO


CREATE INDEX [IX_MonitoringEvents_Source_CreatedAt] ON [MonitoringEvents] ([Source], [CreatedAt]);
GO


CREATE INDEX [IX_Notifications_UserId_CreatedAt] ON [Notifications] ([UserId], [CreatedAt]);
GO


CREATE INDEX [IX_Notifications_UserId_IsRead_CreatedAt] ON [Notifications] ([UserId], [IsRead], [CreatedAt]);
GO


CREATE INDEX [IX_OrganizerVerificationDocuments_RequestId] ON [OrganizerVerificationDocuments] ([RequestId]);
GO


CREATE INDEX [IX_OrganizerVerificationRequests_ReviewedBy] ON [OrganizerVerificationRequests] ([ReviewedBy]);
GO


CREATE INDEX [IX_OrganizerVerificationRequests_Status_SubmittedAt] ON [OrganizerVerificationRequests] ([Status], [SubmittedAt]);
GO


CREATE INDEX [IX_OrganizerVerificationRequests_UserId_SubmittedAt] ON [OrganizerVerificationRequests] ([UserId], [SubmittedAt]);
GO


CREATE INDEX [IX_PackageUsageTransactions_Entitlement] ON [PackageUsageTransactions] ([EntitlementId]);
GO


CREATE INDEX [IX_PackageUsageTransactions_User_CreatedAt] ON [PackageUsageTransactions] ([UserId], [CreatedAt]);
GO


CREATE UNIQUE INDEX [UQ_PackageUsageTransactions_ActiveReference] ON [PackageUsageTransactions] ([UsageType], [ReferenceType], [ReferenceId]) WHERE [Status] = 'CONSUMED';
GO


CREATE INDEX [IX_PaymentTransactions_PackageId] ON [PaymentTransactions] ([PackageId]);
GO


CREATE INDEX [IX_PaymentTransactions_ServicePackageId] ON [PaymentTransactions] ([ServicePackageId]);
GO


CREATE INDEX [IX_PaymentTransactions_Status] ON [PaymentTransactions] ([Status]);
GO


CREATE INDEX [IX_PaymentTransactions_User] ON [PaymentTransactions] ([UserId]);
GO


CREATE INDEX [IX_PaymentTransactions_Wallet] ON [PaymentTransactions] ([WalletId]);
GO


CREATE UNIQUE INDEX [UQ_PaymentTransactions_Provider_OrderCode] ON [PaymentTransactions] ([Provider], [ProviderOrderCode]);
GO


CREATE UNIQUE INDEX [IX_RefreshTokens_Token] ON [RefreshTokens] ([Token]);
GO


CREATE INDEX [IX_RefreshTokens_UserId] ON [RefreshTokens] ([UserId]);
GO


CREATE INDEX [IX_RewardClaims_Rule] ON [RewardClaims] ([RuleId]);
GO


CREATE INDEX [IX_RewardClaims_User] ON [RewardClaims] ([UserId]);
GO


CREATE UNIQUE INDEX [UQ_RewardClaims_User_Rule_ClaimKey] ON [RewardClaims] ([UserId], [RuleId], [ClaimKey]);
GO


CREATE UNIQUE INDEX [IX_Roles_RoleName] ON [Roles] ([RoleName]);
GO


CREATE UNIQUE INDEX [IX_SavedEvidence_UserId_FactId] ON [SavedEvidence] ([UserId], [FactId]);
GO


CREATE INDEX [IX_ServicePackages_Type_IsActive] ON [ServicePackages] ([PackageType], [IsActive]);
GO


CREATE UNIQUE INDEX [UQ_ServicePackages_PackageCode] ON [ServicePackages] ([PackageCode]);
GO


CREATE INDEX [IX_TermsAcceptances_UserId_TermsType_Version_CompetitionId] ON [TermsAcceptances] ([UserId], [TermsType], [Version], [CompetitionId]);
GO


CREATE INDEX [IX_Topics_CompetitionId] ON [Topics] ([CompetitionId]);
GO


CREATE INDEX [IX_Topics_CreatedBy] ON [Topics] ([CreatedBy]);
GO


CREATE INDEX [IX_TournamentCertificates_IssuedBy] ON [TournamentCertificates] ([IssuedBy]);
GO


CREATE INDEX [IX_TournamentCertificates_OrganizerId] ON [TournamentCertificates] ([OrganizerId]);
GO


CREATE INDEX [IX_TournamentCertificates_RevokedBy] ON [TournamentCertificates] ([RevokedBy]);
GO


CREATE INDEX [IX_TournamentCertificates_Status_IssuedAt] ON [TournamentCertificates] ([Status], [IssuedAt]);
GO


CREATE INDEX [IX_TournamentCertificates_TournamentId] ON [TournamentCertificates] ([TournamentId]);
GO


CREATE INDEX [IX_TournamentCertificates_UserId] ON [TournamentCertificates] ([UserId]);
GO


CREATE UNIQUE INDEX [UQ_TournamentCertificates_Active_User_Tournament_Achievement] ON [TournamentCertificates] ([UserId], [TournamentId], [Achievement]) WHERE [Status] = N'Valid';
GO


CREATE UNIQUE INDEX [UQ_TournamentCertificates_CertificateCode] ON [TournamentCertificates] ([CertificateCode]);
GO


CREATE INDEX [IX_UserPackageEntitlements_PackageId] ON [UserPackageEntitlements] ([PackageId]);
GO


CREATE INDEX [IX_UserPackageEntitlements_User_Type_Remaining] ON [UserPackageEntitlements] ([UserId], [EntitlementType], [RemainingUses], [ExpiresAt]);
GO


CREATE UNIQUE INDEX [UQ_UserPackageEntitlements_Payment] ON [UserPackageEntitlements] ([PaymentId]) WHERE [PaymentId] IS NOT NULL;
GO


CREATE INDEX [IX_UserRoles_RoleId] ON [UserRoles] ([RoleId]);
GO


CREATE UNIQUE INDEX [UQ_UserRoles_UserId] ON [UserRoles] ([UserId]);
GO


CREATE UNIQUE INDEX [IX_Users_Email] ON [Users] ([Email]);
GO


CREATE UNIQUE INDEX [IX_Users_UserCode] ON [Users] ([UserCode]) WHERE [UserCode] IS NOT NULL;
GO


CREATE UNIQUE INDEX [IX_Wallets_UserId] ON [Wallets] ([UserId]);
GO


CREATE INDEX [IX_WalletTransactions_CreatedAt] ON [WalletTransactions] ([CreatedAt]);
GO


CREATE INDEX [IX_WalletTransactions_Reference] ON [WalletTransactions] ([ReferenceType], [ReferenceId]);
GO


CREATE INDEX [IX_WalletTransactions_Wallet] ON [WalletTransactions] ([WalletId]);
GO

/* ============================================================
   PHẦN 2. DEFAULT / CHECK BỔ SUNG
   ============================================================ */

ALTER TABLE [Competitions] ADD CONSTRAINT [DF_Competitions_MatchPrepSeconds] DEFAULT (300) FOR [MatchPrepSeconds];
ALTER TABLE [Competitions] ADD CONSTRAINT [DF_Competitions_MatchTurnSeconds] DEFAULT (180) FOR [MatchTurnSeconds];
ALTER TABLE [Competitions] ADD CONSTRAINT [DF_Competitions_MatchTurnPrepSeconds] DEFAULT (60) FOR [MatchTurnPrepSeconds];
ALTER TABLE [Competitions] ADD CONSTRAINT [DF_Competitions_ApprovalStatus] DEFAULT ('Approved') FOR [ApprovalStatus];
ALTER TABLE [Competitions] ADD CONSTRAINT [DF_Competitions_IsHidden] DEFAULT (0) FOR [IsHidden];
ALTER TABLE [Competitions] ADD CONSTRAINT [DF_Competitions_IsBlocked] DEFAULT (0) FOR [IsBlocked];
ALTER TABLE [Notifications] ADD CONSTRAINT [DF_Notifications_IsRead] DEFAULT (0) FOR [IsRead];
ALTER TABLE [Topics] ADD CONSTRAINT [DF_Topics_IsBlockedByAdmin] DEFAULT (0) FOR [IsBlockedByAdmin];
ALTER TABLE [Topics] ADD CONSTRAINT [DF_Topics_IsActive] DEFAULT (1) FOR [IsActive];
ALTER TABLE [Topics] ADD CONSTRAINT [DF_Topics_CreatedAt] DEFAULT (SYSUTCDATETIME()) FOR [CreatedAt];
ALTER TABLE [Roles] ADD CONSTRAINT [DF_Roles_CreatedAt] DEFAULT (SYSUTCDATETIME()) FOR [CreatedAt];
ALTER TABLE [TournamentCertificates] ADD CONSTRAINT [DF_TournamentCertificates_RepTitle] DEFAULT (N'TRƯỞNG BAN TỔ CHỨC') FOR [RepresentativeTitle];
ALTER TABLE [OrganizerVerificationRequests] ADD CONSTRAINT [DF_OrgVerifReq_ReqJudge] DEFAULT (0) FOR [RequestJudgingAuthority];
ALTER TABLE [OrganizerVerificationRequests] ADD CONSTRAINT [DF_OrgVerifReq_AppJudge] DEFAULT (0) FOR [ApprovedJudgingAuthority];
ALTER TABLE [CompetitionCriteriaWeights] ADD CONSTRAINT [CK_CompetitionCriteriaWeights_WeightPercent] CHECK ([WeightPercent] >= 0 AND [WeightPercent] <= 100);
GO

/* ============================================================
   PHẦN 3. DỮ LIỆU NỀN
   ============================================================ */

SET NOCOUNT ON;
SET XACT_ABORT ON;
GO

BEGIN TRANSACTION;

-- Roles: đúng 3 vai trò chuẩn (xem 20261203_NormalizeRoles.sql)
INSERT INTO Roles (RoleName, Description, CreatedAt) VALUES
    (N'Admin',     N'System Administrator',         SYSUTCDATETIME()),
    (N'Organizer', N'Competition Organizer',        SYSUTCDATETIME()),
    (N'Debater',   N'Debate learner / participant', SYSUTCDATETIME());

-- Thể thức: code tra theo tên ("User vs AI", "1 vs 1", "2 vs 2")
INSERT INTO DebateFormats (FormatName, Description, MaxParticipants, TotalRounds, RoundDurationSeconds) VALUES
    (N'User vs AI',    N'A user debates against an AI opponent',  2, 3, 180),
    (N'1 vs 1',        N'Two users debate against each other',    2, 3, 180),
    (N'2 vs 2',        N'Two teams of two debate each other',     4, 3, 180),
    (N'Solo Practice', N'Individual debate practice',             1, 3, 180),
    (N'Team Debate',   N'Two teams debate against each other',    6, 3, 300);

-- Tiêu chí chấm mặc định (migration SeedDefaultDebateCriteria)
INSERT INTO DebateScoreWeight (CriterionCode, CriteriaName, Description, MaxScore, Weight, IsActive, CreatedAt) VALUES
    (N'LOGIC',          N'Logic',          N'Logical consistency, reasoning validity, and avoidance of fallacies',  5.00, 1.0000, 1, SYSUTCDATETIME()),
    (N'EVIDENCE',       N'Evidence',       N'Quality, relevance, and credibility of supporting facts and examples', 5.00, 1.0000, 1, SYSUTCDATETIME()),
    (N'RELEVANCE',      N'Relevance',      N'Direct address of the core motion and debate clash points',            5.00, 1.0000, 1, SYSUTCDATETIME()),
    (N'STRUCTURE',      N'Structure',      N'Clarity, organizational flow, transitions, and time management',       5.00, 1.0000, 1, SYSUTCDATETIME()),
    (N'PERSUASIVENESS', N'Persuasiveness', N'Rhetorical effectiveness, convincing impact, and audience conviction', 5.00, 1.0000, 1, SYSUTCDATETIME());

-- Gói dịch vụ (lượt AI Debate / quy mô giải đấu)
INSERT INTO ServicePackages (PackageCode, PackageName, PackageType, PriceVnd, GrantedUses, CompetitionScale, IsActive) VALUES
    (N'DEBATER_BASIC',    N'Debater Basic (10 lượt AI Debate)',            N'DEBATER',   20000.00,  10, NULL,      1),
    (N'DEBATER_STANDARD', N'Debater Standard (30 lượt AI Debate)',         N'DEBATER',   50000.00,  30, NULL,      1),
    (N'DEBATER_PREMIUM',  N'Debater Premium (65 lượt AI Debate)',          N'DEBATER',  100000.00,  65, NULL,      1),
    (N'ORGANIZER_SMALL',  N'Organizer Small (Tối đa 8 cá nhân / 4 đội)',   N'ORGANIZER', 19000.00,   1, N'SMALL',  1),
    (N'ORGANIZER_MEDIUM', N'Organizer Medium (Tối đa 16 cá nhân / 8 đội)', N'ORGANIZER', 49000.00,   1, N'MEDIUM', 1),
    (N'ORGANIZER_LARGE',  N'Organizer Large (Tối đa 32 cá nhân / 16 đội)', N'ORGANIZER', 99000.00,   1, N'LARGE',  1);

-- Gói credit
INSERT INTO CreditPackages (PackageCode, PackageName, Price, Currency, CreditAmount, BonusCredit, IsActive) VALUES
    (N'BASIC',    N'Gói Cơ Bản (Basic)',        20000.00,  N'VND',  2000, 0, 1),
    (N'STANDARD', N'Gói Tiêu Chuẩn (Standard)', 50000.00,  N'VND',  5200, 0, 1),
    (N'PREMIUM',  N'Gói Cao Cấp (Premium)',     100000.00, N'VND', 11000, 0, 1);

-- Credit rules: giá trị cuối cùng sau CreditSystem-Update-Seed.sql + 20261203_WelcomePassesAndRewardRules.sql
INSERT INTO CreditRules (RuleCode, CreditAmount, Description, IsActive, CreatedAt, UpdatedAt) VALUES
    (N'AI_PRACTICE_MATCH',           150,  N'Phí luyện tập tranh biện với AI có kiểm chứng RAG (mỗi trận)', 1, SYSUTCDATETIME(), NULL),
    (N'AI_PRACTICE_NO_RAG',          110,  N'Phí luyện tập tranh biện với AI không dùng RAG (mỗi trận)',   1, SYSUTCDATETIME(), NULL),
    (N'AI_HINT',                     0,    N'AI Hint miễn phí (tự động ở vòng Phản biện)',                 1, SYSUTCDATETIME(), NULL),
    (N'COMPETITION_SMALL',           500,  N'Phí tạo Competition nhỏ (tối đa 8 cá nhân hoặc 4 đội)',       1, SYSUTCDATETIME(), NULL),
    (N'COMPETITION_MEDIUM',          1200, N'Phí tạo Competition vừa (tối đa 16 cá nhân hoặc 8 đội)',      1, SYSUTCDATETIME(), NULL),
    (N'COMPETITION_LARGE',           2500, N'Phí tạo Competition lớn (tối đa 32 cá nhân hoặc 16 đội)',     1, SYSUTCDATETIME(), NULL),
    (N'CUSTOM_TOPUP_UNIT_PRICE_VND', 12,   N'Đơn giá mua Credit tự do (VNĐ / 1 Credit)',                   1, SYSUTCDATETIME(), NULL),
    (N'DAILY_LOGIN',                 100,  N'Điểm thưởng điểm danh đăng nhập hàng ngày',                   1, SYSUTCDATETIME(), NULL),
    (N'FIRST_LOGIN',                 200,  N'Điểm thưởng chào mừng đăng nhập lần đầu',                     1, SYSUTCDATETIME(), NULL),
    (N'REDEEM_DEBATE_PASS_POINTS',   200,  N'Quy đổi 200 điểm thưởng lấy 1 lượt AI Debate',                1, SYSUTCDATETIME(), NULL);

-- Topic: 3 nhóm education / technology / society (TopicCategories-Seed.sql)
INSERT INTO Topics (Title, Description, Category, Difficulty, CreatedBy, IsActive, CreatedAt)
SELECT s.Title, s.Description, s.Category, s.Difficulty, NULL, 1, SYSUTCDATETIME()
FROM (VALUES
    -- Giáo dục
    (N'Cấm điện thoại trong trường học', N'Nên cấm học sinh sử dụng điện thoại trong trường học.', N'education', N'Easy'),
    (N'Bỏ bài tập về nhà ở tiểu học', N'Nên bỏ bài tập về nhà đối với học sinh tiểu học.', N'education', N'Easy'),
    (N'Học trực tuyến thay lớp học truyền thống', N'Học trực tuyến có thể thay thế hoàn toàn lớp học truyền thống.', N'education', N'Medium'),
    (N'Dùng ChatGPT trong học tập', N'Học sinh nên được phép dùng ChatGPT để hỗ trợ làm bài tập.', N'education', N'Medium'),
    (N'Khám sức khỏe tâm thần trong trường học', N'Trường học nên tổ chức khám sức khỏe tâm thần định kỳ cho học sinh.', N'education', N'Medium'),
    -- Công nghệ
    (N'Kiểm soát AI bằng luật pháp quốc tế', N'Trí tuệ nhân tạo (AI) nên được kiểm soát chặt chẽ bởi luật pháp quốc tế.', N'technology', N'Hard'),
    (N'AI và thị trường lao động', N'Trí tuệ nhân tạo gây hại cho thị trường lao động nhiều hơn là mang lại lợi ích.', N'technology', N'Medium'),
    (N'Mạng xã hội và giới trẻ', N'Mạng xã hội gây hại cho giới trẻ nhiều hơn là mang lại lợi ích.', N'technology', N'Easy'),
    (N'Cấm công nghệ deepfake', N'Nên cấm hoàn toàn việc tạo và phát tán nội dung deepfake.', N'technology', N'Hard'),
    (N'Camera giám sát nơi công cộng', N'Lợi ích của camera giám sát nơi công cộng lớn hơn nguy cơ xâm phạm quyền riêng tư.', N'technology', N'Medium'),
    (N'Quyền được lãng quên', N'Mọi người có quyền yêu cầu xóa thông tin cá nhân của mình trên internet.', N'technology', N'Medium'),
    (N'Nghệ thuật do AI tạo ra', N'Tác phẩm do AI tạo ra không nên được công nhận là nghệ thuật.', N'technology', N'Medium'),
    -- Xã hội (gồm kinh tế, y tế, pháp luật, văn hóa, triết học)
    (N'Tuần làm việc 4 ngày', N'Nên áp dụng tuần làm việc 4 ngày cho người lao động.', N'society', N'Medium'),
    (N'Trách nhiệm của người nổi tiếng', N'Người nổi tiếng phải chịu trách nhiệm về ảnh hưởng của mình đối với giới trẻ.', N'society', N'Easy'),
    (N'Nghĩa vụ tình nguyện cho thanh niên', N'Thanh niên nên tham gia nghĩa vụ tình nguyện bắt buộc.', N'society', N'Medium'),
    (N'Thuế đồ uống có đường', N'Nên đánh thuế cao đối với đồ uống có đường.', N'society', N'Medium'),
    (N'Thu nhập cơ bản phổ quát', N'Nhà nước nên chi trả thu nhập cơ bản cho mọi công dân.', N'society', N'Hard'),
    (N'Mua trước trả sau', N'Hình thức mua trước trả sau gây hại cho người tiêu dùng trẻ.', N'society', N'Easy'),
    (N'Cấm thuốc lá điện tử', N'Nên cấm hoàn toàn thuốc lá điện tử.', N'society', N'Easy'),
    (N'Hiến tạng mặc định', N'Mọi công dân nên được mặc định là người hiến tạng, trừ khi đăng ký từ chối.', N'society', N'Hard'),
    (N'Hạ tuổi chịu trách nhiệm hình sự', N'Nên hạ tuổi chịu trách nhiệm hình sự xuống 12 tuổi.', N'society', N'Hard'),
    (N'Bảo tồn lễ hội truyền thống', N'Nhà nước nên tài trợ để duy trì các lễ hội truyền thống.', N'society', N'Easy'),
    (N'Hoàn trả cổ vật', N'Các bảo tàng nên trả lại cổ vật cho quốc gia gốc.', N'society', N'Hard'),
    (N'Tự do và an ninh', N'Hy sinh một phần tự do cá nhân để đổi lấy an ninh là chính đáng.', N'society', N'Hard'),
    (N'Nói dối vì thiện ý', N'Nói dối vì thiện ý là chấp nhận được.', N'society', N'Easy'),
    (N'Hạnh phúc và thành công', N'Hạnh phúc quan trọng hơn thành công.', N'society', N'Easy')
) AS s(Title, Description, Category, Difficulty)
WHERE NOT EXISTS (SELECT 1 FROM Topics t WHERE LOWER(t.Title) = LOWER(s.Title));

COMMIT TRANSACTION;
GO

/* ============================================================
   PHẦN 4. __EFMigrationsHistory
   ============================================================ */

IF OBJECT_ID(N'[__EFMigrationsHistory]', N'U') IS NULL
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
GO

INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
SELECT v.MigrationId, N'9.0.4'
FROM (VALUES
    (N'20260924093714_InitialCreate'),
    (N'20260926062549_AddDebateCoreDomain'),
    (N'20260926064027_AddDirect1v1AndConstraints'),
    (N'20261103120000_AddSessionDifficulty'),
    (N'20261115000000_AddRoundRubricScoresAndEvaluationStatus'),
    (N'20261123130000_AddSessionEnableRag'),
    (N'20261125000000_AddTopicSideGuides'),
    (N'20261125120000_AllowNullablePackageIdForCustomTopUp'),
    (N'20261127000000_AddDebateSessionRoomCode'),
    (N'20261128000000_AddCompetitionStartedCompletedAt'),
    (N'20261128120000_AddMatchCheckInAndForfeitRule'),
    (N'20261128120000_RefactorPaymentToPackagesAndEntitlements'),
    (N'20261128140000_AddAdminGrantDebatePasses'),
    (N'20261128180000_AddCompetitionAllowSpectators'),
    (N'20261128200000_SeedDefaultDebateCriteria'),
    (N'20261129000000_AddDebateRecordings'),
    (N'20261202104134_AddUserOrganizationInfo'),
    (N'20261202120000_AddAuditLogsAndMonitoringEvents'),
    (N'20261203030000_AddTournamentCertificates'),
    (N'20261204164322_AddCompetitionCoverImage'),
    (N'20261205141608_AddDebateIntegrityEvents'),
    (N'20261206053000_AddDebateAbandonmentTracking')
) v(MigrationId)
WHERE NOT EXISTS (SELECT 1 FROM [__EFMigrationsHistory] h WHERE h.MigrationId = v.MigrationId);
GO


/* ============================================================
   TÀI KHOẢN DEMO (mật khẩu chung: Demo@123)
   debater1@demo.adpp, debater2@demo.adpp     -> Debater
   organizer1@demo.adpp, organizer2@demo.adpp -> Organizer (đã xác minh, được chấm thủ công / ghi đè AI)
   admin1@demo.adpp                           -> Admin
   PasswordHash: BCrypt $2a$11 của "Demo@123" (định dạng AuthService dùng). Chạy lại không tạo trùng.
   ============================================================ */

DECLARE @DemoHash nvarchar(500) = N'$2a$11$evQ1VvvLRStOecY4M216pukgDYoh.GreRJO8McC7JkHjgUp.iyl2q';
DECLARE @Demo TABLE (Email nvarchar(255), FullName nvarchar(150), UserCode varchar(10), RoleName nvarchar(50), IsOrganizer bit);
INSERT INTO @Demo VALUES
    (N'debater1@demo.adpp',   N'Demo Debater 1',   'dbt2a', N'Debater',   0),
    (N'debater2@demo.adpp',   N'Demo Debater 2',   'dbt3b', N'Debater',   0),
    (N'organizer1@demo.adpp', N'Demo Organizer 1', 'zrg2a', N'Organizer', 1),
    (N'organizer2@demo.adpp', N'Demo Organizer 2', 'zrg3b', N'Organizer', 1),
    (N'admin1@demo.adpp',     N'Demo Admin 1',     'adm2a', N'Admin',     0);

INSERT INTO Users (FullName, UserCode, Email, PasswordHash, OrganizationName,
                   OrganizerVerificationStatus, OrganizerVerifiedAt, CanJudgeMatches,
                   IsEmailVerified, IsActive, CreatedAt)
SELECT d.FullName, d.UserCode, d.Email, @DemoHash,
       CASE WHEN d.IsOrganizer = 1 THEN N'ADPP Demo Club' END,
       CASE WHEN d.IsOrganizer = 1 THEN N'Verified' ELSE N'None' END,
       CASE WHEN d.IsOrganizer = 1 THEN SYSUTCDATETIME() END,
       d.IsOrganizer, 1, 1, SYSUTCDATETIME()
FROM @Demo d
WHERE NOT EXISTS (SELECT 1 FROM Users u WHERE u.Email = d.Email);

INSERT INTO UserRoles (UserId, RoleId, AssignedAt)
SELECT u.UserId, r.RoleId, SYSUTCDATETIME()
FROM @Demo d
JOIN Users u ON u.Email = d.Email
JOIN Roles r ON r.RoleName = d.RoleName
WHERE NOT EXISTS (SELECT 1 FROM UserRoles ur WHERE ur.UserId = u.UserId);
GO
