using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.DTOs.Competition.Management;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Debate.Implementations;
using SystemService.BLL.Services.Payment.Implementations;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Entities.Payment;
using SystemService.DAL.Repositories.Competition.Implementations;
using SystemService.DAL.Repositories.Debate.Implementations;
using SystemService.DAL.Repositories.Identity.Implementations;
using SystemService.DAL.Repositories.Payment.Implementations;

namespace SystemService.Tests.Payment
{
    public class OrganizerEntitlementHierarchyTests : IDisposable
    {
        private readonly string _dbName = $"OrgHierarchyTests_{Guid.NewGuid():N}";
        private readonly List<SystemDbContext> _contexts = new();

        private const int Organizer1Id = 10;
        private const int Organizer2Id = 11;
        private const int Debater1Id = 12;

        private sealed class SpyCreditRealtimeNotifier : ICreditRealtimeNotifier
        {
            public List<(int UserId, string EntitlementType, int UsesChanged, long? PaymentId, string? CompetitionScale, string? Reason)> Events { get; } = new();

            public Task NotifyCreditBalanceUpdatedAsync(
                int userId, long balance, long previousBalance, long amountChanged,
                long? transactionId = null, string? referenceId = null, string? reason = null,
                CancellationToken cancellationToken = default) => Task.CompletedTask;

            public Task NotifyCreditTransactionCreatedAsync(
                int userId, object transactionData, CancellationToken cancellationToken = default) => Task.CompletedTask;

            public Task NotifyEntitlementUpdatedAsync(
                int userId, string entitlementType, int usesChanged,
                long? paymentId = null, string? competitionScale = null, string? reason = null,
                CancellationToken cancellationToken = default)
            {
                Events.Add((userId, entitlementType, usesChanged, paymentId, competitionScale, reason));
                return Task.CompletedTask;
            }
        }

        public OrganizerEntitlementHierarchyTests()
        {
            using var ctx = CreateContext();

            ctx.Roles.AddRange(
                new Role { RoleId = 1, RoleName = "Admin" },
                new Role { RoleId = 2, RoleName = "Lecturer" },
                new Role { RoleId = 3, RoleName = "Member" });

            ctx.Users.AddRange(
                new User { UserId = Organizer1Id, FullName = "Organizer 1", Email = "org1@test.local", IsActive = true, OrganizerVerificationStatus = "Verified" },
                new User { UserId = Organizer2Id, FullName = "Organizer 2", Email = "org2@test.local", IsActive = true, OrganizerVerificationStatus = "Verified" },
                new User { UserId = Debater1Id, FullName = "Debater 1", Email = "deb1@test.local", IsActive = true });

            ctx.UserRoles.AddRange(
                new UserRole { UserId = Organizer1Id, RoleId = 2 },
                new UserRole { UserId = Organizer2Id, RoleId = 2 },
                new UserRole { UserId = Debater1Id, RoleId = 3 });

            ctx.DebateFormats.AddRange(
                new DebateFormat { FormatId = 1, FormatName = "1 vs 1", MaxParticipants = 2, TotalRounds = 3, RoundDurationSeconds = 180, IsActive = true },
                new DebateFormat { FormatId = 2, FormatName = "2 vs 2", MaxParticipants = 4, TotalRounds = 3, RoundDurationSeconds = 180, IsActive = true });

            ctx.Topics.Add(new Topic
            {
                TopicId = 1,
                Title = "AI Governance",
                Description = "AI should be regulated globally",
                Category = "technology",
                Difficulty = "Medium",
                IsActive = true
            });

            ctx.ServicePackages.AddRange(
                new ServicePackage { PackageId = 10, PackageCode = "ORGANIZER_SMALL", PackageName = "Organizer Small", PackageType = "ORGANIZER", PriceVnd = 19000m, GrantedUses = 1, CompetitionScale = "SMALL", IsActive = true },
                new ServicePackage { PackageId = 11, PackageCode = "ORGANIZER_MEDIUM", PackageName = "Organizer Medium", PackageType = "ORGANIZER", PriceVnd = 49000m, GrantedUses = 1, CompetitionScale = "MEDIUM", IsActive = true },
                new ServicePackage { PackageId = 12, PackageCode = "ORGANIZER_LARGE", PackageName = "Organizer Large", PackageType = "ORGANIZER", PriceVnd = 99000m, GrantedUses = 1, CompetitionScale = "LARGE", IsActive = true });

            ctx.Wallets.AddRange(
                new Wallet { WalletId = 10, UserId = Organizer1Id, Balance = 0 },
                new Wallet { WalletId = 11, UserId = Organizer2Id, Balance = 0 },
                new Wallet { WalletId = 12, UserId = Debater1Id, Balance = 0 });

            ctx.SaveChanges();
        }

