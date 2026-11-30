using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Debate.Implementations;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Repositories.Competition.Implementations;
using SystemService.DAL.Repositories.Debate.Implementations;
using SystemService.DAL.Repositories.Identity.Implementations;
using SystemService.Tests.Debate;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer
{
    /// <summary>"CompetitionMatchStatusChanged" reaches the players, the organizer and the judges when a match changes state.</summary>
    public class MatchStatusEventTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();
        private readonly Recorder _events = new();
        private const int Owner = Outsider;
        private int _comp, _match, _session;

        public MatchStatusEventTests() => Seed();

        public void Dispose() => _harness.Dispose();

        [Fact]
        public async Task Start_SendsOngoing_ToPlayersAndOrganizer()
        {
            foreach (var player in new[] { UserA, UserB })
                Assert.True((await new CompetitionTournamentService(_harness.CreateContext()).CheckInAsync(_comp, _match, player)).Success);

            using var context = _harness.CreateContext();
            var service = new DebateService(new DebateRepository(context), new UserRepository(context), competitionNotifier: _events);
            var started = await service.StartDebateSessionAsync(Owner, _session);
            Assert.True(started.Success, started.Message);

            var e = Assert.Single(_events.Sent, x => x.Name == "CompetitionMatchStatusChanged");
            Assert.Contains("status = Ongoing", e.Payload.ToString());
            Assert.Equal(new[] { UserA, UserB, Owner }.OrderBy(x => x), e.UserIds.OrderBy(x => x));
        }

        [Fact]
        public async Task Forfeit_SendsCompleted()
        {
            var result = await new CompetitionTournamentService(_harness.CreateContext(), _events).ForfeitMatchAsync(_comp, _match, Owner, "CON", "Vắng mặt");
            Assert.True(result.Success, result.Message);
            var e = Assert.Single(_events.Sent, x => x.Name == "CompetitionMatchStatusChanged");
            Assert.Contains("status = Completed", e.Payload.ToString());
            Assert.Contains($"winnerUserId = {UserA}", e.Payload.ToString());
        }

        [Fact]
        public async Task PracticeRooms_SendNothing()
        {
            int practice = await _harness.StartP2pSessionAsync(SystemService.DAL.Entities.Debate.Enums.DebateSide.PRO);
            using var context = _harness.CreateContext();
            Assert.Null(await new DebateRepository(context).GetCompetitionMatchAudienceAsync(practice));
        }

        private void Seed()
        {
            using (var context = _harness.CreateContext())
            {
                var now = DateTime.UtcNow;
                var competition = new CompetitionEntity
                {
                    Title = "Cup", CreatedBy = Owner, CompetitionType = "INDIVIDUAL", Status = "Ongoing", MaxParticipants = 2,
                    RegistrationStart = now.AddDays(-3), RegistrationEnd = now.AddDays(-2), StartDate = now.AddDays(-1),
                };
                context.Competitions.Add(competition);
                context.Topics.Add(new Topic { TopicId = 1, Title = "Motion", IsActive = true });
                context.SaveChanges();
                _comp = competition.CompetitionId;
                var round = new CompetitionRound { CompetitionId = _comp, RoundNumber = 1, RoundName = "Final", Status = "Ongoing" };
                context.CompetitionRounds.Add(round);
                context.SaveChanges();
                var m = new CompetitionMatch { CompetitionId = _comp, CompetitionRoundId = round.CompetitionRoundId, MatchNumber = 1, BracketPosition = 1, Status = "Ready", RowVersion = new byte[8] };
                m.Participants.Add(new MatchParticipant { UserId = UserA, Side = "PRO" });
                m.Participants.Add(new MatchParticipant { UserId = UserB, Side = "CON" });
                context.CompetitionMatches.Add(m);
                context.SaveChanges();
                _match = m.CompetitionMatchId;
            }
            using (var context = _harness.CreateContext())
            {
                var prepared = new CompetitionDebateBridgeService(context, new DebateRepository(context), new CompetitionTeamRepository(context))
                    .PrepareMatchDebateAsync(Owner, _match, 1).GetAwaiter().GetResult();
                Assert.True(prepared.Success, prepared.Message);
                _session = prepared.Data!.SessionId;
            }
        }

        private sealed class Recorder : ICompetitionRealtimeNotifier
        {
            public List<(string Name, object Payload, IReadOnlyCollection<int> UserIds)> Sent { get; } = new();

            public Task NotifyCompetitionStartedAsync(int competitionId, string title, DateTime plannedStartDate, DateTime startedAt,
                IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default) => Task.CompletedTask;

            public Task NotifyMatchEventAsync(string eventName, object payload, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default)
            {
                Sent.Add((eventName, payload, userIds));
                return Task.CompletedTask;
            }
        }
    }
}
