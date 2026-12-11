using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.DTOs.Competition.Tournament;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Entities.Identity;
using Xunit;

namespace SystemService.Tests.Organizer;

/// <summary>Totals within CompetitionStaff.CloseScoreMargin (0.5) do not decide a match: the judge must re-score.</summary>
public class CloseScoreFinalizeTests
{
    private const int Organizer = 1, Judge = 4, Pro = 1, Con = 2;
    private readonly string _dbName = $"CloseScore_{Guid.NewGuid():N}";

    // A new context per call, as per request in the API: a refused finalize leaves nothing behind
    private SystemDbContext Db() => new(new DbContextOptionsBuilder<SystemDbContext>()
        .UseInMemoryDatabase(_dbName)
        .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
        .Options);

    private async Task SeedAsync(decimal aiPro, decimal aiCon)
    {
        await using var db = Db();
        db.Users.AddRange(
            new User { UserId = 1, Email = "org@test.local", FullName = "Org", PasswordHash = "x" },
            new User { UserId = 2, Email = "p1@test.local", FullName = "P1", PasswordHash = "x" },
            new User { UserId = 3, Email = "p2@test.local", FullName = "P2", PasswordHash = "x" },
            new User { UserId = Judge, Email = "judge@test.local", FullName = "Judge", PasswordHash = "x", OrganizerVerificationStatus = "JudgeOnly" });
        db.Topics.Add(new Topic { TopicId = 1, Title = "AI", Category = "Tech", Difficulty = "Medium" });
        db.DebateFormats.Add(new DebateFormat { FormatId = 2, FormatName = "1v1", MaxParticipants = 2, TotalRounds = 1 });
        db.DebateCriteria.Add(new DebateCriteria { CriteriaId = 1, CriterionCode = "LOGIC", CriteriaName = "Logic", Weight = 1.0m, MaxScore = 5, IsActive = true });
        db.DebateSessions.Add(new DebateSession { DebateSessionId = 10, TopicId = 1, FormatId = 2, CreatedBy = 2, Status = SessionStatus.Completed });
        db.AIJudgements.Add(new AIJudgement { JudgementId = 1, DebateSessionId = 10, OverallScorePro = aiPro, OverallScoreCon = aiCon, CreatedAt = DateTime.UtcNow });
        db.Competitions.Add(new SystemService.DAL.Entities.Competition.Competition
        {
            CompetitionId = 1, Title = "Comp", CompetitionType = "INDIVIDUAL", CreatedBy = Organizer, Status = "Ongoing",
            RegistrationStart = DateTime.UtcNow.AddDays(-2), RegistrationEnd = DateTime.UtcNow.AddDays(-1), StartDate = DateTime.UtcNow
        });
        db.CompetitionRounds.Add(new CompetitionRound { CompetitionRoundId = 1, CompetitionId = 1, RoundNumber = 1, RoundName = "Final", Status = "Active" });
        db.CompetitionMatches.Add(new CompetitionMatch
        {
            CompetitionMatchId = 100, CompetitionId = 1, CompetitionRoundId = 1, DebateSessionId = 10,
            MatchNumber = 1, BracketPosition = 1, Status = "Evaluating", EvaluationStatus = "Completed", AssignedJudgeUserId = Judge
        });
        db.MatchParticipants.AddRange(
            new MatchParticipant { MatchParticipantId = Pro, CompetitionMatchId = 100, UserId = 2, Side = "PRO" },
            new MatchParticipant { MatchParticipantId = Con, CompetitionMatchId = 100, UserId = 3, Side = "CON" });
        await db.SaveChangesAsync();
    }

    private async Task<SystemService.BLL.Common.Responses.ApiResponse<object>> FinalizeAsync(FinalizeMatchRequest request)
    {
        await using var db = Db();
        return await new CompetitionTournamentService(db).FinalizeMatchAsync(1, 100, Judge, request);
    }

    private static FinalizeMatchRequest Override(decimal pro, decimal con) => new(
        legacyScores: new List<ScoreInput> { new(Pro, 1, pro, null), new(Con, 1, con, null) },
        winnerMatchParticipantId: Con, decisionReason: "Judge re-scored");

