using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.BLL.Services.Payment.Implementations;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Entities.Payment;
using SystemService.DAL.Repositories.Identity.Implementations;
using SystemService.DAL.Repositories.Payment.Implementations;
using Xunit;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer
{
    public class CompetitionDraftDeleteTests : IDisposable
    {
        private readonly string _dbName = $"DraftDeleteTests_{Guid.NewGuid():N}";
        private readonly List<SystemDbContext> _contexts = new();
        private readonly InMemoryMediaStorage _storage = new();

        private const int OwnerId = 10;
        private const int OtherUserId = 11;
        private const int CompetitionId = 81;
        private const long EntitlementId = 501;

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
                => Task.FromResult<Stream?>(Files.TryGetValue(key, out var bytes) ? new MemoryStream(bytes) : null);

            public Task DeleteAsync(string key, CancellationToken ct = default)
            {
                Files.Remove(key);
                return Task.CompletedTask;
            }
        }

        public CompetitionDraftDeleteTests()
        {
            using var ctx = CreateContext();
            ctx.Users.AddRange(
                new User { UserId = OwnerId, FullName = "Owner", Email = "owner@test.local", IsActive = true },
                new User { UserId = OtherUserId, FullName = "Other", Email = "other@test.local", IsActive = true });
            ctx.Competitions.Add(new CompetitionEntity
            {
                CompetitionId = CompetitionId,
                Title = "Draft cup",
                CreatedBy = OwnerId,
                CompetitionType = "INDIVIDUAL",
                MaxParticipants = 16,
                RegistrationStart = DateTime.UtcNow.AddDays(1),
                RegistrationEnd = DateTime.UtcNow.AddDays(2),
                StartDate = DateTime.UtcNow.AddDays(3),
                Status = "Draft",
                ApprovalStatus = CompetitionApprovalStatuses.NotSubmitted,
                ImageKey = "competitions/81/image/a.png",
                ImageContentType = "image/png",
            });
            ctx.CompetitionDocuments.Add(new CompetitionDocument
            {
                CompetitionDocumentId = 1,
                CompetitionId = CompetitionId,
                UploadedBy = OwnerId,
                DocumentType = "PLAN",
                FileName = "plan.pdf",
                ContentType = "application/pdf",
                SizeBytes = 3,
                StorageKey = "competitions/81/docs/plan.pdf",
            });
            ctx.CompetitionJudges.Add(new CompetitionJudge { CompetitionJudgeId = 1, CompetitionId = CompetitionId, UserId = OtherUserId });
            ctx.Topics.Add(new Topic { TopicId = 900, Title = "Topic", CompetitionId = CompetitionId, RoundNumber = 1 });
            ctx.UserPackageEntitlements.Add(new UserPackageEntitlement
            {
                EntitlementId = EntitlementId,
                UserId = OwnerId,
                GrantSource = "ADMIN_GRANT",
                EntitlementType = PackageConstants.EntitlementTypeOrganizerRight,
                GrantedUses = 7,
                RemainingUses = 6,
                CompetitionScale = "LARGE",
            });
            ctx.PackageUsageTransactions.Add(new PackageUsageTransaction
            {
                UsageId = 1,
                EntitlementId = EntitlementId,
                UserId = OwnerId,
                UsageType = PackageConstants.UsageTypeCreateCompetition,
                ReferenceType = PackageConstants.ReferenceTypeCompetition,
                ReferenceId = CompetitionId,
                Status = PackageConstants.UsageStatusConsumed,
            });
            ctx.SaveChanges();
            _storage.Files["competitions/81/image/a.png"] = new byte[] { 1 };
            _storage.Files["competitions/81/docs/plan.pdf"] = new byte[] { 2 };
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

        private CompetitionDraftService CreateService(SystemDbContext ctx) => new(
            ctx,
            _storage,
            new EntitlementService(new EntitlementRepository(ctx), NullLogger<EntitlementService>.Instance, ctx, new UserRepository(ctx), null),
            NullLogger<CompetitionDraftService>.Instance);

        private void Update(Action<CompetitionEntity> change)
        {
            using var ctx = CreateContext();
            change(ctx.Competitions.Single(c => c.CompetitionId == CompetitionId));
            ctx.SaveChanges();
        }

        [Theory]
        [InlineData(CompetitionApprovalStatuses.NotSubmitted)]
        [InlineData(CompetitionApprovalStatuses.Rejected)]
        public async Task DeleteDraft_RemovesEverythingAndRefundsTheRight(string approvalStatus)
        {
            Update(c => c.ApprovalStatus = approvalStatus);

            var result = await CreateService(CreateContext()).DeleteDraftAsync(OwnerId, CompetitionId);

            Assert.True(result.Success, result.Message);
            Assert.Equal(1, result.Data!.RefundedRights);
            using var check = CreateContext();
            Assert.False(check.Competitions.Any(c => c.CompetitionId == CompetitionId));
            Assert.False(check.CompetitionDocuments.Any(d => d.CompetitionId == CompetitionId));
            Assert.False(check.CompetitionJudges.Any(j => j.CompetitionId == CompetitionId));
            Assert.False(check.Topics.Any(t => t.CompetitionId == CompetitionId));
            Assert.Equal(7, check.UserPackageEntitlements.Single(e => e.EntitlementId == EntitlementId).RemainingUses);
            Assert.Equal(PackageConstants.UsageStatusRefunded, check.PackageUsageTransactions.Single().Status);
            Assert.Empty(_storage.Files);
        }

        [Theory]
        [InlineData("Draft", CompetitionApprovalStatuses.Pending)]
        [InlineData("Draft", CompetitionApprovalStatuses.Approved)]
        [InlineData("Published", CompetitionApprovalStatuses.Approved)]
        [InlineData("Cancelled", CompetitionApprovalStatuses.NotSubmitted)]
        public async Task DeleteDraft_RefusesAnythingButAnUnapprovedDraft(string status, string approvalStatus)
        {
            Update(c => { c.Status = status; c.ApprovalStatus = approvalStatus; });

            var result = await CreateService(CreateContext()).DeleteDraftAsync(OwnerId, CompetitionId);

            AssertRefused(result.Success, result.Errors, CompetitionErrorCodes.Conflict);
        }

        [Fact]
        public async Task DeleteDraft_RefusesAnotherUser()
        {
            var result = await CreateService(CreateContext()).DeleteDraftAsync(OtherUserId, CompetitionId);

            AssertRefused(result.Success, result.Errors, CompetitionErrorCodes.Forbidden);
        }

        [Fact]
        public async Task DeleteDraft_RefusesABlockedCompetition()
        {
            Update(c => c.IsBlocked = true);

            var result = await CreateService(CreateContext()).DeleteDraftAsync(OwnerId, CompetitionId);

            AssertRefused(result.Success, result.Errors, CompetitionErrorCodes.Conflict);
        }

        [Fact]
        public async Task DeleteDraft_RefusesWhenSomeoneRegistered()
        {
            using (var ctx = CreateContext())
            {
                ctx.CompetitionRegistrations.Add(new CompetitionRegistration { RegistrationId = 1, CompetitionId = CompetitionId, UserId = OtherUserId });
                ctx.SaveChanges();
            }

            var result = await CreateService(CreateContext()).DeleteDraftAsync(OwnerId, CompetitionId);

            AssertRefused(result.Success, result.Errors, CompetitionErrorCodes.Conflict);
        }

        [Fact]
        public async Task DeleteDraft_ReturnsNotFoundForAnUnknownCompetition()
        {
            var result = await CreateService(CreateContext()).DeleteDraftAsync(OwnerId, 9999);

            AssertRefused(result.Success, result.Errors, CompetitionErrorCodes.NotFound);
        }

        [Fact]
        public async Task DeleteDraft_WithoutASpentRightStillDeletes()
        {
            using (var ctx = CreateContext())
            {
                ctx.PackageUsageTransactions.RemoveRange(ctx.PackageUsageTransactions);
                ctx.SaveChanges();
            }

            var result = await CreateService(CreateContext()).DeleteDraftAsync(OwnerId, CompetitionId);

            Assert.True(result.Success, result.Message);
            Assert.Equal(0, result.Data!.RefundedRights);
            using var check = CreateContext();
            Assert.Equal(6, check.UserPackageEntitlements.Single().RemainingUses);
        }

        private void AssertRefused(bool success, object? errors, string code)
        {
            Assert.False(success);
            Assert.Equal(code, errors);
            using var check = CreateContext();
            Assert.True(check.Competitions.Any(c => c.CompetitionId == CompetitionId));
            Assert.Equal(6, check.UserPackageEntitlements.Single().RemainingUses);
            Assert.Equal(2, _storage.Files.Count);
        }
    }
}
