using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SystemService.DAL.Migrations
{
    public partial class AddDebateAbandonmentTracking : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsPaused",
                table: "DebateSessions",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "PausedAtUtc",
                table: "DebateSessions",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AbandonmentType",
                table: "DebateSessions",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "None");

            migrationBuilder.AddColumn<DateTime>(
                name: "AbandonmentDeadlineUtc",
                table: "DebateSessions",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AbandonmentTargetSide",
                table: "DebateSessions",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CompletionReason",
                table: "DebateSessions",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "None");

            migrationBuilder.AddColumn<string>(
                name: "WinnerSide",
                table: "DebateSessions",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EndReason",
                table: "DebateSessions",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConnectionStatus",
                table: "DebateParticipants",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Connected");

            migrationBuilder.AddColumn<string>(
                name: "DisconnectReason",
                table: "DebateParticipants",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "None");

            migrationBuilder.AddColumn<DateTime>(
                name: "AbsentSinceUtc",
                table: "DebateParticipants",
                type: "datetime2",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_DebateSessions_AbandonmentDeadlineUtc",
                table: "DebateSessions",
                columns: new[] { "Status", "AbandonmentDeadlineUtc" },
                filter: "[AbandonmentDeadlineUtc] IS NOT NULL");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_DebateSessions_AbandonmentDeadlineUtc",
                table: "DebateSessions");

            migrationBuilder.DropColumn(name: "IsPaused", table: "DebateSessions");
            migrationBuilder.DropColumn(name: "PausedAtUtc", table: "DebateSessions");
            migrationBuilder.DropColumn(name: "AbandonmentType", table: "DebateSessions");
            migrationBuilder.DropColumn(name: "AbandonmentDeadlineUtc", table: "DebateSessions");
            migrationBuilder.DropColumn(name: "AbandonmentTargetSide", table: "DebateSessions");
            migrationBuilder.DropColumn(name: "CompletionReason", table: "DebateSessions");
            migrationBuilder.DropColumn(name: "WinnerSide", table: "DebateSessions");
            migrationBuilder.DropColumn(name: "EndReason", table: "DebateSessions");

            migrationBuilder.DropColumn(name: "ConnectionStatus", table: "DebateParticipants");
            migrationBuilder.DropColumn(name: "DisconnectReason", table: "DebateParticipants");
            migrationBuilder.DropColumn(name: "AbsentSinceUtc", table: "DebateParticipants");
        }
    }
}

