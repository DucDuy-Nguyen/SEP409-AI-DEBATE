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

        public static async Task EnsureAsync(SystemDbContext db, CancellationToken ct = default)
        {
            if (!db.Database.IsSqlServer()) return;
            foreach (var sql in Notifications)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
            foreach (var sql in AuditAndMonitoring)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
        }
    }
}
