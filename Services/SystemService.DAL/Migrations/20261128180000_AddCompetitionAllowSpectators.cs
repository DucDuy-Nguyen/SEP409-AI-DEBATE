using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SystemService.DAL.Context;

#nullable disable

namespace SystemService.DAL.Migrations
{
    /// <summary>Written by hand (the snapshot is not updated): per-competition spectator option. Run by hand on existing databases.</summary>
    [DbContext(typeof(SystemDbContext))]
    [Migration("20261128180000_AddCompetitionAllowSpectators")]
    public class AddCompetitionAllowSpectators : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "IF COL_LENGTH('Competitions', 'AllowSpectators') IS NULL " +
                "ALTER TABLE [Competitions] ADD [AllowSpectators] bit NOT NULL CONSTRAINT DF_Competitions_AllowSpectators DEFAULT 1;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                "IF COL_LENGTH('Competitions', 'AllowSpectators') IS NOT NULL " +
                "BEGIN ALTER TABLE [Competitions] DROP CONSTRAINT DF_Competitions_AllowSpectators; " +
                "ALTER TABLE [Competitions] DROP COLUMN [AllowSpectators]; END");
        }
    }
}
