using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Repositories.Competition.Implementations;
using SystemService.DAL.Repositories.Debate.Implementations;
using SystemService.DAL.Repositories.Identity.Implementations;

namespace SystemService.Tests.Organizer
{
    public class CompetitionCoverImageTests : IDisposable
    {
        private readonly string _dbName = $"CoverImgTests_{Guid.NewGuid():N}";
        private readonly List<SystemDbContext> _contexts = new();

        private const int OwnerId = 10;
        private const int OtherUserId = 11;

        private sealed class InMemoryMediaStorage : IMediaStorage
        {
            public Dictionary<string, byte[]> Files { get; } = new();

            public async Task SaveAsync(string key, Stream content, CancellationToken ct = default)
            {
                using var ms = new MemoryStream();
                await content.CopyToAsync(ms, ct);
                Files[key] = ms.ToArray();
            }

            public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
            {
                return Task.FromResult<Stream?>(Files.TryGetValue(key, out var bytes) ? new MemoryStream(bytes) : null);
            }

            public Task DeleteAsync(string key, CancellationToken ct = default)
            {
                Files.Remove(key);
                return Task.CompletedTask;
            }
        }

        public CompetitionCoverImageTests()
        {
            using var ctx = CreateContext();
            ctx.Users.AddRange(
                new User { UserId = OwnerId, FullName = "Owner", Email = "owner@test.local", IsActive = true },
                new User { UserId = OtherUserId, FullName = "Other", Email = "other@test.local", IsActive = true });
            ctx.Competitions.Add(new SystemService.DAL.Entities.Competition.Competition
            {
                CompetitionId = 71,
                Title = "Longgggg",
                CreatedBy = OwnerId,
                CompetitionType = "INDIVIDUAL",
                MaxParticipants = 16,
                RegistrationStart = DateTime.UtcNow.AddDays(1),
                RegistrationEnd = DateTime.UtcNow.AddDays(2),
                StartDate = DateTime.UtcNow.AddDays(3),
                Status = "Draft",
                ApprovalStatus = CompetitionApprovalStatuses.NotSubmitted,
                IsPublic = true
            });
            ctx.SaveChanges();
        }

        public void Dispose()
        {
            foreach (var c in _contexts) c.Dispose();
        }

        private SystemDbContext CreateContext()
        {
            var opts = new DbContextOptionsBuilder<SystemDbContext>()
                .UseInMemoryDatabase(_dbName)
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            var ctx = new SystemDbContext(opts);
            _contexts.Add(ctx);
            return ctx;
        }

        private static CompetitionService CreateService(SystemDbContext ctx) =>
            new(
                new CompetitionRepository(ctx),
                new DebateFormatRepository(ctx),
                new UserRepository(ctx),
                new CompetitionRegistrationRepository(ctx),
                new CompetitionTeamRepository(ctx),
                null,
                null,
                ctx);

        private static CompetitionImageService CreateImageService(SystemDbContext ctx, IMediaStorage storage) =>
            new(ctx, storage);

        private static MemoryStream BuildFakePng(int totalBytes)
        {
            var data = new byte[Math.Max(16, totalBytes)];
            data[0] = 0x89; data[1] = 0x50; data[2] = 0x4E; data[3] = 0x47;
            data[4] = 0x0D; data[5] = 0x0A; data[6] = 0x1A; data[7] = 0x0A;
            return new MemoryStream(data);
        }

