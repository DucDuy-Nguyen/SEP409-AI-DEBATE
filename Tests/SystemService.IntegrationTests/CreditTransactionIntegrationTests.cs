using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PayOS.Models.Webhooks;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.DTOs.Competition.Management;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Debate.Implementations;
using SystemService.BLL.Services.Payment.Implementations;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Entities.Payment;
using SystemService.DAL.Repositories.Competition.Implementations;
using SystemService.DAL.Repositories.Debate.Implementations;
using SystemService.DAL.Repositories.Identity.Implementations;
using SystemService.DAL.Repositories.Payment.Implementations;
using Xunit;

namespace SystemService.IntegrationTests
{
    public class CreditTransactionIntegrationTests : IDisposable
    {
        private readonly SqliteConnection _connection;
        private readonly DbContextOptions<SystemDbContext> _options;

        public CreditTransactionIntegrationTests()
        {
            _connection = new SqliteConnection("DataSource=:memory:");
            _connection.Open();

            _options = new DbContextOptionsBuilder<SystemDbContext>()
                .UseSqlite(_connection)
                .Options;

            using var context = new TestSystemDbContext(_options);
            context.Database.EnsureCreated();
        }

        public void Dispose() => _connection.Dispose();

        private sealed class TestSystemDbContext : SystemDbContext
        {
            public TestSystemDbContext(DbContextOptions<SystemDbContext> options) : base(options) { }

            protected override void OnModelCreating(ModelBuilder modelBuilder)
            {
                base.OnModelCreating(modelBuilder);
                modelBuilder.Entity<CompetitionMatch>()
                    .Property(m => m.RowVersion)
                    .HasDefaultValue(new byte[] { 0, 0, 0, 1 });
                modelBuilder.Entity<UserPackageEntitlement>()
                    .Property(e => e.RowVersion)
                    .HasDefaultValue(new byte[] { 0, 0, 0, 1 });
            }
        }

        private SystemDbContext CreateContext(params IInterceptor[] interceptors)
        {
            var builder = new DbContextOptionsBuilder<SystemDbContext>().UseSqlite(_connection);
            if (interceptors.Length > 0) builder.AddInterceptors(interceptors);
            return new TestSystemDbContext(builder.Options);
        }

        private async Task<(int lecturerId, int memberId)> SeedAsync()
        {
            using var ctx = CreateContext();
            var lecRole = new Role { RoleName = "Lecturer" };
            var memRole = new Role { RoleName = "Member" };
            ctx.Roles.AddRange(lecRole, memRole);
            var lec = new User { FullName = "Lec", Email = $"lec_{Guid.NewGuid():N}@test.com", IsActive = true };
            var mem = new User { FullName = "Mem", Email = $"mem_{Guid.NewGuid():N}@test.com", IsActive = true };
            ctx.Users.AddRange(lec, mem);
            await ctx.SaveChangesAsync();

            ctx.UserRoles.AddRange(
                new UserRole { UserId = lec.UserId, RoleId = lecRole.RoleId },
                new UserRole { UserId = mem.UserId, RoleId = memRole.RoleId });

            ctx.Wallets.AddRange(
                new Wallet { UserId = lec.UserId, Balance = 2000 },
                new Wallet { UserId = mem.UserId, Balance = 300 });

            ctx.ServicePackages.AddRange(
                new ServicePackage { PackageCode = "DEBATER_BASIC", PackageName = "Debater Basic", PackageType = "DEBATER", PriceVnd = 20000m, GrantedUses = 10, IsActive = true },
                new ServicePackage { PackageCode = "DEBATER_STANDARD", PackageName = "Debater Standard", PackageType = "DEBATER", PriceVnd = 50000m, GrantedUses = 30, IsActive = true },
                new ServicePackage { PackageCode = "ORGANIZER_SMALL", PackageName = "Organizer Small", PackageType = "ORGANIZER", PriceVnd = 19000m, GrantedUses = 1, CompetitionScale = "SMALL", IsActive = true });

            ctx.DebateFormats.Add(new DebateFormat { FormatName = "User vs AI", MaxParticipants = 2, TotalRounds = 3, RoundDurationSeconds = 180, IsActive = true });
            ctx.Topics.Add(new Topic { Title = "Topic", Description = "Desc", Category = "education", Difficulty = "Medium", IsActive = true });
            await ctx.SaveChangesAsync();
            return (lec.UserId, mem.UserId);
        }

