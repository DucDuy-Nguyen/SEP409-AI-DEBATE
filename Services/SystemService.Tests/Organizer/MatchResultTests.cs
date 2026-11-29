using System.Text.Json;
using SystemService.BLL.DTOs.AI;
using SystemService.BLL.DTOs.Competition.Participation;
using SystemService.BLL.DTOs.Competition.Tournament;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.Tests.Debate;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer
{
    /// <summary>GET api/competitions/{id}/matches/{matchId}/result: the official result with scores per criterion and round, and the AI analysis.</summary>
    public class MatchResultTests : IDisposable
    {
        private const int Judge = 50;
        private const int Stranger = 60;
        private readonly DebateTestHarness _harness = new();
        private int _competitionId;
        private int _matchId;
        private long _pro;
        private long _con;
        private int _opening;
        private int _closing;
        private int _logic;
        private int _evidence;

        public MatchResultTests() => Seed();

        public void Dispose() => _harness.Dispose();

        [Theory]
        [InlineData("Ready")]
        [InlineData("Evaluating")]
        public async Task NotPublished_BeforeTheJudgeConfirms(string status)
        {
            SetMatch(m => m.Status = status);
            var result = await GetAsync(UserA);
            Assert.False(result.Success);
            Assert.Equal(CompetitionErrorCodes.Conflict, result.Errors);
        }

        [Fact]
        public async Task Accept_ShowsTheAiRubric_ByRoundAndCriterion_WithTheAnalysis()
        {
            AddScores("AI");
            var result = (await GetAsync(UserA)).Data!;

            Assert.Equal(("AI", "PRO", "ACCEPT", "Motion X"), (result.ScoreSource, result.WinnerSide, result.DecisionType, result.Topic!.Title));
            Assert.Equal(new[] { "LOGIC", "EVIDENCE" }, result.Criteria.Select(c => c.CriterionCode));
            Assert.Equal("PRO thắng", result.AiSummary);

            var pro = result.Pro!;
            Assert.True(pro.IsMe);
            Assert.False(result.Con!.IsMe);
            Assert.Equal(("Learner A", 16m, true), (pro.DisplayName, pro.FinalScore, pro.IsWinner));
            Assert.Equal(new[] { "opening", "closing" }, pro.Rounds.Select(r => r.Stage));
            var opening = pro.Rounds[0];
            // LOGIC 4 x weight 1 + EVIDENCE 3 x weight 2
            Assert.Equal((1, 10m), (opening.RoundNumber, opening.WeightedScore));
            Assert.Equal(("LOGIC", 4m, "logic ok"), (opening.Criteria[0].CriterionCode, opening.Criteria[0].Score, opening.Criteria[0].Feedback));
            Assert.Equal((7.5m, "rõ ràng"), (opening.AiRoundScore, opening.Strengths.Single()));
            Assert.Equal("thiếu số liệu", opening.Weaknesses.Single());
            var logic = pro.CriteriaTotals.Single(c => c.CriterionCode == "LOGIC");
            Assert.Equal((8m, 10m, 8m), (logic.Score, logic.MaxScore, logic.WeightedScore));
            Assert.Equal(new[] { "lập luận chặt" }, pro.AiAnalysis!.Strengths);
            Assert.Equal(7.8m, pro.AiAnalysis.OverallScore);
            Assert.Null(result.Con.AiAnalysis); // the AI said nothing about CON
        }

        [Fact]
        public async Task Override_TheJudgesScoresAreOfficial_TheAiAnalysisStays()
        {
            AddScores("AI", bonus: 0);
            AddScores("JUDGE", bonus: 1);
            SetMatch(m => { m.DecisionType = "OVERRIDE"; m.DecisionReason = "Phản biện tốt hơn"; });

            var result = (await GetAsync(UserB)).Data!;
            Assert.Equal(("JUDGE", "Phản biện tốt hơn"), (result.ScoreSource, result.DecisionReason));
            Assert.Equal(5m, result.Pro!.Rounds[0].Criteria[0].Score); // judge's 4 + 1, not the AI's 4
            Assert.Equal("thiếu số liệu", result.Pro.Rounds[0].Weaknesses.Single());
            Assert.True(result.Con!.IsMe);
            Assert.Null(result.AiSummary); // the AI's verdict is not the official one
        }

        [Fact]
        public async Task Forfeit_HasNoScores()
        {
            AddScores("AI");
            SetMatch(m => m.DecisionType = "FORFEIT");
            var result = (await GetAsync(Outsider)).Data!;
            Assert.Equal("NONE", result.ScoreSource);
            Assert.Empty(result.Criteria);
            Assert.Empty(result.Pro!.Rounds);
            Assert.Null(result.Pro.AiAnalysis);
            Assert.Null(result.AiSummary);
        }

        [Fact]
        public async Task PrivateCompetition_OnlyPlayersAndStaff()
        {
            AddScores("AI");
            using (var context = _harness.CreateContext())
            {
                context.Competitions.Single(c => c.CompetitionId == _competitionId).IsPublic = false;
                context.CompetitionJudges.Add(new CompetitionJudge { CompetitionId = _competitionId, UserId = Judge });
                context.SaveChanges();
            }

            Assert.Equal(CompetitionErrorCodes.Forbidden, (await GetAsync(Stranger)).Errors);
            Assert.True((await GetAsync(Outsider)).Success); // the organiser
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await GetAsync(null)).Errors);
            Assert.True((await GetAsync(UserA)).Success);
            var asJudge = await GetAsync(Judge);
            Assert.True(asJudge.Success);
            Assert.False(asJudge.Data!.Pro!.IsMe);
        }

        [Fact]
        public async Task MyCompetitions_FlagsTheMatchesWithAResult()
        {
            using (var context = _harness.CreateContext())
            {
                context.CompetitionRegistrations.Add(new CompetitionRegistration { CompetitionId = _competitionId, UserId = UserA, Status = "Approved" });
                context.SaveChanges();
            }
            using var ctx = _harness.CreateContext();
            var mine = (await new CompetitionParticipationService(ctx).GetMyCompetitionsAsync(UserA, new MyCompetitionsQuery())).Data!;
            Assert.True(mine.Single().Matches.Single().HasResult);

            SetMatch(m => m.Status = "Evaluating");
            using var ctx2 = _harness.CreateContext();
            mine = (await new CompetitionParticipationService(ctx2).GetMyCompetitionsAsync(UserA, new MyCompetitionsQuery())).Data!;
            Assert.False(mine.Single().Matches.Single().HasResult);
        }

        private async Task<SystemService.BLL.Common.Responses.ApiResponse<MatchResultResponse>> GetAsync(int? actorId)
        {
            using var context = _harness.CreateContext();
            return await new CompetitionTournamentService(context).GetMatchResultAsync(_competitionId, _matchId, actorId);
        }

        private void SetMatch(Action<CompetitionMatch> change)
        {
            using var context = _harness.CreateContext();
            change(context.CompetitionMatches.Single(m => m.CompetitionMatchId == _matchId));
            context.SaveChanges();
        }

        /// <summary>Opening and closing, both sides: LOGIC 4 (+bonus for PRO), EVIDENCE 3 for PRO; 2 and 2 for CON.</summary>
        private void AddScores(string source, int bonus = 0)
        {
            using var context = _harness.CreateContext();
            foreach (var round in new[] { _opening, _closing })
            {
                context.JudgeScores.AddRange(
                    Score(source, _pro, _logic, round, 4 + bonus, "logic ok"),
                    Score(source, _pro, _evidence, round, 3, null),
                    Score(source, _con, _logic, round, 2, null),
                    Score(source, _con, _evidence, round, 2, null));
            }
            context.SaveChanges();
        }

        private JudgeScore Score(string source, long participant, int criterion, int round, decimal score, string? feedback) => new()
        {
            CompetitionMatchId = _matchId, MatchParticipantId = participant, CriteriaId = criterion, DebateRoundId = round,
            ScoreSource = source, JudgeUserId = source == "JUDGE" ? Judge : null, Score = score, Feedback = feedback,
        };

        private void Seed()
        {
            using var context = _harness.CreateContext();
            var now = DateTime.UtcNow;
            context.Users.Add(new SystemService.DAL.Entities.Identity.User { UserId = Judge, FullName = "Judge", Email = "j@test.local" });
            var topic = new Topic { Title = "Motion X" };
            context.Topics.Add(topic);
            var logic = new DebateCriteria { CriterionCode = "LOGIC", CriteriaName = "Logic", Weight = 1m };
            var evidence = new DebateCriteria { CriterionCode = "EVIDENCE", CriteriaName = "Evidence", Weight = 2m };
            context.DebateCriteria.AddRange(logic, evidence);
            context.SaveChanges();

            var session = new DebateSession { TopicId = topic.TopicId, FormatId = 2, CreatedBy = Outsider, Status = SessionStatus.Completed };
            var opening = new DebateRound { RoundNumber = 1, RoundType = RoundType.OPENING };
            var closing = new DebateRound { RoundNumber = 3, RoundType = RoundType.CLOSING };
            session.DebateRounds.Add(opening);
            session.DebateRounds.Add(closing);
            context.DebateSessions.Add(session);

            var competition = new CompetitionEntity
            {
                Title = "Cup", CreatedBy = Outsider, CompetitionType = "INDIVIDUAL", Status = "Ongoing", IsPublic = true,
                RegistrationStart = now.AddDays(-3), RegistrationEnd = now.AddDays(-2), StartDate = now.AddDays(-1),
            };
            context.Competitions.Add(competition);
            context.SaveChanges();
            var compRound = new CompetitionRound { CompetitionId = competition.CompetitionId, RoundNumber = 1, RoundName = "Chung kết" };
            context.CompetitionRounds.Add(compRound);
            context.SaveChanges();

            var match = new CompetitionMatch
            {
                CompetitionId = competition.CompetitionId, CompetitionRoundId = compRound.CompetitionRoundId, MatchNumber = 1,
                Status = "Completed", DecisionType = "ACCEPT", DebateSessionId = session.DebateSessionId, WinnerUserId = UserA,
                EvaluationStatus = "Completed", CompletedAt = now,
            };
            var pro = new MatchParticipant { UserId = UserA, Side = "PRO", FinalScore = 16m, IsWinner = true };
            var con = new MatchParticipant { UserId = UserB, Side = "CON", FinalScore = 12m };
            match.Participants.Add(pro);
            match.Participants.Add(con);
            context.CompetitionMatches.Add(match);

            var raw = JsonSerializer.Serialize(new
            {
                ProSession = new EvaluateSessionResponse(7.8m, new Dictionary<string, decimal> { ["opening"] = 7.5m }, "tiến bộ",
                    new List<string> { "lập luận chặt" }, new List<string> { "ít ví dụ" }, new List<string> { "thêm số liệu" }),
                ConSession = (EvaluateSessionResponse?)null,
                ProRounds = new List<EvaluateRoundResponse>
                {
                    new("opening", 7.5m, new List<CriterionScoreDto>(), "nhất quán",
                        new List<string> { "rõ ràng" }, new List<string> { "thiếu số liệu" }, new List<string> { "dẫn nguồn" }),
                },
                ConRounds = new List<EvaluateRoundResponse>(),
            });
            context.AIJudgements.Add(new AIJudgement { DebateSessionId = session.DebateSessionId, SuggestedWinnerSide = "PRO", Summary = "PRO thắng", RawResponseJson = raw });
            context.SaveChanges();

            (_competitionId, _matchId, _pro, _con) = (competition.CompetitionId, match.CompetitionMatchId, pro.MatchParticipantId, con.MatchParticipantId);
            (_opening, _closing, _logic, _evidence) = (opening.RoundId, closing.RoundId, logic.CriteriaId, evidence.CriteriaId);
        }
    }
}
