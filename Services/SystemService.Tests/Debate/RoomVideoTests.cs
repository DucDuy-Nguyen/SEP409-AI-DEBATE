using SystemService.BLL.Common.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Repositories.Debate.Implementations;
using static SystemService.Tests.Debate.DebateTestHarness;

namespace SystemService.Tests.Debate
{
    /// <summary>Room video signalling rules: debaters publish, viewers in the room receive, no viewer-to-viewer link.</summary>
    public class RoomVideoTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();

        public void Dispose() => _harness.Dispose();

        [Theory]
        [InlineData("request", false, true, null)]          // viewer asks a debater for the stream
        [InlineData("offer", true, false, null)]            // debater sends it
        [InlineData("ice", false, true, null)]
        [InlineData("answer", true, true, null)]            // debater <-> debater
        [InlineData("hangup", false, true, null)]
        [InlineData("offer", false, false, DebateErrorCodes.NotParticipant)] // viewer <-> viewer
        [InlineData("hello", true, true, DebateErrorCodes.InvalidRequest)]
        public void Authorize_ByRole(string type, bool callerIsDebater, bool targetIsDebater, string? expected)
            => Assert.Equal(expected, RoomVideo.Authorize(type, 100, 1, 2, true, true, callerIsDebater, targetIsDebater));

        [Fact]
        public void Authorize_BothEndsMustBeInTheRoom_NoSelf_PayloadLimited()
        {
            Assert.Equal(DebateErrorCodes.NotParticipant, RoomVideo.Authorize("offer", 10, 1, 2, false, true, true, false));
            Assert.Equal(DebateErrorCodes.NotParticipant, RoomVideo.Authorize("offer", 10, 1, 2, true, false, true, false));
            Assert.Equal(DebateErrorCodes.InvalidRequest, RoomVideo.Authorize("offer", 10, 1, 1, true, true, true, true));
            Assert.Equal(DebateErrorCodes.InvalidRequest, RoomVideo.Authorize("offer", RoomVideo.MaxPayloadLength + 1, 1, 2, true, true, true, false));
            Assert.Null(RoomVideo.Authorize("offer", RoomVideo.MaxPayloadLength, 1, 2, true, true, true, false));
        }

        [Fact]
        public async Task Debaters_AreTheHumanParticipants()
        {
            int session = await _harness.StartP2pSessionAsync(DebateSide.PRO); // UserA, UserB
            using var context = _harness.CreateContext();
            var debaters = await new DebateRepository(context).GetDebaterUserIdsAsync(session);
            Assert.Equal(new[] { UserA, UserB }, debaters.OrderBy(x => x));
        }
    }
}
