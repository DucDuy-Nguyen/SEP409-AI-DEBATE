using SystemService.BLL.DTOs.Competition.Participation;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.DAL.Entities.Competition;
using SystemService.Tests.Debate;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer
{
    /// <summary>GET api/me/competitions: the competitions a learner entered, active ones and history, with their matches.</summary>
    public class CompetitionParticipationServiceTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();

        public void Dispose() => _harness.Dispose();

        [Fact]
        public async Task ListsEntries_WithMatches_Results_AndScopes()
        {
            // Won the semi-final and the final
            int won = AddCompetition("Completed");
            Register(won, UserA, "Approved");
            Register(won, UserB, "Approved");
            int round1 = AddRound(won, 1);
            int round2 = AddRound(won, 2);
            int final = AddMatch(won, round2, "Completed", (UserA, null, "PRO", 8m), (Outsider, null, "CON", 6m), winnerUser: UserA);
            AddMatch(won, round1, "Completed", (UserA, null, "PRO", 7m), (UserB, null, "CON", 5m), winnerUser: UserA, next: final);

            int ongoing = AddCompetition("Ongoing");
            Register(ongoing, UserA, "Approved");
            int ready = AddMatch(ongoing, AddRound(ongoing, 1), "Ready", (UserA, null, "CON", null), (UserB, null, "PRO", null));

            int pending = AddCompetition("OpenRegistration");
            Register(pending, UserA, "Pending");
            int rejected = AddCompetition("OpenRegistration");
            Register(rejected, UserA, "Rejected");
            AddCompetition("OpenRegistration"); // not entered

            // TEAM: A is a member of B's team, which lost its first match
            int team = AddCompetition("Ongoing", "TEAM");
            int myTeam = AddTeam(team, "Team B", captain: UserB, member: UserA);
            int otherTeam = AddTeam(team, "Team O", captain: Outsider, member: null);
            AddMatch(team, AddRound(team, 1), "Completed", (null, myTeam, "PRO", 4m), (null, otherTeam, "CON", 9m), winnerTeam: otherTeam);

            var all = await GetAsync(UserA, null);
            Assert.Equal(5, all.Count);
            Assert.Equal(new[] { false, false, false, true, true }, all.Select(c => c.IsHistory)); // active ones first

            var champion = all.Single(c => c.CompetitionId == won);
            Assert.Equal(("Champion", true, 2, 2, 0, 2, 2), (champion.Result, champion.IsHistory, champion.MatchesPlayed, champion.Wins, champion.Losses, champion.ReachedRound, champion.TotalRounds));
            Assert.Equal(new[] { 1, 2 }, champion.Matches.Select(m => m.RoundNumber));
            Assert.Equal(("Won", "Learner B", 7m, 5m), (champion.Matches[0].Outcome, champion.Matches[0].OpponentName, champion.Matches[0].MyScore, champion.Matches[0].OpponentScore));
            Assert.Null(champion.CurrentMatch);

            var active = all.Single(c => c.CompetitionId == ongoing);
            Assert.Equal(("Active", false, ready, "Pending", "CON"), (active.Result, active.IsHistory, active.CurrentMatch!.MatchId, active.CurrentMatch.Outcome, active.CurrentMatch.Side));
            Assert.Equal("Pending", all.Single(c => c.CompetitionId == pending).Result);
            Assert.Equal(("Rejected", true), (all.Single(c => c.CompetitionId == rejected).Result, all.Single(c => c.CompetitionId == rejected).IsHistory));

            var teamEntry = all.Single(c => c.CompetitionId == team);
            // knocked out, but the competition goes on: it stays with the active ones
            Assert.Equal(("Eliminated", false, "Team B", false, "Lost", "Team O"),
                (teamEntry.Result, teamEntry.IsHistory, teamEntry.TeamName, teamEntry.IsCaptain, teamEntry.Matches.Single().Outcome, teamEntry.Matches.Single().OpponentName));

            Assert.Equal(new[] { ongoing, pending, team }.OrderBy(i => i), (await GetAsync(UserA, "active")).Select(c => c.CompetitionId).OrderBy(i => i));
            Assert.Equal(new[] { won, rejected }.OrderBy(i => i), (await GetAsync(UserA, "HISTORY")).Select(c => c.CompetitionId).OrderBy(i => i));

            // once it is over, it moves to the history
            using (var context = _harness.CreateContext())
            {
                context.Competitions.Single(c => c.CompetitionId == team).Status = "Completed";
                context.SaveChanges();
            }
            Assert.Equal(new[] { won, rejected, team }.OrderBy(i => i), (await GetAsync(UserA, "history")).Select(c => c.CompetitionId).OrderBy(i => i));

            // B: eliminated in the first, captain in the TEAM competition
            var b = await GetAsync(UserB, null);
            Assert.Equal("Eliminated", b.Single(c => c.CompetitionId == won).Result);
            Assert.True(b.Single(c => c.CompetitionId == team).IsCaptain);
        }

        [Fact]
        public async Task UnknownScope_IsABadRequest_AndNoEntries_IsEmpty()
        {
            var bad = await new CompetitionParticipationService(_harness.CreateContext()).GetMyCompetitionsAsync(UserA, new() { Scope = "soon" });
            Assert.Equal(CompetitionErrorCodes.BadRequest, bad.Errors);
            Assert.Empty(await GetAsync(Outsider, "all"));
        }

        private async Task<List<MyCompetitionDto>> GetAsync(int userId, string? scope)
        {
            using var context = _harness.CreateContext();
            var result = await new CompetitionParticipationService(context).GetMyCompetitionsAsync(userId, new MyCompetitionsQuery { Scope = scope });
            Assert.True(result.Success, result.Message);
            return result.Data!;
        }

        private int AddCompetition(string status, string type = "INDIVIDUAL")
        {
            using var context = _harness.CreateContext();
            var now = DateTime.UtcNow;
            var competition = new CompetitionEntity
            {
                Title = $"Cup {status}", CreatedBy = Outsider, CompetitionType = type, Status = status,
                RegistrationStart = now.AddDays(-3), RegistrationEnd = now.AddDays(-2), StartDate = now.AddDays(-1),
            };
            context.Competitions.Add(competition);
            context.SaveChanges();
            return competition.CompetitionId;
        }

        private void Register(int competitionId, int userId, string status)
        {
            using var context = _harness.CreateContext();
            context.CompetitionRegistrations.Add(new CompetitionRegistration { CompetitionId = competitionId, UserId = userId, Status = status });
            context.SaveChanges();
        }

        private int AddTeam(int competitionId, string name, int captain, int? member)
        {
            using var context = _harness.CreateContext();
            var team = new CompetitionTeam { CompetitionId = competitionId, TeamName = name, CaptainUserId = captain, Status = "Active" };
            if (member.HasValue) team.TeamMembers.Add(new CompetitionTeamMember { UserId = member.Value });
            context.CompetitionTeams.Add(team);
            context.SaveChanges();
            return team.TeamId;
        }

        private int AddRound(int competitionId, int number)
        {
            using var context = _harness.CreateContext();
            var round = new CompetitionRound { CompetitionId = competitionId, RoundNumber = number, RoundName = $"Round {number}" };
            context.CompetitionRounds.Add(round);
            context.SaveChanges();
            return round.CompetitionRoundId;
        }

        private int AddMatch(int competitionId, int roundId, string status,
            (int? user, int? team, string side, decimal? score) first, (int? user, int? team, string side, decimal? score) second,
            int? winnerUser = null, int? winnerTeam = null, int? next = null)
        {
            using var context = _harness.CreateContext();
            var match = new CompetitionMatch
            {
                CompetitionId = competitionId, CompetitionRoundId = roundId, MatchNumber = 1, Status = status,
                WinnerUserId = winnerUser, WinnerTeamId = winnerTeam, NextMatchId = next,
            };
            foreach (var p in new[] { first, second })
                match.Participants.Add(new MatchParticipant { UserId = p.user, TeamId = p.team, Side = p.side, FinalScore = p.score });
            context.CompetitionMatches.Add(match);
            context.SaveChanges();
            return match.CompetitionMatchId;
        }
    }
}
