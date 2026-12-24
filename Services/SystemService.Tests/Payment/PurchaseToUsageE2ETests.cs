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
using SystemService.BLL.DTOs.Competition.Management;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Debate.Implementations;
using SystemService.BLL.Services.Payment.Implementations;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.Controllers.Competition;
using SystemService.Controllers.Debate;
using SystemService.Controllers.Payment;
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

namespace SystemService.Tests.Payment
{
    public class PurchaseToUsageE2ETests : IDisposable
    {
        private readonly string _dbName = $"E2EPurchaseUsage_{Guid.NewGuid():N}";
        private readonly List<SystemDbContext> _contexts = new();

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

        private async Task<(int memberId, int participantId)> SeedAsync()
        {
            using var ctx = CreateContext();
            var memberRole = new Role { RoleName = "Member" };
            ctx.Roles.Add(memberRole);

            var member = new User { FullName = "Debater Member", Email = $"mem_{Guid.NewGuid():N}@test.com", IsActive = true };
            var participant = new User { FullName = "Participant", Email = $"part_{Guid.NewGuid():N}@test.com", IsActive = true };
            ctx.Users.AddRange(member, participant);
            await ctx.SaveChangesAsync();

            ctx.UserRoles.AddRange(
                new UserRole { UserId = member.UserId, RoleId = memberRole.RoleId },
                new UserRole { UserId = participant.UserId, RoleId = memberRole.RoleId });

            ctx.Wallets.AddRange(
                new Wallet { UserId = member.UserId, Balance = 200 },
                new Wallet { UserId = participant.UserId, Balance = 0 });

            ctx.ServicePackages.AddRange(
                new ServicePackage { PackageCode = "DEBATER_BASIC", PackageName = "Debater Basic", PackageType = "DEBATER", PriceVnd = 20000m, GrantedUses = 10, IsActive = true },
                new ServicePackage { PackageCode = "ORGANIZER_SMALL", PackageName = "Organizer Small", PackageType = "ORGANIZER", PriceVnd = 19000m, GrantedUses = 1, CompetitionScale = "SMALL", IsActive = true });

            ctx.DebateFormats.AddRange(
                new DebateFormat { FormatName = "User vs AI", MaxParticipants = 2, TotalRounds = 3, RoundDurationSeconds = 180, IsActive = true },
                new DebateFormat { FormatName = "1 vs 1", MaxParticipants = 2, TotalRounds = 3, RoundDurationSeconds = 180, IsActive = true });

            ctx.Topics.Add(new Topic { Title = "E2E Topic", Description = "Desc", Category = "education", Difficulty = "Medium", IsActive = true });
            await ctx.SaveChangesAsync();

            return (member.UserId, participant.UserId);
        }

