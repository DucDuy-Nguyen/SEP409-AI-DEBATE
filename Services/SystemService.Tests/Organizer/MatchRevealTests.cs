using Microsoft.Extensions.DependencyInjection;
using SystemService.BLL.DTOs.Competition.Management;
using SystemService.BLL.Services.Competition;
using SystemService.DAL.Repositories.Identity.Implementations;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Competition.Interfaces;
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
    /// Match room: the players do not see the topic until every player pressed Ready (check-in) and the debate is
    /// prepared; then the topic is revealed, the preparation time runs and round 1 opens. The organizer sets the
    /// preparation / turn time per competition and per match, locked once the topic is revealed.
    /// </summary>
    public class MatchRevealTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();
        private const int Owner = Outsider;
        private readonly int _judge;
        private readonly ServiceProvider _services;
        private int _comp, _match;

        public MatchRevealTests()
        {
            _judge = AddUser("Panel Judge");
            var services = new ServiceCollection();
            services.AddScoped<ICompetitionMatchStarter>(_ => _harness.NewService());
            _services = services.BuildServiceProvider();
            Seed();
        }

        public void Dispose()
        {
            _services.Dispose();
            _harness.Dispose();
        }

        [Fact]
        public async Task LastPlayerReady_RevealsTheTopic_AndStartsThePreparation()
        {
            int sessionId = await PrepareAsync(Owner);
            await CheckInAsync(UserA);
            Assert.Equal(SessionStatus.Waiting, Session(sessionId).Status); // one side only: nothing yet

            var before = DateTime.UtcNow;
            await CheckInAsync(UserB);

            using var context = _harness.CreateContext();
            var session = context.DebateSessions.Single(s => s.DebateSessionId == sessionId);
            var round1 = context.DebateRounds.Single(r => r.DebateSessionId == sessionId && r.RoundNumber == 1);
            var match = context.CompetitionMatches.Single(m => m.CompetitionMatchId == _match);
            Assert.Equal(SessionStatus.InProgress, session.Status);
            Assert.Equal(("Ongoing", (int?)null), (match.Status, match.AssignedJudgeUserId)); // the organizer never judges
            Assert.Equal(360, session.RoundDurationSeconds); // 3-minute turns, two per round
            Assert.InRange((round1.StartTime!.Value - before).TotalSeconds, 299, 302); // default 5 minutes

            var view = (await _harness.NewService().GetSessionDetailsAsync(UserA, sessionId)).Data!;
            Assert.False(view.IsTopicHidden);
            Assert.Equal("Motion", view.Title);
            Assert.True(view.IsPreparing);
            Assert.Equal(300, view.PreparationSeconds);
            Assert.Equal(180, view.CurrentTurn!.TimeLimitSeconds);
            Assert.Equal((_comp, _match), (view.CompetitionId!.Value, view.CompetitionMatchId!.Value));
        }

        [Fact]
        public async Task ReadyBeforeThePreparation_TheTopicIsRevealedWhenTheMatchIsPrepared()
        {
            AssignJudge(_judge);
            await CheckInAsync(UserA);
            await CheckInAsync(UserB);
            int sessionId = await PrepareAsync(_judge);

            Assert.Equal(SessionStatus.InProgress, Session(sessionId).Status);
            using var context = _harness.CreateContext();
            Assert.Equal((int?)_judge, context.CompetitionMatches.Single(m => m.CompetitionMatchId == _match).AssignedJudgeUserId);
        }

        [Fact]
        public async Task PreparingNeverChangesTheJudge_AndOnlyTheMatchJudgeOrOrganizerPrepares()
        {
            Assert.Contains("giám khảo được phân công", (await TryPrepareAsync(_judge)).Message); // on the panel, not on this match
            AssignJudge(_judge);
            await PrepareAsync(Owner);
            using var check = _harness.CreateContext();
            Assert.Equal((int?)_judge, check.CompetitionMatches.Single(m => m.CompetitionMatchId == _match).AssignedJudgeUserId);
        }

        [Fact]
        public async Task BeforeTheReveal_OnlyStaffSeeTheTopic()
        {
            AssignJudge(_judge);
            int sessionId = await PrepareAsync(Owner);
            var spectator = AddUser("Spectator");
            var otherJudge = AddPanelJudge(); // a panel judge sees other matches like a spectator

            foreach (var viewer in new[] { UserA, spectator, otherJudge })
            {
                var room = (await _harness.NewService().GetSessionDetailsAsync(viewer, sessionId)).Data!;
                Assert.True(room.IsTopicHidden);
                Assert.Equal((string.Empty, string.Empty, string.Empty), (room.Topic, room.Motion, room.ProGuide));
                Assert.DoesNotContain("Motion", room.Title);
                var detail = (await Tournament().GetMatchDetailAsync(_comp, _match, viewer)).Data!;
                Assert.True(detail.IsTopicHidden);
                Assert.Null(detail.Topic);
            }
            Assert.DoesNotContain((await _harness.NewService().GetUserHistoryAsync(UserA)).Data!, h => h.Title.Contains("Motion"));
            Assert.Equal(string.Empty, (await _harness.NewService().GetTranscriptAsync(UserA, sessionId)).Data!.Topic);

            var admin = AddUser("Admin", "Admin");
            foreach (var staff in new[] { Owner, _judge, admin })
            {
                Assert.Equal("Motion", (await _harness.NewService().GetSessionDetailsAsync(staff, sessionId)).Data!.Title);
                Assert.Equal("Motion", (await Tournament().GetMatchDetailAsync(_comp, _match, staff)).Data!.Topic!.Title);
            }

            await CheckInAsync(UserA);
            await CheckInAsync(UserB);
            Assert.Equal("Motion", (await Tournament().GetMatchDetailAsync(_comp, _match, spectator)).Data!.Topic!.Title);
        }

        [Fact]
        public async Task MatchTiming_OwnerOnly_InRange_LockedAfterTheReveal()
        {
            AssignJudge(_judge);
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Tournament().SetMatchTimingAsync(_comp, _match, UserA, 120, 90)).Errors);
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Tournament().SetMatchTimingAsync(_comp, _match, _judge, 120, 90)).Errors);
            Assert.Equal(CompetitionErrorCodes.BadRequest, (await Tournament().SetMatchTimingAsync(_comp, _match, Owner, 30, null)).Errors);
            Assert.Equal(CompetitionErrorCodes.BadRequest, (await Tournament().SetMatchTimingAsync(_comp, _match, Owner, null, 601)).Errors);

            var set = await Tournament().SetMatchTimingAsync(_comp, _match, Owner, 120, null);
            Assert.True(set.Success, set.Message);
            Assert.Equal((120, (int?)null, 120, 180), (set.Data!.PrepSeconds!.Value, set.Data.TurnSeconds, set.Data.EffectivePrepSeconds, set.Data.EffectiveTurnSeconds));

            int sessionId = await PrepareAsync(Owner); // a prepared debate can still change its timing
            Assert.True((await Tournament().SetMatchTimingAsync(_comp, _match, Owner, 120, 90)).Success);
            var before = DateTime.UtcNow;
            await CheckInAsync(UserA);
            await CheckInAsync(UserB);

            using (var context = _harness.CreateContext())
            {
                var round1 = context.DebateRounds.Single(r => r.DebateSessionId == sessionId && r.RoundNumber == 1);
                Assert.InRange((round1.StartTime!.Value - before).TotalSeconds, 119, 122);
            }
            Assert.Equal(90, (await _harness.NewService().GetSessionDetailsAsync(UserA, sessionId)).Data!.CurrentTurn!.TimeLimitSeconds);

            var locked = await Tournament().SetMatchTimingAsync(_comp, _match, Owner, 300, 180);
            Assert.Equal(CompetitionErrorCodes.Conflict, locked.Errors);
            Assert.True((await Tournament().GetMatchDetailAsync(_comp, _match, Owner)).Data!.Timing!.Locked);
        }

        [Fact]
        public async Task TurnPreparation_SetByCompetitionOrMatch_AppliesBeforeEveryTurnAfterTheOpening()
        {
            Assert.Equal(CompetitionErrorCodes.BadRequest, (await Tournament().SetMatchTimingAsync(_comp, _match, Owner, null, null, 301)).Errors);
            Assert.Equal(CompetitionErrorCodes.BadRequest, (await Tournament().SetMatchTimingAsync(_comp, _match, Owner, null, null, -1)).Errors);
            using (var context = _harness.CreateContext())
            {
                context.Competitions.Single(c => c.CompetitionId == _comp).MatchTurnPrepSeconds = 45;
                context.SaveChanges();
            }
            var byDefault = (await Tournament().GetMatchDetailAsync(_comp, _match, Owner)).Data!.Timing!;
            Assert.Equal(((int?)null, 45), (byDefault.TurnPrepSeconds, byDefault.EffectiveTurnPrepSeconds));
            var set = await Tournament().SetMatchTimingAsync(_comp, _match, Owner, 120, null, 30);
            Assert.True(set.Success, set.Message);
            Assert.Equal(((int?)30, 30), (set.Data!.TurnPrepSeconds, set.Data.EffectiveTurnPrepSeconds));

            int sessionId = await PrepareAsync(Owner);
            await CheckInAsync(UserA);
            await CheckInAsync(UserB);
            Assert.Equal(30, Session(sessionId).TurnPrepSeconds);
            Assert.Equal(120, (await _harness.NewService().GetSessionDetailsAsync(UserA, sessionId)).Data!.PreparationSeconds); // the reveal preparation

            // PRO opens; CON gets the match's 30 s instead of the usual minute
            var before = DateTime.UtcNow;
            Assert.True((await _harness.UserSubmitsAsync(UserA, sessionId, "Opening PRO")).Success);
            using (var context = _harness.CreateContext())
            {
                var round1 = context.DebateRounds.Single(r => r.DebateSessionId == sessionId && r.RoundNumber == 1);
                Assert.InRange((round1.StartTime!.Value - before).TotalSeconds, 29, 32);
            }
            var details = (await _harness.NewService().GetSessionDetailsAsync(UserB, sessionId)).Data!;
            Assert.Equal((30, true), (details.PreparationSeconds, details.IsPreparing));

            // and the next round opens with it too
            before = DateTime.UtcNow;
            Assert.True((await _harness.UserSubmitsAsync(UserB, sessionId, "Opening CON")).Success);
            using (var context = _harness.CreateContext())
            {
                var round2 = context.DebateRounds.Single(r => r.DebateSessionId == sessionId && r.RoundNumber == 2);
                Assert.InRange((round2.StartTime!.Value - before).TotalSeconds, 29, 32);
            }
        }

        [Fact]
        public async Task TurnPreparation_Zero_TheNextSpeakerGoesAtOnce_ARevealShorterThanATurnIsShownAsIs()
        {
            Assert.True((await Tournament().SetMatchTimingAsync(_comp, _match, Owner, 60, null, 0)).Success);
            int sessionId = await PrepareAsync(Owner);
            await CheckInAsync(UserA);
            await CheckInAsync(UserB);
            Assert.Equal(60, (await _harness.NewService().GetSessionDetailsAsync(UserA, sessionId)).Data!.PreparationSeconds);

            Assert.True((await _harness.UserSubmitsAsync(UserA, sessionId, "Opening PRO")).Success);
            var details = (await _harness.NewService().GetSessionDetailsAsync(UserB, sessionId)).Data!;
            Assert.Equal((0, false), (details.PreparationSeconds, details.IsPreparing));
            _harness.AutoEndPreparation = false; // nothing to wait for
            Assert.True((await _harness.UserSubmitsAsync(UserB, sessionId, "Opening CON")).Success);
        }

        [Fact]
        public async Task TurnPreparation_RevealShorterThanATurn_ShowsTheRevealPreparation()
        {
            Assert.True((await Tournament().SetMatchTimingAsync(_comp, _match, Owner, 60, null, 120)).Success);
            int sessionId = await PrepareAsync(Owner);
            await CheckInAsync(UserA);
            await CheckInAsync(UserB);
            Assert.Equal(60, (await _harness.NewService().GetSessionDetailsAsync(UserA, sessionId)).Data!.PreparationSeconds);
        }

        [Fact]
        public async Task CompetitionTurnPreparation_CreatePatchValidation()
        {
            using var context = _harness.CreateContext();
            var service = new CompetitionService(new CompetitionRepository(context), new DebateFormatRepository(context), new UserRepository(context),
                new CompetitionRegistrationRepository(context), new CompetitionTeamRepository(context));
            Assert.False((await service.PatchAsync(_comp, Owner, new PatchCompetitionRequest { MatchTurnPrepSeconds = 301 })).Success);
            Assert.False((await service.PatchAsync(_comp, Owner, new PatchCompetitionRequest { MatchTurnPrepSeconds = null })).Success);
            var patched = await service.PatchAsync(_comp, Owner, new PatchCompetitionRequest { MatchTurnPrepSeconds = 90 });
            Assert.True(patched.Success, patched.Message);
            Assert.Equal(90, patched.Data!.MatchTurnPrepSeconds);
        }

        [Fact]
        public async Task LeavingTheWaitingRoom_KeepsThePlayerInTheMatch()
        {
            int sessionId = await PrepareAsync(Owner);
            var left = await _harness.NewService().LeaveSessionAsync(UserA, sessionId);
            Assert.True(left.Success, left.Message);
            Assert.True(left.Data!.IsTopicHidden);
            using var context = _harness.CreateContext();
            Assert.Contains(context.DebateParticipants, p => p.DebateSessionId == sessionId && p.UserId == UserA);
        }

        [Fact]
        public async Task JudgeStart_RetriesTheReveal_OnlyTheMatchJudgeOrOrganizer()
        {
            AssignJudge(_judge);
            int sessionId = await PrepareAsync(Owner);
            // Check-ins that cannot reveal (no starter), like a reveal that failed
            foreach (var player in new[] { UserA, UserB })
                Assert.True((await new CompetitionTournamentService(_harness.CreateContext()).CheckInAsync(_comp, _match, player)).Success);
            Assert.Equal(SessionStatus.Waiting, Session(sessionId).Status);

            Assert.False((await _harness.NewService().StartDebateSessionAsync(UserA, sessionId)).Success); // not staff
            Assert.False((await _harness.NewService().StartDebateSessionAsync(AddPanelJudge(), sessionId)).Success); // not this match's judge
            var started = await _harness.NewService().StartDebateSessionAsync(_judge, sessionId);
            Assert.True(started.Success, started.Message);
            Assert.Equal(300, started.Data!.PreparationSeconds);
            Assert.False((await _harness.NewService().StartDebateSessionAsync(_judge, sessionId)).Success); // already revealed

            using var context = _harness.CreateContext();
            Assert.Equal(("Ongoing", (int?)_judge), (context.CompetitionMatches.Single(m => m.CompetitionMatchId == _match) is var m ? (m.Status, m.AssignedJudgeUserId) : default));
        }

        [Fact]
        public async Task EveryOtherRoomResponse_HidesTheTopicByDefault()
        {
            int sessionId = await PrepareAsync(Owner);
            var stranger = AddUser("Stranger");
            var join = await _harness.NewService().JoinP2pSessionAsync(stranger, sessionId, new SystemService.BLL.DTOs.Debate.JoinSessionRequest());
            if (join.Success) Assert.True(join.Data!.IsTopicHidden);
            var leave = await _harness.NewService().LeaveSessionAsync(UserB, sessionId);
            Assert.True(leave.Data!.IsTopicHidden);
            Assert.Equal(string.Empty, leave.Data.Motion);
        }

        [Fact]
        public async Task CheckIn_ReportsWhoIsReady()
        {
            var first = await Tournament().CheckInAsync(_comp, _match, UserB);
            Assert.True(first.Success, first.Message);
            Assert.Equal(new[] { UserB }, first.Data!.ReadyUserIds);
            Assert.Equal(2, first.Data.TotalPlayers);
        }

        private CompetitionTournamentService Tournament() => new(_harness.CreateContext(), services: _services);

        private SystemService.DAL.Entities.Debate.DebateSession Session(int sessionId)
        {
            using var context = _harness.CreateContext();
            return context.DebateSessions.Single(s => s.DebateSessionId == sessionId);
        }

        private async Task CheckInAsync(int userId)
        {
            var result = await Tournament().CheckInAsync(_comp, _match, userId);
            Assert.True(result.Success, result.Message);
        }

        private async Task<int> PrepareAsync(int actor)
        {
            var prepared = await TryPrepareAsync(actor);
            Assert.True(prepared.Success, prepared.Message);
            return prepared.Data!.SessionId;
        }

        private async Task<SystemService.BLL.Common.Responses.ApiResponse<SystemService.BLL.DTOs.Debate.DebateSessionResponse>> TryPrepareAsync(int actor)
        {
            using var context = _harness.CreateContext();
            return await new CompetitionDebateBridgeService(context, new DebateRepository(context), new CompetitionTeamRepository(context),
                    starter: _harness.NewService())
                .PrepareMatchDebateAsync(actor, _match, 1);
        }

        private void AssignJudge(int judgeId)
        {
            using var context = _harness.CreateContext();
            context.CompetitionMatches.Single(m => m.CompetitionMatchId == _match).AssignedJudgeUserId = judgeId;
            context.SaveChanges();
        }

        private int AddPanelJudge()
        {
            int judge = AddUser("Other Judge");
            using var context = _harness.CreateContext();
            context.CompetitionJudges.Add(new CompetitionJudge { CompetitionId = _comp, UserId = judge });
            context.SaveChanges();
            return judge;
        }

        private int AddUser(string name, string? role = null)
        {
            using var context = _harness.CreateContext();
            var user = new User { FullName = name, Email = $"{Guid.NewGuid():N}@test.local", IsActive = true };
            context.Users.Add(user);
            context.SaveChanges();
            if (role != null)
            {
                var entity = context.Roles.FirstOrDefault(r => r.RoleName == role) ?? new Role { RoleName = role };
                context.UserRoles.Add(new UserRole { UserId = user.UserId, Role = entity });
                context.SaveChanges();
            }
            return user.UserId;
        }

        private void Seed()
        {
            using var context = _harness.CreateContext();
            var now = DateTime.UtcNow;
            var competition = new CompetitionEntity
            {
                Title = "Cup", CreatedBy = Owner, CompetitionType = "INDIVIDUAL", Status = "Ongoing", MaxParticipants = 2,
                RegistrationStart = now.AddDays(-3), RegistrationEnd = now.AddDays(-2), StartDate = now.AddDays(-1), StartedAt = now.AddDays(-1),
            };
            context.Competitions.Add(competition);
            context.Topics.Add(new Topic { TopicId = 1, Title = "Motion", Description = "Motion", IsActive = true });
            context.SaveChanges();
            _comp = competition.CompetitionId;
            context.CompetitionJudges.Add(new CompetitionJudge { CompetitionId = _comp, UserId = _judge });
            foreach (var user in new[] { UserA, UserB })
                context.CompetitionRegistrations.Add(new CompetitionRegistration { CompetitionId = _comp, UserId = user, Status = "Approved" });
            var round = new CompetitionRound { CompetitionId = _comp, RoundNumber = 1, RoundName = "Final", Status = "Ongoing" };
            context.CompetitionRounds.Add(round);
            context.SaveChanges();
            var match = new CompetitionMatch { CompetitionId = _comp, CompetitionRoundId = round.CompetitionRoundId, MatchNumber = 1, BracketPosition = 1, Status = "Ready", RowVersion = new byte[8] };
            match.Participants.Add(new MatchParticipant { UserId = UserA, Side = "PRO" });
            match.Participants.Add(new MatchParticipant { UserId = UserB, Side = "CON" });
            context.CompetitionMatches.Add(match);
            context.SaveChanges();
            _match = match.CompetitionMatchId;
        }
    }
}
