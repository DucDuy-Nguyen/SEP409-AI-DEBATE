using SystemService.BLL.Services.Competition;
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
    /// <summary>Session manager: who has the room open, who pressed "ready", when the organiser can start, alerts.</summary>
    public class SessionMonitorTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();
        private readonly FakePresence _presence = new();
        private readonly RecordingNotifier _notifier = new();
        private const int Owner = Outsider;
        private readonly int _judge;
        private int _comp, _match, _session;

        public SessionMonitorTests()
        {
            using (var context = _harness.CreateContext())
            {
                var judge = new User { FullName = "Judge", Email = "judge@test.local", IsActive = true };
                context.Users.Add(judge);
                context.SaveChanges();
                _judge = judge.UserId;
            }
            Seed();
        }

        public void Dispose() => _harness.Dispose();

        [Fact]
        public async Task Sessions_ShowPresenceReadiness_AndWhatTheStaffMayDo()
        {
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Organizer().GetSessionsAsync(_comp, UserA)).Errors);

            var before = Assert.Single((await Organizer().GetSessionsAsync(_comp, _judge)).Data!.Matches);
            Assert.Equal(("Learner A", "Learner B"), (before.Pro!.DisplayName, before.Con!.DisplayName));
            Assert.Equal((false, false, false, false), (before.BothOnline, before.BothReady, before.CanStart, before.CanPrepare)); // already prepared
            Assert.True(before.CanWatch);
            Assert.True(before.CanForfeit);

            int otherJudge; // on the panel but not on this match: sees no session of it
            using (var context = _harness.CreateContext())
            {
                var user = new User { FullName = "Other Judge", Email = "other-judge@test.local", IsActive = true };
                context.Users.Add(user);
                context.SaveChanges();
                otherJudge = user.UserId;
                context.CompetitionJudges.Add(new CompetitionJudge { CompetitionId = _comp, UserId = otherJudge });
                context.SaveChanges();
            }
            Assert.Empty((await Organizer().GetSessionsAsync(_comp, otherJudge)).Data!.Matches);
            Assert.False((await Organizer().GetMatchForSessionAsync(_session, otherJudge)).Data!.IsStaff);

            _presence.Online[_session] = new[] { UserA, Owner };
            await CheckInAsync(UserA);
            var half = Assert.Single((await Organizer().GetSessionsAsync(_comp, Owner)).Data!.Matches);
            Assert.Equal((true, true, false, false), (half.Pro!.Online, half.Pro.Ready, half.Con!.Online, half.Con.Ready));
            Assert.NotNull(half.Pro.Players.Single().ReadyAt);

            _presence.Online[_session] = new[] { UserA, UserB };
            await CheckInAsync(UserB);
            var full = (await Organizer().GetSessionsAsync(_comp, Owner)).Data!;
            Assert.Equal("Owner", full.MyRole);
            var row = Assert.Single(full.Matches);
            Assert.Equal((true, true, true), (row.BothOnline, row.BothReady, row.CanStart));
        }

        [Fact]
        public async Task BothReady_AlertsTheOrganizerAndJudges_Once()
        {
            await CheckInAsync(UserA);
            Assert.DoesNotContain(_notifier.Events, e => e.Name == "CompetitionMatchBothReady");
            await CheckInAsync(UserB);
            await CheckInAsync(UserB); // again: no second alert
            var alert = Assert.Single(_notifier.Events, e => e.Name == "CompetitionMatchBothReady");
            Assert.Equal(new[] { UserA, UserB, Owner, _judge }.OrderBy(x => x), alert.UserIds.OrderBy(x => x));
            Assert.Contains($"debateSessionId = {_session}", alert.Payload.ToString());
        }

        [Fact]
        public async Task RoomLookup_TellsAPlayerTheirSideAndReadiness_AndStaffItIsStaff()
        {
            var player = (await Organizer().GetMatchForSessionAsync(_session, UserA)).Data!;
            Assert.Equal((_comp, _match, "PRO", false, true, false), (player.CompetitionId, player.MatchId, player.MySide, player.IsStaff, player.CanReady, player.MyReady));
            await CheckInAsync(UserA);
            var after = (await Organizer().GetMatchForSessionAsync(_session, UserA)).Data!;
            Assert.Equal((true, false, true), (after.MyReady, after.CanReady, after.CheckIn!.ProReady));

            var staff = (await Organizer().GetMatchForSessionAsync(_session, _judge)).Data!;
            Assert.Equal(((string?)null, true, false), (staff.MySide, staff.IsStaff, staff.CanReady));

            int practice = await _harness.StartP2pSessionAsync(DebateSide.PRO);
            Assert.Null((await Organizer().GetMatchForSessionAsync(practice, UserA)).Data);
        }

        [Fact]
        public async Task RoomPresence_IsPushedToPlayersAndStaff()
        {
            _presence.Online[_session] = new[] { UserB, 999 };
            await Organizer().NotifyRoomPresenceAsync(_session);
            var sent = Assert.Single(_notifier.Events);
            Assert.Equal("CompetitionMatchPresence", sent.Name);
            Assert.Equal(new[] { UserA, UserB, Owner, _judge }.OrderBy(x => x), sent.UserIds.OrderBy(x => x));
            Assert.Contains("onlineUserIds", sent.Payload.ToString());

            int practice = await _harness.StartP2pSessionAsync(DebateSide.PRO);
            await Organizer().NotifyRoomPresenceAsync(practice);
            Assert.Single(_notifier.Events); // not a competition room
        }

        private CompetitionOrganizerService Organizer() => new(_harness.CreateContext(), _notifier, _presence);

        private async Task CheckInAsync(int userId)
        {
            var result = await new CompetitionTournamentService(_harness.CreateContext(), _notifier).CheckInAsync(_comp, _match, userId);
            Assert.True(result.Success, result.Message);
        }

        private void Seed()
        {
            using (var context = _harness.CreateContext())
            {
                var now = DateTime.UtcNow;
                var competition = new CompetitionEntity
                {
                    Title = "Cup", CreatedBy = Owner, CompetitionType = "INDIVIDUAL", Status = "Ongoing", MaxParticipants = 4,
                    RegistrationStart = now.AddDays(-3), RegistrationEnd = now.AddDays(-2), StartDate = now.AddDays(-1),
                };
                context.Competitions.Add(competition);
                context.Topics.Add(new Topic { TopicId = 1, Title = "Motion", IsActive = true });
                context.SaveChanges();
                _comp = competition.CompetitionId;
                context.CompetitionJudges.Add(new CompetitionJudge { CompetitionId = _comp, UserId = _judge });
                var round = new CompetitionRound { CompetitionId = _comp, RoundNumber = 1, RoundName = "Final", Status = "Ongoing" };
                context.CompetitionRounds.Add(round);
                context.SaveChanges();
                var match = new CompetitionMatch { CompetitionId = _comp, CompetitionRoundId = round.CompetitionRoundId, MatchNumber = 1, BracketPosition = 1, Status = "Ready", RowVersion = new byte[8], AssignedJudgeUserId = _judge };
                match.Participants.Add(new MatchParticipant { UserId = UserA, Side = "PRO" });
                match.Participants.Add(new MatchParticipant { UserId = UserB, Side = "CON" });
                context.CompetitionMatches.Add(match);
                context.SaveChanges();
                _match = match.CompetitionMatchId;
            }
            using (var context = _harness.CreateContext())
            {
                var prepared = new CompetitionDebateBridgeService(context, new DebateRepository(context), new CompetitionTeamRepository(context))
                    .PrepareMatchDebateAsync(Owner, _match, 1).GetAwaiter().GetResult();
                Assert.True(prepared.Success, prepared.Message);
                _session = prepared.Data!.SessionId;
            }
        }

        private sealed class FakePresence : IDebateRoomPresence
        {
            public Dictionary<int, int[]> Online { get; } = new();
            public IReadOnlyCollection<int> OnlineUserIds(int debateSessionId) => Online.TryGetValue(debateSessionId, out var ids) ? ids : Array.Empty<int>();
        }

        private sealed class RecordingNotifier : ICompetitionRealtimeNotifier
        {
            public List<(string Name, object Payload, IReadOnlyCollection<int> UserIds)> Events { get; } = new();

            public Task NotifyCompetitionStartedAsync(int competitionId, string title, DateTime plannedStartDate, DateTime startedAt,
                IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default) => Task.CompletedTask;

            public Task NotifyMatchEventAsync(string eventName, object payload, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default)
            {
                if (eventName != "CompetitionMatchCheckIn") Events.Add((eventName, payload, userIds));
                return Task.CompletedTask;
            }
        }
    }
}