        [Fact]
        public async Task E2E_DebaterBasic_Purchase_Webhook_SignalR_Consume_Retry_NoRag_P2pFree()
        {
            var (memberId, participantId) = await SeedAsync();
            var gateway = new ControlledPayOSGateway();
            var notifier = new SpyRealtimeNotifier();

            // 1. Purchase DEBATER_BASIC (20,000 VND = 10 passes) via PaymentsController
            long orderCode;
            long paymentId;
            using (var ctx = CreateContext())
            {
                var paymentsCtrl = CreatePaymentsController(ctx, gateway, notifier, memberId);
                var purchaseAction = await paymentsCtrl.CreatePackagePurchasePayment(
                    new PackagePurchaseRequest { PackageCode = "DEBATER_BASIC", FrontendOrigin = "http://localhost:5173" },
                    CancellationToken.None);

                var ok = Assert.IsType<OkObjectResult>(purchaseAction);
                var link = Assert.IsType<ApiResponse<PaymentLinkResponse>>(ok.Value);
                Assert.True(link.Success);
                Assert.Equal(20000m, link.Data!.Amount);
                Assert.Equal(10, link.Data.PurchasedUses);
                Assert.StartsWith("https://payos.test/checkout/", link.Data.CheckoutUrl);
                orderCode = link.Data.ProviderOrderCode;
                paymentId = link.Data.PaymentId;

                // Redirect before PayOS settles -> must still be Pending, 0 passes granted
                var statusAction = await paymentsCtrl.GetPaymentStatusByOrderCode(orderCode, CancellationToken.None);
                var statusOk = Assert.IsType<OkObjectResult>(statusAction);
                var statusPayload = Assert.IsType<ApiResponse<PaymentStatusResponse>>(statusOk.Value);
                Assert.False(statusPayload.Data!.IsCompleted);
                Assert.Null(statusPayload.Data.GrantedAt);
            }

            // 2. Invalid webhook signature must be rejected without granting passes
            gateway.NextVerification = new WebhookVerificationResult { IsValid = false, ErrorMessage = "Invalid signature" };
            using (var ctx = CreateContext())
            {
                var paymentsCtrl = CreatePaymentsController(ctx, gateway, notifier, memberId);
                var badWebhook = await paymentsCtrl.PayOSWebhook(new Webhook(), CancellationToken.None);
                Assert.IsType<BadRequestObjectResult>(badWebhook);
            }

            // 3. Valid PayOS webhook -> grants 10 passes + emits SignalR EntitlementUpdated
            gateway.NextVerification = new WebhookVerificationResult
            {
                IsValid = true,
                OrderCode = orderCode,
                Amount = 20000m,
                Code = "00",
                Reference = "PAYOS-E2E-DEB-1"
            };
            using (var ctx = CreateContext())
            {
                var paymentsCtrl = CreatePaymentsController(ctx, gateway, notifier, memberId);
                var webhookOk = await paymentsCtrl.PayOSWebhook(new Webhook(), CancellationToken.None);
                Assert.IsType<OkObjectResult>(webhookOk);
            }

            Assert.Contains(notifier.EntitlementEvents, e =>
                e.UserId == memberId && e.EntitlementType == "DEBATE_PASS" && e.UsesChanged == 10 && e.PaymentId == paymentId);

            // Verify GET /api/me/debate-passes + DB entitlement record
            using (var ctx = CreateContext())
            {
                var meCtrl = CreateMeController(ctx, memberId);
                var passesAction = await meCtrl.GetMyDebatePasses(CancellationToken.None);
                var passesOk = Assert.IsType<OkObjectResult>(passesAction);
                var passesPayload = Assert.IsType<ApiResponse<DebatePassesSummaryResponse>>(passesOk.Value);
                Assert.Equal(10, passesPayload.Data!.TotalRemainingPasses);
                Assert.Equal(10, passesPayload.Data.TotalGrantedPasses);

                var dbEnt = await ctx.UserPackageEntitlements.SingleAsync(e => e.PaymentId == paymentId);
                Assert.Equal(memberId, dbEnt.UserId);
                Assert.Equal(10, dbEnt.GrantedUses);
                Assert.Equal(10, dbEnt.RemainingUses);
            }

            // 4. Create waiting room (0 passes consumed) -> Start AI Debate (RAG=true, 1 pass consumed -> 9 left) -> Retry (still 9)
            int ragSessionId;
            using (var ctx = CreateContext())
            {
                var debateSvc = CreateDebateService(ctx, notifier);
                var created = await debateSvc.CreateAiPracticeSessionAsync(memberId, new CreateAiPracticeSessionRequest
                {
                    TopicId = 1, Title = "RAG AI", Topic = "RAG AI", IsAI = true, EnableRag = true, UserSide = DebateSide.PRO
                });
                Assert.True(created.Success);
                ragSessionId = created.Data!.SessionId;

                var meCtrl = CreateMeController(ctx, memberId);
                var beforeStart = (ApiResponse<DebatePassesSummaryResponse>)((OkObjectResult)await meCtrl.GetMyDebatePasses(CancellationToken.None)).Value!;
                Assert.Equal(10, beforeStart.Data!.TotalRemainingPasses);

                var debateCtrl = CreateDebateController(debateSvc, memberId);
                var startRes = await debateCtrl.StartDebateSession(ragSessionId, CancellationToken.None);
                Assert.IsType<OkObjectResult>(startRes);

                var retryRes = await debateCtrl.StartDebateSession(ragSessionId, CancellationToken.None);
                Assert.IsType<BadRequestObjectResult>(retryRes);

                var afterStart = (ApiResponse<DebatePassesSummaryResponse>)((OkObjectResult)await meCtrl.GetMyDebatePasses(CancellationToken.None)).Value!;
                Assert.Equal(9, afterStart.Data!.TotalRemainingPasses);
            }

            // 5. AI Practice with EnableRag = false also consumes exactly 1 pass (9 -> 8)
            using (var ctx = CreateContext())
            {
                var debateSvc = CreateDebateService(ctx, notifier);
                var created = await debateSvc.CreateAiPracticeSessionAsync(memberId, new CreateAiPracticeSessionRequest
                {
                    TopicId = 1, Title = "NoRAG AI", Topic = "NoRAG AI", IsAI = true, EnableRag = false, UserSide = DebateSide.PRO
                });
                var startRes = await debateSvc.StartDebateSessionAsync(memberId, created.Data!.SessionId);
                Assert.True(startRes.Success);

                var meCtrl = CreateMeController(ctx, memberId);
                var afterNoRag = (ApiResponse<DebatePassesSummaryResponse>)((OkObjectResult)await meCtrl.GetMyDebatePasses(CancellationToken.None)).Value!;
                Assert.Equal(8, afterNoRag.Data!.TotalRemainingPasses);
            }

            // 6. P2P 1v1 deducts 1 Debate Pass per human participant on start (8 -> 7 for memberId, Reward Wallet still 200)
            using (var ctx = CreateContext())
            {
                ctx.UserPackageEntitlements.Add(new UserPackageEntitlement
                {
                    UserId = participantId,
                    PackageId = 1,
                    EntitlementType = PackageConstants.EntitlementTypeDebatePass,
                    GrantedUses = 1,
                    RemainingUses = 1,
                    PurchasedAt = DateTime.UtcNow
                });
                await ctx.SaveChangesAsync();

                var debateSvc = CreateDebateService(ctx, notifier);
                var p2p = await debateSvc.CreateP2pSessionAsync(memberId, new CreateP2pSessionRequest
                {
                    TopicId = 1, Title = "P2P", Topic = "P2P", UserSide = DebateSide.PRO
                });
                await debateSvc.JoinP2pSessionAsync(participantId, p2p.Data!.SessionId, new JoinSessionRequest());
                var startP2p = await debateSvc.StartDebateSessionAsync(memberId, p2p.Data.SessionId);
                Assert.True(startP2p.Success);

                var meCtrl = CreateMeController(ctx, memberId);
                var afterP2p = (ApiResponse<DebatePassesSummaryResponse>)((OkObjectResult)await meCtrl.GetMyDebatePasses(CancellationToken.None)).Value!;
                Assert.Equal(7, afterP2p.Data!.TotalRemainingPasses);
                Assert.Equal(200, (await ctx.Wallets.SingleAsync(w => w.UserId == memberId)).Balance);
            }
        }

