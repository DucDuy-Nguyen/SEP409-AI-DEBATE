/*
    Tournament Certificates: official verifiable certificates issued for completed competitions.
    Stores immutable snapshots of recipient, tournament, organizer, and achievement details.
    Safe to run multiple times; does not modify or drop existing data.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.TournamentCertificates', N'U') IS NULL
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
END;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_TournamentCertificates_CertificateCode' AND object_id = OBJECT_ID(N'dbo.TournamentCertificates'))
    CREATE UNIQUE INDEX [UQ_TournamentCertificates_CertificateCode]
        ON [dbo].[TournamentCertificates] ([CertificateCode]);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_TournamentCertificates_Active_User_Tournament_Achievement' AND object_id = OBJECT_ID(N'dbo.TournamentCertificates'))
    CREATE UNIQUE INDEX [UQ_TournamentCertificates_Active_User_Tournament_Achievement]
        ON [dbo].[TournamentCertificates] ([UserId], [TournamentId], [Achievement])
        WHERE [Status] = N'Valid';
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_TournamentCertificates_TournamentId' AND object_id = OBJECT_ID(N'dbo.TournamentCertificates'))
    CREATE INDEX [IX_TournamentCertificates_TournamentId] ON [dbo].[TournamentCertificates] ([TournamentId]);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_TournamentCertificates_UserId' AND object_id = OBJECT_ID(N'dbo.TournamentCertificates'))
    CREATE INDEX [IX_TournamentCertificates_UserId] ON [dbo].[TournamentCertificates] ([UserId]);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_TournamentCertificates_Status_IssuedAt' AND object_id = OBJECT_ID(N'dbo.TournamentCertificates'))
    CREATE INDEX [IX_TournamentCertificates_Status_IssuedAt] ON [dbo].[TournamentCertificates] ([Status], [IssuedAt]);
GO

IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NOT NULL
    EXEC(N'
        IF NOT EXISTS (SELECT 1 FROM [dbo].[__EFMigrationsHistory] WHERE [MigrationId] = N''20261203030000_AddTournamentCertificates'')
        INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
        VALUES (N''20261203030000_AddTournamentCertificates'', N''8.0.17'');
    ');
GO

