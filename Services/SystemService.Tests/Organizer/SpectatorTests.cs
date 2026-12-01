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
    /// <summary>Who may watch a competition match room (hub JoinRoom, session details, transcript).</summary>
    public class SpectatorTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();
        private const int Owner = Outsider;
        private readonly int _judge, _stranger, _competitor;
        private int _comp, _session;

        public SpectatorTests()
        {
            _judge = AddUser("Judge");
            _stranger = AddUser("Stranger");
            _competitor = AddUser("Other competitor");
            Seed();
        }

        public void Dispose() => _harness.Dispose();

        [Theory]
        [InlineData(true, true, true, true)]    // spectators allowed, public: anyone signed in
        [InlineData(true, false, false, true)]  // spectators allowed, private: only people taking part
        [InlineData(false, true, false, false)] // spectators off: players and staff only
        public async Task Watching_FollowsTheCompetitionsOption(bool allowSpectators, bool isPublic, bool strangerMay, bool competitorMay)
        {
            Configure(allowSpectators, isPublic);
            Assert.Equal(strangerMay, await CanWatch(_stranger));
            Assert.Equal(competitorMay, await CanWatch(_competitor));
            foreach (var allowed in new[] { UserA, UserB, Owner, _judge })
                Assert.True(await CanWatch(allowed));
            Assert.False(await CanWatch(0)); // anonymous
        }

        [Fact]
        public async Task SessionDetailsAndTranscript_AreRefused_WhenWatchingIsNotAllowed()
        {
            Configure(allowSpectators: false, isPublic: true);
            var details = await _harness.NewService().GetSessionDetailsAsync(_stranger, _session);
            Assert.False(details.Success);
            Assert.Equal(SystemService.BLL.Common.Debate.DebateErrorCodes.NotParticipant, (details.Errors as SystemService.BLL.Common.Responses.ApiErrorDetail)?.Code);
            Assert.False((await _harness.NewService().GetTranscriptAsync(_stranger, _session)).Success);
            Assert.True((await _harness.NewService().GetSessionDetailsAsync(UserA, _session)).Success);
            Assert.True((await _harness.NewService().GetTranscriptAsync(_judge, _session)).Success);
        }

        // FBK-07: changing the session id in the URL must not open another debater's room or report.
        [Fact]
        public async Task PracticeRooms_OnlyTheirDebatersMayOpenThem()
        {
            int p2p = await _harness.StartP2pSessionAsync(DebateSide.PRO);
            int ai = await _harness.StartAiSessionAsync(DebateSide.PRO);

            foreach (var session in new[] { p2p, ai })
            {
                using (var context = _harness.CreateContext())
                    Assert.False(await new DebateRepository(context).CanWatchSessionAsync(session, _stranger));
                AssertNotParticipant((await _harness.NewService().GetSessionDetailsAsync(_stranger, session)).Errors);
                AssertNotParticipant((await _harness.NewService().GetTranscriptAsync(_stranger, session)).Errors);
                AssertNotParticipant((await _harness.NewService().GetSessionEvaluationAsync(_stranger, session)).Errors);
                Assert.True((await _harness.NewService().GetSessionDetailsAsync(UserA, session)).Success);
            }
            Assert.True((await _harness.NewService().GetSessionDetailsAsync(UserB, p2p)).Success);
            Assert.False((await _harness.NewService().GetSessionDetailsAsync(UserB, ai)).Success);
        }

        [Fact]
        public async Task WaitingP2pRoom_LobbyIsOpen_ButItsReportIsNot()
        {
            var created = await _harness.NewService().CreateP2pSessionAsync(UserA, new SystemService.BLL.DTOs.Debate.CreateP2pSessionRequest
            {
                Category = "education", Title = "Motion", Topic = "Students should not have homework",
                UserSide = DebateSide.PRO, IsAI = false
            });
            Assert.True(created.Success, created.Message);
            int session = created.Data!.SessionId;

            Assert.True((await _harness.NewService().GetSessionDetailsAsync(_stranger, session)).Success);
            Assert.False((await _harness.NewService().GetSessionDetailsAsync(0, session)).Success);
            AssertNotParticipant((await _harness.NewService().GetSessionEvaluationAsync(_stranger, session)).Errors);
        }

        private static void AssertNotParticipant(object? errors)
            => Assert.Equal(SystemService.BLL.Common.Debate.DebateErrorCodes.NotParticipant, (errors as SystemService.BLL.Common.Responses.ApiErrorDetail)?.Code);

        private async Task<bool> CanWatch(int userId)
        {
            using var context = _harness.CreateContext();
            return await new DebateRepository(context).CanWatchSessionAsync(_session, userId);
        }

        private void Configure(bool allowSpectators, bool isPublic)
        {
            using var context = _harness.CreateContext();
            var competition = context.Competitions.Single(c => c.CompetitionId == _comp);
            competition.AllowSpectators = allowSpectators;
            competition.IsPublic = isPublic;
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

        private void Seed()
        {
            int match;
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
                context.CompetitionRegistrations.Add(new CompetitionRegistration { CompetitionId = _comp, UserId = _competitor, Status = "Approved" });
                var round = new CompetitionRound { CompetitionId = _comp, RoundNumber = 1, RoundName = "Round 1", Status = "Ongoing" };
                context.CompetitionRounds.Add(round);
                context.SaveChanges();
                var m = new CompetitionMatch { CompetitionId = _comp, CompetitionRoundId = round.CompetitionRoundId, MatchNumber = 1, BracketPosition = 1, Status = "Ready", RowVersion = new byte[8] };
                m.Participants.Add(new MatchParticipant { UserId = UserA, Side = "PRO" });
                m.Participants.Add(new MatchParticipant { UserId = UserB, Side = "CON" });
                context.CompetitionMatches.Add(m);
                context.SaveChanges();
                match = m.CompetitionMatchId;
            }
            using (var context = _harness.CreateContext())
            {
                var prepared = new CompetitionDebateBridgeService(context, new DebateRepository(context), new CompetitionTeamRepository(context))
                    .PrepareMatchDebateAsync(Owner, match, 1).GetAwaiter().GetResult();
                Assert.True(prepared.Success, prepared.Message);
                _session = prepared.Data!.SessionId;
            }
        }
    }
}
