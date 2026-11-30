using SystemService.BLL.DTOs.Competition.Tournament;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Identity;
using SystemService.Tests.Debate;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer
{
    /// <summary>GET bracket: names on every seat, and a preview tree before the draw (?preview=true).</summary>
    public class BracketViewTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();
        private readonly int _owner;

        public BracketViewTests() => _owner = AddUser("Owner");

        public void Dispose() => _harness.Dispose();

        [Fact]
        public async Task Preview_BeforeTheDraw_SizesTheTree_MarksByes_AndListsEntrants()
        {
            int comp = AddCompetition("OpenRegistration");
            var players = new[] { UserA, UserB, Outsider, AddUser("D"), AddUser("E") };
            foreach (var user in players) Register(comp, user, "Approved");
            Register(comp, AddUser("Waiting"), "Pending");

            var plain = await GetAsync(comp, preview: false);
            Assert.False(plain.IsPreview);
            Assert.Empty(plain.Rounds); // unchanged default: no bracket = no rounds

            var preview = await GetAsync(comp, preview: true);
            Assert.True(preview.IsPreview);
            Assert.Equal((8, 5, "OpenRegistration"), (preview.BracketSize, preview.EntrantCount, preview.CompetitionStatus));
            Assert.Equal(new[] { "Round 1", "Round 2", "Final" }, preview.Rounds.Select(r => r.RoundName));
            Assert.Equal(new[] { 4, 2, 1 }, preview.Rounds.Select(r => r.Matches.Count));
            Assert.Equal(players, preview.Entrants!.Select(e => e.UserId!.Value));
            Assert.Equal("Learner A", preview.Entrants![0].DisplayName);

            var seats = preview.Rounds[0].Matches.SelectMany(m => new[] { m.Pro!, m.Con! }).ToList();
            Assert.Equal(3, seats.Count(s => s.Kind == "Bye"));
            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, seats.Where(s => s.Kind == "Draw").Select(s => s.Seed!.Value).OrderBy(x => x));
            Assert.DoesNotContain(preview.Rounds[0].Matches, m => m.Pro!.Kind == "Bye" && m.Con!.Kind == "Bye");
            Assert.All(preview.Rounds.Skip(1).SelectMany(r => r.Matches), m => Assert.Equal(("TBD", "TBD"), (m.Pro!.Kind, m.Con!.Kind)));
            Assert.All(preview.Rounds.SelectMany(r => r.Matches), m => Assert.Equal(0, m.MatchId));
        }

        [Fact]
        public async Task GeneratedBracket_ShowsNamesSeedsByes_AndWinnersSlots()
        {
            int comp = AddCompetition("RegistrationClosed");
            foreach (var user in new[] { UserA, UserB, Outsider }) Register(comp, user, "Approved");
            using (var context = _harness.CreateContext())
            {
                var generated = await new CompetitionTournamentService(context).GenerateBracketAsync(comp, _owner);
                Assert.True(generated.Success, generated.Message);
            }

            var bracket = await GetAsync(comp, preview: true); // a real bracket ignores the preview flag
            Assert.False(bracket.IsPreview);
            Assert.Equal((4, 3), (bracket.BracketSize, bracket.EntrantCount));
            Assert.Equal(new[] { 1, 2, 3 }, bracket.Entrants!.Select(e => e.Seed!.Value));
            Assert.Equal(new[] { "Learner A", "Learner B", "Outsider" }, bracket.Entrants!.Select(e => e.DisplayName).OrderBy(n => n));

            var round1 = bracket.Rounds[0].Matches;
            var bye = Assert.Single(round1, m => m.Status == "Bye");
            var byeSeats = new[] { bye.Pro!, bye.Con! };
            Assert.Single(byeSeats, s => s.Kind == "Bye");
            var byeWinner = byeSeats.Single(s => s.Kind == "Entrant");
            Assert.Equal(1, byeWinner.Seed); // top seed gets the BYE
            Assert.True(byeWinner.IsWinner);

            var played = round1.Single(m => m.Status != "Bye");
            Assert.Equal(("Entrant", "Entrant"), (played.Pro!.Kind, played.Con!.Kind));
            Assert.NotNull(played.Pro.Entrant!.DisplayName);

            var final = Assert.Single(bracket.Rounds[1].Matches);
            Assert.Equal("Final", bracket.Rounds[1].RoundName);
            var finalSeats = new[] { final.Pro!, final.Con! };
            Assert.Equal(byeWinner.Entrant!.UserId, finalSeats.Single(s => s.Kind == "Entrant").Entrant!.UserId);
            Assert.Single(finalSeats, s => s.Kind == "TBD");
            Assert.Null(bracket.Champion);
        }

        [Theory]
        [InlineData("Ongoing")]
        [InlineData("Completed")]
        [InlineData("Cancelled")]
        public async Task NoPreview_OnceTheCompetitionHasStartedOrEnded(string status)
        {
            int comp = AddCompetition(status);
            Register(comp, UserA, "Approved");
            Register(comp, UserB, "Approved");
            var bracket = await GetAsync(comp, preview: true);
            Assert.False(bracket.IsPreview);
            Assert.Empty(bracket.Rounds);
        }

        [Fact]
        public async Task PreviewEntrants_AreNotPlaced_TheirSeedIsUnknownUntilTheDraw()
        {
            int comp = AddCompetition("RegistrationClosed");
            Register(comp, UserA, "Approved");
            Register(comp, UserB, "Approved");
            var preview = await GetAsync(comp, preview: true);
            Assert.All(preview.Entrants!, e => Assert.Null(e.Seed));
            Assert.All(preview.Rounds[0].Matches.SelectMany(m => new[] { m.Pro!, m.Con! }), s => Assert.Null(s.Entrant));
        }

        [Fact]
        public async Task TeamPreview_ShowsTeamNames_CaptainFirst()
        {
            int comp = AddCompetition("OpenRegistration", "TEAM");
            using (var context = _harness.CreateContext())
            {
                var team = new CompetitionTeam { CompetitionId = comp, TeamName = "Owls", CaptainUserId = UserB, Status = "Active" };
                team.TeamMembers.Add(new CompetitionTeamMember { UserId = UserA });
                context.CompetitionTeams.AddRange(team,
                    new CompetitionTeam { CompetitionId = comp, TeamName = "Gone", CaptainUserId = Outsider, Status = "Withdrawn" });
                context.SaveChanges();
            }

            var preview = await GetAsync(comp, preview: true);
            var owls = Assert.Single(preview.Entrants!);
            Assert.Equal(("Owls", (int?)null), (owls.DisplayName, owls.UserId));
            Assert.Equal(new[] { UserB, UserA }, owls.Members.Select(m => m.UserId));
            Assert.Equal((2, 1), (preview.BracketSize, preview.EntrantCount));
        }

        [Fact]
        public async Task ManualSeats_AreUsedAsPlaced_EmptySeatIsABye()
        {
            int comp = AddCompetition("RegistrationClosed");
            foreach (var user in new[] { UserA, UserB, Outsider }) Register(comp, user, "Approved");

            var seats = new List<BracketSeatInput?> { Seat(UserB), null, Seat(Outsider), Seat(UserA) };
            using (var context = _harness.CreateContext())
            {
                var created = await new CompetitionTournamentService(context).GenerateBracketAsync(comp, _owner, default, seats);
                Assert.True(created.Success, created.Message);
            }

            var bracket = await GetAsync(comp, preview: false);
            var round1 = bracket.Rounds[0].Matches;
            Assert.Equal(("Bye", UserB, "Bye"), (round1[0].Status, round1[0].Pro!.Entrant!.UserId!.Value, round1[0].Con!.Kind));
            Assert.Equal((Outsider, UserA), (round1[1].Pro!.Entrant!.UserId!.Value, round1[1].Con!.Entrant!.UserId!.Value));
            Assert.Equal(new[] { 1, 2, 3 }, new[] { round1[0].Pro!.Seed!.Value, round1[1].Pro!.Seed!.Value, round1[1].Con!.Seed!.Value });
            var final = bracket.Rounds[1].Matches.Single();
            Assert.Equal((UserB, "TBD"), (final.Pro!.Entrant!.UserId!.Value, final.Con!.Kind)); // B got the BYE
        }

        [Fact]
        public async Task ManualSeats_AreValidated()
        {
            int comp = AddCompetition("RegistrationClosed");
            var five = new[] { UserA, UserB, Outsider, AddUser("D"), AddUser("E") };
            foreach (var user in five) Register(comp, user, "Approved");
            int pending = AddUser("Pending");
            Register(comp, pending, "Pending");

            async Task<string> Fails(List<BracketSeatInput?> seats)
            {
                using var context = _harness.CreateContext();
                var result = await new CompetitionTournamentService(context).GenerateBracketAsync(comp, _owner, default, seats);
                Assert.False(result.Success);
                Assert.Equal(SystemService.BLL.Services.Competition.CompetitionErrorCodes.BadRequest, result.Errors);
                return result.Message;
            }
            List<BracketSeatInput?> Seats(params int?[] users) => users.Select(u => u.HasValue ? Seat(u.Value) : null).ToList();

            Assert.Contains("exactly 8", await Fails(Seats(five[0], five[1], five[2], five[3], five[4], null)));
            Assert.Contains("two empty seats", await Fails(Seats(five[0], five[1], five[2], five[3], five[4], null, null, null)));
            Assert.Contains("placed twice", await Fails(Seats(five[0], five[0], five[1], null, five[2], null, five[3], null)));
            Assert.Contains("not an eligible", await Fails(Seats(five[0], pending, five[1], null, five[2], null, five[3], five[4])));
            Assert.Contains("4 of 5", await Fails(Seats(five[0], null, five[1], null, five[2], null, five[3], null)));
            var teamSeat = Seats(five[0], null, five[1], null, five[2], null, five[3], five[4]);
            teamSeat[1] = new BracketSeatInput { TeamId = 9 };
            Assert.Contains("UserId only", await Fails(teamSeat));

            using var check = _harness.CreateContext();
            Assert.False(check.CompetitionRounds.Any(r => r.CompetitionId == comp)); // nothing was created
        }

        [Fact]
        public async Task DeleteBracket_AllowsPlacingAgain_OnlyBeforeAnyDebate()
        {
            int comp = AddCompetition("RegistrationClosed");
            foreach (var user in new[] { UserA, UserB }) Register(comp, user, "Approved");
            CompetitionTournamentService Service() => new(_harness.CreateContext());

            Assert.True((await Service().GenerateBracketAsync(comp, _owner)).Success);
            Assert.Equal(SystemService.BLL.Services.Competition.CompetitionErrorCodes.Forbidden, (await Service().DeleteBracketAsync(comp, UserA)).Errors);
            var reset = await Service().DeleteBracketAsync(comp, _owner);
            Assert.True(reset.Success, reset.Message);
            Assert.Empty((await GetAsync(comp, preview: false)).Rounds);
            Assert.Equal(SystemService.BLL.Services.Competition.CompetitionErrorCodes.NotFound, (await Service().DeleteBracketAsync(comp, _owner)).Errors);

            // Placed again by hand, then a debate is prepared: no more reset
            var placed = await Service().GenerateBracketAsync(comp, _owner, default, new List<BracketSeatInput?> { Seat(UserB), Seat(UserA) });
            Assert.True(placed.Success, placed.Message);
            using (var context = _harness.CreateContext())
            {
                context.CompetitionMatches.Single(m => m.CompetitionId == comp).DebateSessionId = 777;
                context.SaveChanges();
            }
            Assert.Equal(SystemService.BLL.Services.Competition.CompetitionErrorCodes.Conflict, (await Service().DeleteBracketAsync(comp, _owner)).Errors);

            int started = AddCompetition("Ongoing");
            Assert.Equal(SystemService.BLL.Services.Competition.CompetitionErrorCodes.Conflict, (await Service().DeleteBracketAsync(started, _owner)).Errors);
        }

        private static BracketSeatInput Seat(int userId) => new() { UserId = userId };

        private async Task<BracketResponse> GetAsync(int competitionId, bool preview)
        {
            using var context = _harness.CreateContext();
            var result = await new CompetitionTournamentService(context).GetBracketAsync(competitionId, default, _owner, preview);
            Assert.True(result.Success, result.Message);
            return result.Data!;
        }

        private int AddUser(string name)
        {
            using var context = _harness.CreateContext();
            var user = new User { FullName = name, Email = $"{Guid.NewGuid():N}@test.local", IsActive = true };
            context.Users.Add(user);
            context.SaveChanges();
            return user.UserId;
        }

        private int AddCompetition(string status, string type = "INDIVIDUAL")
        {
            using var context = _harness.CreateContext();
            var now = DateTime.UtcNow;
            var competition = new CompetitionEntity
            {
                Title = "Cup", CreatedBy = _owner, CompetitionType = type, Status = status, MaxParticipants = 16,
                RegistrationStart = now.AddDays(-2), RegistrationEnd = now.AddDays(-1), StartDate = now.AddDays(1),
            };
            context.Competitions.Add(competition);
            context.SaveChanges();
            return competition.CompetitionId;
        }

        private void Register(int competitionId, int userId, string status)
        {
            using var context = _harness.CreateContext();
            context.CompetitionRegistrations.Add(new CompetitionRegistration
            {
                CompetitionId = competitionId, UserId = userId, Status = status, RegisteredAt = DateTime.UtcNow.AddMinutes(userId),
            });
            context.SaveChanges();
        }
    }
}