        public void Dispose()
        {
            foreach (var ctx in _contexts)
            {
                ctx.Dispose();
            }
        }

        private SystemDbContext CreateContext()
        {
            var options = new DbContextOptionsBuilder<SystemDbContext>()
                .UseInMemoryDatabase(_dbName)
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            var ctx = new SystemDbContext(options);
            _contexts.Add(ctx);
            return ctx;
        }

        private static int PackageIdForScale(string scale) => scale.ToUpperInvariant() switch
        {
            "SMALL" => 10,
            "MEDIUM" => 11,
            "LARGE" => 12,
            _ => throw new ArgumentOutOfRangeException(nameof(scale))
        };

        private static UserPackageEntitlement SeedOrganizerEntitlement(
            SystemDbContext ctx,
            int userId,
            string scale,
            int remainingUses = 1,
            int grantedUses = 1,
            DateTime? expiresAt = null,
            DateTime? purchasedAt = null)
        {
            var ent = new UserPackageEntitlement
            {
                UserId = userId,
                PackageId = PackageIdForScale(scale),
                GrantSource = PackageConstants.GrantSourcePayOS,
                EntitlementType = PackageConstants.EntitlementTypeOrganizerRight,
                GrantedUses = grantedUses,
                RemainingUses = remainingUses,
                CompetitionScale = scale,
                PurchasedAt = purchasedAt ?? DateTime.UtcNow,
                ExpiresAt = expiresAt
            };
            ctx.UserPackageEntitlements.Add(ent);
            ctx.SaveChanges();
            return ent;
        }

        private static EntitlementService CreateEntitlementService(SystemDbContext ctx, ICreditRealtimeNotifier? notifier = null) =>
            new(new EntitlementRepository(ctx), NullLogger<EntitlementService>.Instance, ctx, null, notifier);

        private static CompetitionService CreateCompetitionService(SystemDbContext ctx, ICreditRealtimeNotifier? notifier = null) =>
            new(
                new CompetitionRepository(ctx),
                new DebateFormatRepository(ctx),
                new UserRepository(ctx),
                new CompetitionRegistrationRepository(ctx),
                new CompetitionTeamRepository(ctx),
                new WalletRepository(ctx),
                null,
                ctx,
                notifier,
                CreateEntitlementService(ctx, notifier));

        private static CreateCompetitionRequest BuildCompetitionRequest(string title, int maxParticipants, string type = "INDIVIDUAL") =>
            new()
            {
                Title = title,
                CompetitionType = type,
                MaxParticipants = maxParticipants,
                RegistrationStart = DateTime.UtcNow.AddDays(1),
                RegistrationEnd = DateTime.UtcNow.AddDays(2),
                StartDate = DateTime.UtcNow.AddDays(3),
                EndDate = DateTime.UtcNow.AddDays(4)
            };

        [Fact]
        public async Task BE01_SmallEntitlement_CreatesSmallCompetition_Success()
        {
            using var ctx = CreateContext();
            var ent = SeedOrganizerEntitlement(ctx, Organizer1Id, "SMALL");
            var svc = CreateCompetitionService(ctx);

            var res = await svc.CreateAsync(Organizer1Id, BuildCompetitionRequest("Small Cup", 8));

            Assert.True(res.Success);
            Assert.Equal("SMALL", res.Data!.Scale);
            Assert.Equal("SMALL", res.Data.ConsumedEntitlementType);
            Assert.Equal(1, res.Data.ConsumedUses);
            Assert.Equal(0, (await ctx.UserPackageEntitlements.FindAsync(ent.EntitlementId))!.RemainingUses);
        }

