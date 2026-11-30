using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate.Enums;
using static SystemService.Tests.Debate.DebateTestHarness;
using FakeEvaluatorClient = SystemService.Tests.Debate.DebateAiEvaluatorIntegrationTests.FakeEvaluatorClient;

namespace SystemService.Tests.Debate
{
    /// <summary>
    /// WF-03: the last turn of a competition debate completes the session, moves the linked match to "Evaluating" and
    /// auto-evaluates it; a GET /evaluation arriving meanwhile shares that evaluation (one AIJudgement).
    /// </summary>
    public class CompetitionDebateIntegrationTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();

        public void Dispose() => _harness.Dispose();

        [Fact]
        public async Task LastTurn_MovesMatchToEvaluating_AndAutoEvaluatesOnce_EvenWithAConcurrentGet()
        {
            int sessionId = await _harness.StartP2pSessionAsync(DebateSide.PRO); // UserA PRO, UserB CON
            int matchId = SeedOngoingMatch(sessionId);

            // Backend turn order: PRO, CON, PRO, CON, CON, PRO
            foreach (var user in new[] { UserA, UserB, UserA, UserB, UserB })
            {
                ApiResponseAssert.Succeeds(await _harness.UserSubmitsAsync(user, sessionId));
            }
            Assert.Equal("Ongoing", MatchStatus(matchId));

            var client = new FakeEvaluatorClient(_ => 2000);
            _harness.AiEvaluator = client;

            var submitted = ApiResponseAssert.Succeeds(await _harness.UserSubmitsAsync(UserA, sessionId));
            // The auto-evaluation runs in the background: the other debater opens the result while it is running
            Assert.True(_harness.Coordinator.IsRunning(sessionId));
            // The organizer opens the result (twice, like two screens) while it is running; players only get a thank-you
            var seenByB = ApiResponseAssert.Succeeds(await _harness.NewService().GetSessionEvaluationAsync(Outsider, sessionId));
            var seenByA = ApiResponseAssert.Succeeds(await _harness.NewService().GetSessionEvaluationAsync(Outsider, sessionId));

            Assert.Equal(SessionStatus.Completed, submitted.Status);
            Assert.Equal("Evaluating", MatchStatus(matchId));
            Assert.Equal(6, client.RoundRequests.Count);
            Assert.Equal(2, client.SessionRequests.Count);
            Assert.Equal(1, JudgementCount(sessionId));
            Assert.Equal(seenByA.JudgementId, seenByB.JudgementId);
            Assert.Equal(seenByA.OverallScorePro, seenByB.OverallScorePro);
            Assert.Equal(seenByA.OverallScoreCon, seenByB.OverallScoreCon);
        }

        [Fact]
        public async Task FailedAutoEvaluation_StillCompletesTheSession_AndTheMatchWaitsInEvaluating()
        {
            int sessionId = await _harness.StartP2pSessionAsync(DebateSide.PRO);
            int matchId = SeedOngoingMatch(sessionId);
            foreach (var user in new[] { UserA, UserB, UserA, UserB, UserB })
            {
                ApiResponseAssert.Succeeds(await _harness.UserSubmitsAsync(user, sessionId));
            }
            _harness.AiEvaluator = new FakeEvaluatorClient { FailStage = "opening" };

            var submitted = ApiResponseAssert.Succeeds(await _harness.UserSubmitsAsync(UserA, sessionId));
            await WaitUntilAsync(() => !_harness.Coordinator.IsRunning(sessionId)); // the background evaluation failed

            Assert.Equal(SessionStatus.Completed, submitted.Status);
            Assert.Equal("Evaluating", MatchStatus(matchId));
            Assert.Equal(0, JudgementCount(sessionId));

            // Evaluation on demand afterwards works and creates the judgement the official review needs
            _harness.AiEvaluator = new FakeEvaluatorClient();
            ApiResponseAssert.Succeeds(await _harness.NewService().GetSessionEvaluationAsync(Outsider, sessionId));
            Assert.Equal(1, JudgementCount(sessionId));
            Assert.Equal("Evaluating", MatchStatus(matchId));
        }

