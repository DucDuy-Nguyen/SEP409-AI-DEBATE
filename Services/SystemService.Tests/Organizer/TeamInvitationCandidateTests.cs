using SystemService.BLL.Services.Competition.Implementations;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Repositories.Competition.Implementations;
using SystemService.DAL.Repositories.Identity.Implementations;
using SystemService.Tests.Debate;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer
{
    /// <summary>A 2v2 captain finds the teammate to invite by name or by user id.</summary>
    public class TeamInvitationCandidateTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();
        private const int Organizer = Outsider;
        private readonly int _binh, _binh2, _judge, _admin, _inactive, _otherCaptain, _pending;
        private int _comp, _team;

        public TeamInvitationCandidateTests()
        {
            _binh = AddUser("Nguyễn Văn Bình");
            _binh2 = AddUser("Trần Bình An");
            _judge = AddUser("Bình Giám Khảo");
            _admin = AddUser("Admin Bình", role: "Admin");
            _inactive = AddUser("Bình Bị Khoá", active: false);
            _otherCaptain = AddUser("Bình Đội Khác");
            _pending = AddUser("Lê Văn Chờ");
            Seed();
        }

        public void Dispose() => _harness.Dispose();

        [Fact]
        public async Task ByName_FindsOnlyUsersWhoCanStillBeInvited()
        {
            var result = await Search("bình", UserA);

            Assert.True(result.Success, result.Message);
            Assert.Equal(new[] { _binh, _binh2 }.OrderBy(x => x), result.Data!.Select(c => c.UserId).OrderBy(x => x));
            Assert.Contains(result.Data!, c => c.FullName == "Nguyễn Văn Bình");
        }

        [Fact]
        public async Task ById_FindsThatUser_AndFlagsAPendingInvitation()
        {
            var result = await Search(_pending.ToString(), UserA);

            var first = Assert.Single(result.Data!);
            Assert.Equal((_pending, "Lê Văn Chờ", true), (first.UserId, first.FullName, first.HasPendingRequest));
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        [InlineData(null)]
        public async Task EmptyKeyword_ReturnsNothing(string? keyword)
        {
            var result = await Search(keyword, UserA);
            Assert.True(result.Success);
            Assert.Empty(result.Data!);
        }

        [Fact]
        public async Task OnlyTheCaptain_MaySearch()
        {
            Assert.False((await Search("bình", UserB)).Success);
        }

        [Fact]
        public async Task TheCaptainAndTheOrganizer_AreNotCandidates()
        {
            Assert.Empty((await Search(UserA.ToString(), UserA)).Data!);
            Assert.Empty((await Search(Organizer.ToString(), UserA)).Data!);
        }

        // ---- one pending invitation per team ----

        [Fact]
        public async Task WhileAnInvitationIsPending_NoOtherCanBeSent_UntilTheCaptainCancelsIt()
        {
            var waiting = (await NewService().GetTeamPendingInvitationAsync(_comp, _team, UserA)).Data!;
            Assert.Equal(_pending, waiting.UserId);

            var blocked = await Invite(_binh);
            Assert.False(blocked.Success);
            Assert.Contains("hủy lời mời", blocked.Message);
            Assert.All((await Search("bình", UserA)).Data!, c => Assert.False(c.CanInvite));

            Assert.True((await NewService().CancelInvitationAsync(_comp, _team, waiting.RequestId, UserA)).Success);
            Assert.Null((await NewService().GetTeamPendingInvitationAsync(_comp, _team, UserA)).Data);
            Assert.All((await Search("bình", UserA)).Data!, c => Assert.True(c.CanInvite));

            Assert.True((await Invite(_binh)).Success);
            Assert.False((await Invite(_binh2)).Success);
            Assert.Equal(_binh, (await NewService().GetTeamPendingInvitationAsync(_comp, _team, UserA)).Data!.UserId);
        }

        [Fact]
        public async Task OnlyTheCaptain_CancelsAPendingInvitation_Once()
        {
            long requestId = (await NewService().GetTeamPendingInvitationAsync(_comp, _team, UserA)).Data!.RequestId;

            Assert.False((await NewService().CancelInvitationAsync(_comp, _team, requestId, UserB)).Success);
            Assert.False((await NewService().GetTeamPendingInvitationAsync(_comp, _team, UserB)).Success);
            Assert.True((await NewService().CancelInvitationAsync(_comp, _team, requestId, UserA)).Success);
            Assert.False((await NewService().CancelInvitationAsync(_comp, _team, requestId, UserA)).Success);
        }

        // ---- public user code ----

        [Fact]
        public void EveryNewUser_GetsAUniqueFiveCharacterCode_WithLettersAndDigits()
        {
            using var context = _harness.CreateContext();
            var codes = context.Users.Select(u => u.UserCode).ToList();

            Assert.All(codes, c => Assert.True(UserCodes.IsValid(c), $"invalid code '{c}'"));
            Assert.Equal(codes.Count, codes.Distinct().Count());
            Assert.All(Enumerable.Range(0, 500).Select(_ => UserCodes.Generate()), c => Assert.True(UserCodes.IsValid(c)));
        }

        [Fact]
        public async Task UsersAddedThroughANavigation_OrInBulk_AlsoGetDistinctCodes()
        {
            using (var context = _harness.CreateContext())
            {
                var role = new Role { RoleName = "Graph" };
                for (int i = 0; i < 50; i++)
                    role.UserRoles.Add(new UserRole { User = new User { FullName = $"Graph {i}", Email = $"g{i}-{Guid.NewGuid():N}@test.local" } });
                context.Roles.Add(role);
                await context.SaveChangesAsync();
            }
            using (var context = _harness.CreateContext())
            {
                context.Users.Add(new User { FullName = "Sync", Email = $"{Guid.NewGuid():N}@test.local" });
                context.SaveChanges();
            }

            using var check = _harness.CreateContext();
            var codes = check.Users.Select(u => u.UserCode).ToList();
            Assert.All(codes, c => Assert.True(UserCodes.IsValid(c), $"invalid code '{c}'"));
            Assert.Equal(codes.Count, codes.Distinct().Count());
        }

        [Fact]
        public async Task TheCaptain_FindsAndInvitesAUser_ByTheirCode_InAnyCase()
        {
            string code = CodeOf(_binh);
            var found = Assert.Single((await Search(code.ToUpperInvariant(), UserA)).Data!);
            Assert.Equal((_binh, code), (found.UserId, found.UserCode));

            long pending = (await NewService().GetTeamPendingInvitationAsync(_comp, _team, UserA)).Data!.RequestId;
            Assert.True((await NewService().CancelInvitationAsync(_comp, _team, pending, UserA)).Success);

            var sent = await NewService().SendInvitationAsync(_comp, _team, UserA,
                new SystemService.BLL.DTOs.Competition.Team.SendTeamInvitationRequest { UserCode = " " + code.ToUpperInvariant() + " " });
            Assert.True(sent.Success, sent.Message);
            Assert.Equal((_binh, code), (sent.Data!.UserId, sent.Data.UserCode));
        }

        [Fact]
        public async Task AnUnknownCode_IsRefused()
        {
            var sent = await NewService().SendInvitationAsync(_comp, _team, UserA,
                new SystemService.BLL.DTOs.Competition.Team.SendTeamInvitationRequest { UserCode = "zz99z" });
            Assert.False(sent.Success);
        }

        private string CodeOf(int userId)
        {
            using var context = _harness.CreateContext();
            return context.Users.Single(u => u.UserId == userId).UserCode!;
        }

        private Task<SystemService.BLL.Common.Responses.ApiResponse<SystemService.BLL.DTOs.Competition.Team.CompetitionTeamRequestResponse>> Invite(int userId)
            => NewService().SendInvitationAsync(_comp, _team, UserA, new SystemService.BLL.DTOs.Competition.Team.SendTeamInvitationRequest { UserId = userId });

        private Task<SystemService.BLL.Common.Responses.ApiResponse<List<SystemService.BLL.DTOs.Competition.Team.TeamInvitationCandidateResponse>>> Search(string? q, int caller)
            => NewService().SearchInvitationCandidatesAsync(_comp, _team, caller, q);

        private CompetitionTeamRequestService NewService()
        {
            var context = _harness.CreateContext();
            return new CompetitionTeamRequestService(
                new CompetitionTeamRequestRepository(context),
                new CompetitionTeamRepository(context),
                new CompetitionRepository(context),
                new UserRepository(context));
        }

        private int AddUser(string name, string? role = null, bool active = true)
        {
            using var context = _harness.CreateContext();
            var user = new User { FullName = name, Email = $"{Guid.NewGuid():N}@test.local", IsActive = active };
            if (role != null)
            {
                var r = context.Roles.FirstOrDefault(x => x.RoleName == role) ?? new Role { RoleName = role };
                user.UserRoles.Add(new UserRole { Role = r });
            }
            context.Users.Add(user);
            context.SaveChanges();
            return user.UserId;
        }

        private void Seed()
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

            context.CompetitionJudges.Add(new CompetitionJudge { CompetitionId = _comp, UserId = _judge });
            var team = new CompetitionTeam { CompetitionId = _comp, TeamName = "A", CaptainUserId = UserA, Status = CompetitionTeamStatuses.Forming };
            context.CompetitionTeams.Add(team);
            context.CompetitionTeams.Add(new CompetitionTeam { CompetitionId = _comp, TeamName = "B", CaptainUserId = _otherCaptain, Status = CompetitionTeamStatuses.Forming });
            context.SaveChanges();
            _team = team.TeamId;

            context.CompetitionTeamRequests.Add(new CompetitionTeamRequest
            {
                TeamId = _team, UserId = _pending, CreatedByUserId = UserA, RequestType = "Invitation", Status = "Pending", CreatedAt = now
            });
            context.SaveChanges();
        }
    }
}
