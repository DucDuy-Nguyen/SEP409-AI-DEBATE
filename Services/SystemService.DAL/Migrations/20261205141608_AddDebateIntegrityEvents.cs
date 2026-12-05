using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SystemService.DAL.Migrations
{
    /// <inheritdoc />
    public partial class AddDebateIntegrityEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DebateIntegrityEvents",
                columns: table => new
                {
                    EventId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClientEventKey = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DebateSessionId = table.Column<int>(type: "int", nullable: false),
                    ParticipantId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<int>(type: "int", nullable: false),
                    RoundId = table.Column<int>(type: "int", nullable: false),
                    EventType = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    DetectedFaceCount = table.Column<int>(type: "int", nullable: false),
                    StartedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EndedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    DurationSeconds = table.Column<int>(type: "int", nullable: false),
                    ReviewStatus = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false, defaultValue: "PENDING"),
                    ReviewedBy = table.Column<int>(type: "int", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    ReviewNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DebateIntegrityEvents", x => x.EventId);
                    table.ForeignKey(
                        name: "FK_DebateIntegrityEvents_DebateParticipants_ParticipantId",
                        column: x => x.ParticipantId,
                        principalTable: "DebateParticipants",
                        principalColumn: "ParticipantId");
                    table.ForeignKey(
                        name: "FK_DebateIntegrityEvents_DebateSessions_DebateSessionId",
                        column: x => x.DebateSessionId,
                        principalTable: "DebateSessions",
                        principalColumn: "DebateSessionId");
                });

            migrationBuilder.CreateIndex(
                name: "IX_DebateIntegrityEvents_ParticipantId",
                table: "DebateIntegrityEvents",
                column: "ParticipantId");

            migrationBuilder.CreateIndex(
                name: "IX_DebateIntegrityEvents_Session_StartedAt",
                table: "DebateIntegrityEvents",
                columns: new[] { "DebateSessionId", "StartedAt" });

            migrationBuilder.CreateIndex(
                name: "UX_DebateIntegrityEvents_Session_Participant_ClientKey",
                table: "DebateIntegrityEvents",
                columns: new[] { "DebateSessionId", "ParticipantId", "ClientEventKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DebateIntegrityEvents");
        }
    }
}