        [Fact]
        public async Task CompetitionCreate_DatabaseFailure_RollsBackEntitlementAndCompetition()
        {
            var (lecturerId, _) = await SeedAsync();
            var gateway = new StubGateway();

            using (var ctx = CreateContext())
            {
                var paymentSvc = NewPaymentService(ctx, gateway);
                var link = await paymentSvc.CreatePackagePurchasePaymentAsync(lecturerId, new PackagePurchaseRequest
                {
                    PackageCode = "ORGANIZER_SMALL",
                    FrontendOrigin = "http://localhost:5173"
                });
                gateway.Result = new WebhookVerificationResult
                {
                    IsValid = true,
                    OrderCode = link.Data!.ProviderOrderCode,
                    Amount = 19000m,
                    Code = "00",
                    Reference = "SQLITE-ORG-1"
                };
                await paymentSvc.ProcessPayOSWebhookAsync(new Webhook());
            }

            var failInterceptor = new FailOnUsageTransactionSaveInterceptor();
            using (var ctx = CreateContext(failInterceptor))
            {
                var entitlementSvc = new EntitlementService(new EntitlementRepository(ctx), NullLogger<EntitlementService>.Instance);
                var compService = new CompetitionService(
                    new CompetitionRepository(ctx),
                    new DebateFormatRepository(ctx),
                    new UserRepository(ctx),
                    new CompetitionRegistrationRepository(ctx),
                    new CompetitionTeamRepository(ctx),
                    new WalletRepository(ctx),
                    null,
                    ctx,
                    null,
                    entitlementSvc);

                var now = DateTime.UtcNow;
                await Assert.ThrowsAsync<InvalidOperationException>(() => compService.CreateAsync(lecturerId, new CreateCompetitionRequest
                {
                    Title = "Will Rollback",
                    CompetitionType = "INDIVIDUAL",
                    MaxParticipants = 8,
                    RegistrationStart = now.AddDays(1),
                    RegistrationEnd = now.AddDays(2),
                    StartDate = now.AddDays(3)
                }));
            }

            using var verify = CreateContext();
            Assert.Empty(await verify.Competitions.ToListAsync());
            Assert.Equal(1, (await verify.UserPackageEntitlements.SingleAsync(e => e.UserId == lecturerId)).RemainingUses);
            Assert.Empty(await verify.PackageUsageTransactions.ToListAsync());
        }

        [Fact]
        public async Task AiPracticeStart_DatabaseFailure_RollsBackDebatePassAndSessionRemainsWaiting()
        {
            var (_, memberId) = await SeedAsync();
            var gateway = new StubGateway();

            using (var ctx = CreateContext())
            {
                var paymentSvc = NewPaymentService(ctx, gateway);
                var link = await paymentSvc.CreatePackagePurchasePaymentAsync(memberId, new PackagePurchaseRequest
                {
                    PackageCode = "DEBATER_BASIC",
                    FrontendOrigin = "http://localhost:5173"
                });
                gateway.Result = new WebhookVerificationResult
                {
                    IsValid = true,
                    OrderCode = link.Data!.ProviderOrderCode,
                    Amount = 20000m,
                    Code = "00",
                    Reference = "SQLITE-DEB-1"
                };
                await paymentSvc.ProcessPayOSWebhookAsync(new Webhook());
            }

            int sessionId;
            using (var ctx = CreateContext())
            {
                var debateService = new DebateService(new DebateRepository(ctx), new UserRepository(ctx));
                var created = await debateService.CreateAiPracticeSessionAsync(memberId, new CreateAiPracticeSessionRequest
                {
                    TopicId = 1, Title = "AI", Topic = "AI", UserSide = DebateSide.PRO, IsAI = true
                });
                Assert.True(created.Success, created.Message);
                sessionId = created.Data!.SessionId;
            }

            var failInterceptor = new FailOnUsageTransactionSaveInterceptor();
            using (var ctx = CreateContext(failInterceptor))
            {
                var entitlementSvc = new EntitlementService(new EntitlementRepository(ctx), NullLogger<EntitlementService>.Instance);
                var debateService = new DebateService(
                    new DebateRepository(ctx),
                    new UserRepository(ctx),
                    entitlementService: entitlementSvc);

                var res = await debateService.StartDebateSessionAsync(memberId, sessionId);
                Assert.False(res.Success);
            }

            using var verify = CreateContext();
            var session = await verify.DebateSessions.SingleAsync(s => s.DebateSessionId == sessionId);
            Assert.Equal(SessionStatus.Waiting, session.Status);
            Assert.Equal(10, (await verify.UserPackageEntitlements.SingleAsync(e => e.UserId == memberId)).RemainingUses);
            Assert.Empty(await verify.PackageUsageTransactions.ToListAsync());
        }