        [Fact]
        public async Task BE02_SmallEntitlement_CreatesMediumCompetition_Rejected()
        {
            using var ctx = CreateContext();
            var ent = SeedOrganizerEntitlement(ctx, Organizer1Id, "SMALL");
            var svc = CreateCompetitionService(ctx);

            var res = await svc.CreateAsync(Organizer1Id, BuildCompetitionRequest("Medium Cup", 16));

            Assert.False(res.Success);
            Assert.Equal(PackageConstants.ErrorInsufficientOrganizerEntitlement, res.Code);
            Assert.Equal(1, (await ctx.UserPackageEntitlements.FindAsync(ent.EntitlementId))!.RemainingUses);
            Assert.Empty(ctx.Competitions);
        }

        [Fact]
        public async Task BE03_SmallEntitlement_CreatesLargeCompetition_Rejected()
        {
            using var ctx = CreateContext();
            var ent = SeedOrganizerEntitlement(ctx, Organizer1Id, "SMALL");
            var svc = CreateCompetitionService(ctx);

            var res = await svc.CreateAsync(Organizer1Id, BuildCompetitionRequest("Large Cup", 32));

            Assert.False(res.Success);
            Assert.Equal(PackageConstants.ErrorInsufficientOrganizerEntitlement, res.Code);
            Assert.Equal(1, (await ctx.UserPackageEntitlements.FindAsync(ent.EntitlementId))!.RemainingUses);
        }

        [Fact]
        public async Task BE04_MediumEntitlement_CreatesSmallCompetition_Success_ConsumesMedium()
        {
            using var ctx = CreateContext();
            var ent = SeedOrganizerEntitlement(ctx, Organizer1Id, "MEDIUM");
            var svc = CreateCompetitionService(ctx);

            var res = await svc.CreateAsync(Organizer1Id, BuildCompetitionRequest("Small Cup via Medium", 8));

            Assert.True(res.Success);
            Assert.Equal("SMALL", res.Data!.Scale);
            Assert.Equal("MEDIUM", res.Data.ConsumedEntitlementType);
            Assert.Equal(0, (await ctx.UserPackageEntitlements.FindAsync(ent.EntitlementId))!.RemainingUses);
        }

        [Fact]
        public async Task BE05_MediumEntitlement_CreatesMediumCompetition_Success()
        {
            using var ctx = CreateContext();
            var ent = SeedOrganizerEntitlement(ctx, Organizer1Id, "MEDIUM");
            var svc = CreateCompetitionService(ctx);

            var res = await svc.CreateAsync(Organizer1Id, BuildCompetitionRequest("Medium Cup", 16));

            Assert.True(res.Success);
            Assert.Equal("MEDIUM", res.Data!.Scale);
            Assert.Equal("MEDIUM", res.Data.ConsumedEntitlementType);
            Assert.Equal(0, (await ctx.UserPackageEntitlements.FindAsync(ent.EntitlementId))!.RemainingUses);
        }

        [Fact]
        public async Task BE06_MediumEntitlement_CreatesLargeCompetition_Rejected()
        {
            using var ctx = CreateContext();
            var ent = SeedOrganizerEntitlement(ctx, Organizer1Id, "MEDIUM");
            var svc = CreateCompetitionService(ctx);

            var res = await svc.CreateAsync(Organizer1Id, BuildCompetitionRequest("Large Cup", 32));

            Assert.False(res.Success);
            Assert.Equal(PackageConstants.ErrorInsufficientOrganizerEntitlement, res.Code);
            Assert.Equal(1, (await ctx.UserPackageEntitlements.FindAsync(ent.EntitlementId))!.RemainingUses);
        }

