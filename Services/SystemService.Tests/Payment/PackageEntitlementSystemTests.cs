using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using PayOS.Models.Webhooks;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.AI;
using SystemService.BLL.DTOs.Competition.Management;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.AI.Interfaces;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Debate.Implementations;
using SystemService.BLL.Services.Payment.Implementations;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.Controllers.Competition;
using SystemService.Controllers.Debate;
using SystemService.Controllers.Payment;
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
    public class PackageEntitlementSystemTests : IDisposable
    {
        private readonly string _dbName = $"PkgEntitlementTests_{Guid.NewGuid():N}";
        private readonly List<SystemDbContext> _contexts = new();

        private const int LecturerId = 1;
        private const int Member1Id = 2;
        private const int Member2Id = 3;

        public PackageEntitlementSystemTests()
        {
            using var ctx = CreateContext();

            ctx.Roles.AddRange(
                new Role { RoleId = 1, RoleName = "Admin" },
                new Role { RoleId = 2, RoleName = "Lecturer" },
                new Role { RoleId = 3, RoleName = "Member" });

            ctx.Users.AddRange(
                new User { UserId = LecturerId, FullName = "Lecturer", Email = "lec@test.local", IsActive = true, OrganizerVerificationStatus = "Verified" },
                new User { UserId = Member1Id, FullName = "Member 1", Email = "m1@test.local", IsActive = true },
                new User { UserId = Member2Id, FullName = "Member 2", Email = "m2@test.local", IsActive = true });

            ctx.UserRoles.AddRange(
                new UserRole { UserId = LecturerId, RoleId = 2 },
                new UserRole { UserId = Member1Id, RoleId = 3 },
                new UserRole { UserId = Member2Id, RoleId = 3 });

            ctx.DebateFormats.AddRange(
                new DebateFormat { FormatId = 1, FormatName = "User vs AI", MaxParticipants = 2, TotalRounds = 3, RoundDurationSeconds = 180, IsActive = true },
                new DebateFormat { FormatId = 2, FormatName = "1 vs 1", MaxParticipants = 2, TotalRounds = 3, RoundDurationSeconds = 180, IsActive = true },
                new DebateFormat { FormatId = 3, FormatName = "2 vs 2", MaxParticipants = 4, TotalRounds = 3, RoundDurationSeconds = 180, IsActive = true });

            ctx.Topics.Add(new Topic
            {
                TopicId = 1,
                Title = "AI in Education",
                Description = "AI should assist teachers in classrooms",
                Category = "education",
                Difficulty = "Medium",
                IsActive = true
            });

            ctx.ServicePackages.AddRange(
                new ServicePackage { PackageId = 1, PackageCode = "DEBATER_BASIC", PackageName = "Debater Basic", PackageType = "DEBATER", PriceVnd = 20000m, GrantedUses = 10, IsActive = true },
                new ServicePackage { PackageId = 2, PackageCode = "DEBATER_STANDARD", PackageName = "Debater Standard", PackageType = "DEBATER", PriceVnd = 50000m, GrantedUses = 30, IsActive = true },
                new ServicePackage { PackageId = 3, PackageCode = "DEBATER_PREMIUM", PackageName = "Debater Premium", PackageType = "DEBATER", PriceVnd = 100000m, GrantedUses = 65, IsActive = true },
                new ServicePackage { PackageId = 4, PackageCode = "ORGANIZER_SMALL", PackageName = "Organizer Small", PackageType = "ORGANIZER", PriceVnd = 19000m, GrantedUses = 1, CompetitionScale = "SMALL", IsActive = true },
                new ServicePackage { PackageId = 5, PackageCode = "ORGANIZER_MEDIUM", PackageName = "Organizer Medium", PackageType = "ORGANIZER", PriceVnd = 49000m, GrantedUses = 1, CompetitionScale = "MEDIUM", IsActive = true },
                new ServicePackage { PackageId = 6, PackageCode = "ORGANIZER_LARGE", PackageName = "Organizer Large", PackageType = "ORGANIZER", PriceVnd = 99000m, GrantedUses = 1, CompetitionScale = "LARGE", IsActive = true });

            ctx.CreditRules.AddRange(
                new CreditRule { RuleCode = CreditRuleCodes.AiHint, CreditAmount = 5, Description = "AI Hint", IsActive = true },
                new CreditRule { RuleCode = CreditRuleCodes.DailyLogin, CreditAmount = 20, Description = "Daily Login", IsActive = true },
                new CreditRule { RuleCode = CreditRuleCodes.FirstLogin, CreditAmount = 200, Description = "First Login", IsActive = true });

            ctx.Wallets.AddRange(
                new Wallet { WalletId = 1, UserId = LecturerId, Balance = 100 },
                new Wallet { WalletId = 2, UserId = Member1Id, Balance = 200 },
                new Wallet { WalletId = 3, UserId = Member2Id, Balance = 50 });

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

        private static IConfiguration BuildConfig() =>
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PayOS:FrontendOrigin"] = "http://localhost:5173"
                })
                .Build();

        private PaymentService CreatePaymentService(SystemDbContext ctx, FakePayOSGateway gateway) =>
            new(
                ctx,
                new WalletRepository(ctx),
                new CreditPackageRepository(ctx),
                new PaymentRepository(ctx),
                gateway,
                BuildConfig(),
                NullLogger<PaymentService>.Instance,
                new RewardRepository(ctx),
                null,
                new ServicePackageRepository(ctx),
                new EntitlementRepository(ctx));

        private EntitlementService CreateEntitlementService(SystemDbContext ctx) =>
            new(new EntitlementRepository(ctx), NullLogger<EntitlementService>.Instance);

        private DebateService CreateDebateService(SystemDbContext ctx, IAiEvaluatorClient? evaluator = null) =>
            new(
                new DebateRepository(ctx),
                new UserRepository(ctx),
                evaluator,
                NullLogger<DebateService>.Instance,
                new DebateEvaluationCoordinator(),
                null,
                new WalletRepository(ctx),
                null,
                null,
                CreateEntitlementService(ctx));

        private CompetitionService CreateCompetitionService(SystemDbContext ctx) =>
            new(
                new CompetitionRepository(ctx),
                new DebateFormatRepository(ctx),
                new UserRepository(ctx),
                new CompetitionRegistrationRepository(ctx),
                new CompetitionTeamRepository(ctx),
                new WalletRepository(ctx),
                null,
                ctx,
                null,
                CreateEntitlementService(ctx));

        private static Webhook BuildWebhook(long orderCode, decimal amount, string code = "00") =>
            new()
            {
                Code = code,
                Success = code == "00",
                Data = new WebhookData
                {
                    OrderCode = orderCode,
                    Amount = (int)amount,
                    Code = code,
                    Description = "Payment",
                    Reference = $"REF_{orderCode}"
                }
            };

        // 1. Mua 3 gói Debater đúng giá và số lượt
        [Theory]
        [InlineData("DEBATER_BASIC", 20000, 10)]
        [InlineData("DEBATER_STANDARD", 50000, 30)]
        [InlineData("DEBATER_PREMIUM", 100000, 65)]
        public async Task Test01_BuyThreeDebaterPackages_ExactPriceAndPasses_NoCreditAdded(
            string packageCode, decimal expectedPrice, int expectedPasses)
        {
            using var ctx = CreateContext();
            var gateway = new FakePayOSGateway();
            var paymentService = CreatePaymentService(ctx, gateway);
            var entitlementService = CreateEntitlementService(ctx);

            var walletBefore = (await ctx.Wallets.FirstAsync(w => w.UserId == Member1Id)).Balance;

            var createResp = await paymentService.CreatePackagePurchasePaymentAsync(
                Member1Id, new PackagePurchaseRequest { PackageCode = packageCode });

            Assert.True(createResp.Success);
            Assert.Equal(expectedPrice, createResp.Data!.Amount);
            Assert.Equal(expectedPasses, createResp.Data.PurchasedUses);
            Assert.Equal(0, createResp.Data.CreditAmount);

            var webhookResp = await paymentService.ProcessPayOSWebhookAsync(
                BuildWebhook(createResp.Data.ProviderOrderCode, expectedPrice));
            Assert.True(webhookResp.Success);

            var passes = await entitlementService.GetMyDebatePassesAsync(Member1Id);
            Assert.Equal(expectedPasses, passes.Data!.TotalRemainingPasses);

            // Credit wallet must remain untouched
            var walletAfter = (await ctx.Wallets.FirstAsync(w => w.UserId == Member1Id)).Balance;
            Assert.Equal(walletBefore, walletAfter);
        }

        // 2. Mua tự do 10K, 25K, 50K, 100K và kiểm tra số lượt
        [Theory]
        [InlineData(10000, 4)]
        [InlineData(25000, 10)]
        [InlineData(50000, 20)]
        [InlineData(100000, 40)]
        public async Task Test02_BuyCustomDebatePasses_ValidAmounts_Calculates2500PerPass(
            decimal amountVnd, int expectedPasses)
        {
            using var ctx = CreateContext();
            var gateway = new FakePayOSGateway();
            var paymentService = CreatePaymentService(ctx, gateway);
            var entitlementService = CreateEntitlementService(ctx);

            var quote = await paymentService.GetCustomDebatePassesQuoteAsync(amountVnd);
            Assert.True(quote.Success);
            Assert.Equal(expectedPasses, quote.Data!.GrantedPasses);
            Assert.Equal(2500m, quote.Data.UnitPriceVnd);

            var createResp = await paymentService.CreateCustomDebatePassesPaymentAsync(
                Member1Id, new CustomDebatePassesRequest { AmountVnd = amountVnd });
            Assert.True(createResp.Success);
            Assert.Equal(expectedPasses, createResp.Data!.PurchasedUses);

            var webhook = await paymentService.ProcessPayOSWebhookAsync(
                BuildWebhook(createResp.Data.ProviderOrderCode, amountVnd));
            Assert.True(webhook.Success);

            var passes = await entitlementService.GetMyDebatePassesAsync(Member1Id);
            Assert.Equal(expectedPasses, passes.Data!.TotalRemainingPasses);
        }

        // 3. Từ chối số tiền âm, dưới 10K, trên 1 triệu hoặc không chia hết 2.500
        [Theory]
        [InlineData(-5000)]
        [InlineData(0)]
        [InlineData(5000)]
        [InlineData(9999)]
        [InlineData(12000)]
        [InlineData(1002500)]
        [InlineData(25000.5)]
        public async Task Test03_BuyCustomDebatePasses_InvalidAmounts_Rejected(decimal invalidAmount)
        {
            using var ctx = CreateContext();
            var gateway = new FakePayOSGateway();
            var paymentService = CreatePaymentService(ctx, gateway);

            var quote = await paymentService.GetCustomDebatePassesQuoteAsync(invalidAmount);
            Assert.False(quote.Success);

            var create = await paymentService.CreateCustomDebatePassesPaymentAsync(
                Member1Id, new CustomDebatePassesRequest { AmountVnd = invalidAmount });
            Assert.False(create.Success);
        }

        // 4. Mua và sử dụng Organizer Small/Medium/Large (bao gồm thứ tự tránh lãng phí)
        [Fact]
        public async Task Test04_BuyAndUseOrganizerPackages_SmallMediumLarge_ConsumesSmallestEligibleFirst()
        {
            using var ctx = CreateContext();
            var gateway = new FakePayOSGateway();
            var paymentService = CreatePaymentService(ctx, gateway);
            var compService = CreateCompetitionService(ctx);
            var entitlementService = CreateEntitlementService(ctx);

            // Buy LARGE (99k) and SMALL (19k)
            var pLarge = await paymentService.CreatePackagePurchasePaymentAsync(
                LecturerId, new PackagePurchaseRequest { PackageCode = "ORGANIZER_LARGE" });
            await paymentService.ProcessPayOSWebhookAsync(BuildWebhook(pLarge.Data!.ProviderOrderCode, 99000m));

            var pSmall = await paymentService.CreatePackagePurchasePaymentAsync(
                LecturerId, new PackagePurchaseRequest { PackageCode = "ORGANIZER_SMALL" });
            await paymentService.ProcessPayOSWebhookAsync(BuildWebhook(pSmall.Data!.ProviderOrderCode, 19000m));

            // Create a SMALL competition -> must consume SMALL first, leaving LARGE intact!
            var createSmallComp = await compService.CreateAsync(LecturerId, new CreateCompetitionRequest
            {
                Title = "Small Cup",
                CompetitionType = "INDIVIDUAL",
                MaxParticipants = 8,
                RegistrationStart = DateTime.UtcNow.AddDays(1),
                RegistrationEnd = DateTime.UtcNow.AddDays(2),
                StartDate = DateTime.UtcNow.AddDays(3)
            });
            Assert.True(createSmallComp.Success);
            await CompetitionApprovalForTests.ApproveAsync(ctx, createSmallComp.Data!.CompetitionId); // charged on approval

            var remaining = await entitlementService.GetMyOrganizerEntitlementsAsync(LecturerId);
            Assert.Equal(0, remaining.Data!.RemainingByScale["SMALL"]);
            Assert.Equal(1, remaining.Data.RemainingByScale["LARGE"]);

            // Create a MEDIUM competition -> can use LARGE when MEDIUM is unavailable
            var createMedComp = await compService.CreateAsync(LecturerId, new CreateCompetitionRequest
            {
                Title = "Medium Cup",
                CompetitionType = "TEAM",
                MaxParticipants = 16,
                RegistrationStart = DateTime.UtcNow.AddDays(4),
                RegistrationEnd = DateTime.UtcNow.AddDays(5),
                StartDate = DateTime.UtcNow.AddDays(6)
            });
            Assert.True(createMedComp.Success);
            await CompetitionApprovalForTests.ApproveAsync(ctx, createMedComp.Data!.CompetitionId);

            remaining = await entitlementService.GetMyOrganizerEntitlementsAsync(LecturerId);
            Assert.Equal(0, remaining.Data!.TotalRemainingRights);
        }

        // The FE sends a hard-coded FormatId (4 for 2v2) that does not exist in every database:
        // the format must follow the competition type instead.
        [Theory]
        [InlineData("TEAM", 4, "2 vs 2")]
        [InlineData("INDIVIDUAL", 99, "1 vs 1")]
        [InlineData("TEAM", null, "2 vs 2")]
        public async Task CreateCompetition_FormatFollowsTheType_WhateverFormatIdTheClientSent(string type, int? sentFormatId, string expectedFormat)
        {
            using var ctx = CreateContext();
            ctx.UserPackageEntitlements.Add(new UserPackageEntitlement
            {
                UserId = LecturerId, PackageId = 6, GrantSource = "ADMIN_GRANT", EntitlementType = "ORGANIZER_RIGHT",
                GrantedUses = 1, RemainingUses = 1, CompetitionScale = "LARGE", PurchasedAt = DateTime.UtcNow
            });
            await ctx.SaveChangesAsync();

            var created = await CreateCompetitionService(ctx).CreateAsync(LecturerId, new CreateCompetitionRequest
            {
                Title = "Format Cup",
                CompetitionType = type,
                FormatId = sentFormatId,
                MaxParticipants = 8,
                RegistrationStart = DateTime.UtcNow.AddDays(1),
                RegistrationEnd = DateTime.UtcNow.AddDays(2),
                StartDate = DateTime.UtcNow.AddDays(3)
            });

            Assert.True(created.Success, created.Message);
            var formatId = ctx.Competitions.AsNoTracking().Single(c => c.CompetitionId == created.Data!.CompetitionId).FormatId;
            Assert.Equal(expectedFormat, ctx.DebateFormats.Single(f => f.FormatId == formatId).FormatName);
        }

        // 5. Chỉ Organizer đã được duyệt hồ sơ mới tạo giải: Member hay tài khoản giám khảo có gói cũng không được
        [Fact]
        public async Task Test05_OnlyAVerifiedOrganizer_CreatesCompetitions_NotAMemberOrAJudgeAccount_EvenWithAnEntitlement()
        {
            using var ctx = CreateContext();
            ctx.Users.Add(new User { UserId = 50, FullName = "Judge", Email = "judge@test.local", IsActive = true, OrganizerVerificationStatus = "JudgeOnly" });
            ctx.UserRoles.Add(new UserRole { UserId = 50, RoleId = 2 });
            foreach (var userId in new[] { Member1Id, 50 })
                ctx.UserPackageEntitlements.Add(new UserPackageEntitlement
                {
                    UserId = userId, PackageId = 6, GrantSource = "ADMIN_GRANT", EntitlementType = "ORGANIZER_RIGHT",
                    GrantedUses = 1, RemainingUses = 1, CompetitionScale = "LARGE", PurchasedAt = DateTime.UtcNow
                });
            await ctx.SaveChangesAsync();
            var compService = CreateCompetitionService(ctx);
            CreateCompetitionRequest Request() => new()
            {
                Title = "Hosted Tournament",
                CompetitionType = "INDIVIDUAL",
                MaxParticipants = 16,
                RegistrationStart = DateTime.UtcNow.AddDays(1),
                RegistrationEnd = DateTime.UtcNow.AddDays(2),
                StartDate = DateTime.UtcNow.AddDays(3)
            };

            Assert.Equal("ORGANIZER_VERIFICATION_REQUIRED", (await compService.CreateAsync(Member1Id, Request())).Code);
            Assert.Equal("JUDGE_ACCOUNT_CANNOT_ORGANIZE", (await compService.CreateAsync(50, Request())).Code);
            Assert.Empty(ctx.Competitions);

            var resp = await compService.CreateAsync(LecturerId, Request()); // Verified organizer
            Assert.False(resp.Success); // no entitlement of their own
            Assert.Equal(PackageConstants.ErrorInsufficientOrganizerEntitlement, resp.Code);
        }

        [Fact]
        public async Task Test06_InsufficientDebatePasses_CannotCreateAiPractice_ReturnsErrorCode()
        {
            using var ctx = CreateContext();
            var debateService = CreateDebateService(ctx);
            int sessionsBefore = await ctx.DebateSessions.CountAsync();

            var createResp = await debateService.CreateAiPracticeSessionAsync(Member2Id, new CreateAiPracticeSessionRequest
            {
                TopicId = 1,
                Title = "AI",
                Topic = "AI",
                IsAI = true,
                EnableRag = true,
                UserSide = DebateSide.PRO
            });
            Assert.False(createResp.Success);
            Assert.Equal(PackageConstants.ErrorInsufficientDebatePasses, createResp.Code);
            var detail = Assert.IsType<InsufficientDebatePassesErrorDetail>(createResp.Errors);
            Assert.Equal(0, detail.CurrentPasses);
            Assert.Equal(1, detail.MissingPasses);

            // The P2P endpoint with an AI opponent is refused the same way
            var p2pAi = await debateService.CreateP2pSessionAsync(Member2Id, new CreateP2pSessionRequest
            {
                TopicId = 1, Title = "AI", Topic = "AI", IsAI = true, UserSide = DebateSide.PRO
            });
            Assert.False(p2pAi.Success);
            Assert.Equal(PackageConstants.ErrorInsufficientDebatePasses, p2pAi.Code);

            Assert.Equal(sessionsBefore, await ctx.DebateSessions.CountAsync());

            // A P2P room against a person also requires at least 1 Debate Pass (Option A)
            var p2p = await debateService.CreateP2pSessionAsync(Member2Id, new CreateP2pSessionRequest
            {
                TopicId = 1, Title = "P2P", Topic = "P2P", UserSide = DebateSide.PRO
            });
            Assert.False(p2p.Success);
            Assert.Equal(PackageConstants.ErrorInsufficientDebatePasses, p2p.Code);
        }

        // 7. Không đủ quyền Organizer không cho tạo Competition
        [Fact]
        public async Task Test07_InsufficientOrganizerEntitlement_CannotCreateCompetition()
        {
            using var ctx = CreateContext();
            var compService = CreateCompetitionService(ctx);

            var resp = await compService.CreateAsync(LecturerId, new CreateCompetitionRequest
            {
                Title = "Unauthorized Comp",
                CompetitionType = "INDIVIDUAL",
                MaxParticipants = 8,
                RegistrationStart = DateTime.UtcNow.AddDays(1),
                RegistrationEnd = DateTime.UtcNow.AddDays(2),
                StartDate = DateTime.UtcNow.AddDays(3)
            });

            Assert.False(resp.Success);
            Assert.Equal(PackageConstants.ErrorInsufficientOrganizerEntitlement, resp.Code);
            Assert.Empty(ctx.Competitions);
        }

        // 8. Hai request bắt đầu cùng một phiên chỉ trừ một lượt (và bật/tắt RAG đều tính 1 lượt)
        [Fact]
        public async Task Test08_ConcurrentOrRepeatedStartSameSession_ConsumesOnlyOnePass()
        {
            using var ctx = CreateContext();
            var gateway = new FakePayOSGateway();
            var paymentService = CreatePaymentService(ctx, gateway);
            var debateService = CreateDebateService(ctx);
            var entitlementService = CreateEntitlementService(ctx);

            var buy = await paymentService.CreatePackagePurchasePaymentAsync(
                Member1Id, new PackagePurchaseRequest { PackageCode = "DEBATER_BASIC" });
            await paymentService.ProcessPayOSWebhookAsync(BuildWebhook(buy.Data!.ProviderOrderCode, 20000m));

            var createResp = await debateService.CreateAiPracticeSessionAsync(Member1Id, new CreateAiPracticeSessionRequest
            {
                TopicId = 1,
                Title = "AI",
                Topic = "AI",
                IsAI = true,
                EnableRag = false, // No RAG also consumes exactly 1 pass
                UserSide = DebateSide.PRO
            });
            int sessionId = createResp.Data!.SessionId;

            var start1 = await debateService.StartDebateSessionAsync(Member1Id, sessionId);
            var start2 = await debateService.StartDebateSessionAsync(Member1Id, sessionId);

            Assert.True(start1.Success);
            Assert.False(start2.Success);

            var passes = await entitlementService.GetMyDebatePassesAsync(Member1Id);
            Assert.Equal(9, passes.Data!.TotalRemainingPasses);
            Assert.Equal(1, await ctx.PackageUsageTransactions.CountAsync(u => u.ReferenceId == sessionId && u.Status == "CONSUMED"));
        }

        // 9. Thất bại trước khi bắt đầu / huỷ trước khi có lượt lập luận phải hoàn trả lượt
        [Fact]
        public async Task Test09_CancelBeforeFirstArgument_RefundsDebatePass()
        {
            using var ctx = CreateContext();
            var gateway = new FakePayOSGateway();
            var paymentService = CreatePaymentService(ctx, gateway);
            var debateService = CreateDebateService(ctx);
            var entitlementService = CreateEntitlementService(ctx);

            var buy = await paymentService.CreatePackagePurchasePaymentAsync(
                Member1Id, new PackagePurchaseRequest { PackageCode = "DEBATER_BASIC" });
            await paymentService.ProcessPayOSWebhookAsync(BuildWebhook(buy.Data!.ProviderOrderCode, 20000m));

            var createResp = await debateService.CreateAiPracticeSessionAsync(Member1Id, new CreateAiPracticeSessionRequest
            {
                TopicId = 1,
                Title = "AI",
                Topic = "AI",
                IsAI = true,
                UserSide = DebateSide.PRO
            });
            int sessionId = createResp.Data!.SessionId;

            var startResp = await debateService.StartDebateSessionAsync(Member1Id, sessionId);
            Assert.True(startResp.Success);
            Assert.Equal(9, (await entitlementService.GetMyDebatePassesAsync(Member1Id)).Data!.TotalRemainingPasses);

            var cancelResp = await debateService.LeaveSessionAsync(Member1Id, sessionId);
            Assert.True(cancelResp.Success);
            Assert.Equal(10, (await entitlementService.GetMyDebatePassesAsync(Member1Id)).Data!.TotalRemainingPasses);
        }

        // 10. Webhook PayOS lặp không cấp trùng
        [Fact]
        public async Task Test10_DuplicatePayOSWebhook_DoesNotGrantDuplicateEntitlement()
        {
            using var ctx = CreateContext();
            var gateway = new FakePayOSGateway();
            var paymentService = CreatePaymentService(ctx, gateway);
            var entitlementService = CreateEntitlementService(ctx);

            var create = await paymentService.CreatePackagePurchasePaymentAsync(
                Member1Id, new PackagePurchaseRequest { PackageCode = "DEBATER_BASIC" });
            var webhook = BuildWebhook(create.Data!.ProviderOrderCode, 20000m);

            var w1 = await paymentService.ProcessPayOSWebhookAsync(webhook);
            var w2 = await paymentService.ProcessPayOSWebhookAsync(webhook);

            Assert.True(w1.Success);
            Assert.True(w2.Success);
            Assert.Equal(10, (await entitlementService.GetMyDebatePassesAsync(Member1Id)).Data!.TotalRemainingPasses);
            Assert.Equal(1, await ctx.UserPackageEntitlements.CountAsync(e => e.UserId == Member1Id));
        }

        // 11. Payment Cancelled / Failed / Expired / Wrong Amount không cấp quyền
        [Fact]
        public async Task Test11_CancelledFailedExpiredOrMismatchedWebhook_DoesNotGrantEntitlement()
        {
            using var ctx = CreateContext();
            var gateway = new FakePayOSGateway();
            var paymentService = CreatePaymentService(ctx, gateway);
            var entitlementService = CreateEntitlementService(ctx);

            var p1 = await paymentService.CreatePackagePurchasePaymentAsync(
                Member1Id, new PackagePurchaseRequest { PackageCode = "DEBATER_BASIC" });
            await paymentService.CancelPaymentByOrderCodeAsync(Member1Id, p1.Data!.ProviderOrderCode);
            var w1 = await paymentService.ProcessPayOSWebhookAsync(BuildWebhook(p1.Data.ProviderOrderCode, 20000m));
            Assert.False(w1.Success);

            var p2 = await paymentService.CreatePackagePurchasePaymentAsync(
                Member1Id, new PackagePurchaseRequest { PackageCode = "DEBATER_BASIC" });
            var w2 = await paymentService.ProcessPayOSWebhookAsync(BuildWebhook(p2.Data!.ProviderOrderCode, 20000m, code: "01"));
            Assert.False(w2.Success);

            var p3 = await paymentService.CreatePackagePurchasePaymentAsync(
                Member1Id, new PackagePurchaseRequest { PackageCode = "DEBATER_BASIC" });
            var w3 = await paymentService.ProcessPayOSWebhookAsync(BuildWebhook(p3.Data!.ProviderOrderCode, 10000m));
            Assert.False(w3.Success);

            Assert.Equal(0, (await entitlementService.GetMyDebatePassesAsync(Member1Id)).Data!.TotalRemainingPasses);
        }

        // 12. Không trừ Credit khi mua, bắt đầu AI Debate hoặc tạo Competition
        [Fact]
        public async Task Test12_CreditWalletUntouched_AcrossPurchaseDebateAndCompetition()
        {
            using var ctx = CreateContext();
            var gateway = new FakePayOSGateway();
            var paymentService = CreatePaymentService(ctx, gateway);
            var debateService = CreateDebateService(ctx);
            var compService = CreateCompetitionService(ctx);

            long initialBalance = (await ctx.Wallets.FirstAsync(w => w.UserId == Member1Id)).Balance;

            var pDebate = await paymentService.CreatePackagePurchasePaymentAsync(
                Member1Id, new PackagePurchaseRequest { PackageCode = "DEBATER_BASIC" });
            await paymentService.ProcessPayOSWebhookAsync(BuildWebhook(pDebate.Data!.ProviderOrderCode, 20000m));

            var pOrg = await paymentService.CreatePackagePurchasePaymentAsync(
                Member1Id, new PackagePurchaseRequest { PackageCode = "ORGANIZER_SMALL" });
            await paymentService.ProcessPayOSWebhookAsync(BuildWebhook(pOrg.Data!.ProviderOrderCode, 19000m));

            var session = await debateService.CreateAiPracticeSessionAsync(Member1Id, new CreateAiPracticeSessionRequest { TopicId = 1, Title = "AI", Topic = "AI", IsAI = true, UserSide = DebateSide.PRO });
            await debateService.StartDebateSessionAsync(Member1Id, session.Data!.SessionId);

            await compService.CreateAsync(Member1Id, new CreateCompetitionRequest
            {
                Title = "Zero Credit Comp",
                CompetitionType = "INDIVIDUAL",
                MaxParticipants = 8,
                RegistrationStart = DateTime.UtcNow.AddDays(1),
                RegistrationEnd = DateTime.UtcNow.AddDays(2),
                StartDate = DateTime.UtcNow.AddDays(3)
            });

            long finalBalance = (await ctx.Wallets.FirstAsync(w => w.UserId == Member1Id)).Balance;
            Assert.Equal(initialBalance, finalBalance);
            Assert.Empty(ctx.WalletTransactions);
        }

        // 13. Reward FIRST_LOGIN (+200), DAILY_LOGIN (+20) và AI_HINT (-5) vẫn đúng
        [Fact]
        public async Task Test13_RewardPoints_FirstLoginDailyLoginAndAiHint_WorkCorrectly()
        {
            using var ctx = CreateContext();
            var rewardService = new RewardService(ctx, new RewardRepository(ctx), new WalletRepository(ctx), NullLogger<RewardService>.Instance);

            var firstLogin = await rewardService.ClaimFirstLoginRewardAsync(Member2Id);
            Assert.True(firstLogin.Success);
            Assert.Equal(200, firstLogin.Data!.CreditAmount);
            Assert.Equal(250, firstLogin.Data.NewBalance);

            var dailyLogin = await rewardService.ClaimDailyLoginRewardAsync(Member2Id);
            Assert.True(dailyLogin.Success);
            Assert.Equal(100, dailyLogin.Data!.CreditAmount);
            Assert.Equal(350, dailyLogin.Data.NewBalance);

            var creditService = new CreditService(
                ctx,
                new RewardRepository(ctx),
                new WalletRepository(ctx),
                new DebateRepository(ctx),
                new FakeEvaluatorClient(),
                NullLogger<CreditService>.Instance);

            // Create and start an active session for Member2 to request AI Hint
            var gateway = new FakePayOSGateway();
            var paymentService = CreatePaymentService(ctx, gateway);
            var buy = await paymentService.CreatePackagePurchasePaymentAsync(Member2Id, new PackagePurchaseRequest { PackageCode = "DEBATER_BASIC" });
            await paymentService.ProcessPayOSWebhookAsync(BuildWebhook(buy.Data!.ProviderOrderCode, 20000m));

            var debateService = CreateDebateService(ctx);
            var session = await debateService.CreateAiPracticeSessionAsync(Member2Id, new CreateAiPracticeSessionRequest { TopicId = 1, Title = "AI", Topic = "AI", IsAI = true, UserSide = DebateSide.PRO });
            await debateService.StartDebateSessionAsync(Member2Id, session.Data!.SessionId);

            // Round 1 (OPENING) must reject AI Hint
            var openingHint = await creditService.RequestArgumentHintAsync(Member2Id, new AiHintRequest
            {
                SessionId = session.Data.SessionId,
                RoundNumber = 1,
                DraftText = "AI improves personalized feedback for students.",
                RequestId = "hint-req-opening"
            });
            Assert.False(openingHint.Success);
            Assert.Equal("AI_HINT_REBUTTAL_ONLY", openingHint.Code);

            // Round 2 (REBUTTAL) succeeds for FREE (0 points charged)
            foreach (var round in ctx.DebateRounds.Where(r => r.DebateSessionId == session.Data.SessionId).ToList())
            {
                round.StartTime = round.RoundNumber <= 2 ? DateTime.UtcNow.AddMinutes(-1) : null;
                round.EndTime = round.RoundNumber == 1 ? DateTime.UtcNow.AddSeconds(-30) : null;
            }
            await ctx.SaveChangesAsync();

            var hintResp = await creditService.RequestArgumentHintAsync(Member2Id, new AiHintRequest
            {
                SessionId = session.Data.SessionId,
                RoundNumber = 2,
                RequestId = "hint-req-rebuttal-1"
            });

            Assert.True(hintResp.Success);
            Assert.Equal(0, hintResp.Data!.CreditsCharged);
            Assert.Equal(350, hintResp.Data.RemainingBalance);

            // Redeem 200 reward points -> 1 AI Debate pass
            var redeemResp = await rewardService.RedeemDebatePassAsync(Member2Id, 1);
            Assert.True(redeemResp.Success);
            Assert.Equal(1, redeemResp.Data!.PassesGranted);
            Assert.Equal(200, redeemResp.Data.PointsSpent);
            Assert.Equal(150, redeemResp.Data.NewRewardBalance);
        }

        // 14. P2P và Competition participation vẫn miễn phí
        [Fact]
        public async Task Test14_P2pSession_DeductsPerParticipantOnStart_AndRefundsOnCancelBeforeArgument()
        {
            using var ctx = CreateContext();
            var debateService = CreateDebateService(ctx);
            var entService = CreateEntitlementService(ctx);

            // Member2 has 0 debate passes -> blocked from creating P2P room
            var blocked = await debateService.CreateP2pSessionAsync(Member2Id, new CreateP2pSessionRequest
            {
                TopicId = 1,
                Title = "P2P Blocked",
                Topic = "P2P",
                UserSide = DebateSide.PRO
            });
            Assert.False(blocked.Success);
            Assert.Equal(PackageConstants.ErrorInsufficientDebatePasses, blocked.Code);

            // Grant 2 passes to Member1 and 2 passes to Member2
            ctx.UserPackageEntitlements.AddRange(
                new UserPackageEntitlement
                {
                    UserId = Member1Id,
                    PackageId = 1,
                    EntitlementType = PackageConstants.EntitlementTypeDebatePass,
                    GrantedUses = 2,
                    RemainingUses = 2,
                    PurchasedAt = DateTime.UtcNow
                },
                new UserPackageEntitlement
                {
                    UserId = Member2Id,
                    PackageId = 1,
                    EntitlementType = PackageConstants.EntitlementTypeDebatePass,
                    GrantedUses = 2,
                    RemainingUses = 2,
                    PurchasedAt = DateTime.UtcNow
                });
            await ctx.SaveChangesAsync();

            var create = await debateService.CreateP2pSessionAsync(Member2Id, new CreateP2pSessionRequest
            {
                TopicId = 1,
                Title = "P2P",
                Topic = "P2P",
                UserSide = DebateSide.PRO
            });
            Assert.True(create.Success);

            var join = await debateService.JoinP2pSessionAsync(Member1Id, create.Data!.SessionId, new JoinSessionRequest());
            Assert.True(join.Success);

            // Creating and joining do NOT deduct yet
            Assert.Equal(2, await entService.GetAvailableDebatePassCountAsync(Member1Id));
            Assert.Equal(2, await entService.GetAvailableDebatePassCountAsync(Member2Id));

            // Starting deducts 1 pass per human participant
            var start = await debateService.StartDebateSessionAsync(Member2Id, create.Data.SessionId);
            Assert.True(start.Success);
            Assert.Equal(SessionStatus.InProgress, start.Data!.Status);
            Assert.Equal(1, await entService.GetAvailableDebatePassCountAsync(Member1Id));
            Assert.Equal(1, await entService.GetAvailableDebatePassCountAsync(Member2Id));
            Assert.Equal(2, await ctx.PackageUsageTransactions.CountAsync(t =>
                t.UsageType == PackageConstants.UsageTypeP2pDebatePass &&
                t.Status == PackageConstants.UsageStatusConsumed));

            // Leaving an InProgress P2P session starts abandonment countdown; once expired before any argument is submitted,
            // the session is cancelled and BOTH participants are refunded their P2P Debate Pass.
            var leave = await debateService.LeaveSessionAsync(Member2Id, create.Data.SessionId);
            Assert.True(leave.Success);
            var cancelled = await debateService.ProcessExpiredAbandonmentAsync(create.Data.SessionId, DateTime.UtcNow.AddMinutes(10));
            Assert.True(cancelled);
            Assert.Equal(2, await entService.GetAvailableDebatePassCountAsync(Member1Id));
            Assert.Equal(2, await entService.GetAvailableDebatePassCountAsync(Member2Id));
            Assert.Equal(2, await ctx.PackageUsageTransactions.CountAsync(t =>
                t.UsageType == PackageConstants.UsageTypeP2pDebatePass &&
                t.Status == PackageConstants.UsageStatusRefunded));
        }

        // 15. Dữ liệu thanh toán và Credit cũ vẫn truy vấn được + endpoint cũ bị vô hiệu hóa
        [Fact]
        public async Task Test15_LegacyWalletAndPaymentDataPreserved_OldTopUpEndpointsDisabled()
        {
            using var ctx = CreateContext();
            ctx.PaymentTransactions.Add(new PaymentTransaction
            {
                UserId = Member1Id,
                WalletId = 2,
                PackageId = null,
                Amount = 120000m,
                Currency = "VND",
                CreditAmount = 10000,
                Provider = "PayOS",
                ProviderOrderCode = 999888777L,
                Status = "Paid",
                PaidAt = DateTime.UtcNow.AddDays(-10)
            });
            await ctx.SaveChangesAsync();

            var walletService = new WalletService(new WalletRepository(ctx));
            var walletResp = await walletService.GetMyWalletAsync(Member1Id);
            Assert.True(walletResp.Success);
            Assert.Equal(200, walletResp.Data!.Balance);

            var paymentService = CreatePaymentService(ctx, new FakePayOSGateway());
            var legacyStatus = await paymentService.GetPaymentStatusByOrderCodeAsync(Member1Id, 999888777L);
            Assert.True(legacyStatus.Success);
            Assert.Equal(10000, legacyStatus.Data!.CreditAmount);

            // Old top-up endpoints disabled
            var oldQuote = await paymentService.GetCustomTopUpQuoteAsync(100);
            var oldCustom = await paymentService.CreateCustomTopUpPaymentAsync(Member1Id, new CustomTopUpRequest { CreditAmount = 100 });
            var oldTopUp = await paymentService.CreateTopUpPaymentAsync(Member1Id, new TopUpRequest { PackageId = 1 });

            Assert.False(oldQuote.Success);
            Assert.Equal(PackageConstants.ErrorLegacyTopupDisabled, oldQuote.Code);
            Assert.False(oldCustom.Success);
            Assert.Equal(PackageConstants.ErrorLegacyTopupDisabled, oldCustom.Code);
            Assert.False(oldTopUp.Success);
            Assert.Equal(PackageConstants.ErrorLegacyTopupDisabled, oldTopUp.Code);
        }

        [Fact]
        public async Task Test16_AdminGrantDebatePasses_Grants100_Idempotent_Consumes1To99_NoPaymentOrWalletChange()
        {
            using var ctx = CreateContext();
            ctx.Users.Add(new User { UserId = 10, FullName = "Admin User", Email = "admin@test.local", IsActive = true });
            ctx.UserRoles.Add(new UserRole { UserId = 10, RoleId = 1 });
            ctx.Users.Add(new User { UserId = 11, FullName = "Long Phi", Email = "longphivo2004@gmail.com", IsActive = true });
            ctx.UserRoles.Add(new UserRole { UserId = 11, RoleId = 3 });
            ctx.Wallets.Add(new Wallet { UserId = 11, Balance = 200 });
            await ctx.SaveChangesAsync();

            var spyNotifier = new SpyNotifier();
            var entitlementSvc = new EntitlementService(
                new EntitlementRepository(ctx),
                NullLogger<EntitlementService>.Instance,
                ctx,
                new UserRepository(ctx),
                spyNotifier);

            // Non-admin must be rejected
            var forbidden = await entitlementSvc.AdminGrantDebatePassesAsync(Member1Id, new AdminGrantDebatePassesRequest
            {
                TargetEmail = "longphivo2004@gmail.com",
                Amount = 100,
                Reason = "Test",
                RequestId = "REQ-FORBIDDEN"
            });
            Assert.False(forbidden.Success);
            Assert.Equal("FORBIDDEN", forbidden.Code);

            // Admin grants 100 passes
            var req = new AdminGrantDebatePassesRequest
            {
                TargetEmail = "longphivo2004@gmail.com",
                Amount = 100,
                Reason = "QA testing AI Debate",
                RequestId = "GRANT-100-LONG-001"
            };
            var grant1 = await entitlementSvc.AdminGrantDebatePassesAsync(10, req);
            var grant2 = await entitlementSvc.AdminGrantDebatePassesAsync(10, req);

            Assert.True(grant1.Success);
            Assert.False(grant1.Data!.AlreadyGranted);
            Assert.Equal(100, grant1.Data.TargetTotalRemainingPasses);

            Assert.True(grant2.Success);
            Assert.True(grant2.Data!.AlreadyGranted);
            Assert.Equal(100, grant2.Data.TargetTotalRemainingPasses);

            // SignalR EntitlementUpdated emitted once
            Assert.Single(spyNotifier.Events, e => e.UserId == 11 && e.UsesChanged == 100 && e.Reason == PackageConstants.GrantSourceAdmin);

            // No fake PaymentTransaction and no Wallet change
            Assert.Empty(ctx.PaymentTransactions);
            Assert.Equal(200, (await ctx.Wallets.SingleAsync(w => w.UserId == 11)).Balance);

            // Verify GET /api/me/debate-passes == 100
            var passesBefore = await entitlementSvc.GetMyDebatePassesAsync(11);
            Assert.Equal(100, passesBefore.Data!.TotalRemainingPasses);
            Assert.Null(passesBefore.Data.Entitlements.Single().PaymentId);
            Assert.Equal(PackageConstants.GrantSourceAdmin, passesBefore.Data.Entitlements.Single().GrantSource);

            // Start AI Debate consumes 1 -> 99 remaining
            var debateSvc = new DebateService(
                new DebateRepository(ctx),
                new UserRepository(ctx),
                null,
                NullLogger<DebateService>.Instance,
                new DebateEvaluationCoordinator(),
                null,
                new WalletRepository(ctx),
                null,
                spyNotifier,
                entitlementSvc);

            var session = await debateSvc.CreateAiPracticeSessionAsync(11, new CreateAiPracticeSessionRequest
            {
                TopicId = 1, Title = "Admin Grant Test", Topic = "Admin Grant Test", IsAI = true, UserSide = DebateSide.PRO
            });
            var start = await debateSvc.StartDebateSessionAsync(11, session.Data!.SessionId);
            Assert.True(start.Success);

            var passesAfter = await entitlementSvc.GetMyDebatePassesAsync(11);
            Assert.Equal(99, passesAfter.Data!.TotalRemainingPasses);
            Assert.Equal(200, (await ctx.Wallets.SingleAsync(w => w.UserId == 11)).Balance);
        }

        [Fact]
        public async Task Test15_GetMyPayments_ReturnsOnlyCurrentUser_SupportsFiltersAndPagination()
        {
            using var ctx = CreateContext();
            var gateway = new FakePayOSGateway();
            var paymentService = CreatePaymentService(ctx, gateway);

            var buy1 = await paymentService.CreatePackagePurchasePaymentAsync(
                Member1Id, new PackagePurchaseRequest { PackageCode = "DEBATER_BASIC" });
            await paymentService.ProcessPayOSWebhookAsync(BuildWebhook(buy1.Data!.ProviderOrderCode, 20000m));

            var buy2 = await paymentService.CreatePackagePurchasePaymentAsync(
                Member1Id, new PackagePurchaseRequest { PackageCode = "ORGANIZER_SMALL" });
            await paymentService.CancelPaymentByOrderCodeAsync(Member1Id, buy2.Data!.ProviderOrderCode);

            // Other user's payment must never leak
            var otherBuy = await paymentService.CreatePackagePurchasePaymentAsync(
                Member2Id, new PackagePurchaseRequest { PackageCode = "DEBATER_STANDARD" });
            await paymentService.ProcessPayOSWebhookAsync(BuildWebhook(otherBuy.Data!.ProviderOrderCode, 50000m));

            var allM1 = await paymentService.GetMyPaymentsAsync(Member1Id);
            Assert.True(allM1.Success);
            Assert.Equal(2, allM1.Data!.TotalCount);
            Assert.All(allM1.Data.Items, item => Assert.NotEqual("DEBATER_STANDARD", item.PackageCode));

            var paidOnly = await paymentService.GetMyPaymentsAsync(Member1Id, status: "Paid");
            Assert.True(paidOnly.Success);
            Assert.Single(paidOnly.Data!.Items);
            Assert.Equal("DEBATER_BASIC", paidOnly.Data.Items[0].PackageCode);
            Assert.Equal(10, paidOnly.Data.Items[0].GrantedUses);
        }

        [Fact]
        public async Task Test16_DebatePassesSummary_DistinguishesPurchasedAdminGrantedUsedAndRemaining()
        {
            using var ctx = CreateContext();
            ctx.Users.Add(new User { UserId = 10, FullName = "Admin User", Email = "admin2@test.local", IsActive = true });
            ctx.UserRoles.Add(new UserRole { UserId = 10, RoleId = 1 });
            await ctx.SaveChangesAsync();

            var gateway = new FakePayOSGateway();
            var paymentService = CreatePaymentService(ctx, gateway);
            var debateSvc = CreateDebateService(ctx);
            var entitlementSvc = new EntitlementService(
                new EntitlementRepository(ctx),
                NullLogger<EntitlementService>.Instance,
                ctx,
                new UserRepository(ctx),
                null);

            var buy = await paymentService.CreatePackagePurchasePaymentAsync(
                Member1Id, new PackagePurchaseRequest { PackageCode = "DEBATER_BASIC" });
            await paymentService.ProcessPayOSWebhookAsync(BuildWebhook(buy.Data!.ProviderOrderCode, 20000m));

            var grantResp = await entitlementSvc.AdminGrantDebatePassesAsync(10, new AdminGrantDebatePassesRequest
            {
                TargetUserId = Member1Id,
                Amount = 5,
                Reason = "Test grant",
                RequestId = "grant-summary-1"
            });
            Assert.True(grantResp.Success);

            var session = await debateSvc.CreateAiPracticeSessionAsync(Member1Id, new CreateAiPracticeSessionRequest
            {
                TopicId = 1, Title = "Summary Test", Topic = "Summary Test", IsAI = true, UserSide = DebateSide.PRO
            });
            await debateSvc.StartDebateSessionAsync(Member1Id, session.Data!.SessionId);

            var summary = await entitlementSvc.GetMyDebatePassesAsync(Member1Id);
            Assert.True(summary.Success);
            Assert.Equal(10, summary.Data!.TotalPurchasedPasses);
            Assert.Equal(5, summary.Data.TotalAdminGrantedPasses);
            Assert.Equal(15, summary.Data.TotalGrantedPasses);
            Assert.Equal(1, summary.Data.TotalUsedPasses);
            Assert.Equal(14, summary.Data.TotalRemainingPasses);
        }

        private sealed class SpyNotifier : ICreditRealtimeNotifier
        {
            public List<(int UserId, string EntitlementType, int UsesChanged, string? Reason)> Events { get; } = new();
            public Task NotifyCreditBalanceUpdatedAsync(int userId, long balance, long previousBalance, long amountChanged, long? transactionId = null, string? referenceId = null, string? reason = null, CancellationToken cancellationToken = default) => Task.CompletedTask;
            public Task NotifyCreditTransactionCreatedAsync(int userId, object transactionData, CancellationToken cancellationToken = default) => Task.CompletedTask;
            public Task NotifyEntitlementUpdatedAsync(int userId, string entitlementType, int usesChanged, long? paymentId = null, string? competitionScale = null, string? reason = null, CancellationToken cancellationToken = default)
            {
                Events.Add((userId, entitlementType, usesChanged, reason));
                return Task.CompletedTask;
            }
        }

        private sealed class FakePayOSGateway : IPaymentGateway
        {
            public string ProviderName => "PayOS";

            public Task<PaymentGatewayResult> CreatePaymentLinkAsync(PaymentLinkArgs args, CancellationToken cancellationToken = default) =>
                Task.FromResult(new PaymentGatewayResult
                {
                    Success = true,
                    CheckoutUrl = $"https://payos.test/checkout/{args.OrderCode}",
                    QrCode = $"QR_{args.OrderCode}"
                });

            public Task<WebhookVerificationResult> VerifyWebhookAsync(Webhook webhook, CancellationToken cancellationToken = default) =>
                Task.FromResult(new WebhookVerificationResult
                {
                    IsValid = true,
                    OrderCode = webhook.Data.OrderCode,
                    Amount = webhook.Data.Amount,
                    Code = webhook.Code,
                    Reference = webhook.Data.Reference
                });

            public Task<PaymentGatewayOrderInfo> GetPaymentLinkInformationAsync(long orderCode, CancellationToken cancellationToken = default) =>
                Task.FromResult(new PaymentGatewayOrderInfo
                {
                    Success = true,
                    OrderCode = orderCode,
                    Status = "PENDING"
                });
        }

        private sealed class FakeEvaluatorClient : IAiEvaluatorClient
        {
            public Task<EvaluateArgumentResponse?> EvaluateArgumentAsync(EvaluateArgumentRequest req, CancellationToken ct = default) =>
                Task.FromResult<EvaluateArgumentResponse?>(new EvaluateArgumentResponse(
                    7.5m,
                    "Solid point",
                    new List<CriterionScoreDto> { new("Logic", 8, "Clear") },
                    new List<string> { "Clear structure" },
                    new List<string> { "Needs data" },
                    new List<string> { "Add statistics" },
                    null,
                    null));

            public Task<EvaluateRoundResponse?> EvaluateRoundAsync(EvaluateRoundRequest req, CancellationToken ct = default) =>
                Task.FromResult<EvaluateRoundResponse?>(null);

            public Task<EvaluateSessionResponse?> EvaluateSessionAsync(EvaluateSessionRequest req, CancellationToken ct = default) =>
                Task.FromResult<EvaluateSessionResponse?>(null);

            public Task<CoachingResultDto?> CoachArgumentAsync(ArgumentCoachingRequest req, CancellationToken ct = default) =>
                Task.FromResult<CoachingResultDto?>(new CoachingResultDto(
                    new List<CriterionCoachingDto> { new("Evidence", 7, "Needs more stats", new List<string> { "PEEL" }, "Cite a study") },
                    new IdeaDevelopmentDto("Stronger claim", new List<string> { "Supporting reason" }, new List<string> { "Example" }),
                    null));

            public Task<CoachingResultDto?> CoachRoundAsync(RoundCoachingRequest req, CancellationToken ct = default) =>
                Task.FromResult<CoachingResultDto?>(null);
        }
    }
}
