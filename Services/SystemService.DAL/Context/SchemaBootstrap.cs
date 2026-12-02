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

        public static async Task EnsureAsync(SystemDbContext db, CancellationToken ct = default)
        {
            if (!db.Database.IsSqlServer()) return;
            foreach (var sql in Notifications)
                await db.Database.ExecuteSqlRawAsync(sql, ct);
        }
    }
}
