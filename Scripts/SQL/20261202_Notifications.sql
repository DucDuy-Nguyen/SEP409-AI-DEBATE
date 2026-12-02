/*
    Notifications: what the bell shows. One row per user per notification, kept so a user who was offline when the
    realtime push ("NotificationCreated") went out still sees it. Type is one of NotificationTypes (SystemService.BLL);
    Link is a front-end path. Safe to run more than once.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID('dbo.Notifications', 'U') IS NULL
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
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Notifications_UserId_IsRead_CreatedAt' AND object_id = OBJECT_ID('dbo.Notifications'))
    CREATE INDEX IX_Notifications_UserId_IsRead_CreatedAt ON dbo.Notifications (UserId, IsRead, CreatedAt);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Notifications_UserId_CreatedAt' AND object_id = OBJECT_ID('dbo.Notifications'))
    CREATE INDEX IX_Notifications_UserId_CreatedAt ON dbo.Notifications (UserId, CreatedAt);
GO
