using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SystemService.DAL.Context;

#nullable disable

namespace SystemService.DAL.Migrations
{
    /// <summary>
    /// Written by hand (the snapshot is not updated): the no-show rule of a competition and the players' check-ins.
    /// Existing databases need these statements run by hand, hence the checks.
    /// </summary>
    [DbContext(typeof(SystemDbContext))]
    [Migration("20261128120000_AddMatchCheckInAndForfeitRule")]
    public class AddMatchCheckInAndForfeitRule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "IF COL_LENGTH('Competitions', 'ForfeitAfterMinutes') IS NULL " +
                "ALTER TABLE [Competitions] ADD [ForfeitAfterMinutes] int NOT NULL CONSTRAINT DF_Competitions_ForfeitAfterMinutes DEFAULT 10;");
            migrationBuilder.Sql(
                "IF OBJECT_ID('CompetitionMatchCheckIns') IS NULL " +
                "CREATE TABLE [CompetitionMatchCheckIns] (" +
                "[CheckInId] bigint IDENTITY(1,1) NOT NULL CONSTRAINT PK_CompetitionMatchCheckIns PRIMARY KEY, " +
                "[CompetitionMatchId] int NOT NULL CONSTRAINT FK_CompetitionMatchCheckIns_CompetitionMatches " +
                "REFERENCES [CompetitionMatches]([CompetitionMatchId]) ON DELETE CASCADE, " +
                "[UserId] int NOT NULL CONSTRAINT FK_CompetitionMatchCheckIns_Users REFERENCES [Users]([UserId]), " +
                "[CheckedInAt] datetime2 NOT NULL);");
            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_CompetitionMatchCheckIns_CompetitionMatchId_UserId') " +
                "CREATE UNIQUE INDEX [IX_CompetitionMatchCheckIns_CompetitionMatchId_UserId] ON [CompetitionMatchCheckIns] ([CompetitionMatchId], [UserId]);");
            migrationBuilder.Sql(
                "IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_CompetitionMatchCheckIns_UserId') " +
                "CREATE INDEX [IX_CompetitionMatchCheckIns_UserId] ON [CompetitionMatchCheckIns] ([UserId]);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("IF OBJECT_ID('CompetitionMatchCheckIns') IS NOT NULL DROP TABLE [CompetitionMatchCheckIns];");
            migrationBuilder.Sql(
                "IF COL_LENGTH('Competitions', 'ForfeitAfterMinutes') IS NOT NULL " +
                "BEGIN ALTER TABLE [Competitions] DROP CONSTRAINT DF_Competitions_ForfeitAfterMinutes; " +
                "ALTER TABLE [Competitions] DROP COLUMN [ForfeitAfterMinutes]; END");
        }
    }
}