        [Fact]
        public async Task E2E_NoDebatePass_CreateAiPractice_Returns400WithPassNumbers_AndNoRoom()
        {
            var (memberId, _) = await SeedAsync();
            using var ctx = CreateContext();
            var debateCtrl = CreateDebateController(CreateDebateService(ctx, new SpyRealtimeNotifier()), memberId);

            var res = await debateCtrl.CreateAiPracticeSession(new CreateAiPracticeSessionRequest
            {
                TopicId = 1, Title = "AI", Topic = "AI", IsAI = true, UserSide = DebateSide.PRO
            }, CancellationToken.None);

            var bad = Assert.IsType<BadRequestObjectResult>(res);
            var body = Assert.IsType<ApiResponse<InsufficientDebatePassesData>>(bad.Value);
            Assert.Equal(PackageConstants.ErrorInsufficientDebatePasses, body.Code);
            Assert.Equal(1, body.Data!.RequiredPasses);
            Assert.Equal(0, body.Data.CurrentPasses);
            Assert.Equal(1, body.Data.MissingPasses);
            Assert.False(await ctx.DebateSessions.AnyAsync());
        }

        [Fact]
        public async Task E2E_OrganizerSmall_Purchase_Webhook_CreateCompetition_ExhaustedBlocksSecond_ParticipantFree()
        {
            var (memberId, participantId) = await SeedAsync();
            var gateway = new ControlledPayOSGateway();
            var notifier = new SpyRealtimeNotifier();
            using (var ctx = CreateContext()) // only a verified Organizer buys organizer packages and creates competitions
            {
                var organizerRole = new Role { RoleName = "Organizer" };
                ctx.Roles.Add(organizerRole);
                ctx.UserRoles.RemoveRange(ctx.UserRoles.Where(ur => ur.UserId == memberId));
                ctx.UserRoles.Add(new UserRole { UserId = memberId, Role = organizerRole });
                ctx.Users.Single(u => u.UserId == memberId).OrganizerVerificationStatus = "Verified";
                await ctx.SaveChangesAsync();
            }

            long orderCode;
            using (var ctx = CreateContext())
            {
                var paymentsCtrl = CreatePaymentsController(ctx, gateway, notifier, memberId);
                var purchaseAction = await paymentsCtrl.CreatePackagePurchasePayment(
                    new PackagePurchaseRequest { PackageCode = "ORGANIZER_SMALL", FrontendOrigin = "http://localhost:5173" },
                    CancellationToken.None);

                var ok = Assert.IsType<OkObjectResult>(purchaseAction);
                var link = Assert.IsType<ApiResponse<PaymentLinkResponse>>(ok.Value);
                Assert.Equal(19000m, link.Data!.Amount);
                Assert.Equal(1, link.Data.PurchasedUses);
                Assert.Equal("SMALL", link.Data.CompetitionScale);
                orderCode = link.Data.ProviderOrderCode;
            }

            gateway.NextVerification = new WebhookVerificationResult
            {
                IsValid = true,
                OrderCode = orderCode,
                Amount = 19000m,
                Code = "00",
                Reference = "PAYOS-E2E-ORG-1"
            };
            using (var ctx = CreateContext())
            {
                var paymentsCtrl = CreatePaymentsController(ctx, gateway, notifier, memberId);
                Assert.IsType<OkObjectResult>(await paymentsCtrl.PayOSWebhook(new Webhook(), CancellationToken.None));
            }

            Assert.Contains(notifier.EntitlementEvents, e =>
                e.UserId == memberId && e.EntitlementType == "ORGANIZER_RIGHT" && e.CompetitionScale == "SMALL");

            int compId;
            using (var ctx = CreateContext())
            {
                var compCtrl = CreateCompetitionsController(ctx, notifier, memberId);
                var req = new CreateCompetitionRequest
                {
                    Title = "E2E Small Cup",
                    CompetitionType = "INDIVIDUAL",
                    MaxParticipants = 8,
                    RegistrationStart = DateTime.UtcNow.AddMinutes(-5),
                    RegistrationEnd = DateTime.UtcNow.AddDays(1),
                    StartDate = DateTime.UtcNow.AddDays(2)
                };

                var createAction = await compCtrl.Create(req, CancellationToken.None);
                var ok = Assert.IsType<OkObjectResult>(createAction);
                var created = Assert.IsType<ApiResponse<CompetitionResponse>>(ok.Value);
                Assert.True(created.Success);
                compId = created.Data!.CompetitionId;
                // The right is charged when an admin approves the competition
                await CompetitionApprovalForTests.ApproveAsync(ctx, compId, notifier);

                var meCtrl = CreateMeController(ctx, memberId);
                var orgEnts = (ApiResponse<OrganizerEntitlementsSummaryResponse>)((OkObjectResult)await meCtrl.GetMyOrganizerEntitlements(CancellationToken.None)).Value!;
                Assert.Equal(0, orgEnts.Data!.TotalRemainingRights);

                // Second competition must be rejected with INSUFFICIENT_ORGANIZER_ENTITLEMENT
                var secondAction = await compCtrl.Create(new CreateCompetitionRequest
                {
                    Title = "Second Cup",
                    CompetitionType = "INDIVIDUAL",
                    MaxParticipants = 8,
                    RegistrationStart = DateTime.UtcNow.AddDays(3),
                    RegistrationEnd = DateTime.UtcNow.AddDays(4),
                    StartDate = DateTime.UtcNow.AddDays(5)
                }, CancellationToken.None);
                var bad = Assert.IsType<BadRequestObjectResult>(secondAction);
                var err = Assert.IsType<ApiResponse<InsufficientOrganizerEntitlementData>>(bad.Value);
                Assert.Equal(PackageConstants.ErrorInsufficientOrganizerEntitlement, err.Code);
            }

            // Open registration and verify participant registration is free (0 credits, 0 passes)
            using (var ctx = CreateContext())
            {
                var compSvc = CreateCompetitionService(ctx, notifier);
                // New competitions wait for the admin review: approve it as an admin would
                ctx.Competitions.Single(c => c.CompetitionId == compId).ApprovalStatus = "Approved";
                ctx.SaveChanges();
                Assert.True((await compSvc.OpenRegistrationAsync(compId, memberId)).Success);

                var regSvc = new CompetitionRegistrationService(
                    new CompetitionRegistrationRepository(ctx),
                    new CompetitionRepository(ctx));
                var regRes = await regSvc.RegisterAsync(compId, participantId);
                Assert.True(regRes.Success);
                Assert.Equal(200, (await ctx.Wallets.SingleAsync(w => w.UserId == memberId)).Balance);
                Assert.Equal(0, (await ctx.Wallets.SingleAsync(w => w.UserId == participantId)).Balance);
            }
        }