        [Fact]
        public async Task BE07_LargeEntitlement_CreatesSmallCompetition_Success_ConsumesLarge()
        {
            using var ctx = CreateContext();
            var ent = SeedOrganizerEntitlement(ctx, Organizer1Id, "LARGE");
            var svc = CreateCompetitionService(ctx);

            var res = await svc.CreateAsync(Organizer1Id, BuildCompetitionRequest("Small Cup via Large", 8));

            Assert.True(res.Success);
            Assert.Equal("SMALL", res.Data!.Scale);
            Assert.Equal("LARGE", res.Data.ConsumedEntitlementType);
            Assert.Equal(0, (await ctx.UserPackageEntitlements.FindAsync(ent.EntitlementId))!.RemainingUses);
        }

        [Fact]
        public async Task BE08_BE19_LargeEntitlement_CreatesMediumCompetition_Success_PreservesScaleAndConsumesLarge()
        {
            using var ctx = CreateContext();
            var ent = SeedOrganizerEntitlement(ctx, Organizer1Id, "LARGE");
            var svc = CreateCompetitionService(ctx);

            var res = await svc.CreateAsync(Organizer1Id, BuildCompetitionRequest("Medium Cup via Large", 16));

            Assert.True(res.Success);
            Assert.Equal("MEDIUM", res.Data!.Scale);
            Assert.Equal("LARGE", res.Data.ConsumedEntitlementType);
            Assert.Equal(1, res.Data.ConsumedUses);
            Assert.Equal(0, res.Data.RemainingUses);

            var compInDb = await ctx.Competitions.FindAsync(res.Data.CompetitionId);
            Assert.NotNull(compInDb);
            Assert.Equal(16, compInDb!.MaxParticipants);
            Assert.Equal(0, (await ctx.UserPackageEntitlements.FindAsync(ent.EntitlementId))!.RemainingUses);
        }

        [Fact]
        public async Task BE09_LargeEntitlement_CreatesLargeCompetition_Success()
        {
            using var ctx = CreateContext();
            var ent = SeedOrganizerEntitlement(ctx, Organizer1Id, "LARGE");
            var svc = CreateCompetitionService(ctx);

            var res = await svc.CreateAsync(Organizer1Id, BuildCompetitionRequest("Large Cup", 32));

            Assert.True(res.Success);
            Assert.Equal("LARGE", res.Data!.Scale);
            Assert.Equal("LARGE", res.Data.ConsumedEntitlementType);
            Assert.Equal(0, (await ctx.UserPackageEntitlements.FindAsync(ent.EntitlementId))!.RemainingUses);
        }

        [Fact]
        public async Task BE10_AllScalesOwned_CreateSmall_PrioritizesSmall()
        {
            using var ctx = CreateContext();
            var small = SeedOrganizerEntitlement(ctx, Organizer1Id, "SMALL");
            var medium = SeedOrganizerEntitlement(ctx, Organizer1Id, "MEDIUM");
            var large = SeedOrganizerEntitlement(ctx, Organizer1Id, "LARGE");
            var svc = CreateCompetitionService(ctx);

            var res = await svc.CreateAsync(Organizer1Id, BuildCompetitionRequest("Small Cup", 8));

            Assert.True(res.Success);
            Assert.Equal("SMALL", res.Data!.ConsumedEntitlementType);
            Assert.Equal(0, (await ctx.UserPackageEntitlements.FindAsync(small.EntitlementId))!.RemainingUses);
            Assert.Equal(1, (await ctx.UserPackageEntitlements.FindAsync(medium.EntitlementId))!.RemainingUses);
            Assert.Equal(1, (await ctx.UserPackageEntitlements.FindAsync(large.EntitlementId))!.RemainingUses);
        }