        [Fact]
        public async Task Upload_Valid5Point45MbPng_SavesToStorageAndDatabase_AndReturnsInDetail()
        {
            using var ctx = CreateContext();
            var storage = new InMemoryMediaStorage();
            var svc = CreateService(ctx);
            var imgSvc = CreateImageService(ctx, storage);

            int sizeBytes = (int)(5.45 * 1024 * 1024);
            using var png = BuildFakePng(sizeBytes);

            var uploadRes = await imgSvc.UploadAsync(OwnerId, 71, "image/png", sizeBytes, png);

            Assert.True(uploadRes.Success);
            Assert.NotNull(uploadRes.Data!.ImageUrl);
            Assert.NotNull(uploadRes.Data.ImageUpdatedAt);
            Assert.StartsWith("/api/competitions/71/image?v=", uploadRes.Data.ImageUrl);
            Assert.Single(storage.Files);

            var detail = await svc.GetByIdAsync(71, default, OwnerId, false);
            Assert.True(detail.Success);
            Assert.Equal(uploadRes.Data.ImageUrl, detail.Data!.ImageUrl);
            Assert.Equal(uploadRes.Data.ImageUpdatedAt, detail.Data.ImageUpdatedAt);

            var openRes = await imgSvc.OpenAsync(71);
            Assert.True(openRes.Success);
            Assert.Equal("image/png", openRes.Data!.ContentType);
            Assert.Equal(sizeBytes, openRes.Data.Stream.Length);

            // Organizer managed list & Admin list must return the exact same ImageUrl & ImageUpdatedAt as Detail
            var orgSvc = new CompetitionOrganizerService(ctx);
            var managed = await orgSvc.GetManagedCompetitionsAsync(OwnerId);
            Assert.True(managed.Success);
            var managedItem = Assert.Single(managed.Data!);
            Assert.Equal(uploadRes.Data.ImageUrl, managedItem.ImageUrl);
            Assert.Equal(uploadRes.Data.ImageUpdatedAt, managedItem.ImageUpdatedAt);

            var adminSvc = new AdminCompetitionService(ctx, null!);
            var adminList = await adminSvc.ListAsync(new SystemService.BLL.Services.Competition.Interfaces.AdminCompetitionQuery());
            Assert.True(adminList.Success);
            var adminItem = Assert.Single(adminList.Data!.Items);
            Assert.Equal(uploadRes.Data.ImageUrl, adminItem.ImageUrl);
            Assert.Equal(uploadRes.Data.ImageUpdatedAt, adminItem.ImageUpdatedAt);
        }

        [Fact]
        public async Task Upload_Over50Mb_OrInvalidBytes_IsRejected_WithoutLosingPreviousCover()
        {
            using var ctx = CreateContext();
            var storage = new InMemoryMediaStorage();
            var svc = CreateService(ctx);
            var imgSvc = CreateImageService(ctx, storage);

            using var valid = BuildFakePng(1024);
            var first = await imgSvc.UploadAsync(OwnerId, 71, "image/png", 1024, valid);
            Assert.True(first.Success);
            var firstUrl = first.Data!.ImageUrl;

            long over50Mb = 50L * 1024 * 1024 + 1;
            using var tinyStream = BuildFakePng(16);
            var tooBig = await imgSvc.UploadAsync(OwnerId, 71, "image/png", over50Mb, tinyStream);
            Assert.False(tooBig.Success);

            using var corrupted = new MemoryStream(System.Text.Encoding.UTF8.GetBytes("not-a-real-image-file"));
            var badBytes = await imgSvc.UploadAsync(OwnerId, 71, "image/png", corrupted.Length, corrupted);
            Assert.False(badBytes.Success);

            var detail = await svc.GetByIdAsync(71, default, OwnerId, false);
            Assert.Equal(firstUrl, detail.Data!.ImageUrl);
            Assert.Single(storage.Files);
        }

        [Fact]
        public async Task Upload_ByNonOwner_ReturnsForbidden()
        {
            using var ctx = CreateContext();
            var storage = new InMemoryMediaStorage();
            var imgSvc = CreateImageService(ctx, storage);

            using var png = BuildFakePng(512);
            var res = await imgSvc.UploadAsync(OtherUserId, 71, "image/png", 512, png);

            Assert.False(res.Success);
            Assert.Equal(CompetitionErrorCodes.Forbidden, res.Errors);
            Assert.Empty(storage.Files);
        }

        [Fact]
        public async Task DeleteCover_ClearsDatabaseAndStorage()
        {
            using var ctx = CreateContext();
            var storage = new InMemoryMediaStorage();
            var svc = CreateService(ctx);
            var imgSvc = CreateImageService(ctx, storage);

            using var png = BuildFakePng(512);
            var up = await imgSvc.UploadAsync(OwnerId, 71, "image/png", 512, png);
            Assert.True(up.Success);

            var del = await imgSvc.DeleteAsync(OwnerId, false, 71);
            Assert.True(del.Success);
            Assert.Null(del.Data!.ImageUrl);
            Assert.Empty(storage.Files);

            var detail = await svc.GetByIdAsync(71, default, OwnerId, false);
            Assert.Null(detail.Data!.ImageUrl);
        }
    }
}
