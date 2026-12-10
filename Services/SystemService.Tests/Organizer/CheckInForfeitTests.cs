using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Repositories.Competition.Implementations;
using SystemService.DAL.Repositories.Debate.Implementations;
using SystemService.Tests.Debate;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer
{
    /// <summary>
    /// Match day: players check in; a match starts only when both sides are here, run by the organizer or the match's judge;
    /// a side absent ForfeitAfterMinutes after the scheduled time forfeits; the organizer or the match's judge can declare a forfeit.
    /// </summary>
    public class CheckInForfeitTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();
        private const int Owner = Outsider;
        private readonly int _judge;
        private readonly int _finalist;
        private int _comp, _semi, _final;

        public CheckInForfeitTests()
        {
            _judge = AddUser("Panel Judge");
            _finalist = AddUser("Finalist");
            Seed();
        }

        public void Dispose() => _harness.Dispose();

        [Fact]
        public async Task CheckIn_OnlyPlayers_OnlyInsideTheWindow_Idempotent()
        {
            Schedule(_semi, DateTime.UtcNow.AddHours(2)); // opens 30 min before: not yet
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Tournament().CheckInAsync(_comp, _semi, _judge)).Errors);
            var early = await Tournament().CheckInAsync(_comp, _semi, UserA);
            Assert.Equal(CompetitionErrorCodes.Conflict, early.Errors);
            Assert.Contains("opens", early.Message);

            Schedule(_semi, DateTime.UtcNow.AddMinutes(10)); // inside the window
            var first = await Tournament().CheckInAsync(_comp, _semi, UserA);
            Assert.True(first.Success, first.Message);
            Assert.Equal(("PRO", true, false), (first.Data!.Side, first.Data.ProReady, first.Data.ConReady));
            Assert.True((await Tournament().CheckInAsync(_comp, _semi, UserA)).Success); // again: fine
            using (var context = _harness.CreateContext())
                Assert.Equal(1, context.CompetitionMatchCheckIns.Count(c => c.CompetitionMatchId == _semi));

            Schedule(_semi, DateTime.UtcNow.AddMinutes(-11)); // 10 min rule: deadline passed
            var late = await Tournament().CheckInAsync(_comp, _semi, UserB);
            Assert.Equal(CompetitionErrorCodes.Conflict, late.Errors);
            Assert.Contains("deadline", late.Message);

            Assert.Equal(CompetitionErrorCodes.Conflict, (await Tournament().CheckInAsync(_comp, _final, _finalist)).Errors); // not Ready
        }

        [Fact]
        public async Task Start_NeedsBothSides_OnlyTheMatchJudgeOrOrganizerMayStart()
        {
            int sessionId = await PrepareAsync(_semi, Owner);

            Assert.Contains("check-in", (await _harness.NewService().StartDebateSessionAsync(Owner, sessionId)).Message);
            await CheckInAsync(_semi, UserA);
            Assert.Contains("check-in", (await _harness.NewService().StartDebateSessionAsync(Owner, sessionId)).Message);
            await CheckInAsync(_semi, UserB);

            Assert.False((await _harness.NewService().StartDebateSessionAsync(_finalist, sessionId)).Success); // not staff
            Assert.False((await _harness.NewService().StartDebateSessionAsync(_judge, sessionId)).Success); // panel judge, not this match's
            AssignJudge(_semi, _judge);
            var started = await _harness.NewService().StartDebateSessionAsync(_judge, sessionId);
            Assert.True(started.Success, started.Message);

            using var context = _harness.CreateContext();
            var match = context.CompetitionMatches.Single(m => m.CompetitionMatchId == _semi);
            Assert.Equal(("Ongoing", (int?)_judge), (match.Status, match.AssignedJudgeUserId)); // starting never changes the judge
        }

        [Fact]
        public async Task OnlyTheMatchJudge_AmongThePanel_MayPrepareTheDebate()
        {
            Assert.False((await TryPrepareAsync(_semi, _judge)).Success);
            AssignJudge(_semi, _judge);
            Assert.True(await PrepareAsync(_semi, _judge) > 0);
        }

        [Fact]
        public async Task ManualForfeit_OtherSideWins_AndMovesOn_SessionCancelled()
        {
            int sessionId = await PrepareAsync(_semi, Owner);
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Tournament().ForfeitMatchAsync(_comp, _semi, _judge, "CON", "x")).Errors); // not this match's judge
            AssignJudge(_semi, _judge);
            Assert.Equal(CompetitionErrorCodes.BadRequest, (await Tournament().ForfeitMatchAsync(_comp, _semi, _judge, "CON", " ")).Errors);
            Assert.Equal(CompetitionErrorCodes.BadRequest, (await Tournament().ForfeitMatchAsync(_comp, _semi, _judge, "BOTH", "x")).Errors);
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Tournament().ForfeitMatchAsync(_comp, _semi, UserA, "CON", "x")).Errors);

            var result = await Tournament().ForfeitMatchAsync(_comp, _semi, _judge, "CON", "Rút lui vì lý do sức khỏe");
            Assert.True(result.Success, result.Message);

            using (var context = _harness.CreateContext())
            {
                var semi = context.CompetitionMatches.Single(m => m.CompetitionMatchId == _semi);
                Assert.Equal(("Completed", "FORFEIT", (int?)UserA, (int?)_judge), (semi.Status, semi.DecisionType, semi.WinnerUserId, semi.FinalizedByUserId));
                Assert.Equal(SessionStatus.Cancelled, context.DebateSessions.Single(s => s.DebateSessionId == sessionId).Status);
                var final = context.CompetitionMatches.Single(m => m.CompetitionMatchId == _final);
                Assert.Equal("Ready", final.Status);
                Assert.Contains(context.MatchParticipants.Where(p => p.CompetitionMatchId == _final), p => p.UserId == UserA && p.Side == "PRO");
            }
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Tournament().ForfeitMatchAsync(_comp, _semi, _judge, "PRO", "again")).Errors);

            // Forfeiting the final ends the competition
            Assert.True((await Tournament().ForfeitMatchAsync(_comp, _final, Owner, "PRO", "Không đến")).Success);
            using var check = _harness.CreateContext();
            var competition = check.Competitions.Single(c => c.CompetitionId == _comp);
            Assert.Equal("Completed", competition.Status);
            Assert.NotNull(competition.CompletedAt);
        }

        [Fact]
        public async Task NoShowRule_TheAbsentSideForfeits_OnlyAfterTheDeadline_BothAbsentIsLeftToTheJudge()
        {
            Schedule(_semi, DateTime.UtcNow.AddMinutes(-5));
            await CheckInAsync(_semi, UserB);
            Assert.Equal(0, await Tournament().ProcessNoShowsAsync(DateTime.UtcNow)); // 5 of 10 minutes

            Assert.Equal(1, await Tournament().ProcessNoShowsAsync(DateTime.UtcNow.AddMinutes(6)));
            using (var context = _harness.CreateContext())
            {
                var semi = context.CompetitionMatches.Single(m => m.CompetitionMatchId == _semi);
                Assert.Equal(("Completed", "FORFEIT", (int?)UserB, (int?)null), (semi.Status, semi.DecisionType, semi.WinnerUserId, semi.FinalizedByUserId));
                Assert.Contains("No-show: PRO", semi.DecisionReason);
                Assert.Contains(context.MatchParticipants.Where(p => p.CompetitionMatchId == _final), p => p.UserId == UserB);
            }

            // Final: nobody came
            Schedule(_final, DateTime.UtcNow.AddMinutes(-30));
            Assert.Equal(0, await Tournament().ProcessNoShowsAsync(DateTime.UtcNow));
            using var check = _harness.CreateContext();
            Assert.Equal("Ready", check.CompetitionMatches.Single(m => m.CompetitionMatchId == _final).Status);
        }

        [Fact]
        public async Task AutomaticForfeit_IsReCheckedUnderTheLock()
        {
            // Called as the rule (actor null) while the deadline has not passed, or when the "absent" side is here
            Schedule(_semi, DateTime.UtcNow.AddMinutes(5));
            await CheckInAsync(_semi, UserB);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Tournament().ForfeitMatchAsync(_comp, _semi, null, "PRO", null)).Errors);
            Schedule(_semi, DateTime.UtcNow.AddMinutes(-15));
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Tournament().ForfeitMatchAsync(_comp, _semi, null, "CON", null)).Errors); // CON is here
            Assert.True((await Tournament().ForfeitMatchAsync(_comp, _semi, null, "PRO", null)).Success);
        }

        [Fact]
        public async Task NoShowRule_UsesTheCompetitionsMinutes_AndIgnoresUnscheduledMatches()
        {
            using (var context = _harness.CreateContext())
            {
                context.Competitions.Single(c => c.CompetitionId == _comp).ForfeitAfterMinutes = 30;
                context.SaveChanges();
            }
            await CheckInAsync(_semi, UserA);
            Assert.Equal(0, await Tournament().ProcessNoShowsAsync(DateTime.UtcNow.AddDays(1))); // not scheduled
            Schedule(_semi, DateTime.UtcNow.AddMinutes(-20));
            Assert.Equal(0, await Tournament().ProcessNoShowsAsync(DateTime.UtcNow)); // 20 of 30
            Assert.Equal(1, await Tournament().ProcessNoShowsAsync(DateTime.UtcNow.AddMinutes(11)));
        }

        [Fact]
        public async Task LeavingARunningMatch_Forfeits_TheOpponentMovesOn()
        {
            int sessionId = await StartAsync();

            var left = await _harness.NewService().LeaveSessionAsync(UserB, sessionId);
            Assert.True(left.Success, left.Message);
            Assert.Equal(SystemService.BLL.Services.Debate.Implementations.DebateService.LeftCompetitionMatchMessage, left.Message);

            using var context = _harness.CreateContext();
            var semi = context.CompetitionMatches.Single(m => m.CompetitionMatchId == _semi);
            Assert.Equal(("Completed", "FORFEIT", (int?)UserA, (int?)null), (semi.Status, semi.DecisionType, semi.WinnerUserId, semi.FinalizedByUserId));
            Assert.Contains("Left the debate", semi.DecisionReason);
            Assert.Equal(sessionId, semi.DebateSessionId); // kept: the room stays closed to its players
            Assert.Equal(SessionStatus.Cancelled, context.DebateSessions.Single(s => s.DebateSessionId == sessionId).Status);
            Assert.Contains(context.MatchParticipants.Where(p => p.CompetitionMatchId == _final), p => p.UserId == UserA && p.Side == "PRO");
        }

        [Fact]
        public async Task LeavingRightAfterTheLastTurn_IsNoForfeit_TheDebateIsJudged()
        {
            int sessionId = await StartAsync();
            using (var context = _harness.CreateContext())
            {
                context.DebateSessions.Single(s => s.DebateSessionId == sessionId).Status = SessionStatus.Completed; // match still Ongoing
                context.SaveChanges();
            }

            var forfeit = await Tournament().ForfeitLeavingPlayerAsync(sessionId, UserB);
            Assert.Equal(CompetitionErrorCodes.Conflict, forfeit.Errors);
            using var check = _harness.CreateContext();
            var semi = check.CompetitionMatches.Single(m => m.CompetitionMatchId == _semi);
            Assert.Equal(("Ongoing", (string?)null, (int?)null), (semi.Status, semi.DecisionType, semi.WinnerUserId));
            Assert.Equal(SessionStatus.Completed, check.DebateSessions.Single(s => s.DebateSessionId == sessionId).Status);
        }

        [Fact]
        public async Task LeavingBeforeTheStart_IsNoForfeit()
        {
            int sessionId = await PrepareAsync(_semi, Owner);
            Assert.True((await _harness.NewService().LeaveSessionAsync(UserA, sessionId)).Success);
            using var context = _harness.CreateContext();
            var semi = context.CompetitionMatches.Single(m => m.CompetitionMatchId == _semi);
            Assert.Equal(("Ready", (string?)null), (semi.Status, semi.DecisionType));
        }

        [Theory]
        [InlineData("Evaluating", false)]
        [InlineData("Completed", true)]
        public async Task OverMatch_PlayersCannotReenterTheRoom_StaffStillCan(string status, bool hasResult)
        {
            int sessionId = await StartAsync();
            using (var context = _harness.CreateContext())
            {
                context.CompetitionMatches.Single(m => m.CompetitionMatchId == _semi).Status = status;
                context.SaveChanges();
            }

            foreach (var player in new[] { UserA, UserB })
            {
                var room = await _harness.NewService().GetSessionDetailsAsync(player, sessionId);
                Assert.False(room.Success);
                var ended = Assert.IsType<SystemService.BLL.Common.Debate.CompetitionMatchEndedError>(room.Errors);
                Assert.Equal((_comp, _semi, status, hasResult), (ended.CompetitionId, ended.MatchId, ended.MatchStatus, ended.HasResult));
            }
            Assert.True((await _harness.NewService().GetSessionDetailsAsync(_judge, sessionId)).Success);
            Assert.True((await _harness.NewService().GetSessionDetailsAsync(Owner, sessionId)).Success);
        }

        [Fact]
        public async Task RunningMatch_PlayersStillEnterTheRoom()
        {
            int sessionId = await StartAsync();
            Assert.True((await _harness.NewService().GetSessionDetailsAsync(UserA, sessionId)).Success);
        }

        private async Task<int> StartAsync()
        {
            AssignJudge(_semi, _judge);
            int sessionId = await PrepareAsync(_semi, Owner);
            await CheckInAsync(_semi, UserA);
            await CheckInAsync(_semi, UserB);
            var started = await _harness.NewService().StartDebateSessionAsync(_judge, sessionId);
            Assert.True(started.Success, started.Message);
            return sessionId;
        }

        private CompetitionTournamentService Tournament() => new(_harness.CreateContext());

        private async Task CheckInAsync(int matchId, int userId)
        {
            var result = await Tournament().CheckInAsync(_comp, matchId, userId);
            Assert.True(result.Success, result.Message);
        }

        private async Task<int> PrepareAsync(int matchId, int actor)
        {
            var prepared = await TryPrepareAsync(matchId, actor);
            Assert.True(prepared.Success, prepared.Message);
            return prepared.Data!.SessionId;
        }

        private async Task<SystemService.BLL.Common.Responses.ApiResponse<SystemService.BLL.DTOs.Debate.DebateSessionResponse>> TryPrepareAsync(int matchId, int actor)
        {
            using var context = _harness.CreateContext();
            return await new CompetitionDebateBridgeService(context, new DebateRepository(context), new CompetitionTeamRepository(context))
                .PrepareMatchDebateAsync(actor, matchId, 1);
        }

        private void AssignJudge(int matchId, int judgeId)
        {
            using var context = _harness.CreateContext();
            context.CompetitionMatches.Single(m => m.CompetitionMatchId == matchId).AssignedJudgeUserId = judgeId;
            context.SaveChanges();
        }

        private void Schedule(int matchId, DateTime when)
        {
            using var context = _harness.CreateContext();
            context.CompetitionMatches.Single(m => m.CompetitionMatchId == matchId).ScheduledAt = when;
            context.SaveChanges();
        }

        private int AddUser(string name)
        {
            using var context = _harness.CreateContext();
            var user = new User { FullName = name, Email = $"{Guid.NewGuid():N}@test.local", IsActive = true };
            context.Users.Add(user);
            context.SaveChanges();
            return user.UserId;
        }

        /// <summary>Semi-final A (PRO) vs B (CON), winner goes to the PRO seat of the final against the finalist.</summary>
        private void Seed()
        {
            using var context = _harness.CreateContext();
            var now = DateTime.UtcNow;
            var competition = new CompetitionEntity
            {
                Title = "Cup", CreatedBy = Owner, CompetitionType = "INDIVIDUAL", Status = "Ongoing", MaxParticipants = 4,
                RegistrationStart = now.AddDays(-3), RegistrationEnd = now.AddDays(-2), StartDate = now.AddDays(-1), StartedAt = now.AddDays(-1),
            };
            context.Competitions.Add(competition);
            context.Topics.Add(new Topic { TopicId = 1, Title = "Motion", IsActive = true });
            context.SaveChanges();
            _comp = competition.CompetitionId;
            context.CompetitionJudges.Add(new CompetitionJudge { CompetitionId = _comp, UserId = _judge });
            foreach (var user in new[] { UserA, UserB, _finalist })
                context.CompetitionRegistrations.Add(new CompetitionRegistration { CompetitionId = _comp, UserId = user, Status = "Approved" });
            var round1 = new CompetitionRound { CompetitionId = _comp, RoundNumber = 1, RoundName = "Round 1", Status = "Ongoing" };
            var round2 = new CompetitionRound { CompetitionId = _comp, RoundNumber = 2, RoundName = "Final", Status = "Pending" };
            context.CompetitionRounds.AddRange(round1, round2);
            context.SaveChanges();

            var final = new CompetitionMatch { CompetitionId = _comp, CompetitionRoundId = round2.CompetitionRoundId, MatchNumber = 1, BracketPosition = 1, Status = "Scheduled", RowVersion = new byte[8] };
            final.Participants.Add(new MatchParticipant { UserId = _finalist, Side = "CON" });
            context.CompetitionMatches.Add(final);
            context.SaveChanges();
            var semi = new CompetitionMatch { CompetitionId = _comp, CompetitionRoundId = round1.CompetitionRoundId, MatchNumber = 1, BracketPosition = 1, Status = "Ready", NextMatchId = final.CompetitionMatchId, RowVersion = new byte[8] };
            semi.Participants.Add(new MatchParticipant { UserId = UserA, Side = "PRO" });
            semi.Participants.Add(new MatchParticipant { UserId = UserB, Side = "CON" });
            context.CompetitionMatches.Add(semi);
            context.SaveChanges();
            (_semi, _final) = (semi.CompetitionMatchId, final.CompetitionMatchId);
        }
    }
}