        [Fact]
        public async Task LastTurn_ReturnsBeforeTheEvaluationIsDone()
        {
            int sessionId = await _harness.StartP2pSessionAsync(DebateSide.PRO);
            int matchId = SeedOngoingMatch(sessionId);
            foreach (var user in new[] { UserA, UserB, UserA, UserB, UserB })
            {
                ApiResponseAssert.Succeeds(await _harness.UserSubmitsAsync(user, sessionId));
            }
            var client = new FakeEvaluatorClient(_ => 2000); // each evaluator call takes > 2 s
            _harness.AiEvaluator = client;

            var stopwatch = System.Diagnostics.Stopwatch.StartNew();
            var submitted = ApiResponseAssert.Succeeds(await _harness.UserSubmitsAsync(UserA, sessionId));
            var submitTook = stopwatch.Elapsed;

            Assert.Equal(SessionStatus.Completed, submitted.Status);
            Assert.True(submitTook < TimeSpan.FromSeconds(1.5), $"The last turn waited {submitTook.TotalSeconds:F1} s for the evaluation");
            Assert.True(_harness.Coordinator.IsRunning(sessionId));
            Assert.Equal(0, JudgementCount(sessionId));
            Assert.Equal("Evaluating", MatchStatus(matchId)); // WF-03 transition is done before the response

            // GET /evaluation waits for that same evaluation: no second one
            ApiResponseAssert.Succeeds(await _harness.NewService().GetSessionEvaluationAsync(Outsider, sessionId));
            Assert.Equal(1, JudgementCount(sessionId));
            Assert.Equal(6, client.RoundRequests.Count);
        }

        [Fact]
        public async Task AiPractice_LastAiTurn_AlsoStartsTheEvaluationInTheBackground()
        {
            int sessionId = await _harness.StartAiSessionAsync(DebateSide.CON); // the AI (PRO) speaks last
            ApiResponseAssert.Succeeds(await _harness.AiSubmitsAsync(sessionId, 0));
            ApiResponseAssert.Succeeds(await _harness.UserSubmitsAsync(UserA, sessionId));
            ApiResponseAssert.Succeeds(await _harness.AiSubmitsAsync(sessionId, 2));
            ApiResponseAssert.Succeeds(await _harness.UserSubmitsAsync(UserA, sessionId));
            ApiResponseAssert.Succeeds(await _harness.UserSubmitsAsync(UserA, sessionId));
            _harness.AiEvaluator = new FakeEvaluatorClient(_ => 2000); // still running when the response is back

            var final = ApiResponseAssert.Succeeds(await _harness.AiSubmitsAsync(sessionId, 5));

            Assert.Equal(SessionStatus.Completed, final.Session.Status);
            Assert.True(_harness.Coordinator.IsRunning(sessionId));
            ApiResponseAssert.Succeeds(await _harness.NewService().GetSessionEvaluationAsync(UserA, sessionId));
            Assert.Equal(1, JudgementCount(sessionId));
        }

        [Fact]
        public async Task LeavingOngoingCompetitionSession_Forfeits_TheDebateIsNotReplayed()
        {
            int sessionId = await _harness.StartP2pSessionAsync(DebateSide.PRO);
            int matchId = SeedOngoingMatch(sessionId);

            var left = ApiResponseAssert.Succeeds(await _harness.NewService().LeaveSessionAsync(UserA, sessionId));

            Assert.Equal(SessionStatus.Cancelled, left.Status);
            using var context = _harness.CreateContext();
            var match = context.CompetitionMatches.Single(m => m.CompetitionMatchId == matchId);
            var leaver = context.MatchParticipants.Single(p => p.CompetitionMatchId == matchId && p.UserId == UserA);
            Assert.Equal(("Completed", "FORFEIT", (int?)sessionId), (match.Status, match.DecisionType, match.DebateSessionId));
            Assert.False(leaver.IsWinner);
            Assert.NotEqual(UserA, match.WinnerUserId);
        }

        [Fact]
        public async Task GenerateBracket_FiveEntrants_MarksDoubleByeNextMatchReady()
        {
            using var context = _harness.CreateContext();
            var competition = new Competition
            {
                Title = "Giải 5 người",
                CreatedBy = Outsider,
                CompetitionType = "INDIVIDUAL",
                Status = "RegistrationClosed",
                RegistrationStart = DateTime.UtcNow.AddDays(-3),
                RegistrationEnd = DateTime.UtcNow.AddDays(-1),
                StartDate = DateTime.UtcNow.AddHours(1),
            };
            context.Competitions.Add(competition);
            var entrantIds = new List<int> { UserA, UserB };
            for (int i = 0; i < 3; i++)
            {
                var u = new SystemService.DAL.Entities.Identity.User
                {
                    Email = $"entrant_{i}@test.local",
                    PasswordHash = "x",
                    FullName = $"Entrant {i}",
                    IsActive = true
                };
                context.Users.Add(u);
                context.SaveChanges();
                entrantIds.Add(u.UserId);
            }
            foreach (var uid in entrantIds)
            {
                context.CompetitionRegistrations.Add(new CompetitionRegistration
                {
                    Competition = competition,
                    UserId = uid,
                    Status = "Approved"
                });
            }
            context.SaveChanges();

            var tournamentService = new SystemService.BLL.Services.Competition.Implementations.CompetitionTournamentService(context);
            var bracket = ApiResponseAssert.Succeeds(await tournamentService.GenerateBracketAsync(competition.CompetitionId, Outsider));

            var round1 = bracket.Rounds.Single(r => r.RoundNumber == 1);
            var round2 = bracket.Rounds.Single(r => r.RoundNumber == 2);
            Assert.Equal(3, round1.Matches.Count(m => m.Status == "Bye"));
            var doubleByeTarget = round2.Matches.Single(m => m.BracketPosition == 2);
            Assert.NotNull(doubleByeTarget.ProUserId);
            Assert.NotNull(doubleByeTarget.ConUserId);
            Assert.Equal("Ready", doubleByeTarget.Status);
        }

