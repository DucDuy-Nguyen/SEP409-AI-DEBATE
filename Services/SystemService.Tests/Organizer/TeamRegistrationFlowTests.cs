using SystemService.BLL.DTOs.Competition.Team;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Repositories.Competition.Implementations;
using SystemService.DAL.Repositories.Identity.Implementations;
using SystemService.Tests.Debate;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer
{
    /// <summary>
    /// 2v2 team registration: the captain forms the team (invitations only), submits it once full,
    /// and the competition creator approves or rejects it. Join requests no longer exist.
    /// </summary>
    public class TeamRegistrationFlowTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();
        private const int Organizer = Outsider;
        private int _comp;

        public TeamRegistrationFlowTests()
        {
            using var context = _harness.CreateContext();
            var now = DateTime.UtcNow;
            var competition = new CompetitionEntity
            {
                Title = "2v2 Cup", CreatedBy = Organizer, CompetitionType = "TEAM", Status = "OpenRegistration", MaxParticipants = 8,
                RegistrationStart = now.AddDays(-1), RegistrationEnd = now.AddDays(2), StartDate = now.AddDays(3),
            };
            context.Competitions.Add(competition);
            context.SaveChanges();
            _comp = competition.CompetitionId;
        }

        public void Dispose() => _harness.Dispose();

        [Fact]
        public async Task FormSubmitApprove_TheTeamOnlyCountsOnceTheOrganizerApprovesIt()
        {
            int team = await CreateTeamAsync();
            Assert.Equal(CompetitionTeamStatuses.Forming, StatusOf(team));

            var tooEarly = await Teams().SubmitRegistrationAsync(_comp, team, UserA);
            Assert.False(tooEarly.Success);
            Assert.Contains("đủ 2 người", tooEarly.Message);

            await AddTeammateAsync(team);
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Teams().SubmitRegistrationAsync(_comp, team, UserB)).Errors);
            Assert.True((await Teams().SubmitRegistrationAsync(_comp, team, UserA)).Success);
            Assert.Equal(CompetitionTeamStatuses.Pending, StatusOf(team));
            Assert.False((await Teams().SubmitRegistrationAsync(_comp, team, UserA)).Success); // already waiting

            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Teams().ApproveTeamAsync(_comp, team, UserA)).Errors);
            var approved = await Teams().ApproveTeamAsync(_comp, team, Organizer);
            Assert.True(approved.Success, approved.Message);
            Assert.Equal(CompetitionTeamStatuses.Active, StatusOf(team));
            Assert.False((await Teams().ApproveTeamAsync(_comp, team, Organizer)).Success);
        }

        [Fact]
        public async Task ASubmittedTeam_CannotInviteAnyone()
        {
            int team = await CreateTeamAsync();
            await AddTeammateAsync(team);
            Assert.True((await Teams().LeaveTeamAsync(_comp, team, UserB)).Success);
            int third = AddUser("Third");
            await AddTeammateAsync(team, third);
            Assert.True((await Teams().SubmitRegistrationAsync(_comp, team, UserA)).Success);

            var invite = await Requests().SendInvitationAsync(_comp, team, UserA, new SendTeamInvitationRequest { UserId = UserB });
            Assert.False(invite.Success);
            Assert.Equal(CompetitionErrorCodes.Conflict, invite.Errors);
        }

        [Fact]
        public async Task ARejectedTeam_CanChangeItsRoster_AndSubmitAgain()
        {
            int team = await CreateTeamAsync();
            await AddTeammateAsync(team);
            Assert.True((await Teams().SubmitRegistrationAsync(_comp, team, UserA)).Success);

            Assert.True((await Teams().RejectTeamAsync(_comp, team, Organizer)).Success);
            Assert.Equal(CompetitionTeamStatuses.Rejected, StatusOf(team));

            Assert.True((await Teams().RemoveMemberAsync(_comp, team, UserB, UserA)).Success);
            await AddTeammateAsync(team, AddUser("Replacement"));
            Assert.True((await Teams().SubmitRegistrationAsync(_comp, team, UserA)).Success);
            Assert.Equal(CompetitionTeamStatuses.Pending, StatusOf(team));
        }

        [Fact]
        public async Task LosingTheTeammate_AfterSubmitOrApproval_SendsTheTeamBackToForming()
        {
            int team = await CreateTeamAsync();
            await AddTeammateAsync(team);
            Assert.True((await Teams().SubmitRegistrationAsync(_comp, team, UserA)).Success);
            Assert.True((await Teams().ApproveTeamAsync(_comp, team, Organizer)).Success);

            Assert.True((await Teams().LeaveTeamAsync(_comp, team, UserB)).Success);

            Assert.Equal(CompetitionTeamStatuses.Forming, StatusOf(team));
        }

        [Fact]
        public async Task AUserInATeamBeingFormed_CannotStartOrJoinAnotherTeam()
        {
            int team = await CreateTeamAsync();
            await AddTeammateAsync(team);

            var second = await Teams().CreateTeamAsync(_comp, UserB, new CreateCompetitionTeamRequest { TeamName = "Other" });
            Assert.False(second.Success);
        }

        // ---- organizer team management ----

        [Fact]
        public async Task TheOrganizer_SeesEveryTeamWithItsPlayersAndStatus()
        {
            int complete = await CreateTeamAsync();
            await AddTeammateAsync(complete);
            Assert.True((await Teams().SubmitRegistrationAsync(_comp, complete, UserA)).Success);
            int forming = AddUser("Captain 2");
            var second = await Teams().CreateTeamAsync(_comp, forming, new CreateCompetitionTeamRequest { TeamName = "B" });
            int invited = AddUser("Invited");
            Assert.True((await Requests().SendInvitationAsync(_comp, second.Data!.TeamId, forming, new SendTeamInvitationRequest { UserId = invited })).Success);

            var view = await Organizers().GetTeamsAsync(_comp, Organizer, null);

            Assert.True(view.Success, view.Message);
            Assert.Equal((4, 0, true, true), (view.Data!.Capacity, view.Data.ApprovedCount, view.Data.CanReview, view.Data.CanRemove));
            Assert.Equal(1, view.Data.Counts[CompetitionTeamStatuses.Pending]);
            Assert.Equal(1, view.Data.Counts[CompetitionTeamStatuses.Forming]);
            var a = view.Data.Teams.Single(t => t.TeamId == complete);
            Assert.Equal((UserA, UserB, true), (a.Captain.UserId, a.Member!.UserId, a.IsComplete));
            Assert.False(string.IsNullOrEmpty(a.Captain.UserCode));
            var b = view.Data.Teams.Single(t => t.TeamId == second.Data.TeamId);
            Assert.Equal((false, invited), (b.IsComplete, b.InvitedUser!.UserId));

            var pendingOnly = await Organizers().GetTeamsAsync(_comp, Organizer, "pending");
            Assert.Equal(complete, Assert.Single(pendingOnly.Data!.Teams).TeamId);
        }

        [Fact]
        public async Task OnlyStaff_SeeTheTeams_AndOnlyTheCreator_RemovesOne()
        {
            int team = await CreateTeamAsync();
            await AddTeammateAsync(team);

            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Organizers().GetTeamsAsync(_comp, UserA, null)).Errors);
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Organizers().RemoveTeamAsync(_comp, team, UserA)).Errors);

            Assert.True((await Organizers().RemoveTeamAsync(_comp, team, Organizer)).Success);
            Assert.Equal(CompetitionTeamStatuses.Removed, StatusOf(team));
            Assert.False((await Organizers().RemoveTeamAsync(_comp, team, Organizer)).Success);

            // the players are free to form another team
            var again = await Teams().CreateTeamAsync(_comp, UserB, new CreateCompetitionTeamRequest { TeamName = "New" });
            Assert.True(again.Success, again.Message);
        }

        private CompetitionOrganizerService Organizers() => new(_harness.CreateContext());

        private async Task<int> CreateTeamAsync()
        {
            var created = await Teams().CreateTeamAsync(_comp, UserA, new CreateCompetitionTeamRequest { TeamName = "A" });
            Assert.True(created.Success, created.Message);
            return created.Data!.TeamId;
        }

        private async Task AddTeammateAsync(int team, int userId = UserB)
        {
            var invite = await Requests().SendInvitationAsync(_comp, team, UserA, new SendTeamInvitationRequest { UserId = userId });
            Assert.True(invite.Success, invite.Message);
            var accepted = await Requests().AcceptInvitationAsync(_comp, invite.Data!.RequestId, userId);
            Assert.True(accepted.Success, accepted.Message);
        }

        private string StatusOf(int team)
        {
            using var context = _harness.CreateContext();
            return context.CompetitionTeams.Single(t => t.TeamId == team).Status;
        }

        private int AddUser(string name)
        {
            using var context = _harness.CreateContext();
            var user = new SystemService.DAL.Entities.Identity.User { FullName = name, Email = $"{Guid.NewGuid():N}@test.local", IsActive = true };
            context.Users.Add(user);
            context.SaveChanges();
            return user.UserId;
        }

        private CompetitionTeamService Teams()
        {
            var context = _harness.CreateContext();
            return new CompetitionTeamService(new CompetitionTeamRepository(context), new CompetitionRepository(context),
                new CompetitionRegistrationRepository(context), new UserRepository(context));
        }

        private CompetitionTeamRequestService Requests()
        {
            var context = _harness.CreateContext();
            return new CompetitionTeamRequestService(new CompetitionTeamRequestRepository(context), new CompetitionTeamRepository(context),
                new CompetitionRepository(context), new UserRepository(context));
        }
    }
}