        [Fact]
        public async Task BE11_MediumAndLargeOwned_CreateMedium_PrioritizesMedium()
        {
            using var ctx = CreateContext();
            var medium = SeedOrganizerEntitlement(ctx, Organizer1Id, "MEDIUM");
            var large = SeedOrganizerEntitlement(ctx, Organizer1Id, "LARGE");
            var svc = CreateCompetitionService(ctx);

            var res = await svc.CreateAsync(Organizer1Id, BuildCompetitionRequest("Medium Cup", 16));

            Assert.True(res.Success);
            Assert.Equal("MEDIUM", res.Data!.ConsumedEntitlementType);
            Assert.Equal(0, (await ctx.UserPackageEntitlements.FindAsync(medium.EntitlementId))!.RemainingUses);
            Assert.Equal(1, (await ctx.UserPackageEntitlements.FindAsync(large.EntitlementId))!.RemainingUses);
        }

        [Fact]
        public async Task BE12_BE13_ExhaustedOrExpiredEntitlement_CannotBeUsed()
        {
            using var ctx = CreateContext();
            SeedOrganizerEntitlement(ctx, Organizer1Id, "LARGE", remainingUses: 0, grantedUses: 1);
            SeedOrganizerEntitlement(ctx, Organizer1Id, "MEDIUM", remainingUses: 1, grantedUses: 1, expiresAt: DateTime.UtcNow.AddMinutes(-5));
            var svc = CreateCompetitionService(ctx);

            var res = await svc.CreateAsync(Organizer1Id, BuildCompetitionRequest("Medium Cup", 16));

            Assert.False(res.Success);
            Assert.Equal(PackageConstants.ErrorInsufficientOrganizerEntitlement, res.Code);
        }

        [Fact]
        public async Task BE14_BE15_ValidationFailure_DoesNotConsumeEntitlement()
        {
            using var ctx = CreateContext();
            var ent = SeedOrganizerEntitlement(ctx, Organizer1Id, "LARGE");
            var svc = CreateCompetitionService(ctx);

            var invalidReq = BuildCompetitionRequest("Invalid Dates", 16);
            invalidReq.RegistrationEnd = invalidReq.RegistrationStart.AddHours(-1);

            var res = await svc.CreateAsync(Organizer1Id, invalidReq);

            Assert.False(res.Success);
            Assert.Equal(1, (await ctx.UserPackageEntitlements.FindAsync(ent.EntitlementId))!.RemainingUses);
            Assert.Empty(ctx.PackageUsageTransactions);
        }

        [Fact]
        public async Task BE16_IdempotentConsumption_SameCompetition_DoesNotDoubleChargeOrGoNegative()
        {
            using var ctx = CreateContext();
            var ent = SeedOrganizerEntitlement(ctx, Organizer1Id, "LARGE", remainingUses: 1, grantedUses: 1);
            var entService = CreateEntitlementService(ctx);

            var first = await entService.ConsumeOrganizerRightAsync(Organizer1Id, "MEDIUM", 777);
            var second = await entService.ConsumeOrganizerRightAsync(Organizer1Id, "MEDIUM", 777);

            Assert.True(first.Success);
            Assert.False(first.Data!.AlreadyConsumed);
            Assert.True(second.Success);
            Assert.True(second.Data!.AlreadyConsumed);
            Assert.Equal(0, (await ctx.UserPackageEntitlements.FindAsync(ent.EntitlementId))!.RemainingUses);
            Assert.Single(ctx.PackageUsageTransactions);
        }

