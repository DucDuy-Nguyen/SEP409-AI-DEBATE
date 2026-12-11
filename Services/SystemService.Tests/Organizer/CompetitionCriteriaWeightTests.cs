using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.DTOs.Competition.Management;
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

/// <summary>The organizer sets how much (percent) each criterion counts in the competition's match totals.</summary>
public class CompetitionCriteriaWeightTests
{
    private const int Owner = 1, Other = 4, Judge = 5, Pro = 1, Con = 2, Logic = 1, Evidence = 2;
    private readonly string _dbName = $"CriteriaWeights_{Guid.NewGuid():N}";

    private SystemDbContext Db() => new(new DbContextOptionsBuilder<SystemDbContext>()
        .UseInMemoryDatabase(_dbName)
        .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
        .Options);

    /// <summary>Two active criteria of weight 1 (defaults 50% / 50%), one inactive; a match ready to finalize.</summary>
    private async Task SeedAsync(string status = "OpenRegistration", bool blocked = false)
    {
        await using var db = Db();
        db.Users.AddRange(
            new User { UserId = 1, Email = "org@test.local", FullName = "Org", PasswordHash = "x" },
            new User { UserId = 2, Email = "p1@test.local", FullName = "P1", PasswordHash = "x" },
            new User { UserId = 3, Email = "p2@test.local", FullName = "P2", PasswordHash = "x" },
            new User { UserId = 4, Email = "other@test.local", FullName = "Other", PasswordHash = "x" },
            new User { UserId = Judge, Email = "judge@test.local", FullName = "Judge", PasswordHash = "x", OrganizerVerificationStatus = "JudgeOnly" });
        db.DebateCriteria.AddRange(
            new DebateCriteria { CriteriaId = Logic, CriterionCode = "LOGIC", CriteriaName = "Logic", Weight = 1.0m, MaxScore = 5, IsActive = true },
            new DebateCriteria { CriteriaId = Evidence, CriterionCode = "EVIDENCE", CriteriaName = "Evidence", Weight = 1.0m, MaxScore = 5, IsActive = true },
            new DebateCriteria { CriteriaId = 3, CriterionCode = "OLD", CriteriaName = "Old", Weight = 1.0m, MaxScore = 5, IsActive = false });
        db.Topics.Add(new Topic { TopicId = 1, Title = "AI", Category = "Tech", Difficulty = "Medium" });
        db.DebateFormats.Add(new DebateFormat { FormatId = 2, FormatName = "1v1", MaxParticipants = 2, TotalRounds = 1 });
        db.DebateSessions.Add(new DebateSession { DebateSessionId = 10, TopicId = 1, FormatId = 2, CreatedBy = 2, Status = SessionStatus.Completed });
        db.AIJudgements.Add(new AIJudgement { JudgementId = 1, DebateSessionId = 10, OverallScorePro = 6m, OverallScoreCon = 6m, CreatedAt = DateTime.UtcNow });
        db.Competitions.Add(new SystemService.DAL.Entities.Competition.Competition
        {
            CompetitionId = 1, Title = "Comp", CompetitionType = "INDIVIDUAL", CreatedBy = Owner, Status = status, IsBlocked = blocked,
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

    private async Task<T> With<T>(Func<CompetitionCriteriaWeightService, Task<T>> call)
    {
        await using var db = Db();
        return await call(new CompetitionCriteriaWeightService(db));
    }

    private static UpdateCompetitionCriteriaWeightsRequest Percents(params (int id, decimal percent)[] items) => new()
    {
        Criteria = items.Select(i => new CriterionWeightInput { CriteriaId = i.id, WeightPercent = i.percent }).ToList()
    };

    private async Task SetStatusAsync(string status)
    {
        await using var db = Db();
        (await db.Competitions.SingleAsync()).Status = status;
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Defaults_AreTheSystemWeightsAsPercents_OfTheActiveCriteria()
    {
        await SeedAsync();
        var r = (await With(s => s.GetAsync(1, null, false))).Data!;
        Assert.False(r.IsCustom);
        Assert.False(r.CanEdit);
        Assert.Equal(new[] { (Logic, 50m), (Evidence, 50m) }, r.Criteria.Select(c => (c.CriteriaId, c.WeightPercent)));
    }

    [Fact]
    public async Task Owner_SetsPercents_EveryoneSeesThem_AndResetGoesBackToDefaults()
    {
        await SeedAsync();
        var updated = await With(s => s.UpdateAsync(Owner, 1, Percents((Logic, 70m), (Evidence, 30m))));
        Assert.True(updated.Success, updated.Message);
        Assert.True(updated.Data!.IsCustom && updated.Data.CanEdit);

        var seen = (await With(s => s.GetAsync(1, null, false))).Data!;
        Assert.Equal(new[] { 70m, 30m }, seen.Criteria.Select(c => c.WeightPercent));

        Assert.True((await With(s => s.UpdateAsync(Owner, 1, Percents((Logic, 40.5m), (Evidence, 59.5m))))).Success);
        await using (var db = Db())
            Assert.Equal(2, await db.CompetitionCriteriaWeights.CountAsync());

        var reset = await With(s => s.ResetAsync(Owner, 1));
        Assert.True(reset.Success);
        Assert.False(reset.Data!.IsCustom);
        await using (var db = Db())
        {
            Assert.False(await db.CompetitionCriteriaWeights.AnyAsync());
            Assert.All(await db.DebateCriteria.ToListAsync(), c => Assert.Equal(1.0m, c.Weight));  // shared table untouched
        }
    }

    public static IEnumerable<object[]> InvalidRequests() => new[]
    {
        new object[] { Percents((Logic, 60m), (Evidence, 30m)) },             // sum 90
        new object[] { Percents((Logic, 100m)) },                            // a criterion missing
        new object[] { Percents((Logic, 50m), (Evidence, 30m), (3, 20m)) },   // inactive criterion
        new object[] { Percents((Logic, 50m), (Logic, 50m)) },               // duplicate
        new object[] { Percents((Logic, 120m), (Evidence, -20m)) },          // out of range
        new object[] { Percents((Logic, 33.333m), (Evidence, 66.667m)) },    // more than 2 decimals
    };

    [Theory]
    [MemberData(nameof(InvalidRequests))]
    public async Task Invalid_Percents_AreRefused(UpdateCompetitionCriteriaWeightsRequest request)
    {
        await SeedAsync();
        var r = await With(s => s.UpdateAsync(Owner, 1, request));
        Assert.Equal(CompetitionErrorCodes.BadRequest, r.Errors);
        await using var db = Db();
        Assert.False(await db.CompetitionCriteriaWeights.AnyAsync());
    }

    [Fact]
    public async Task ANullItem_IsABadRequest_NotACrash()
    {
        await SeedAsync();
        var request = new UpdateCompetitionCriteriaWeightsRequest { Criteria = new List<CriterionWeightInput> { null!, new() { CriteriaId = Logic, WeightPercent = 100m } } };
        Assert.Equal(CompetitionErrorCodes.BadRequest, (await With(s => s.UpdateAsync(Owner, 1, request))).Errors);
    }

    [Theory]
    [InlineData("Ongoing")]
    [InlineData("Completed")]
    [InlineData("Cancelled")]
    public async Task Weights_AreLocked_OnceTheCompetitionStarted(string status)
    {
        await SeedAsync(status);
        Assert.Equal(CompetitionErrorCodes.Conflict, (await With(s => s.UpdateAsync(Owner, 1, Percents((Logic, 70m), (Evidence, 30m))))).Errors);
        Assert.Equal(CompetitionErrorCodes.Conflict, (await With(s => s.ResetAsync(Owner, 1))).Errors);
        Assert.False((await With(s => s.GetAsync(1, Owner, false))).Data!.CanEdit);
    }

    [Fact]
    public async Task OnlyTheOwner_MayChange_AndNotWhileBlocked()
    {
        await SeedAsync();
        Assert.Equal(CompetitionErrorCodes.Forbidden, (await With(s => s.UpdateAsync(Other, 1, Percents((Logic, 70m), (Evidence, 30m))))).Errors);
        Assert.Equal(CompetitionErrorCodes.Forbidden, (await With(s => s.ResetAsync(Other, 1))).Errors);

        await using (var db = Db())
        {
            (await db.Competitions.SingleAsync()).IsBlocked = true;
            await db.SaveChangesAsync();
        }
        Assert.Equal(CompetitionErrorCodes.Conflict, (await With(s => s.UpdateAsync(Owner, 1, Percents((Logic, 70m), (Evidence, 30m))))).Errors);
        Assert.Equal(CompetitionErrorCodes.NotFound, (await With(s => s.GetAsync(1, Other, false))).Errors);
        Assert.True((await With(s => s.GetAsync(1, Other, true))).Success);  // admin
    }

    [Fact]
    public async Task ADraft_IsHiddenFromOthers()
    {
        await SeedAsync("Draft");
        Assert.Equal(CompetitionErrorCodes.NotFound, (await With(s => s.GetAsync(1, null, false))).Errors);
        Assert.True((await With(s => s.GetAsync(1, Owner, false))).Data!.CanEdit);
    }

    [Fact]
    public async Task Finalize_Review_AndResult_UseTheCompetitionsPercents()
    {
        await SeedAsync();
        // Equal weights: PRO 5+1 = CON 1+5 → too close. 80/20 → weights 1.6/0.4: PRO 8.4, CON 3.6
        Assert.True((await With(s => s.UpdateAsync(Owner, 1, Percents((Logic, 80m), (Evidence, 20m))))).Success);
        await SetStatusAsync("Ongoing");
        await using (var db = Db())
        {
            db.JudgeScores.AddRange(
                new JudgeScore { CompetitionMatchId = 100, MatchParticipantId = Pro, CriteriaId = Logic, Score = 5, ScoreSource = "AI" },
                new JudgeScore { CompetitionMatchId = 100, MatchParticipantId = Pro, CriteriaId = Evidence, Score = 1, ScoreSource = "AI" },
                new JudgeScore { CompetitionMatchId = 100, MatchParticipantId = Con, CriteriaId = Logic, Score = 1, ScoreSource = "AI" },
                new JudgeScore { CompetitionMatchId = 100, MatchParticipantId = Con, CriteriaId = Evidence, Score = 5, ScoreSource = "AI" });
            await db.SaveChangesAsync();
        }

        await using (var db = Db())
        {
            var review = (await new CompetitionTournamentService(db).GetReviewAsync(1, 100, Judge)).Data!;
            Assert.Equal((8.4m, 3.6m, false), (review.AcceptScorePro, review.AcceptScoreCon, review.AcceptTooClose));
            Assert.Equal(new[] { 1.6m, 0.4m }, review.Criteria.Select(c => c.Weight));
        }

        await using (var db = Db())
        {
            var finalized = await new CompetitionTournamentService(db).FinalizeMatchAsync(1, 100, Judge, new FinalizeMatchRequest(decisionType: "ACCEPT"));
            Assert.True(finalized.Success, finalized.Message);
        }

        await using (var db = Db())
        {
            var match = await db.CompetitionMatches.SingleAsync();
            Assert.Equal(("Completed", 2), (match.Status, match.WinnerUserId));
            var final = await db.MatchParticipants.OrderBy(p => p.MatchParticipantId).Select(p => p.FinalScore).ToListAsync();
            Assert.Equal(new decimal?[] { 8.4m, 3.6m }, final);
            Assert.All(await db.DebateCriteria.ToListAsync(), c => Assert.Equal(1.0m, c.Weight));  // never written back
        }

        await using (var db = Db())
        {
            var result = await new CompetitionTournamentService(db).GetMatchResultAsync(1, 100, Owner);
            Assert.True(result.Success, result.Message);
            var json = System.Text.Json.JsonSerializer.Serialize(result.Data);
            Assert.Contains("1.6", json);
            Assert.Contains("8.4", json);
        }
    }

    [Fact]
    public async Task WithoutCustomPercents_ScoringStaysAsBefore()
    {
        await SeedAsync("Ongoing");
        await using var db = Db();
        var criteria = await CompetitionScoringWeights.CriteriaForAsync(db, 1, activeOnly: true, default);
        Assert.Equal(new[] { 1.0m, 1.0m }, criteria.Select(c => c.Weight));
        Assert.Equal(1m, CompetitionScoringWeights.ToWeight(50m, 2));
    }
}
