using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.Services.Debate.Implementations;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Repositories.Debate.Implementations;
using SystemService.DAL.Repositories.Identity.Implementations;
using static SystemService.Tests.Debate.DebateTestHarness;

namespace SystemService.Tests.Debate
{
    /// <summary>
    /// DebateService keeps "is this room public" in a static map keyed by session id, which tests running in parallel
    /// (each with its own in-memory database, so the same ids) overwrite: run this class on its own.
    /// </summary>
    [CollectionDefinition(nameof(PublicRoomMapCollection), DisableParallelization = true)]
    public class PublicRoomMapCollection { }

    /// <summary>The public user code (e.g. "47th5") in debate rooms, challenges and the public room list.</summary>
    [Collection(nameof(PublicRoomMapCollection))]
    public class UserCodeInDebateTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();

        public void Dispose() => _harness.Dispose();

        [Fact]
        public async Task AChallenge_CanTargetAUserByCode_AndShowsBothCodes()
        {
            using var context = _harness.CreateContext();
            var challenges = new DebateChallengeService(new DebateChallengeRepository(context), new DebateRepository(context), new UserRepository(context));

            var challenge = ApiResponseAssert.Succeeds(await challenges.CreateChallengeAsync(UserA, new CreateChallengeRequest
            {
                ChallengedUserCode = " " + CodeOf(UserB).ToUpperInvariant(),
                Topic = "Students should not have homework",
                Category = "education",
                ChallengerPreferredSide = DebateSide.PRO
            }));

            Assert.Equal((UserA, CodeOf(UserA)), (challenge.Challenger.UserId, challenge.Challenger.UserCode));
            Assert.Equal((UserB, CodeOf(UserB)), (challenge.Challenged.UserId, challenge.Challenged.UserCode));

            using var fresh = _harness.CreateContext();
            var lists = new DebateChallengeService(new DebateChallengeRepository(fresh), new DebateRepository(fresh), new UserRepository(fresh));
            var sent = Assert.Single(ApiResponseAssert.Succeeds(await lists.GetSentChallengesAsync(UserA)));
            var received = Assert.Single(ApiResponseAssert.Succeeds(await lists.GetReceivedChallengesAsync(UserB)));
            foreach (var c in new[] { sent, received })
                Assert.Equal((CodeOf(UserA), CodeOf(UserB)), (c.Challenger.UserCode, c.Challenged.UserCode));
        }

        [Fact]
        public async Task AChallenge_ToAnUnknownCode_OrToYourOwnCode_IsRefused()
        {
            using var context = _harness.CreateContext();
            var challenges = new DebateChallengeService(new DebateChallengeRepository(context), new DebateRepository(context), new UserRepository(context));
            CreateChallengeRequest To(string code) => new()
            {
                ChallengedUserCode = code, Topic = "Students should not have homework", Category = "education", ChallengerPreferredSide = DebateSide.PRO
            };

            Assert.False((await challenges.CreateChallengeAsync(UserA, To("zz99z"))).Success);
            Assert.False((await challenges.CreateChallengeAsync(UserA, To(CodeOf(UserA)))).Success);
        }

        [Fact]
        public async Task TheDebateRoom_ShowsEachDebatersCode_AndNoneForTheAi()
        {
            int p2p = await _harness.StartP2pSessionAsync(DebateSide.PRO);
            var room = ApiResponseAssert.Succeeds(await _harness.NewService().GetSessionDetailsAsync(UserA, p2p));
            Assert.Equal(new[] { CodeOf(UserA), CodeOf(UserB) }.OrderBy(c => c), room.Participants.Select(p => p.UserCode).OrderBy(c => c));

            int ai = await _harness.StartAiSessionAsync(DebateSide.PRO);
            var aiRoom = ApiResponseAssert.Succeeds(await _harness.NewService().GetSessionDetailsAsync(UserA, ai));
            Assert.Null(aiRoom.Participants.Single(p => p.IsAI).UserCode);
            Assert.Equal(CodeOf(UserA), aiRoom.Participants.Single(p => !p.IsAI).UserCode);
        }

        [Fact]
        public async Task ThePublicRoomList_ShowsTheHostsCode()
        {
            ApiResponseAssert.Succeeds(await _harness.NewService().CreateP2pSessionAsync(UserA, new CreateP2pSessionRequest
            {
                Category = "education", Title = "Motion", Topic = "Students should not have homework", UserSide = DebateSide.PRO, IsAI = false, IsPublic = true
            }));

            var rooms = ApiResponseAssert.Succeeds(await _harness.NewService().GetPublicRoomsAsync(null));
            Assert.Equal(CodeOf(UserA), Assert.Single(rooms).HostUserCode);
        }

        private string CodeOf(int userId)
        {
            using var context = _harness.CreateContext();
            return context.Users.Single(u => u.UserId == userId).UserCode!;
        }
    }
}