        [Fact]
        public async Task BE17_BE18_UsageHistoryAndSignalR_RecordActualConsumedLargeEntitlement()
        {
            using var ctx = CreateContext();
            var ent = SeedOrganizerEntitlement(ctx, Organizer1Id, "LARGE");
            var spyNotifier = new SpyCreditRealtimeNotifier();
            var svc = CreateCompetitionService(ctx, spyNotifier);
            var entSvc = CreateEntitlementService(ctx, spyNotifier);

            var res = await svc.CreateAsync(Organizer1Id, BuildCompetitionRequest("Medium Cup History", 16));

            Assert.True(res.Success);
            var usage = await ctx.PackageUsageTransactions.SingleAsync();
            Assert.Equal(ent.EntitlementId, usage.EntitlementId);
            Assert.Equal(res.Data!.CompetitionId, usage.ReferenceId);
            Assert.Equal(PackageConstants.UsageTypeCreateCompetition, usage.UsageType);
            Assert.Equal(PackageConstants.UsageStatusConsumed, usage.Status);

            var history = await entSvc.GetMyUsageHistoryAsync(Organizer1Id);
            Assert.True(history.Success);
            var item = Assert.Single(history.Data!);
            Assert.Equal("LARGE", item.CompetitionScale);
            Assert.Equal("ORGANIZER_LARGE", item.PackageCode);
            Assert.Equal(res.Data.CompetitionId, item.ReferenceId);

            // The organizer page asks for its own rows only; the filter is case-insensitive
            var organizerOnly = await entSvc.GetMyUsageHistoryAsync(Organizer1Id, usageType: "create_competition");
            Assert.Single(organizerOnly.Data!);
            var passesOnly = await entSvc.GetMyUsageHistoryAsync(Organizer1Id, usageType: PackageConstants.UsageTypeAiDebatePass);
            Assert.Empty(passesOnly.Data!);

            Assert.Contains(spyNotifier.Events, e =>
                e.UserId == Organizer1Id &&
                e.EntitlementType == PackageConstants.EntitlementTypeOrganizerRight &&
                e.UsesChanged == -1 &&
                e.CompetitionScale == "LARGE");
        }

        [Fact]
        public async Task BE20_CannotUseAnotherUsersEntitlement()
        {
            using var ctx = CreateContext();
            var org2Ent = SeedOrganizerEntitlement(ctx, Organizer2Id, "LARGE");
            var svc = CreateCompetitionService(ctx);

            var res = await svc.CreateAsync(Organizer1Id, BuildCompetitionRequest("Unauthorized", 16));

            Assert.False(res.Success);
            Assert.Equal(PackageConstants.ErrorInsufficientOrganizerEntitlement, res.Code);
            Assert.Equal(1, (await ctx.UserPackageEntitlements.FindAsync(org2Ent.EntitlementId))!.RemainingUses);
        }

        [Fact]
        public async Task BE21_BE22_CompetitionRegistrationAndP2pSessions_DoNotConsumeOrganizerEntitlements()
        {
            using var ctx = CreateContext();
            var orgEnt = SeedOrganizerEntitlement(ctx, Organizer1Id, "LARGE");
            var entSvc = CreateEntitlementService(ctx);
            var debateSvc = new DebateService(
                new DebateRepository(ctx),
                new UserRepository(ctx),
                null,
                NullLogger<DebateService>.Instance,
                new DebateEvaluationCoordinator(),
                null,
                new WalletRepository(ctx),
                null,
                null,
                entSvc);

            // Grant a DEBATE_PASS to Organizer1 so P2P room creation succeeds, and verify ORGANIZER_RIGHT is never consumed
            ctx.UserPackageEntitlements.Add(new UserPackageEntitlement
            {
                UserId = Organizer1Id,
                PackageId = 1,
                EntitlementType = PackageConstants.EntitlementTypeDebatePass,
                GrantedUses = 2,
                RemainingUses = 2,
                PurchasedAt = DateTime.UtcNow
            });
            await ctx.SaveChangesAsync();

            var p2p1v1 = await debateSvc.CreateP2pSessionAsync(Organizer1Id, new CreateP2pSessionRequest
            {
                TopicId = 1,
                Title = "P2P 1v1",
                Topic = "AI Governance",
                UserSide = DebateSide.PRO,
                TurnTimeLimitSeconds = 180,
                IsPublic = true
            });
            var p2p2v2 = await debateSvc.Create2v2SessionAsync(Organizer1Id, new Create2v2SessionRequest
            {
                TopicId = 1,
                Title = "P2P 2v2",
                Topic = "AI Governance",
                UserSide = DebateSide.PRO,
                TurnTimeLimitSeconds = 180,
                IsPublic = true
            });

            Assert.True(p2p1v1.Success);
            Assert.True(p2p2v2.Success);
            Assert.Equal(1, (await ctx.UserPackageEntitlements.FindAsync(orgEnt.EntitlementId))!.RemainingUses);
            Assert.Empty(ctx.PackageUsageTransactions);
        }
    }
}
