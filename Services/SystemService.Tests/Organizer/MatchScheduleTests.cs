using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Repositories.Competition.Implementations;
using SystemService.DAL.Repositories.Debate.Implementations;
using SystemService.Tests.Debate;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer
{
    /// <summary>Match schedule, the "can start" flag of the organiser queue, and the players' notifications.</summary>
    public class MatchScheduleTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();
        private readonly RecordingNotifier _notifier = new();
        private const int Owner = Outsider;

        public void Dispose() => _harness.Dispose();

        [Fact]
        public async Task Schedule_OwnerOnly_FutureOnly_NotifiesThePlayers_AndShowsEverywhere()
        {
            var (comp, match) = Seed("Ready");
            var when = DateTime.UtcNow.AddDays(1).AddSeconds(-DateTime.UtcNow.Second);

            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Organizer().ScheduleMatchAsync(comp, match, UserA, when)).Errors);
            Assert.Equal(CompetitionErrorCodes.BadRequest, (await Organizer().ScheduleMatchAsync(comp, match, Owner, DateTime.UtcNow.AddHours(-1))).Errors);
            Assert.Equal(CompetitionErrorCodes.NotFound, (await Organizer().ScheduleMatchAsync(comp, 9999, Owner, when)).Errors);

            var set = await Organizer().ScheduleMatchAsync(comp, match, Owner, when);
            Assert.True(set.Success, set.Message);
            Assert.Equal(when, set.Data!.ScheduledAt);
            var sent = Assert.Single(_notifier.Events);
            Assert.Equal("CompetitionMatchScheduled", sent.Name);
            Assert.Equal(new[] { UserA, UserB }, sent.UserIds.OrderBy(x => x));

            using (var context = _harness.CreateContext())
            {
                var bracket = await new CompetitionTournamentService(context).GetBracketAsync(comp, default, Owner);
                Assert.Equal(when, bracket.Data!.Rounds[0].Matches.Single().ScheduledAt);
                var detail = await new CompetitionTournamentService(context).GetMatchDetailAsync(comp, match, Owner);
                Assert.Equal(when, detail.Data!.ScheduledAt);
            }
            using (var context = _harness.CreateContext())
            {
                var mine = await new CompetitionParticipationService(context).GetMyCompetitionsAsync(UserA, null);
                Assert.Equal(when, mine.Data!.Single().Matches.Single().ScheduledAt);
            }

            var cleared = await Organizer().ScheduleMatchAsync(comp, match, Owner, null);
            Assert.True(cleared.Success, cleared.Message);
            Assert.Null(cleared.Data!.ScheduledAt);

            var (_, done) = Seed("Completed", competitionId: comp);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Organizer().ScheduleMatchAsync(comp, done, Owner, when)).Errors);
        }

        [Fact]
        public async Task PreparingTheDebate_NotifiesThePlayers_AndTheQueueOffersStart()
        {
            var (comp, match) = Seed("Ready");
            var queued = (await Organizer().GetMatchesToJudgeAsync(Owner, new())).Data!.Single();
            Assert.False(queued.CanStart);

            using (var context = _harness.CreateContext())
            {
                var bridge = new CompetitionDebateBridgeService(context, new DebateRepository(context), new CompetitionTeamRepository(context), _notifier);
                var prepared = await bridge.PrepareMatchDebateAsync(Owner, match, 1);
                Assert.True(prepared.Success, prepared.Message);
            }

            var ready = Assert.Single(_notifier.Events);
            Assert.Equal("CompetitionMatchReady", ready.Name);
            Assert.Equal(new[] { UserA, UserB, Owner }, ready.UserIds.OrderBy(x => x));
            Assert.DoesNotContain("Motion", ready.Payload.ToString()); // the topic stays secret until the players are ready

            var row = (await Organizer().GetMatchesToJudgeAsync(Owner, new())).Data!.Single();
            Assert.False(row.CanStart); // nobody checked in yet
            Assert.Equal("Waiting", row.DebateSessionStatus);
            Assert.NotNull(row.DebateSessionId);
            Assert.Equal((false, false), (row.CheckIn!.ProReady, row.CheckIn.ConReady));

            foreach (var player in new[] { UserA, UserB })
                using (var context = _harness.CreateContext())
                    Assert.True((await new CompetitionTournamentService(context).CheckInAsync(comp, match, player)).Success);
            Assert.True((await Organizer().GetMatchesToJudgeAsync(Owner, new())).Data!.Single().CanStart);
        }

        [Fact]
        public async Task Queue_ListsScheduledMatchesToo_SortedByTime()
        {
            var (comp, later) = Seed("Scheduled");
            var (_, sooner) = Seed("Ready", competitionId: comp);
            Assert.True((await Organizer().ScheduleMatchAsync(comp, later, Owner, DateTime.UtcNow.AddDays(2))).Success);
            Assert.True((await Organizer().ScheduleMatchAsync(comp, sooner, Owner, DateTime.UtcNow.AddDays(1))).Success);

            var queue = (await Organizer().GetMatchesToJudgeAsync(Owner, new())).Data!;
            Assert.Equal(new[] { sooner, later }, queue.Select(m => m.MatchId));
        }

        private CompetitionOrganizerService Organizer() => new(_harness.CreateContext(), _notifier);

        private (int Competition, int Match) Seed(string matchStatus, int? competitionId = null)
        {
            using var context = _harness.CreateContext();
            int comp = competitionId ?? 0;
            if (competitionId == null)
            {
                var now = DateTime.UtcNow;
                var competition = new CompetitionEntity
                {
                    Title = "Cup", CreatedBy = Owner, CompetitionType = "INDIVIDUAL", Status = "Ongoing", MaxParticipants = 8,
                    RegistrationStart = now.AddDays(-3), RegistrationEnd = now.AddDays(-2), StartDate = now.AddDays(-1),
                };
                context.Competitions.Add(competition);
                if (!context.Topics.Any(t => t.TopicId == 1))
                    context.Topics.Add(new Topic { TopicId = 1, Title = "Motion: homework should be banned", IsActive = true });
                context.SaveChanges();
                comp = competition.CompetitionId;
                context.CompetitionRegistrations.AddRange(
                    new CompetitionRegistration { CompetitionId = comp, UserId = UserA, Status = "Approved" },
                    new CompetitionRegistration { CompetitionId = comp, UserId = UserB, Status = "Approved" });
            }
            var round = context.CompetitionRounds.FirstOrDefault(r => r.CompetitionId == comp)
                ?? context.CompetitionRounds.Add(new CompetitionRound { CompetitionId = comp, RoundNumber = 1, RoundName = "Round 1", Status = "Ongoing" }).Entity;
            context.SaveChanges();
            var match = new CompetitionMatch
            {
                CompetitionId = comp, CompetitionRoundId = round.CompetitionRoundId, MatchNumber = 1,
                BracketPosition = context.CompetitionMatches.Count(m => m.CompetitionId == comp) + 1, Status = matchStatus, RowVersion = new byte[8],
            };
            match.Participants.Add(new MatchParticipant { UserId = UserA, Side = "PRO" });
            match.Participants.Add(new MatchParticipant { UserId = UserB, Side = "CON" });
            context.CompetitionMatches.Add(match);
            context.SaveChanges();
            return (comp, match.CompetitionMatchId);
        }

        private sealed class RecordingNotifier : ICompetitionRealtimeNotifier
        {
            public List<(string Name, object Payload, IReadOnlyCollection<int> UserIds)> Events { get; } = new();

            public Task NotifyCompetitionStartedAsync(int competitionId, string title, DateTime plannedStartDate, DateTime startedAt,
                IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default) => Task.CompletedTask;

            public Task NotifyMatchEventAsync(string eventName, object payload, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default)
            {
                Events.Add((eventName, payload, userIds));
                return Task.CompletedTask;
            }
        }
    }
}
