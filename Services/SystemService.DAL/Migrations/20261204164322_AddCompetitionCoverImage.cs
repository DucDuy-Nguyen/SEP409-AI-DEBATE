using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SystemService.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddCompetitionCoverImage : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ImageStorageKey",
                table: "Competitions",
                type: "nvarchar(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ImageContentType",
                table: "Competitions",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ImageUpdatedAt",
                table: "Competitions",
                type: "datetime2",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ImageStorageKey",
                table: "Competitions");

            migrationBuilder.DropColumn(
                name: "ImageContentType",
                table: "Competitions");

            migrationBuilder.DropColumn(
                name: "ImageUpdatedAt",
                table: "Competitions");
        }
    }
}
