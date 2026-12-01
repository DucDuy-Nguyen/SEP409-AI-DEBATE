using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Repositories.Competition.Implementations;
using SystemService.DAL.Repositories.Competition.Interfaces;
using SystemService.DAL.Repositories.Identity.Implementations;
using SystemService.Tests.Debate;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer
{
    /// <summary>StartDate / registration dates are the planned schedule: the organiser may open, close and start early.</summary>
    public class CompetitionScheduleTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();
        private readonly RecordingNotifier _notifier = new();
        private const int Owner = Outsider;

        public void Dispose() => _harness.Dispose();

        [Fact]
        public async Task OpenRegistration_EarlyMovesTheStart_ButNotAfterTheDeadline()
        {
            var now = DateTime.UtcNow;
            int early = AddCompetition("Draft", registrationStart: now.AddDays(2), registrationEnd: now.AddDays(5), start: now.AddDays(7));
            var opened = await Service().OpenRegistrationAsync(early, Owner);
            Assert.True(opened.Success, opened.Message);
            var c = Load(early);
            Assert.Equal("OpenRegistration", c.Status);
            Assert.InRange(c.RegistrationStart, now.AddSeconds(-5), DateTime.UtcNow.AddSeconds(5));
            Assert.Equal(now.AddDays(5), c.RegistrationEnd);

            int late = AddCompetition("Draft", registrationStart: now.AddDays(-5), registrationEnd: now.AddDays(-1), start: now.AddDays(1));
            var refused = await Service().OpenRegistrationAsync(late, Owner);
            Assert.Equal(CompetitionErrorCodes.Conflict, refused.Errors);
            Assert.Contains("deadline", refused.Message);
        }

        [Fact]
        public async Task CloseRegistration_EarlyRecordsTheActualEnd()
        {
            var now = DateTime.UtcNow;
            int comp = AddCompetition("OpenRegistration", registrationStart: now.AddDays(-1), registrationEnd: now.AddDays(3), start: now.AddDays(5));
            Assert.True((await Service().CloseRegistrationAsync(comp, Owner)).Success);
            var c = Load(comp);
            Assert.Equal("RegistrationClosed", c.Status);
            Assert.InRange(c.RegistrationEnd, now.AddSeconds(-5), DateTime.UtcNow.AddSeconds(5));
            Assert.Equal(now.AddDays(5), c.StartDate); // the planned start is kept
        }

        [Fact]
        public async Task Start_BeforeThePlannedTime_RecordsStartedAt_AndTellsEveryone()
        {
            var now = DateTime.UtcNow;
            int comp = AddCompetition("RegistrationClosed", registrationStart: now.AddDays(-3), registrationEnd: now.AddDays(-1), start: now.AddDays(4));
            Register(comp, UserA);
            Register(comp, UserB);
            using (var context = _harness.CreateContext())
            {
                context.Users.Add(new SystemService.DAL.Entities.Identity.User { UserId = 50, FullName = "Judge", Email = "j@test.local", IsActive = true });
                context.CompetitionJudges.Add(new CompetitionJudge { CompetitionId = comp, UserId = 50 });
                context.SaveChanges();
            }
            using (var context = _harness.CreateContext())
                Assert.True((await new CompetitionTournamentService(context).GenerateBracketAsync(comp, Owner)).Success);

            var started = await Service().StartCompetitionAsync(comp, Owner);

            Assert.True(started.Success, started.Message);
            var c = Load(comp);
            Assert.Equal("Ongoing", c.Status);
            Assert.NotNull(c.StartedAt);
            Assert.True(c.StartedAt < c.StartDate);
            Assert.Contains("startedEarly = True", started.Data!.ToString());

            var sent = Assert.Single(_notifier.Sent);
            Assert.Equal((comp, "Cup"), (sent.CompetitionId, sent.Title));
            Assert.Equal(new[] { UserA, UserB, 50 }.OrderBy(x => x), sent.UserIds.OrderBy(x => x));
            Assert.Equal(c.StartedAt, sent.StartedAt);

            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().StartCompetitionAsync(comp, Owner)).Errors);
            Assert.Single(_notifier.Sent);
        }

        [Fact]
        public async Task Start_StillNeedsClosedRegistrationAndABracket()
        {
            var now = DateTime.UtcNow;
            int open = AddCompetition("OpenRegistration", registrationStart: now.AddDays(-1), registrationEnd: now.AddDays(1), start: now.AddDays(2));
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().StartCompetitionAsync(open, Owner)).Errors);
            int noBracket = AddCompetition("RegistrationClosed", registrationStart: now.AddDays(-2), registrationEnd: now.AddDays(-1), start: now.AddDays(2));
            Register(noBracket, UserA);
            Register(noBracket, UserB);
            var refused = await Service().StartCompetitionAsync(noBracket, Owner);
            Assert.Equal(CompetitionErrorCodes.Conflict, refused.Errors);
            Assert.Contains("bracket", refused.Message);
            Assert.Empty(_notifier.Sent);
        }

        private CompetitionService Service()
        {
            var context = _harness.CreateContext();
            return new CompetitionService(new InMemoryStartRepository(context), new DebateFormatRepository(context), new UserRepository(context),
                new CompetitionRegistrationRepository(context), new CompetitionTeamRepository(context), competitionNotifier: _notifier);
        }

        private CompetitionEntity Load(int id)
        {
            using var context = _harness.CreateContext();
            return context.Competitions.Single(c => c.CompetitionId == id);
        }

        private int AddCompetition(string status, DateTime registrationStart, DateTime registrationEnd, DateTime start)
        {
            using var context = _harness.CreateContext();
            var competition = new CompetitionEntity
            {
                Title = "Cup", CreatedBy = Owner, CompetitionType = "INDIVIDUAL", Status = status, MaxParticipants = 8,
                RegistrationStart = registrationStart, RegistrationEnd = registrationEnd, StartDate = start,
            };
            context.Competitions.Add(competition);
            context.SaveChanges();
            return competition.CompetitionId;
        }

        private void Register(int competitionId, int userId)
        {
            using var context = _harness.CreateContext();
            context.CompetitionRegistrations.Add(new CompetitionRegistration { CompetitionId = competitionId, UserId = userId, Status = "Approved" });
            context.SaveChanges();
        }

        private sealed class RecordingNotifier : ICompetitionRealtimeNotifier
        {
            public List<(int CompetitionId, string Title, DateTime Planned, DateTime StartedAt, IReadOnlyCollection<int> UserIds)> Sent { get; } = new();

            public Task NotifyCompetitionStartedAsync(int competitionId, string title, DateTime plannedStartDate, DateTime startedAt,
                IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default)
            {
                Sent.Add((competitionId, title, plannedStartDate, startedAt, userIds));
                return Task.CompletedTask;
            }

            public Task NotifyMatchEventAsync(string eventName, object payload, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken = default)
                => Task.CompletedTask;
        }

        /// <summary>The real repository, except the start: EF InMemory cannot run ExecuteUpdate, so it is done with tracking.</summary>
        private sealed class InMemoryStartRepository : ICompetitionRepository
        {
            private readonly SystemDbContext _context;
            private readonly CompetitionRepository _inner;

            public InMemoryStartRepository(SystemDbContext context) { _context = context; _inner = new CompetitionRepository(context); }

            public async Task<bool> StartWithReadyMatchesAsync(int competitionId, CancellationToken cancellationToken = default, DateTime? startedAt = null)
            {
                var competition = _context.Competitions.Single(c => c.CompetitionId == competitionId);
                if (competition.Status != "RegistrationClosed") return false;
                competition.Status = "Ongoing";
                competition.StartedAt = startedAt ?? DateTime.UtcNow;
                foreach (var match in _context.CompetitionMatches.Where(m => m.CompetitionId == competitionId && m.Status == "Scheduled" && m.Participants.Count == 2))
                    match.Status = "Ready";
                await _context.SaveChangesAsync(cancellationToken);
                return true;
            }

            public Task<CompetitionEntity?> GetByIdAsync(int id, CancellationToken ct = default) => _inner.GetByIdAsync(id, ct);
            public Task<CompetitionEntity?> GetDetailByIdAsync(int id, CancellationToken ct = default) => _inner.GetDetailByIdAsync(id, ct);
            public Task<List<CompetitionEntity>> GetListAsync(string? status, string? type, bool? isPublic, string? keyword, CancellationToken ct = default) => _inner.GetListAsync(status, type, isPublic, keyword, ct);
            public Task AddAsync(CompetitionEntity competition, CancellationToken ct = default) => _inner.AddAsync(competition, ct);
            public Task CreateWithJudgeAsync(CompetitionEntity competition, CompetitionJudge judge, CancellationToken ct = default) => _inner.CreateWithJudgeAsync(competition, judge, ct);
            public Task UpdateAsync(CompetitionEntity competition, CancellationToken ct = default) => _inner.UpdateAsync(competition, ct);
            public Task<bool> ExistsAsync(int id, CancellationToken ct = default) => _inner.ExistsAsync(id, ct);
            public Task<List<int>> GetMemberUserIdsAsync(int competitionId, CancellationToken ct = default) => _inner.GetMemberUserIdsAsync(competitionId, ct);
            public Task<bool> IsStaffAsync(int competitionId, int userId, CancellationToken ct = default) => _inner.IsStaffAsync(competitionId, userId, ct);
            public Task<List<CompetitionRound>> GetRoundsWithMatchesAsync(int competitionId, CancellationToken ct = default) => _inner.GetRoundsWithMatchesAsync(competitionId, ct);
        }
    }
}
