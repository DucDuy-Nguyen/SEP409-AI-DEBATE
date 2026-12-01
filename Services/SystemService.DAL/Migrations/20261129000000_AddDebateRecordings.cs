using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SystemService.DAL.Context;

#nullable disable

namespace SystemService.DAL.Migrations
{
    /// <summary>Written by hand (the snapshot is not updated): per-argument camera / voice recordings. Run by hand on existing databases.</summary>
    [DbContext(typeof(SystemDbContext))]
    [Migration("20261129000000_AddDebateRecordings")]
    public class AddDebateRecordings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "IF OBJECT_ID('DebateRecordings') IS NULL " +
                "CREATE TABLE [DebateRecordings] (" +
                "[RecordingId] bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_DebateRecordings PRIMARY KEY, " +
                "[DebateSessionId] int NOT NULL CONSTRAINT FK_DebateRecordings_DebateSessions REFERENCES [DebateSessions]([DebateSessionId]), " +
                "[ArgumentId] int NOT NULL CONSTRAINT FK_DebateRecordings_Arguments REFERENCES [Arguments]([ArgumentId]) ON DELETE CASCADE, " +
                "[UserId] int NOT NULL CONSTRAINT FK_DebateRecordings_Users REFERENCES [Users]([UserId]), " +
                "[Kind] nvarchar(10) NOT NULL, [ContentType] nvarchar(100) NOT NULL, [SizeBytes] bigint NOT NULL, " +
                "[DurationSeconds] int NULL, [StorageKey] nvarchar(300) NOT NULL, [CreatedAt] datetime2 NOT NULL);");
            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_DebateRecordings_ArgumentId_Kind') " +
                "CREATE UNIQUE INDEX [IX_DebateRecordings_ArgumentId_Kind] ON [DebateRecordings] ([ArgumentId], [Kind]);");
            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_DebateRecordings_DebateSessionId') " +
                "CREATE INDEX [IX_DebateRecordings_DebateSessionId] ON [DebateRecordings] ([DebateSessionId]);");
            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_DebateRecordings_UserId') " +
                "CREATE INDEX [IX_DebateRecordings_UserId] ON [DebateRecordings] ([UserId]);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF OBJECT_ID('DebateRecordings') IS NOT NULL DROP TABLE [DebateRecordings];");
        }
    }
}
