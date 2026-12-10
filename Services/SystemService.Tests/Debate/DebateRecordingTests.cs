using System.Text;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.Services.Debate.Implementations;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Entities.Identity;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Debate
{
    /// <summary>Argument recordings: the speaker uploads; organizer and judges replay; players only their own.</summary>
    public class DebateRecordingTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();
        private readonly MemoryStorage _storage = new();

        public void Dispose() => _harness.Dispose();

        [Fact]
        public async Task Upload_OnlyTheSpeaker_SupportedTypes_ReplacesThePrevious()
        {
            var (session, argument) = await SessionWithFirstArgumentAsync(); // UserA spoke first (PRO)

            Assert.Equal(DebateErrorCodes.NotParticipant, Code(await UploadAsync(UserB, session, argument, "video", "video/webm")));
            Assert.Equal(DebateErrorCodes.InvalidRequest, Code(await UploadAsync(UserA, session, argument, "video", "image/png")));
            Assert.Equal(DebateErrorCodes.InvalidRequest, Code(await UploadAsync(UserA, session, argument, "screen", "video/webm")));
            Assert.Equal(DebateErrorCodes.SessionNotFound, Code(await UploadAsync(UserA, session, 99999, "video", "video/webm")));

            var first = await UploadAsync(UserA, session, argument, "video", "video/webm;codecs=vp8,opus", "first");
            Assert.True(first.Success, first.Message);
            Assert.Equal(("video/webm", "PRO", 1, "opening"), (first.Data!.ContentType, first.Data.Side, first.Data.RoundNumber, first.Data.Stage));
            var second = await UploadAsync(UserA, session, argument, "video", "video/webm", "second");
            Assert.True(second.Success);
            Assert.Equal(first.Data.RecordingId, second.Data!.RecordingId); // same row, new file
            Assert.Single(_storage.Files); // the old file was deleted

            var opened = await Service().OpenAsync(UserA, second.Data.RecordingId);
            Assert.Equal("second", new StreamReader(opened.Data!.Stream).ReadToEnd());
        }

        [Fact]
        public async Task Competition_OrganizerAndMatchJudgeSeeAll_PlayersTheirOwn_OthersNothing()
        {
            var (session, argument) = await SessionWithFirstArgumentAsync();
            int owner = AddUser("Owner"), judge = AddUser("Judge"), panelJudge = AddUser("Panel Judge"), stranger = AddUser("Stranger");
            LinkToCompetition(session, owner, judge, panelJudge);
            var recording = (await UploadAsync(UserA, session, argument, "audio", "audio/webm")).Data!;

            foreach (var staff in new[] { owner, judge })
            {
                var list = await Service().ListAsync(staff, session);
                Assert.Equal("Learner A", Assert.Single(list.Data!).SpeakerName);
                Assert.True((await Service().OpenAsync(staff, recording.RecordingId)).Success);
            }
            Assert.Single((await Service().ListAsync(UserA, session)).Data!);
            Assert.Empty((await Service().ListAsync(UserB, session)).Data!); // the opponent: own recordings only
            Assert.Equal(DebateErrorCodes.NotParticipant, Code(await Service().OpenAsync(UserB, recording.RecordingId)));
            Assert.Equal(DebateErrorCodes.NotParticipant, Code(await Service().ListAsync(stranger, session)));
            Assert.Equal(DebateErrorCodes.NotParticipant, Code(await Service().ListAsync(panelJudge, session))); // on the panel, not on this match
        }

        [Fact]
        public async Task Practice_DebatersSeeAll()
        {
            var (session, argument) = await SessionWithFirstArgumentAsync();
            await UploadAsync(UserA, session, argument, "video", "video/mp4");
            Assert.Single((await Service().ListAsync(UserB, session)).Data!);
            Assert.Equal(DebateErrorCodes.NotParticipant, Code(await Service().ListAsync(Outsider, session)));
        }

        private DebateRecordingService Service() => new(_harness.CreateContext(), _storage);

        private Task<ApiResponse<SystemService.BLL.DTOs.Debate.DebateRecordingDto>> UploadAsync(
            int user, int session, int argument, string kind, string type, string body = "data")
        {
            var bytes = Encoding.UTF8.GetBytes(body);
            return Service().UploadAsync(user, session, argument, kind, type, bytes.Length, new MemoryStream(bytes), 30);
        }

        private static string? Code<T>(ApiResponse<T> r) => (r.Errors as ApiErrorDetail)?.Code;

        private async Task<(int Session, int Argument)> SessionWithFirstArgumentAsync()
        {
            int session = await _harness.StartP2pSessionAsync(DebateSide.PRO);
            ApiResponseAssert.Succeeds(await _harness.UserSubmitsAsync(UserA, session));
            using var context = _harness.CreateContext();
            int argument = context.Arguments.Where(a => a.Round.DebateSessionId == session).Select(a => a.ArgumentId).Single();
            return (session, argument);
        }

        private int AddUser(string name)
        {
            using var context = _harness.CreateContext();
            var user = new User { FullName = name, Email = $"{Guid.NewGuid():N}@test.local", IsActive = true };
            context.Users.Add(user);
            context.SaveChanges();
            return user.UserId;
        }

        /// <summary>A match of a competition by owner, judged by judge; panelJudge is on the panel but not on this match.</summary>
        private void LinkToCompetition(int session, int owner, int judge, int panelJudge)
        {
            using var context = _harness.CreateContext();
            var now = DateTime.UtcNow;
            var competition = new CompetitionEntity
            {
                Title = "Cup", CreatedBy = owner, CompetitionType = "INDIVIDUAL", Status = "Ongoing",
                RegistrationStart = now.AddDays(-3), RegistrationEnd = now.AddDays(-2), StartDate = now.AddDays(-1),
            };
            var round = new CompetitionRound { Competition = competition, RoundNumber = 1, RoundName = "Final", Status = "Ongoing" };
            context.CompetitionMatches.Add(new CompetitionMatch { Competition = competition, Round = round, DebateSessionId = session, MatchNumber = 1, Status = "Ongoing", RowVersion = new byte[8], AssignedJudgeUserId = judge });
            context.SaveChanges();
            context.CompetitionJudges.Add(new CompetitionJudge { CompetitionId = competition.CompetitionId, UserId = judge });
            context.CompetitionJudges.Add(new CompetitionJudge { CompetitionId = competition.CompetitionId, UserId = panelJudge });
            context.SaveChanges();
        }

        private sealed class MemoryStorage : IMediaStorage
        {
            public Dictionary<string, byte[]> Files { get; } = new();

            public async Task SaveAsync(string key, Stream content, CancellationToken ct = default)
            {
                using var buffer = new MemoryStream();
                await content.CopyToAsync(buffer, ct);
                Files[key] = buffer.ToArray();
            }

            public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
                => Task.FromResult<Stream?>(Files.TryGetValue(key, out var b) ? new MemoryStream(b) : null);

            public Task DeleteAsync(string key, CancellationToken ct = default)
            {
                Files.Remove(key);
                return Task.CompletedTask;
            }
        }
    }
}
