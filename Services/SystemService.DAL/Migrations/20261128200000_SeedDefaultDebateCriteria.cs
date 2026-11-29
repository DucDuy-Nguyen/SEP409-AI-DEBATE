using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using SystemService.DAL.Context;

#nullable disable

namespace SystemService.DAL.Migrations
{
    /// <summary>
    /// The 5 default rubric criteria (AIDebate-V0.9.sql seed + the codes and 1-5 scale of AddRoundRubricScoresAndEvaluationStatus).
    /// Without them every AI competition evaluation fails with "unknown criterion". Idempotent; existing databases need it run by hand.
    /// </summary>
    [DbContext(typeof(SystemDbContext))]
    [Migration("20261128200000_SeedDefaultDebateCriteria")]
    public class SeedDefaultDebateCriteria : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(@"
INSERT INTO DebateScoreWeight (CriteriaName, Description, MaxScore, Weight, IsActive, CreatedAt, CriterionCode)
SELECT v.Name, v.Descr, 5.00, 1.0000, 1, SYSUTCDATETIME(), v.Code
FROM (VALUES
  (N'Logic', N'Logical consistency, reasoning validity, and avoidance of fallacies', N'LOGIC'),
  (N'Evidence', N'Quality, relevance, and credibility of supporting facts and examples', N'EVIDENCE'),
  (N'Relevance', N'Direct address of the core motion and debate clash points', N'RELEVANCE'),
  (N'Structure', N'Clarity, organizational flow, transitions, and time management', N'STRUCTURE'),
  (N'Persuasiveness', N'Rhetorical effectiveness, convincing impact, and audience conviction', N'PERSUASIVENESS')
) v(Name, Descr, Code)
WHERE NOT EXISTS (SELECT 1 FROM DebateScoreWeight d WHERE d.CriterionCode = v.Code OR d.CriteriaName = v.Name);");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Criteria may already be referenced by JudgeScores: leave them.
        }
    }
}
