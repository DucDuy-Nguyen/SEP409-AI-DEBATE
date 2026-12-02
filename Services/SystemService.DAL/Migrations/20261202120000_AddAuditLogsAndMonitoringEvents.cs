using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SystemService.DAL.Context;

#nullable disable

namespace SystemService.DAL.Migrations
{
    /// <summary>
    /// Idempotent migration adding AuditLogs and MonitoringEvents tables for Admin Audit & Monitoring (ADM-06, ADM-07).
    /// </summary>
    [DbContext(typeof(SystemDbContext))]
    [Migration("20261202120000_AddAuditLogsAndMonitoringEvents")]
    public class AddAuditLogsAndMonitoringEvents : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'dbo.AuditLogs', N'U') IS NULL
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
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLogs_CreatedAt' AND object_id = OBJECT_ID(N'dbo.AuditLogs'))
    CREATE INDEX IX_AuditLogs_CreatedAt ON dbo.AuditLogs (CreatedAt);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLogs_Action_CreatedAt' AND object_id = OBJECT_ID(N'dbo.AuditLogs'))
    CREATE INDEX IX_AuditLogs_Action_CreatedAt ON dbo.AuditLogs (Action, CreatedAt);

IF OBJECT_ID(N'dbo.MonitoringEvents', N'U') IS NULL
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
END;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_MonitoringEvents_CreatedAt' AND object_id = OBJECT_ID(N'dbo.MonitoringEvents'))
    CREATE INDEX IX_MonitoringEvents_CreatedAt ON dbo.MonitoringEvents (CreatedAt);

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_MonitoringEvents_Source_CreatedAt' AND object_id = OBJECT_ID(N'dbo.MonitoringEvents'))
    CREATE INDEX IX_MonitoringEvents_Source_CreatedAt ON dbo.MonitoringEvents (Source, CreatedAt);
");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
IF OBJECT_ID(N'dbo.MonitoringEvents', N'U') IS NOT NULL
    DROP TABLE dbo.MonitoringEvents;

IF OBJECT_ID(N'dbo.AuditLogs', N'U') IS NOT NULL
    DROP TABLE dbo.AuditLogs;
");
        }
    }
}