        [Fact]
        public async Task PayOSWebhook_SqliteTransaction_GrantsPackageEntitlementOnceOnReplay()
        {
            var (_, memberId) = await SeedAsync();
            var gateway = new StubGateway();

            long orderCode;
            using (var ctx = CreateContext())
            {
                var paymentService = NewPaymentService(ctx, gateway);
                var link = await paymentService.CreatePackagePurchasePaymentAsync(memberId, new PackagePurchaseRequest
                {
                    PackageCode = "DEBATER_STANDARD",
                    FrontendOrigin = "http://localhost:5173"
                });
                Assert.True(link.Success, link.Message);
                orderCode = link.Data!.ProviderOrderCode;
            }

            gateway.Result = new WebhookVerificationResult
            {
                IsValid = true,
                OrderCode = orderCode,
                Amount = 50000m,
                Code = "00",
                Reference = "SQLITE-REF-1"
            };

            using (var ctx = CreateContext())
            {
                var res = await NewPaymentService(ctx, gateway).ProcessPayOSWebhookAsync(new Webhook());
                Assert.True(res.Success, res.Message);
            }

            using (var ctx = CreateContext())
            {
                var replay = await NewPaymentService(ctx, gateway).ProcessPayOSWebhookAsync(new Webhook());
                Assert.True(replay.Success, replay.Message);
            }

            using var verify = CreateContext();
            var entitlement = await verify.UserPackageEntitlements.SingleAsync(e => e.UserId == memberId);
            Assert.Equal(30, entitlement.RemainingUses);
            Assert.Equal(300, (await verify.Wallets.SingleAsync(w => w.UserId == memberId)).Balance);
        }

        [Fact]
        public async Task CustomDebatePasses_PayOSWebhook_SqliteTransaction_GrantsOnceOnReplay_WithoutTouchingWallet()
        {
            var (_, memberId) = await SeedAsync();
            var gateway = new StubGateway();

            long customOrderCode;
            long packageOrderCode;
            using (var ctx = CreateContext())
            {
                var paymentService = NewPaymentService(ctx, gateway);

                var customRes = await paymentService.CreateCustomDebatePassesPaymentAsync(memberId, new CustomDebatePassesRequest
                {
                    AmountVnd = 25000m,
                    FrontendOrigin = "http://localhost:5173"
                });
                Assert.True(customRes.Success, customRes.Message);
                Assert.Equal(25000m, customRes.Data!.Amount);
                Assert.Equal(10, customRes.Data.PurchasedUses);
                customOrderCode = customRes.Data.ProviderOrderCode;

                var pkgRes = await paymentService.CreatePackagePurchasePaymentAsync(memberId, new PackagePurchaseRequest
                {
                    PackageCode = "DEBATER_STANDARD",
                    FrontendOrigin = "http://localhost:5173"
                });
                Assert.True(pkgRes.Success, pkgRes.Message);
                packageOrderCode = pkgRes.Data!.ProviderOrderCode;
            }

            gateway.Result = new WebhookVerificationResult
            {
                IsValid = true,
                OrderCode = customOrderCode,
                Amount = 25000m,
                Code = "00",
                Reference = "SQLITE-CUSTOM-1"
            };
            using (var ctx = CreateContext())
            {
                Assert.True((await NewPaymentService(ctx, gateway).ProcessPayOSWebhookAsync(new Webhook())).Success);
            }
            using (var ctx = CreateContext())
            {
                Assert.True((await NewPaymentService(ctx, gateway).ProcessPayOSWebhookAsync(new Webhook())).Success);
            }

            gateway.Result = new WebhookVerificationResult
            {
                IsValid = true,
                OrderCode = packageOrderCode,
                Amount = 50000m,
                Code = "00",
                Reference = "SQLITE-PKG-1"
            };
            using (var ctx = CreateContext())
            {
                Assert.True((await NewPaymentService(ctx, gateway).ProcessPayOSWebhookAsync(new Webhook())).Success);
            }

            using var verify = CreateContext();
            Assert.Equal(40, await verify.UserPackageEntitlements.Where(e => e.UserId == memberId).SumAsync(e => e.RemainingUses));
            Assert.Equal(300, (await verify.Wallets.SingleAsync(w => w.UserId == memberId)).Balance);
            Assert.Empty(await verify.WalletTransactions.ToListAsync());
        }

