using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SystemService.DAL.Context;

#nullable disable

namespace SystemService.DAL.Migrations
{
    /// <summary>
    /// Written by hand like AddTopicSideGuides (the snapshot is not updated): StartDate / EndDate become the planned
    /// times, StartedAt / CompletedAt record what actually happened. Existing databases need these run by hand.
    /// </summary>
    [DbContext(typeof(SystemDbContext))]
    [Migration("20261128000000_AddCompetitionStartedCompletedAt")]
    public class AddCompetitionStartedCompletedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "IF COL_LENGTH('Competitions', 'StartedAt') IS NULL " +
                "ALTER TABLE [Competitions] ADD [StartedAt] datetime2 NULL;");
            migrationBuilder.Sql(
                "IF COL_LENGTH('Competitions', 'CompletedAt') IS NULL " +
                "ALTER TABLE [Competitions] ADD [CompletedAt] datetime2 NULL;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "IF COL_LENGTH('Competitions', 'StartedAt') IS NOT NULL " +
                "ALTER TABLE [Competitions] DROP COLUMN [StartedAt];");
            migrationBuilder.Sql(
                "IF COL_LENGTH('Competitions', 'CompletedAt') IS NOT NULL " +
                "ALTER TABLE [Competitions] DROP COLUMN [CompletedAt];");
        }
    }
}