        [Fact]
        public async Task CompetitionPlayers_GetAThankYou_NotTheEvaluation_PracticeRoomsAreUnchanged()
        {
            int sessionId = await _harness.StartP2pSessionAsync(DebateSide.PRO);
            SeedOngoingMatch(sessionId);
            foreach (var user in new[] { UserA, UserB, UserA, UserB, UserB, UserA })
            {
                ApiResponseAssert.Succeeds(await _harness.UserSubmitsAsync(user, sessionId));
            }
            _harness.AiEvaluator = new FakeEvaluatorClient();

            foreach (var player in new[] { UserA, UserB })
            {
                var hidden = await _harness.NewService().GetSessionEvaluationAsync(player, sessionId);
                Assert.False(hidden.Success);
                Assert.Equal(SystemService.BLL.Services.Debate.Implementations.DebateService.CompetitionResultHiddenMessage, hidden.Message);
                Assert.Equal(SystemService.BLL.Common.Debate.DebateErrorCodes.CompetitionResultHidden, (hidden.Errors as SystemService.BLL.Common.Responses.ApiErrorDetail)?.Code);
                Assert.False((await _harness.NewService().EvaluateSessionAsync(player, sessionId)).Success);
            }
            ApiResponseAssert.Succeeds(await _harness.NewService().GetSessionEvaluationAsync(Outsider, sessionId)); // the organizer

            int practice = await _harness.StartP2pSessionAsync(DebateSide.PRO);
            foreach (var user in new[] { UserA, UserB, UserA, UserB, UserB, UserA })
            {
                ApiResponseAssert.Succeeds(await _harness.UserSubmitsAsync(user, practice));
            }
            ApiResponseAssert.Succeeds(await _harness.NewService().GetSessionEvaluationAsync(UserA, practice));
        }

        private int SeedOngoingMatch(int sessionId)
        {
            using var context = _harness.CreateContext();
            var competition = new Competition
            {
                Title = "Giải thử",
                CreatedBy = Outsider,
                CompetitionType = "Individual",
                Status = "Ongoing",
                RegistrationStart = DateTime.UtcNow.AddDays(-3),
                RegistrationEnd = DateTime.UtcNow.AddDays(-2),
                StartDate = DateTime.UtcNow.AddDays(-1),
            };
            var round = new CompetitionRound { Competition = competition, RoundNumber = 1, RoundName = "Vòng 1", Status = "Ongoing" };
            if (!context.DebateCriteria.Any())
            {
                context.DebateCriteria.Add(new SystemService.DAL.Entities.Debate.DebateCriteria
                {
                    CriterionCode = "EVIDENCE",
                    CriteriaName = "Evidence",
                    MaxScore = 5.0m,
                    Weight = 1.0m,
                    IsActive = true
                });
            }

            var match = new CompetitionMatch
            {
                Competition = competition,
                Round = round,
                DebateSessionId = sessionId,
                MatchNumber = 1,
                Status = "Ongoing",
                AssignedJudgeUserId = Outsider,
                RowVersion = new byte[8],
            };
            context.CompetitionMatches.Add(match);
            context.MatchParticipants.AddRange(
                new MatchParticipant { Match = match, UserId = UserA, Side = "PRO" },
                new MatchParticipant { Match = match, UserId = UserB, Side = "CON" }
            );
            context.SaveChanges();
            return match.CompetitionMatchId;
        }

        private string MatchStatus(int matchId)
        {
            using var context = _harness.CreateContext();
            return context.CompetitionMatches.Single(m => m.CompetitionMatchId == matchId).Status;
        }

        private int JudgementCount(int sessionId)
        {
            using var context = _harness.CreateContext();
            return context.AIJudgements.Count(j => j.DebateSessionId == sessionId);
        }

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            for (int i = 0; i < 200 && !condition(); i++)
            {
                await Task.Delay(10);
            }
            Assert.True(condition(), "Timed out waiting for the auto-evaluation to start");
        }
    }
}
