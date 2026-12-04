using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Management;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Repositories.Competition.Implementations;
using SystemService.DAL.Repositories.Identity.Implementations;
using SystemService.Tests.Debate;
using Xunit;
using static SystemService.Tests.Debate.ApiResponseAssert;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer
{
    /// <summary>The organizer uploads, replaces and removes the cover image; everyone sees it through imageUrl.</summary>
    public class CompetitionImageTests : IDisposable
    {
        private const int Organizer = Outsider;

        private static readonly byte[] Png = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4 };
        private static readonly byte[] Jpeg = { 0xFF, 0xD8, 0xFF, 0xE0, 5, 6, 7, 8 };
        private static readonly byte[] Webp = { 0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x45, 0x42, 0x50, 9 };

        private readonly DebateTestHarness _harness = new();
        private readonly MemoryStorage _storage = new();

        public void Dispose() => _harness.Dispose();

        private static void Fails<T>(ApiResponse<T> response, string code)
        {
            Assert.False(response.Success, response.Message);
            Assert.Equal(code, response.Errors);
        }

        private CompetitionImageService Images() => new(_harness.CreateContext(), _storage);

        private Task<ApiResponse<CompetitionImageResponse>> UploadAsync(int user, int competitionId, string type, byte[] bytes, long? length = null)
            => Images().UploadAsync(user, competitionId, type, length ?? bytes.Length, new MemoryStream(bytes));

        private int AddCompetition(bool blocked = false)
        {
            using var context = _harness.CreateContext();
            var now = DateTime.UtcNow;
            var competition = new CompetitionEntity
            {
                Title = "Cup", CreatedBy = Organizer, CompetitionType = "INDIVIDUAL", Status = "OpenRegistration",
                ApprovalStatus = CompetitionApprovalStatuses.Approved, IsBlocked = blocked,
                RegistrationStart = now.AddDays(-1), RegistrationEnd = now.AddDays(5), StartDate = now.AddDays(7),
            };
            context.Competitions.Add(competition);
            context.SaveChanges();
            return competition.CompetitionId;
        }

        private CompetitionService Competitions()
        {
            var context = _harness.CreateContext();
            return new CompetitionService(new CompetitionRepository(context), new DebateFormatRepository(context), new UserRepository(context),
                new CompetitionRegistrationRepository(context), new CompetitionTeamRepository(context));
        }

        [Fact]
        public async Task Organizer_UploadsReplacesAndRemoves_ImageUrlFollowsAndOldFilesAreDeleted()
        {
            int id = AddCompetition();

            var first = Succeeds(await UploadAsync(Organizer, id, "image/png", Png));
            Assert.StartsWith($"/api/competitions/{id}/image?v=", first.ImageUrl);
            var firstKey = Assert.Single(_storage.Files.Keys);
            Assert.StartsWith($"competitions/{id}/image/", firstKey);
            Assert.EndsWith(".png", firstKey);

            // Shown in the detail and in the public list
            var detail = Succeeds(await Competitions().GetByIdAsync(id, default, UserA));
            Assert.Equal(first.ImageUrl, detail.ImageUrl);
            var row = Assert.Single(Succeeds(await Competitions().GetListAsync(new CompetitionQueryRequest())), c => c.CompetitionId == id);
            Assert.Equal(first.ImageUrl, row.ImageUrl);

            var open = Succeeds(await Images().OpenAsync(id));
            Assert.Equal("image/png", open.ContentType);
            using (var read = new MemoryStream()) { await open.Stream.CopyToAsync(read); Assert.Equal(Png, read.ToArray()); }

            // Replace: a new URL version, the old file is gone
            await Task.Delay(5);
            var second = Succeeds(await UploadAsync(Organizer, id, "image/webp", Webp));
            Assert.NotEqual(first.ImageUrl, second.ImageUrl);
            var secondKey = Assert.Single(_storage.Files.Keys);
            Assert.NotEqual(firstKey, secondKey);
            Assert.EndsWith(".webp", secondKey);
            Assert.Equal("image/webp", Succeeds(await Images().OpenAsync(id)).ContentType);

            // Remove
            var removed = Succeeds(await Images().DeleteAsync(Organizer, false, id));
            Assert.Null(removed.ImageUrl);
            Assert.Empty(_storage.Files);
            Assert.Null(Succeeds(await Competitions().GetByIdAsync(id, default, UserA)).ImageUrl);
            Fails(await Images().OpenAsync(id), CompetitionErrorCodes.NotFound);
        }

        [Fact]
        public async Task OnlyTheOrganizerUploads_AdminMayRemove_BlockedCompetitionIsFrozenAndHidden()
        {
            int id = AddCompetition();
            Fails(await UploadAsync(UserA, id, "image/png", Png), CompetitionErrorCodes.Forbidden);
            Fails(await UploadAsync(Organizer, 9999, "image/png", Png), CompetitionErrorCodes.NotFound);
            Assert.Empty(_storage.Files);

            Succeeds(await UploadAsync(Organizer, id, "image/jpeg", Jpeg));
            Fails(await Images().DeleteAsync(UserA, false, id), CompetitionErrorCodes.Forbidden);
            Assert.Null(Succeeds(await Images().DeleteAsync(UserA, true, id)).ImageUrl); // admin moderation
            Assert.Empty(_storage.Files);

            int blocked = AddCompetition(blocked: true);
            Fails(await UploadAsync(Organizer, blocked, "image/png", Png), CompetitionErrorCodes.Conflict);
            using (var context = _harness.CreateContext())
            {
                var c = context.Competitions.Single(x => x.CompetitionId == blocked);
                c.ImageKey = "competitions/x/image/old.png";
                c.ImageContentType = "image/png";
                context.SaveChanges();
            }
            _storage.Files["competitions/x/image/old.png"] = Png;
            Fails(await Images().OpenAsync(blocked), CompetitionErrorCodes.NotFound);
        }

        [Theory]
        [InlineData("image/gif")]       // not accepted
        [InlineData("application/pdf")] // not an image
        public async Task RejectsOtherTypes(string type)
        {
            int id = AddCompetition();
            Fails(await UploadAsync(Organizer, id, type, Png), CompetitionErrorCodes.BadRequest);
            Assert.Empty(_storage.Files);
        }

        [Fact]
        public async Task RejectsSpoofedContent_EmptyOrTooLargeFiles_AndLengthMismatch()
        {
            int id = AddCompetition();
            Fails(await UploadAsync(Organizer, id, "image/png", Jpeg), CompetitionErrorCodes.BadRequest);  // declared PNG, is JPEG
            Fails(await UploadAsync(Organizer, id, "image/webp", Png), CompetitionErrorCodes.BadRequest);
            Fails(await UploadAsync(Organizer, id, "image/png", Array.Empty<byte>()), CompetitionErrorCodes.BadRequest);
            Fails(await UploadAsync(Organizer, id, "image/png", Png, CompetitionImages.MaxBytes + 1), CompetitionErrorCodes.BadRequest);
            Fails(await UploadAsync(Organizer, id, "image/png", Png, Png.Length + 1), CompetitionErrorCodes.BadRequest);
            Assert.Empty(_storage.Files);
            Assert.Null(Succeeds(await Competitions().GetByIdAsync(id, default, Organizer)).ImageUrl);
        }

        [Fact]
        public void UrlOf_IsNullWithoutImage_AndVersionedByUploadTime()
        {
            Assert.Null(CompetitionImages.UrlOf(1, null, DateTime.UtcNow));
            var at = new DateTime(2026, 12, 4, 8, 0, 0, DateTimeKind.Utc);
            Assert.Equal($"/api/competitions/7/image?v={at.Ticks}", CompetitionImages.UrlOf(7, "k", at));
        }

        private sealed class MemoryStorage : IMediaStorage
        {
            public Dictionary<string, byte[]> Files { get; } = new();

            public async Task SaveAsync(string key, Stream content, CancellationToken ct = default)
            {
                using var buffer = new MemoryStream();
                await content.CopyToAsync(buffer, ct);
                lock (Files) Files[key] = buffer.ToArray();
            }

            public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
                => Task.FromResult<Stream?>(Files.TryGetValue(key, out var b) ? new MemoryStream(b) : null);

            public Task DeleteAsync(string key, CancellationToken ct = default)
            {
                lock (Files) Files.Remove(key);
                return Task.CompletedTask;
            }
        }
    }
}