    [Fact]
    public async Task AMatchAssignedBeforeTheRule_ToAnAccountThatIsNotAJudgeAccount_CannotBeScored()
    {
        await SeedAsync(8.5m, 7.0m);
        await using (var db = Db())
        {
            db.Users.Single(u => u.UserId == Judge).OrganizerVerificationStatus = "Verified"; // an organizer, assigned earlier
            await db.SaveChangesAsync();
        }
        Assert.Equal(CompetitionErrorCodes.Forbidden, (await FinalizeAsync(new FinalizeMatchRequest(decisionType: "ACCEPT"))).Errors);
        await using (var db = Db())
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await new CompetitionTournamentService(db).GetReviewAsync(1, 100, Judge)).Errors);
        await AssertStillOpenAsync();
    }

    private async Task AssertStillOpenAsync()
    {
        await using var db = Db();
        var match = await db.CompetitionMatches.SingleAsync(m => m.CompetitionMatchId == 100);
        Assert.Equal("Evaluating", match.Status);
        Assert.Null(match.WinnerUserId);
        Assert.False(await db.JudgeScores.AnyAsync(s => s.ScoreSource == "JUDGE"));
        Assert.All(await db.MatchParticipants.ToListAsync(), p => Assert.Null(p.FinalScore));
    }

    [Theory]
    [InlineData(7.5, 7.0)]  // exactly the margin
    [InlineData(7.0, 7.3)]
    [InlineData(6.0, 6.0)]  // equal
    public async Task Accept_WithAiTotalsWithinHalfAPoint_IsRefused_TheJudgeMustReScore(double pro, double con)
    {
        await SeedAsync((decimal)pro, (decimal)con);
        var result = await FinalizeAsync(new FinalizeMatchRequest(decisionType: "ACCEPT"));

        Assert.False(result.Success);
        Assert.Equal(CompetitionErrorCodes.ScoresTooClose, result.Errors);
        Assert.Contains("tie", result.Message);  // Tests/api FIN-11 looks for it
        Assert.Contains("OVERRIDE", result.Message);
        await AssertStillOpenAsync();
    }

    [Fact]
    public async Task Accept_WithAiTotalsMoreThanHalfAPointApart_DecidesTheMatch()
    {
        await SeedAsync(7.51m, 7.0m);
        var result = await FinalizeAsync(new FinalizeMatchRequest(decisionType: "ACCEPT"));

        Assert.True(result.Success, result.Message);
        await using var db = Db();
        Assert.Equal(2, (await db.CompetitionMatches.SingleAsync()).WinnerUserId);
    }

    [Fact]
    public async Task Override_WithinHalfAPoint_IsRefusedAndSavesNothing_ThenARescoreWithALargerGapDecides()
    {
        await SeedAsync(7.5m, 7.0m);

        var close = await FinalizeAsync(Override(3.0m, 3.5m));
        Assert.Equal(CompetitionErrorCodes.ScoresTooClose, close.Errors);
        await AssertStillOpenAsync();

        var rescored = await FinalizeAsync(Override(3.0m, 3.51m));
        Assert.True(rescored.Success, rescored.Message);
        await using var db = Db();
        var match = await db.CompetitionMatches.SingleAsync();
        Assert.Equal(("Completed", 3), (match.Status, match.WinnerUserId));
        Assert.Equal(2, await db.JudgeScores.CountAsync(s => s.ScoreSource == "JUDGE"));
    }

    [Theory]
    [InlineData(7.5, 7.0, true)]
    [InlineData(7.51, 7.0, false)]
    public async Task Review_TellsTheJudgeBeforehandWhetherAcceptIsTooClose(double pro, double con, bool tooClose)
    {
        await SeedAsync((decimal)pro, (decimal)con);
        await using var db = Db();
        var review = (await new CompetitionTournamentService(db).GetReviewAsync(1, 100, Judge)).Data!;
        Assert.Equal(((decimal)pro, (decimal)con, tooClose, 0.5m),
            (review.AcceptScorePro, review.AcceptScoreCon, review.AcceptTooClose, review.CloseScoreMargin));
    }

    [Fact]
    public async Task Review_AcceptTotalsUseTheAiRubricWithWeights_LikeFinalize()
    {
        await SeedAsync(9.0m, 2.0m);  // overall scores far apart, but ACCEPT decides on the rubric when it exists
        await using (var db = Db())
        {
            db.DebateCriteria.Add(new DebateCriteria { CriteriaId = 2, CriterionCode = "EVIDENCE", CriteriaName = "Evidence", Weight = 0.5m, MaxScore = 5, IsActive = true });
            db.JudgeScores.AddRange(
                new JudgeScore { CompetitionMatchId = 100, MatchParticipantId = Pro, CriteriaId = 1, Score = 4, ScoreSource = "AI" },
                new JudgeScore { CompetitionMatchId = 100, MatchParticipantId = Pro, CriteriaId = 2, Score = 2, ScoreSource = "AI" },
                new JudgeScore { CompetitionMatchId = 100, MatchParticipantId = Con, CriteriaId = 1, Score = 3, ScoreSource = "AI" },
                new JudgeScore { CompetitionMatchId = 100, MatchParticipantId = Con, CriteriaId = 2, Score = 3, ScoreSource = "AI" });
            await db.SaveChangesAsync();
        }
        await using (var db = Db())
        {
            var review = (await new CompetitionTournamentService(db).GetReviewAsync(1, 100, Judge)).Data!;
            Assert.Equal((5.0m, 4.5m, true), (review.AcceptScorePro, review.AcceptScoreCon, review.AcceptTooClose));
        }
        Assert.Equal(CompetitionErrorCodes.ScoresTooClose, (await FinalizeAsync(new FinalizeMatchRequest(decisionType: "ACCEPT"))).Errors);
    }

    [Fact]
    public void Margin_IsHalfAPoint() => Assert.Equal(0.5m, CompetitionStaff.CloseScoreMargin);
}