        private PaymentsController CreatePaymentsController(
            SystemDbContext ctx,
            IPaymentGateway gateway,
            ICreditRealtimeNotifier notifier,
            int userId)
        {
            var cfg = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["PayOS:FrontendOrigin"] = "http://localhost:5173" })
                .Build();
            var svc = new PaymentService(
                ctx,
                new WalletRepository(ctx),
                new CreditPackageRepository(ctx),
                new PaymentRepository(ctx),
                gateway,
                cfg,
                NullLogger<PaymentService>.Instance,
                new RewardRepository(ctx),
                notifier,
                new ServicePackageRepository(ctx),
                new EntitlementRepository(ctx));

            var ctrl = new PaymentsController(svc);
            SetUser(ctrl, userId, "Member");
            return ctrl;
        }

        private MeEntitlementsController CreateMeController(SystemDbContext ctx, int userId)
        {
            var ctrl = new MeEntitlementsController(new EntitlementService(new EntitlementRepository(ctx), NullLogger<EntitlementService>.Instance));
            SetUser(ctrl, userId, "Member");
            return ctrl;
        }

        private DebateService CreateDebateService(SystemDbContext ctx, ICreditRealtimeNotifier notifier) =>
            new(
                new DebateRepository(ctx),
                new UserRepository(ctx),
                null,
                NullLogger<DebateService>.Instance,
                new DebateEvaluationCoordinator(),
                null,
                new WalletRepository(ctx),
                null,
                notifier,
                new EntitlementService(new EntitlementRepository(ctx), NullLogger<EntitlementService>.Instance));

        private static DebateController CreateDebateController(DebateService svc, int userId)
        {
            var ctrl = new DebateController(svc);
            SetUser(ctrl, userId, "Member");
            return ctrl;
        }

        private CompetitionService CreateCompetitionService(SystemDbContext ctx, ICreditRealtimeNotifier notifier) =>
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
                new EntitlementService(new EntitlementRepository(ctx), NullLogger<EntitlementService>.Instance));

        private CompetitionsController CreateCompetitionsController(SystemDbContext ctx, ICreditRealtimeNotifier notifier, int userId)
        {
            var ctrl = new CompetitionsController(
                CreateCompetitionService(ctx, notifier),
                new CompetitionDebateBridgeService(ctx, new DebateRepository(ctx), new CompetitionTeamRepository(ctx)),
                null!);
            SetUser(ctrl, userId, "Member");
            return ctrl;
        }

        private static void SetUser(ControllerBase controller, int userId, string role)
        {
            controller.ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext
                {
                    User = new ClaimsPrincipal(new ClaimsIdentity(new[]
                    {
                        new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                        new Claim(ClaimTypes.Role, role)
                    }, "Test"))
                }
            };
        }

        private sealed class ControlledPayOSGateway : IPaymentGateway
        {
            public string ProviderName => "PayOS";
            public WebhookVerificationResult NextVerification { get; set; } = new() { IsValid = false };

            public Task<PaymentGatewayResult> CreatePaymentLinkAsync(PaymentLinkArgs args, CancellationToken cancellationToken = default) =>
                Task.FromResult(new PaymentGatewayResult
                {
                    Success = true,
                    CheckoutUrl = $"https://payos.test/checkout/{args.OrderCode}",
                    QrCode = $"QR_{args.OrderCode}"
                });

            public Task<WebhookVerificationResult> VerifyWebhookAsync(Webhook webhook, CancellationToken cancellationToken = default) =>
                Task.FromResult(NextVerification);

            public Task<PaymentGatewayOrderInfo> GetPaymentLinkInformationAsync(long orderCode, CancellationToken cancellationToken = default) =>
                Task.FromResult(new PaymentGatewayOrderInfo { Success = true, OrderCode = orderCode, Status = "PENDING" });
        }

        private sealed class SpyRealtimeNotifier : ICreditRealtimeNotifier
        {
            public List<(int UserId, string EntitlementType, int UsesChanged, long? PaymentId, string? CompetitionScale, string? Reason)> EntitlementEvents { get; } = new();

            public Task NotifyCreditBalanceUpdatedAsync(int userId, long balance, long previousBalance, long amountChanged, long? transactionId = null, string? referenceId = null, string? reason = null, CancellationToken cancellationToken = default) =>
                Task.CompletedTask;

            public Task NotifyCreditTransactionCreatedAsync(int userId, object transactionData, CancellationToken cancellationToken = default) =>
                Task.CompletedTask;

            public Task NotifyEntitlementUpdatedAsync(int userId, string entitlementType, int usesChanged, long? paymentId = null, string? competitionScale = null, string? reason = null, CancellationToken cancellationToken = default)
            {
                EntitlementEvents.Add((userId, entitlementType, usesChanged, paymentId, competitionScale, reason));
                return Task.CompletedTask;
            }
        }
    }
}