        [Fact]
        public async Task CustomDebatePasses_ConcurrentCreate_GeneratesUniqueOrderCodes()
        {
            var (_, memberId) = await SeedAsync();
            var dbPath = Path.Combine(Path.GetTempPath(), $"custom_passes_conc_{Guid.NewGuid():N}.db");
            var opts = new DbContextOptionsBuilder<SystemDbContext>().UseSqlite($"Data Source={dbPath}").Options;

            try
            {
                using (var setup = new TestSystemDbContext(opts))
                {
                    setup.Database.EnsureCreated();
                    setup.Users.Add(new User { UserId = memberId, FullName = "Mem", Email = "c@test.com", IsActive = true });
                    await setup.SaveChangesAsync();
                }

                using var gate = new ManualResetEventSlim(false);
                var tasks = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
                {
                    using var ctx = new TestSystemDbContext(opts);
                    var svc = NewPaymentService(ctx, new StubGateway());
                    gate.Wait();
                    return await svc.CreateCustomDebatePassesPaymentAsync(memberId, new CustomDebatePassesRequest
                    {
                        AmountVnd = 10000m,
                        FrontendOrigin = "http://localhost:5173"
                    });
                })).ToArray();

                gate.Set();
                var results = await Task.WhenAll(tasks);

                Assert.All(results, r => Assert.True(r.Success, r.Message));
                Assert.Equal(2, results.Select(r => r.Data!.ProviderOrderCode).Distinct().Count());
            }
            finally
            {
                if (File.Exists(dbPath))
                {
                    try { File.Delete(dbPath); } catch { }
                }
            }
        }

        [Fact]
        public async Task AiPracticeStart_ConcurrentRequests_ConsumesOnceAndNeverNegativePasses()
        {
            var dbPath = Path.Combine(Path.GetTempPath(), $"ai_practice_conc_{Guid.NewGuid():N}.db");
            var opts = new DbContextOptionsBuilder<SystemDbContext>().UseSqlite($"Data Source={dbPath}").Options;

            try
            {
                int userId;
                int sessionId;
                using (var setup = new TestSystemDbContext(opts))
                {
                    setup.Database.EnsureCreated();
                    var user = new User { FullName = "Debater", Email = "debater@test.com", IsActive = true };
                    setup.Users.Add(user);
                    var fmt = new DebateFormat { FormatName = "User vs AI", MaxParticipants = 2, TotalRounds = 3, RoundDurationSeconds = 180, IsActive = true };
                    setup.DebateFormats.Add(fmt);
                    var topic = new Topic { Title = "Topic", Description = "Desc", Category = "education", Difficulty = "Medium", IsActive = true };
                    setup.Topics.Add(topic);
                    await setup.SaveChangesAsync();

                    userId = user.UserId;
                    var payment = new PaymentTransaction
                    {
                        UserId = userId,
                        PaymentPurpose = PackageConstants.PurposeCustomDebatePasses,
                        PurchasedUses = 1,
                        EntitlementType = PackageConstants.EntitlementTypeDebatePass,
                        PriceVndSnapshot = 10000m,
                        Amount = 10000m,
                        ProviderOrderCode = 123456789L,
                        Status = "Paid",
                        PaidAt = DateTime.UtcNow,
                        GrantedAt = DateTime.UtcNow
                    };
                    setup.PaymentTransactions.Add(payment);
                    await setup.SaveChangesAsync();

                    setup.UserPackageEntitlements.Add(new UserPackageEntitlement
                    {
                        UserId = userId,
                        PaymentId = payment.PaymentId,
                        EntitlementType = PackageConstants.EntitlementTypeDebatePass,
                        GrantedUses = 1,
                        RemainingUses = 1,
                        PurchasedAt = DateTime.UtcNow
                    });
                    await setup.SaveChangesAsync();

                    var debateSvc = new DebateService(new DebateRepository(setup), new UserRepository(setup));
                    var created = await debateSvc.CreateAiPracticeSessionAsync(userId, new CreateAiPracticeSessionRequest
                    {
                        TopicId = topic.TopicId, Title = "AI", Topic = "AI", UserSide = DebateSide.PRO, IsAI = true
                    });
                    Assert.True(created.Success, created.Message);
                    sessionId = created.Data!.SessionId;
                }

                using var gate = new ManualResetEventSlim(false);
                var tasks = Enumerable.Range(0, 2).Select(_ => Task.Run(async () =>
                {
                    using var ctx = new TestSystemDbContext(opts);
                    var entitlementSvc = new EntitlementService(new EntitlementRepository(ctx), NullLogger<EntitlementService>.Instance);
                    var debateSvc = new DebateService(
                        new DebateRepository(ctx),
                        new UserRepository(ctx),
                        entitlementService: entitlementSvc);
                    gate.Wait();
                    return await debateSvc.StartDebateSessionAsync(userId, sessionId);
                })).ToArray();

                gate.Set();
                var results = await Task.WhenAll(tasks);

                Assert.Single(results, r => r.Success);
                Assert.Single(results, r => !r.Success);

                using var verify = new TestSystemDbContext(opts);
                var ent = await verify.UserPackageEntitlements.SingleAsync(e => e.UserId == userId);
                Assert.Equal(0, ent.RemainingUses);
                Assert.Equal(1, await verify.PackageUsageTransactions.CountAsync(u => u.UserId == userId && u.Status == "CONSUMED"));
            }
            finally
            {
                if (File.Exists(dbPath))
                {
                    try { File.Delete(dbPath); } catch { }
                }
            }
        }

        private PaymentService NewPaymentService(SystemDbContext ctx, IPaymentGateway gateway)
        {
            var cfg = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PayOS:FrontendOrigin"] = "http://localhost:5173"
                })
                .Build();
            return new PaymentService(
                ctx,
                new WalletRepository(ctx),
                new CreditPackageRepository(ctx),
                new PaymentRepository(ctx),
                gateway,
                cfg,
                NullLogger<PaymentService>.Instance,
                new RewardRepository(ctx),
                null,
                new ServicePackageRepository(ctx),
                new EntitlementRepository(ctx));
        }

        private sealed class FailOnUsageTransactionSaveInterceptor : SaveChangesInterceptor
        {
            public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
            {
                if (eventData.Context != null && eventData.Context.ChangeTracker.Entries<PackageUsageTransaction>().Any(e => e.State == EntityState.Added))
                {
                    throw new InvalidOperationException("Simulated DB failure when writing PackageUsageTransaction");
                }
                return base.SavingChanges(eventData, result);
            }

            public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
                DbContextEventData eventData,
                InterceptionResult<int> result,
                CancellationToken cancellationToken = default)
            {
                if (eventData.Context != null && eventData.Context.ChangeTracker.Entries<PackageUsageTransaction>().Any(e => e.State == EntityState.Added))
                {
                    throw new InvalidOperationException("Simulated DB failure when writing PackageUsageTransaction");
                }
                return base.SavingChangesAsync(eventData, result, cancellationToken);
            }
        }

        private sealed class StubGateway : IPaymentGateway
        {
            public string ProviderName => "PayOS";
            public WebhookVerificationResult Result { get; set; } = new() { IsValid = false };

            public Task<PaymentGatewayResult> CreatePaymentLinkAsync(PaymentLinkArgs args, CancellationToken cancellationToken = default) =>
                Task.FromResult(new PaymentGatewayResult { Success = true, CheckoutUrl = "https://pay.local", QrCode = "QR" });

            public Task<WebhookVerificationResult> VerifyWebhookAsync(Webhook webhook, CancellationToken cancellationToken = default) =>
                Task.FromResult(Result);

            public Task<PaymentGatewayOrderInfo> GetPaymentLinkInformationAsync(long orderCode, CancellationToken cancellationToken = default) =>
                Task.FromResult(new PaymentGatewayOrderInfo { Success = true, OrderCode = orderCode, Status = "PENDING" });
        }
    }
}
