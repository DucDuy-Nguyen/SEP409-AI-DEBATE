using SystemService.BLL.Common.Debate;
using SystemService.BLL.DTOs.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using static SystemService.Tests.Debate.DebateTestHarness;

namespace SystemService.Tests.Debate
{
    public class SessionScoringPresetTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();

        public void Dispose() => _harness.Dispose();

        [Theory]
        [InlineData("logic", "logic")]
        [InlineData("  EVIDENCE ", "evidence")]
        [InlineData("persuasion", "persuasion")]
        public async Task ChosenPreset_IsStoredNormalised_AndReturned(string chosen, string expected)
        {
            var created = ApiResponseAssert.Succeeds(await CreateAsync(chosen));
            var details = ApiResponseAssert.Succeeds(await _harness.NewService().GetSessionDetailsAsync(UserA, created.SessionId));

            Assert.Equal(expected, created.ScoringPreset);
            Assert.Equal(expected, details.ScoringPreset);
            Assert.Equal(expected, _harness.LoadSession(created.SessionId).ScoringPreset);
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("balanced")]
        [InlineData("Balanced")]
        public async Task NothingOrBalanced_StoresNull_AndReturnsBalanced(string? chosen)
        {
            var created = ApiResponseAssert.Succeeds(await CreateAsync(chosen));

            Assert.Equal(ScoringPresets.Balanced, created.ScoringPreset);
            Assert.Null(_harness.LoadSession(created.SessionId).ScoringPreset);
        }

        [Fact]
        public async Task UnknownPreset_IsRejected_AndNoSessionIsMade()
        {
            var result = await CreateAsync("speed");

            Assert.False(result.Success);
            Assert.Equal(ScoringPresets.InvalidMessage, result.Message);
            using var context = _harness.CreateContext();
            Assert.Empty(context.DebateSessions);
        }

        [Fact]
        public async Task NonAiSession_FromTheSameEndpoint_DoesNotStoreIt()
        {
            var created = ApiResponseAssert.Succeeds(await CreateAsync("logic", isAi: false));

            Assert.Null(_harness.LoadSession(created.SessionId).ScoringPreset);
            Assert.Equal(ScoringPresets.Balanced, created.ScoringPreset);
        }

        private Task<SystemService.BLL.Common.Responses.ApiResponse<DebateSessionResponse>> CreateAsync(string? preset, bool isAi = true)
        {
            return _harness.NewService().CreateAiPracticeSessionAsync(UserA, new CreateAiPracticeSessionRequest
            {
                Category = "education",
                Title = "Luật AI",
                Topic = "Mô tả",
                UserSide = DebateSide.PRO,
                IsAI = isAi,
                ScoringPreset = preset
            });
        }
    }
}
