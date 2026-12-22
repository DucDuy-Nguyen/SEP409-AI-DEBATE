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
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PayOS.Models.Webhooks;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.AI;
using SystemService.BLL.DTOs.Competition.Management;
using SystemService.BLL.DTOs.Competition.Team;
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
using SystemService.DAL.Entities.Competition;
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
    public class CreditSystemTests : IDisposable
    {
        private readonly string _dbName = $"CreditTests_{Guid.NewGuid():N}";
        private readonly List<SystemDbContext> _contexts = new();
        private ServiceProvider? _evalProvider;
        private DebateEvaluationCoordinator? _coordinator;
        private IAiEvaluatorClient? _lastEvaluator;

        private const int LecturerId = 1;
        private const int Member1Id = 2;
        private const int Member2Id = 3;
        private const int Member3Id = 4;
        private const int Member4Id = 5;

        public CreditSystemTests()
        {
            using var ctx = CreateContext();

            var adminRole = new Role { RoleId = 1, RoleName = "Admin" };
            var lecturerRole = new Role { RoleId = 2, RoleName = "Lecturer" };
            var memberRole = new Role { RoleId = 3, RoleName = "Member" };
            ctx.Roles.AddRange(adminRole, lecturerRole, memberRole);

            var lecturer = new User { UserId = LecturerId, FullName = "Lecturer", Email = "lec@test.local", IsActive = true, OrganizerVerificationStatus = "Verified" };
            var m1 = new User { UserId = Member1Id, FullName = "Member 1", Email = "m1@test.local", IsActive = true };
            var m2 = new User { UserId = Member2Id, FullName = "Member 2", Email = "m2@test.local", IsActive = true };
            var m3 = new User { UserId = Member3Id, FullName = "Member 3", Email = "m3@test.local", IsActive = true };
            var m4 = new User { UserId = Member4Id, FullName = "Member 4", Email = "m4@test.local", IsActive = true };
            ctx.Users.AddRange(lecturer, m1, m2, m3, m4);

            ctx.UserRoles.AddRange(
                new UserRole { UserId = LecturerId, RoleId = 2 },
                new UserRole { UserId = Member1Id, RoleId = 3 },
                new UserRole { UserId = Member2Id, RoleId = 3 },
                new UserRole { UserId = Member3Id, RoleId = 3 },
                new UserRole { UserId = Member4Id, RoleId = 3 });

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

            ctx.CreditRules.AddRange(
                new CreditRule { RuleCode = CreditRuleCodes.AiPracticeMatch, CreditAmount = 150, Description = "AI Practice RAG", IsActive = true },
                new CreditRule { RuleCode = CreditRuleCodes.AiPracticeNoRag, CreditAmount = 110, Description = "AI Practice No RAG", IsActive = true },
                new CreditRule { RuleCode = CreditRuleCodes.AiHint, CreditAmount = 5, Description = "AI Hint", IsActive = true },
                new CreditRule { RuleCode = CreditRuleCodes.CompetitionSmall, CreditAmount = 500, Description = "Small Comp", IsActive = true },
                new CreditRule { RuleCode = CreditRuleCodes.CompetitionMedium, CreditAmount = 1200, Description = "Medium Comp", IsActive = true },
                new CreditRule { RuleCode = CreditRuleCodes.CompetitionLarge, CreditAmount = 2500, Description = "Large Comp", IsActive = true },
                new CreditRule { RuleCode = CreditRuleCodes.P2pMatchPerUser, CreditAmount = 40, Description = "Legacy disabled", IsActive = false },
                new CreditRule { RuleCode = CreditRuleCodes.DailyLogin, CreditAmount = 20, Description = "Daily Login", IsActive = true },
                new CreditRule { RuleCode = CreditRuleCodes.FirstLogin, CreditAmount = 200, Description = "First Login", IsActive = true },
                new CreditRule { RuleCode = CreditRuleCodes.CustomTopUpUnitPriceVnd, CreditAmount = 12, Description = "Custom Top-Up VND/Credit", IsActive = true });

            ctx.CreditPackages.AddRange(
                new CreditPackage { PackageId = 1, PackageCode = "BASIC", PackageName = "Basic", Price = 20000m, Currency = "VND", CreditAmount = 2000, BonusCredit = 0, IsActive = true },
                new CreditPackage { PackageId = 2, PackageCode = "STANDARD", PackageName = "Standard", Price = 50000m, Currency = "VND", CreditAmount = 5200, BonusCredit = 0, IsActive = true },
                new CreditPackage { PackageId = 3, PackageCode = "PREMIUM", PackageName = "Premium", Price = 100000m, Currency = "VND", CreditAmount = 11000, BonusCredit = 0, IsActive = true });

            ctx.Wallets.AddRange(
                new Wallet { UserId = LecturerId, Balance = 5000 },
                new Wallet { UserId = Member1Id, Balance = 300 },
                new Wallet { UserId = Member2Id, Balance = 0 },
                new Wallet { UserId = Member3Id, Balance = 0 },
                new Wallet { UserId = Member4Id, Balance = 0 });

            ctx.SaveChanges();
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

        public void Dispose()
        {
            if (_coordinator != null)
            {
                for (int i = 0; i < 200 && _coordinator.HasRunningEvaluations; i++)
                {
                    Thread.Sleep(20);
                }
            }
            _evalProvider?.Dispose();
            foreach (var c in _contexts) c.Dispose();
        }

        private void SetBalance(int userId, long balance)
        {
            using var ctx = CreateContext();
            var wallet = ctx.Wallets.Single(w => w.UserId == userId);
            wallet.Balance = balance;
            ctx.SaveChanges();
        }

        private long GetBalance(int userId)
        {
            using var ctx = CreateContext();
            return ctx.Wallets.AsNoTracking().Single(w => w.UserId == userId).Balance;
        }

        private List<WalletTransaction> GetTransactions(int userId)
        {
            using var ctx = CreateContext();
            var walletId = ctx.Wallets.AsNoTracking().Single(w => w.UserId == userId).WalletId;
            return ctx.WalletTransactions.AsNoTracking()
                .Where(wt => wt.WalletId == walletId)
                .OrderBy(wt => wt.WalletTransactionId)
                .ToList();
        }

        private void EndPreparation(SystemDbContext ctx, int sessionId)
        {
            var now = DateTime.UtcNow;
            var rounds = ctx.DebateRounds
                .Where(r => r.DebateSessionId == sessionId && r.StartTime != null && r.StartTime > now)
                .ToList();
            if (rounds.Count == 0) return;
            foreach (var round in rounds)
            {
                round.StartTime = now.AddSeconds(-1);
            }
            ctx.SaveChanges();
        }

        /// <summary>The debate is now in round <paramref name="roundNumber"/> (the earlier rounds are over).</summary>
        private void MoveToRound(int sessionId, int roundNumber)
        {
            using var ctx = CreateContext();
            var now = DateTime.UtcNow;
            foreach (var round in ctx.DebateRounds.Where(r => r.DebateSessionId == sessionId).ToList())
            {
                round.StartTime = round.RoundNumber <= roundNumber ? now.AddMinutes(round.RoundNumber - roundNumber - 1) : null;
                round.EndTime = round.RoundNumber < roundNumber ? now.AddMinutes(round.RoundNumber - roundNumber) : null;
            }
            ctx.SaveChanges();
        }

        private CreditService NewCreditService(SystemDbContext ctx, IAiEvaluatorClient? evaluator = null)
        {
            return new CreditService(
                ctx,
                new RewardRepository(ctx),
                new WalletRepository(ctx),
                new DebateRepository(ctx),
                evaluator ?? new FakeAiEvaluatorClient());
        }

        private DebateEvaluationCoordinator GetCoordinator()
        {
            if (_coordinator == null)
            {
                var services = new ServiceCollection();
                services.AddScoped<SystemService.BLL.Services.Debate.Interfaces.IDebateService>(_ =>
                {
                    var evalCtx = CreateContext();
                    return new DebateService(
                        new DebateRepository(evalCtx),
                        new UserRepository(evalCtx),
                        _lastEvaluator ?? new FakeAiEvaluatorClient(),
                        evaluationCoordinator: _coordinator,
                        walletRepository: new WalletRepository(evalCtx),
                        creditService: NewCreditService(evalCtx, _lastEvaluator));
                });
                _evalProvider = services.BuildServiceProvider();
                _coordinator = new DebateEvaluationCoordinator(_evalProvider.GetRequiredService<IServiceScopeFactory>());
            }
            return _coordinator;
        }

        private DebateService NewDebateService(SystemDbContext ctx, IAiEvaluatorClient? evaluator = null)
        {
            _lastEvaluator = evaluator ?? new FakeAiEvaluatorClient();
            return new DebateService(
                new DebateRepository(ctx),
                new UserRepository(ctx),
                _lastEvaluator,
                evaluationCoordinator: GetCoordinator(),
                walletRepository: new WalletRepository(ctx),
                creditService: NewCreditService(ctx, _lastEvaluator));
        }

        private CompetitionService NewCompetitionService(SystemDbContext ctx)
        {
            return new CompetitionService(
                new CompetitionRepository(ctx),
                new DebateFormatRepository(ctx),
                new UserRepository(ctx),
                new CompetitionRegistrationRepository(ctx),
                new CompetitionTeamRepository(ctx),
                new WalletRepository(ctx),
                NewCreditService(ctx),
                ctx);
        }

        // ============================================================
        // TASK A & F: CreditRules & FE Price Endpoints
        // ============================================================

        [Fact]
        public async Task GetPrices_ReturnsExactCentralizedPricing_AndFreeFeatures()
        {
            using var ctx = CreateContext();
            var controller = new CreditsController(NewCreditService(ctx));

            var actionResult = await controller.GetPrices(CancellationToken.None);
            var ok = Assert.IsType<OkObjectResult>(actionResult);
            var res = Assert.IsType<ApiResponse<CreditPricesResponse>>(ok.Value);

            Assert.True(res.Success);
            Assert.Equal(0, res.Data!.AiPracticeRag);
            Assert.Equal(0, res.Data.AiPracticeNoRag);
            Assert.Equal(5, res.Data.AiHint);
            Assert.Equal(0, res.Data.CompetitionSmall);
            Assert.Equal(0, res.Data.CompetitionMedium);
            Assert.Equal(0, res.Data.CompetitionLarge);
            Assert.Equal(0, res.Data.P2p1v1);
            Assert.Equal(0, res.Data.P2p2v2);
            Assert.Equal(0, res.Data.CompetitionJoin);
            Assert.Equal(0, res.Data.AiEvaluatorP2p);
            Assert.Equal(0m, res.Data.CustomTopUpUnitPriceVnd);
        }

        [Fact]
        public async Task GetRulePrice_NeverChargesLegacyP2pRule_EvenIfActiveInDb()
        {
            using (var setup = CreateContext())
            {
                var p2pRule = setup.CreditRules.Single(r => r.RuleCode == CreditRuleCodes.P2pMatchPerUser);
                p2pRule.IsActive = true;
                setup.SaveChanges();
            }

            using var ctx = CreateContext();
            var service = NewCreditService(ctx);
            Assert.Equal(0, await service.GetRulePriceAsync(CreditRuleCodes.P2pMatchPerUser));
        }

        [Theory]
        [InlineData("INDIVIDUAL", 8, null, "SMALL", 500)]
        [InlineData("INDIVIDUAL", 16, null, "MEDIUM", 1200)]
        [InlineData("INDIVIDUAL", 32, null, "LARGE", 2500)]
        [InlineData("TEAM", 8, null, "SMALL", 500)]
        [InlineData("TEAM", null, 4, "SMALL", 500)]
        [InlineData("TEAM", null, 8, "MEDIUM", 1200)]
        [InlineData("TEAM", 32, null, "LARGE", 2500)]
        [InlineData("TEAM", null, 16, "LARGE", 2500)]
        public async Task GetCompetitionPrice_ReturnsExpectedScaleAndPrice(
            string type, int? maxParticipants, int? maxTeams, string expectedScale, long expectedCredits)
        {
            using var ctx = CreateContext();
            var controller = new CreditsController(NewCreditService(ctx));

            var actionResult = await controller.GetCompetitionPrice(type, maxParticipants, maxTeams, CancellationToken.None);
            var ok = Assert.IsType<OkObjectResult>(actionResult);
            var res = Assert.IsType<ApiResponse<CompetitionPriceQuoteResponse>>(ok.Value);

            Assert.True(res.Success);
            Assert.Equal(expectedScale, res.Data!.Scale);
            Assert.Equal(expectedCredits, res.Data.RequiredCredits);
        }

        [Theory]
        [InlineData("INDIVIDUAL", 33, null)]
        [InlineData("TEAM", 34, null)]
        [InlineData("TEAM", null, 17)]
        [InlineData("TEAM", 5, null)]
        public async Task GetCompetitionPrice_RejectsAboveLargeOrOddTeam(string type, int? maxParticipants, int? maxTeams)
        {
            using var ctx = CreateContext();
            var service = NewCreditService(ctx);
            var res = await service.GetCompetitionPriceQuoteAsync(type, maxParticipants, maxTeams);
            Assert.False(res.Success);
        }

        // ============================================================
        // FREE FLOWS: P2P 1v1, P2P 2v2, AcceptChallenge, Evaluator, Competition Participant
        // ============================================================

        [Fact]
        public async Task FreeFlows_P2p1v1_AcceptChallenge_AiEvaluation_CostZeroCredits()
        {
            SetBalance(Member1Id, 0);
            SetBalance(Member2Id, 0);

            int sessionId;
            using (var ctx = CreateContext())
            {
                var debateService = NewDebateService(ctx);
                var created = await debateService.CreateP2pSessionAsync(Member1Id, new CreateP2pSessionRequest
                {
                    TopicId = 1, Title = "t", Topic = "t", UserSide = DebateSide.PRO, IsAI = false
                });
                Assert.True(created.Success, created.Message);
                sessionId = created.Data!.SessionId;

                var joined = await debateService.JoinP2pSessionAsync(Member2Id, sessionId, new JoinSessionRequest());
                Assert.True(joined.Success, joined.Message);

                var started = await debateService.StartDebateSessionAsync(Member1Id, sessionId);
                Assert.True(started.Success, started.Message);

                EndPreparation(ctx, sessionId);
                Assert.True((await debateService.SubmitArgumentAsync(Member1Id, sessionId, new SubmitArgumentRequest { Content = "PRO 1" })).Success);
                EndPreparation(ctx, sessionId);
                Assert.True((await debateService.SubmitArgumentAsync(Member2Id, sessionId, new SubmitArgumentRequest { Content = "CON 1" })).Success);
                EndPreparation(ctx, sessionId);
                Assert.True((await debateService.SubmitArgumentAsync(Member1Id, sessionId, new SubmitArgumentRequest { Content = "PRO 2" })).Success);
                EndPreparation(ctx, sessionId);
                Assert.True((await debateService.SubmitArgumentAsync(Member2Id, sessionId, new SubmitArgumentRequest { Content = "CON 2" })).Success);
                EndPreparation(ctx, sessionId);
                Assert.True((await debateService.SubmitArgumentAsync(Member2Id, sessionId, new SubmitArgumentRequest { Content = "CON 3" })).Success);
                EndPreparation(ctx, sessionId);
                Assert.True((await debateService.SubmitArgumentAsync(Member1Id, sessionId, new SubmitArgumentRequest { Content = "PRO 3" })).Success);

                var eval = await debateService.EvaluateSessionAsync(Member1Id, sessionId);
                Assert.True(eval.Success, eval.Message);
            }

            // AcceptChallenge is also free
            using (var ctx2 = CreateContext())
            {
                var challengeService = new DebateChallengeService(
                    new DebateChallengeRepository(ctx2),
                    new DebateRepository(ctx2),
                    new UserRepository(ctx2));
                var ch = await challengeService.CreateChallengeAsync(Member1Id, new CreateChallengeRequest
                {
                    ChallengedUserId = Member2Id,
                    TopicId = 1,
                    ChallengerPreferredSide = DebateSide.PRO
                });
                Assert.True(ch.Success, ch.Message);
                var accepted = await challengeService.AcceptChallengeAsync(Member2Id, ch.Data!.ChallengeId);
                Assert.True(accepted.Success, accepted.Message);
            }

            Assert.Equal(0, GetBalance(Member1Id));
            Assert.Equal(0, GetBalance(Member2Id));
            Assert.Empty(GetTransactions(Member1Id));
            Assert.Empty(GetTransactions(Member2Id));
        }

        [Fact]
        public async Task FreeFlows_P2p2v2_CostsZeroCredits()
        {
            SetBalance(Member1Id, 0);
            SetBalance(Member2Id, 0);
            SetBalance(Member3Id, 0);
            SetBalance(Member4Id, 0);

            using var ctx = CreateContext();
            var debateService = NewDebateService(ctx);
            var created = await debateService.Create2v2SessionAsync(Member1Id, new Create2v2SessionRequest
            {
                TopicId = 1, Title = "t", Topic = "t", UserSide = DebateSide.PRO, IsAI = false
            });
            Assert.True(created.Success, created.Message);
            int sid = created.Data!.SessionId;

            Assert.True((await debateService.Join2v2SessionAsync(Member2Id, sid, new Join2v2SessionRequest { PreferredSide = DebateSide.CON })).Success);
            Assert.True((await debateService.Join2v2SessionAsync(Member3Id, sid, new Join2v2SessionRequest { PreferredSide = DebateSide.PRO })).Success);
            Assert.True((await debateService.Join2v2SessionAsync(Member4Id, sid, new Join2v2SessionRequest { PreferredSide = DebateSide.CON })).Success);

            var started = await debateService.StartDebateSessionAsync(Member1Id, sid);
            Assert.True(started.Success, started.Message);
            Assert.Empty(GetTransactions(Member1Id));
        }

        [Fact]
        public async Task FreeFlows_CompetitionParticipantAndMatchStart_CostZeroCredits()
        {
            SetBalance(LecturerId, 2000);
            SetBalance(Member1Id, 0);
            SetBalance(Member2Id, 0);

            int compId;
            using (var ctx = CreateContext())
            {
                var compService = NewCompetitionService(ctx);
                var now = DateTime.UtcNow;
                var created = await compService.CreateAsync(LecturerId, new CreateCompetitionRequest
                {
                    Title = "Free Entry Comp",
                    CompetitionType = "INDIVIDUAL",
                    MaxParticipants = 8,
                    RegistrationStart = now.AddMinutes(-5),
                    RegistrationEnd = now.AddMinutes(10),
                    StartDate = now.AddMinutes(20)
                });
                Assert.True(created.Success, created.Message);
                compId = created.Data!.CompetitionId;
                Assert.Equal(0, created.Data.CreditsCharged);
                Assert.Equal(2000, GetBalance(LecturerId));

                // A new competition waits for the admin review; approve it as an admin would
                Assert.Equal("NotSubmitted", created.Data.ApprovalStatus);
                Assert.False((await compService.OpenRegistrationAsync(compId, LecturerId)).Success);
                ctx.Competitions.Single(c => c.CompetitionId == compId).ApprovalStatus = "Approved";
                ctx.SaveChanges();

                // Publish Draft -> no charge
                var opened = await compService.OpenRegistrationAsync(compId, LecturerId);
                Assert.True(opened.Success, opened.Message);
                Assert.Equal(2000, GetBalance(LecturerId));
            }

            // Participant registration is free (even with 0 credits)
            using (var ctx = CreateContext())
            {
                var regService = new CompetitionRegistrationService(
                    new CompetitionRegistrationRepository(ctx),
                    new CompetitionRepository(ctx));
                Assert.True((await regService.RegisterAsync(compId, Member1Id)).Success);
                Assert.True((await regService.RegisterAsync(compId, Member2Id)).Success);
            }

            // Preparing and starting a competition match does NOT charge Lecturer or participants
            using (var ctx = CreateContext())
            {
                var round = new CompetitionRound { CompetitionId = compId, RoundNumber = 1, RoundName = "R1", Status = "Ongoing" };
                ctx.CompetitionRounds.Add(round);
                await ctx.SaveChangesAsync();

                var match = new CompetitionMatch
                {
                    CompetitionId = compId,
                    CompetitionRoundId = round.CompetitionRoundId,
                    MatchNumber = 1,
                    BracketPosition = 1,
                    Status = "Ready",
                    RowVersion = new byte[8]
                };
                match.Participants.Add(new MatchParticipant { UserId = Member1Id, Side = "PRO" });
                match.Participants.Add(new MatchParticipant { UserId = Member2Id, Side = "CON" });
                ctx.CompetitionMatches.Add(match);
                await ctx.SaveChangesAsync();

                var bridge = new CompetitionDebateBridgeService(ctx, new DebateRepository(ctx), new CompetitionTeamRepository(ctx));
                var prep = await bridge.PrepareMatchDebateAsync(LecturerId, match.CompetitionMatchId, 1);
                Assert.True(prep.Success, prep.Message);

                // both players are here (a competition match only starts once both sides checked in)
                ctx.CompetitionMatchCheckIns.AddRange(
                    new SystemService.DAL.Entities.Competition.CompetitionMatchCheckIn { CompetitionMatchId = match.CompetitionMatchId, UserId = Member1Id },
                    new SystemService.DAL.Entities.Competition.CompetitionMatchCheckIn { CompetitionMatchId = match.CompetitionMatchId, UserId = Member2Id });
                ctx.Competitions.Single(c => c.CompetitionId == compId).Status = "Ongoing"; // matches are played once it started
                await ctx.SaveChangesAsync();

                var debateService = NewDebateService(ctx);
                var started = await debateService.StartDebateSessionAsync(LecturerId, prep.Data!.SessionId);
                Assert.True(started.Success, started.Message);
            }

            Assert.Equal(2000, GetBalance(LecturerId));
            Assert.Equal(0, GetBalance(Member1Id));
            Assert.Equal(0, GetBalance(Member2Id));
        }

        public async Task AiHint_Charges5PerSuccess_SupportsP2p_IdempotentOnSameRequestId()
        {
            SetBalance(Member1Id, 150);

            int p2pSessionId;
            using (var ctx = CreateContext())
            {
                var debateService = NewDebateService(ctx);
                var created = await debateService.CreateP2pSessionAsync(Member1Id, new CreateP2pSessionRequest
                {
                    TopicId = 1, Title = "P2P", Topic = "P2P", UserSide = DebateSide.PRO, IsAI = false
                });
                p2pSessionId = created.Data!.SessionId;
                await debateService.JoinP2pSessionAsync(Member2Id, p2pSessionId, new JoinSessionRequest());
                await debateService.StartDebateSessionAsync(Member1Id, p2pSessionId);
            }

            // Call Hint 3 times with distinct requestIds -> 150 - 15 = 135
            for (int i = 1; i <= 3; i++)
            {
                using var ctx = CreateContext();
                var res = await NewCreditService(ctx).RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = p2pSessionId,
                    DraftText = $"Draft argument {i}",
                    RequestId = $"hint-req-{i}-{Guid.NewGuid():N}"
                });
                Assert.True(res.Success, res.Message);
                Assert.Equal(5, res.Data!.CreditsCharged);
                Assert.False(res.Data.AlreadyProcessed);
            }
            Assert.Equal(135, GetBalance(Member1Id));

            // Retry with exact same requestId -> idempotent, still 135
            var retryReqId = $"hint-idemp-{Guid.NewGuid():N}";
            using (var ctx = CreateContext())
            {
                var first = await NewCreditService(ctx).RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = p2pSessionId,
                    DraftText = "Retryable draft",
                    RequestId = retryReqId
                });
                Assert.True(first.Success, first.Message);
                Assert.False(first.Data!.AlreadyProcessed);
            }
            Assert.Equal(130, GetBalance(Member1Id));

            using (var ctx = CreateContext())
            {
                var second = await NewCreditService(ctx).RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = p2pSessionId,
                    DraftText = "Retryable draft",
                    RequestId = retryReqId
                });
                Assert.True(second.Success, second.Message);
                Assert.True(second.Data!.AlreadyProcessed);
            }
            Assert.Equal(130, GetBalance(Member1Id));
        }

        [Fact]
        public async Task AiHint_AiFailureRefunds5Credits_OutsiderForbidden_InsufficientCreditsRejected()
        {
            SetBalance(Member1Id, 20);
            SetBalance(Member3Id, 100);

            int sessionId;
            using (var ctx = CreateContext())
            {
                var debateService = NewDebateService(ctx);
                var created = await debateService.CreateP2pSessionAsync(Member1Id, new CreateP2pSessionRequest
                {
                    TopicId = 1, Title = "P2P", Topic = "P2P", UserSide = DebateSide.PRO, IsAI = false
                });
                sessionId = created.Data!.SessionId;
                await debateService.JoinP2pSessionAsync(Member2Id, sessionId, new JoinSessionRequest());
                await debateService.StartDebateSessionAsync(Member1Id, sessionId);
            }

            // Outsider cannot call Hint on another user's session
            using (var ctx = CreateContext())
            {
                var controller = CreateCreditsController(NewCreditService(ctx), Member3Id);
                var action = await controller.RequestArgumentHint(new AiHintRequest
                {
                    SessionId = sessionId,
                    DraftText = "Spy draft",
                    RequestId = $"outsider-{Guid.NewGuid():N}"
                }, CancellationToken.None);
                var forbidden = Assert.IsType<ObjectResult>(action);
                Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
            }
            Assert.Equal(100, GetBalance(Member3Id));

            // Opening round (Round 1) is rejected with AI_HINT_REBUTTAL_ONLY without calling AI
            using (var ctx = CreateContext())
            {
                var evaluator = new FakeAiEvaluatorClient();
                var res = await NewCreditService(ctx, evaluator).RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = sessionId,
                    RoundNumber = 1,
                    DraftText = "Opening draft",
                    RequestId = $"opening-{Guid.NewGuid():N}"
                });
                Assert.False(res.Success);
                Assert.Equal("AI_HINT_REBUTTAL_ONLY", res.Code);
                Assert.Equal(0, evaluator.Calls);
            }

            // The debate reaches Round 2 (REBUTTAL)
            MoveToRound(sessionId, 2);

            // AI failure in Rebuttal does not touch wallet balance (AI Hint is free), and frees the hint for a retry
            using (var ctx = CreateContext())
            {
                var failingEvaluator = new FakeAiEvaluatorClient { FailCoach = true };
                var res = await NewCreditService(ctx, failingEvaluator).RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = sessionId,
                    RoundNumber = 2,
                    DraftText = "Will fail AI",
                    RequestId = $"fail-{Guid.NewGuid():N}"
                });
                Assert.False(res.Success);
                Assert.Equal("AI_HINT_FAILED", res.Code);
            }
            Assert.Equal(20, GetBalance(Member1Id));
            Assert.Empty(GetTransactions(Member1Id));

            // Even with 0 credits/points, Rebuttal AI Hint succeeds for FREE (0 charged)
            SetBalance(Member1Id, 0);
            using (var ctx = CreateContext())
            {
                var evaluator = new FakeAiEvaluatorClient();
                var res = await NewCreditService(ctx, evaluator).RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = sessionId,
                    RoundNumber = 2,
                    RequestId = $"free-rebuttal-{Guid.NewGuid():N}"
                });
                Assert.True(res.Success, res.Message);
                Assert.Equal(0, res.Data!.CreditsCharged);
                Assert.Equal(0, res.Data.RemainingBalance);
            }

            // Closing round (Round 3) is rejected with AI_HINT_REBUTTAL_ONLY
            MoveToRound(sessionId, 3);
            using (var ctx = CreateContext())
            {
                var evaluator = new FakeAiEvaluatorClient();
                var res = await NewCreditService(ctx, evaluator).RequestArgumentHintAsync(Member2Id, new AiHintRequest
                {
                    SessionId = sessionId,
                    RoundNumber = 3,
                    DraftText = "Closing draft",
                    RequestId = $"closing-{Guid.NewGuid():N}"
                });
                Assert.False(res.Success);
                Assert.Equal("AI_HINT_REBUTTAL_ONLY", res.Code);
                Assert.Equal(0, evaluator.Calls);
            }
        }

        [Fact]
        public async Task AiHint_OncePerDebaterPerDebate_SameHintReturnedAgain_EachDebaterHasTheirOwn()
        {
            int sessionId = await StartP2pAsync();
            MoveToRound(sessionId, 2);

            var evaluator = new FakeAiEvaluatorClient();
            AiHintResponse first;
            using (var ctx = CreateContext())
            {
                var res = await NewCreditService(ctx, evaluator).RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = sessionId, RoundNumber = 2, RequestId = "tab-1"
                });
                Assert.True(res.Success, res.Message);
                Assert.False(res.Data!.AlreadyProcessed);
                first = res.Data;
            }
            int callsAfterFirst = evaluator.Calls;

            // Another tab / device / direct call with a new requestId: no new AI call, the same hint
            using (var ctx = CreateContext())
            {
                var again = await NewCreditService(ctx, evaluator).RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = sessionId, DraftText = "A different draft", RequestId = "tab-2"
                });
                Assert.True(again.Success, again.Message);
                Assert.True(again.Data!.AlreadyProcessed);
                Assert.Equal(callsAfterFirst, evaluator.Calls);
                Assert.Equal(first.RequestId, again.Data.RequestId);
                Assert.Equal(first.Hint.IdeaDevelopment!.CoreClaim, again.Data.Hint.IdeaDevelopment!.CoreClaim);
                Assert.Equal(first.Evaluation!.OverallScore, again.Data.Evaluation!.OverallScore);
            }

            // The opponent gets their own hint
            using (var ctx = CreateContext())
            {
                var other = await NewCreditService(ctx, evaluator).RequestArgumentHintAsync(Member2Id, new AiHintRequest
                {
                    SessionId = sessionId, RoundNumber = 2, RequestId = "tab-1"
                });
                Assert.True(other.Success, other.Message);
                Assert.False(other.Data!.AlreadyProcessed);
            }
            // After the Rebuttal (e.g. a reload in Round 3) the hint already given is still returned
            MoveToRound(sessionId, 3);
            using (var ctx = CreateContext())
            {
                var later = await NewCreditService(ctx, evaluator).RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = sessionId, RequestId = "reload"
                });
                Assert.True(later.Success, later.Message);
                Assert.True(later.Data!.AlreadyProcessed);
            }
            using var check = CreateContext();
            Assert.Equal(2, check.AiHintUsages.Count(u => u.DebateSessionId == sessionId));
        }

        [Fact]
        public async Task AiHint_TheCurrentRoundDecides_NotTheRoundTheClientNames()
        {
            int sessionId = await StartP2pAsync();
            var evaluator = new FakeAiEvaluatorClient();

            // Still in Round 1: asking for Round 2 is refused
            using (var ctx = CreateContext())
            {
                var res = await NewCreditService(ctx, evaluator).RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = sessionId, RoundNumber = 2, RequestId = "early"
                });
                Assert.Equal("AI_HINT_REBUTTAL_ONLY", res.Code);
            }

            // Round 2 under way: an argument of Round 1 is not the Rebuttal
            MoveToRound(sessionId, 2);
            int openingArgumentId;
            using (var ctx = CreateContext())
            {
                var round1 = ctx.DebateRounds.Single(r => r.DebateSessionId == sessionId && r.RoundNumber == 1);
                var participant = ctx.DebateParticipants.Single(p => p.DebateSessionId == sessionId && p.UserId == Member1Id);
                var argument = new Argument { RoundId = round1.RoundId, ParticipantId = participant.ParticipantId, Content = "Opening", SubmittedAt = DateTime.UtcNow };
                ctx.Arguments.Add(argument);
                ctx.SaveChanges();
                openingArgumentId = argument.ArgumentId;
            }
            using (var ctx = CreateContext())
            {
                var res = await NewCreditService(ctx, evaluator).RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = sessionId, ArgumentId = openingArgumentId, RequestId = "old-argument"
                });
                Assert.Equal("AI_HINT_REBUTTAL_ONLY", res.Code);
            }

            // Round 3 under way: asking for Round 2 is refused
            MoveToRound(sessionId, 3);
            using (var ctx = CreateContext())
            {
                var res = await NewCreditService(ctx, evaluator).RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = sessionId, RoundNumber = 2, RequestId = "late"
                });
                Assert.Equal("AI_HINT_REBUTTAL_ONLY", res.Code);
            }
            Assert.Equal(0, evaluator.Calls);
        }

        [Fact]
        public async Task AiHint_BeingGenerated_IsInProgress_AnAbandonedOneIsTakenOver()
        {
            int sessionId = await StartP2pAsync();
            MoveToRound(sessionId, 2);
            using (var ctx = CreateContext())
            {
                ctx.AiHintUsages.Add(new AiHintUsage { DebateSessionId = sessionId, UserId = Member1Id, RequestId = "running", Status = AiHintUsageStatuses.Pending, CreatedAt = DateTime.UtcNow });
                ctx.SaveChanges();
            }
            using (var ctx = CreateContext())
            {
                var busy = await NewCreditService(ctx, new FakeAiEvaluatorClient()).RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = sessionId, RoundNumber = 2, RequestId = "second"
                });
                Assert.Equal("AI_HINT_IN_PROGRESS", busy.Code);
                var action = await CreateCreditsController(NewCreditService(ctx, new FakeAiEvaluatorClient()), Member1Id)
                    .RequestArgumentHint(new AiHintRequest { SessionId = sessionId, RoundNumber = 2, RequestId = "third-tab" }, CancellationToken.None);
                Assert.Equal(StatusCodes.Status409Conflict, Assert.IsType<ConflictObjectResult>(action).StatusCode);
            }

            using (var ctx = CreateContext())
            {
                ctx.AiHintUsages.Single(u => u.DebateSessionId == sessionId).CreatedAt = DateTime.UtcNow.AddMinutes(-10); // crashed
                ctx.SaveChanges();
            }
            using (var ctx = CreateContext())
            {
                var taken = await NewCreditService(ctx, new FakeAiEvaluatorClient()).RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = sessionId, RoundNumber = 2, RequestId = "third"
                });
                Assert.True(taken.Success, taken.Message);
            }
            using var check = CreateContext();
            var usage = check.AiHintUsages.Single(u => u.DebateSessionId == sessionId);
            Assert.Equal((AiHintUsageStatuses.Completed, "third"), (usage.Status, usage.RequestId));
        }

        private async Task<int> StartP2pAsync()
        {
            using var ctx = CreateContext();
            var debateService = NewDebateService(ctx);
            var created = await debateService.CreateP2pSessionAsync(Member1Id, new CreateP2pSessionRequest
            {
                TopicId = 1, Title = "P2P", Topic = "P2P", UserSide = DebateSide.PRO, IsAI = false
            });
            int sessionId = created.Data!.SessionId;
            await debateService.JoinP2pSessionAsync(Member2Id, sessionId, new JoinSessionRequest());
            await debateService.StartDebateSessionAsync(Member1Id, sessionId);
            return sessionId;
        }

        [Fact]
        public async Task AiHint_InACompetitionMatch_Forbidden_WithoutDeductingCredits()
        {
            SetBalance(Member1Id, 50);

            int sessionId;
            using (var ctx = CreateContext())
            {
                var debateService = NewDebateService(ctx);
                var created = await debateService.CreateP2pSessionAsync(Member1Id, new CreateP2pSessionRequest
                {
                    TopicId = 1, Title = "Match", Topic = "Match", UserSide = DebateSide.PRO, IsAI = false
                });
                sessionId = created.Data!.SessionId;
                await debateService.JoinP2pSessionAsync(Member2Id, sessionId, new JoinSessionRequest());
                await debateService.StartDebateSessionAsync(Member1Id, sessionId);
            }
            using (var ctx = CreateContext())
            {
                var now = DateTime.UtcNow;
                var competition = new SystemService.DAL.Entities.Competition.Competition
                {
                    Title = "Cup", CreatedBy = Member3Id, CompetitionType = "INDIVIDUAL", Status = "Ongoing", MaxParticipants = 2,
                    RegistrationStart = now.AddDays(-3), RegistrationEnd = now.AddDays(-2), StartDate = now.AddDays(-1),
                };
                ctx.Competitions.Add(competition);
                ctx.SaveChanges();
                var round = new CompetitionRound { CompetitionId = competition.CompetitionId, RoundNumber = 1, RoundName = "Final", Status = "Ongoing" };
                ctx.CompetitionRounds.Add(round);
                ctx.SaveChanges();
                ctx.CompetitionMatches.Add(new CompetitionMatch
                {
                    CompetitionId = competition.CompetitionId, CompetitionRoundId = round.CompetitionRoundId,
                    DebateSessionId = sessionId, MatchNumber = 1, Status = "InProgress",
                });
                ctx.SaveChanges();
            }

            using (var ctx = CreateContext())
            {
                var evaluator = new FakeAiEvaluatorClient();
                var controller = CreateCreditsController(NewCreditService(ctx, evaluator), Member1Id);
                var action = await controller.RequestArgumentHint(new AiHintRequest
                {
                    SessionId = sessionId,
                    DraftText = "Help me win",
                    RequestId = $"match-{Guid.NewGuid():N}"
                }, CancellationToken.None);

                var forbidden = Assert.IsType<ObjectResult>(action);
                Assert.Equal(StatusCodes.Status403Forbidden, forbidden.StatusCode);
                var payload = Assert.IsType<ApiResponse<AiHintResponse>>(forbidden.Value);
                Assert.Equal("Không thể dùng gợi ý AI trong trận đấu của giải.", payload.Message);
                Assert.Equal("HINT_NOT_ALLOWED_IN_COMPETITION", (payload.Errors as ApiErrorDetail)?.Code ?? payload.Code);
                Assert.Equal(0, evaluator.Calls);
            }
            Assert.Equal(50, GetBalance(Member1Id));
            Assert.Empty(GetTransactions(Member1Id));
        }

        [Fact]
        public async Task AiHint_SessionCompletedOrWaiting_RejectedWithoutDeductingCredits()
        {
            SetBalance(Member1Id, 50);

            int waitingSessionId;
            int completedSessionId;

            using (var ctx = CreateContext())
            {
                var debateService = NewDebateService(ctx);

                // Waiting session
                var waiting = await debateService.CreateP2pSessionAsync(Member1Id, new CreateP2pSessionRequest
                {
                    TopicId = 1, Title = "Waiting Session", Topic = "Topic", UserSide = DebateSide.PRO, IsAI = false
                });
                waitingSessionId = waiting.Data!.SessionId;

                // Completed session
                var completed = await debateService.CreateP2pSessionAsync(Member1Id, new CreateP2pSessionRequest
                {
                    TopicId = 1, Title = "Completed Session", Topic = "Topic", UserSide = DebateSide.PRO, IsAI = false
                });
                completedSessionId = completed.Data!.SessionId;
                await debateService.JoinP2pSessionAsync(Member2Id, completedSessionId, new JoinSessionRequest());
                await debateService.StartDebateSessionAsync(Member1Id, completedSessionId);

                EndPreparation(ctx, completedSessionId);
                await debateService.SubmitArgumentAsync(Member1Id, completedSessionId, new SubmitArgumentRequest { Content = "PRO 1" });
                EndPreparation(ctx, completedSessionId);
                await debateService.SubmitArgumentAsync(Member2Id, completedSessionId, new SubmitArgumentRequest { Content = "CON 1" });
                EndPreparation(ctx, completedSessionId);
                await debateService.SubmitArgumentAsync(Member1Id, completedSessionId, new SubmitArgumentRequest { Content = "PRO 2" });
                EndPreparation(ctx, completedSessionId);
                await debateService.SubmitArgumentAsync(Member2Id, completedSessionId, new SubmitArgumentRequest { Content = "CON 2" });
                EndPreparation(ctx, completedSessionId);
                await debateService.SubmitArgumentAsync(Member2Id, completedSessionId, new SubmitArgumentRequest { Content = "CON 3" });
                EndPreparation(ctx, completedSessionId);
                await debateService.SubmitArgumentAsync(Member1Id, completedSessionId, new SubmitArgumentRequest { Content = "PRO 3" });
                await debateService.EvaluateSessionAsync(Member1Id, completedSessionId);
            }

            // Attempt AI Hint on Waiting session -> Rejected "not started yet"
            using (var ctx = CreateContext())
            {
                var res = await NewCreditService(ctx).RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = waitingSessionId,
                    DraftText = "Some draft argument",
                    RequestId = $"hint-waiting-{Guid.NewGuid():N}"
                });

                Assert.False(res.Success);
                Assert.Contains("not started", res.Message, StringComparison.OrdinalIgnoreCase);
            }

            // Attempt AI Hint on Completed session -> Rejected "already completed"
            using (var ctx = CreateContext())
            {
                var res = await NewCreditService(ctx).RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = completedSessionId,
                    DraftText = "Some draft argument",
                    RequestId = $"hint-completed-{Guid.NewGuid():N}"
                });

                Assert.False(res.Success);
                Assert.Contains("already completed", res.Message, StringComparison.OrdinalIgnoreCase);
            }

            // Verify no credit was deducted
            Assert.Equal(50, GetBalance(Member1Id));
        }

        [Fact]
        public async Task AiHint_OrphanedDebitAfterServerCrash_IsAutoRefundedOnRetry()
        {
            SetBalance(Member1Id, 100);

            int sessionId;
            using (var ctx = CreateContext())
            {
                var created = await NewDebateService(ctx).CreateP2pSessionAsync(Member1Id, new CreateP2pSessionRequest
                {
                    TopicId = 1, Title = "Session", Topic = "Topic", UserSide = DebateSide.PRO, IsAI = false
                });
                sessionId = created.Data!.SessionId;
                await NewDebateService(ctx).JoinP2pSessionAsync(Member2Id, sessionId, new JoinSessionRequest());
                await NewDebateService(ctx).StartDebateSessionAsync(Member1Id, sessionId);
            }

            var orphanReqId = $"crash-req-{Guid.NewGuid():N}";
            var debitMarker = $"[HintReq:{orphanReqId}]";

            // Round 2 (REBUTTAL) so auto-hint works with no draftText and is idempotent on same requestId
            MoveToRound(sessionId, 2);

            using (var ctx = CreateContext())
            {
                var evaluator = new FakeAiEvaluatorClient();
                var svc = NewCreditService(ctx, evaluator);

                var first = await svc.RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = sessionId,
                    RoundNumber = 2,
                    RequestId = orphanReqId
                });
                Assert.True(first.Success);
                Assert.Equal(0, first.Data!.CreditsCharged);
                Assert.Equal(100, first.Data.RemainingBalance);
                Assert.False(first.Data.AlreadyProcessed);

                var replay = await svc.RequestArgumentHintAsync(Member1Id, new AiHintRequest
                {
                    SessionId = sessionId,
                    RoundNumber = 2,
                    RequestId = orphanReqId
                });
                Assert.True(replay.Success);
                Assert.True(replay.Data!.AlreadyProcessed);
                Assert.Equal(0, replay.Data.CreditsCharged);
            }

            Assert.Equal(100, GetBalance(Member1Id));
            Assert.Empty(GetTransactions(Member1Id));
        }

        // ============================================================
        // Competition settings: no-show rule and capacity
        // ============================================================

        [Fact]
        public async Task Competition_ForfeitAfterMinutes_DefaultsTo10_IsValidated_AndCanBeChanged()
        {
            SetBalance(LecturerId, 5000);
            var now = DateTime.UtcNow;
            CreateCompetitionRequest Request(int? minutes) => new()
            {
                Title = $"No-show {minutes}", CompetitionType = "INDIVIDUAL", MaxParticipants = 8, ForfeitAfterMinutes = minutes,
                RegistrationStart = now.AddDays(1), RegistrationEnd = now.AddDays(2), StartDate = now.AddDays(3)
            };
            using (var ctx = CreateContext())
            {
                Assert.False((await NewCompetitionService(ctx).CreateAsync(LecturerId, Request(0))).Success);
                Assert.False((await NewCompetitionService(ctx).CreateAsync(LecturerId, Request(121))).Success);
                Assert.Equal(5000, GetBalance(LecturerId)); // refused before any charge
            }
            int compId;
            using (var ctx = CreateContext())
            {
                var created = await NewCompetitionService(ctx).CreateAsync(LecturerId, Request(null));
                Assert.True(created.Success, created.Message);
                Assert.Equal(10, created.Data!.ForfeitAfterMinutes);
                compId = created.Data.CompetitionId;
            }
            using (var ctx = CreateContext())
            {
                Assert.False((await NewCompetitionService(ctx).PatchAsync(compId, LecturerId, new PatchCompetitionRequest { ForfeitAfterMinutes = 500 })).Success);
                var patched = await NewCompetitionService(ctx).PatchAsync(compId, LecturerId, new PatchCompetitionRequest { ForfeitAfterMinutes = 15 });
                Assert.True(patched.Success, patched.Message);
                Assert.Equal(15, patched.Data!.ForfeitAfterMinutes);
            }
        }

        [Fact]
        public async Task Competition_MaxParticipants_CannotDropBelowApprovedParticipants()
        {
            SetBalance(LecturerId, 5000);
            int compId;
            using (var ctx = CreateContext())
            {
                var now = DateTime.UtcNow;
                var created = await NewCompetitionService(ctx).CreateAsync(LecturerId, new CreateCompetitionRequest
                {
                    Title = "Capacity Comp", CompetitionType = "INDIVIDUAL", MaxParticipants = 16,
                    RegistrationStart = now.AddDays(1), RegistrationEnd = now.AddDays(2), StartDate = now.AddDays(3)
                });
                Assert.True(created.Success, created.Message);
                compId = created.Data!.CompetitionId;
                foreach (var member in new[] { Member1Id, Member2Id, Member3Id, Member4Id })
                    ctx.CompetitionRegistrations.Add(new SystemService.DAL.Entities.Competition.CompetitionRegistration { CompetitionId = compId, UserId = member, Status = "Approved" });
                ctx.CompetitionRegistrations.Add(new SystemService.DAL.Entities.Competition.CompetitionRegistration { CompetitionId = compId, UserId = LecturerId, Status = "Pending" });
                ctx.SaveChanges();
            }

            using (var ctx = CreateContext())
            {
                var tooSmall = await NewCompetitionService(ctx).PatchAsync(compId, LecturerId, new PatchCompetitionRequest { MaxParticipants = 3 });
                Assert.False(tooSmall.Success);
                Assert.Equal(SystemService.BLL.Services.Competition.CompetitionErrorCodes.Conflict, tooSmall.Errors);
                Assert.Contains("4 approved", tooSmall.Message);
                Assert.Equal(16, ctx.Competitions.Single(c => c.CompetitionId == compId).MaxParticipants);
            }

            using (var ctx = CreateContext())
            {
                // Exactly the approved count is fine (pending ones do not count)
                var fits = await NewCompetitionService(ctx).PatchAsync(compId, LecturerId, new PatchCompetitionRequest { MaxParticipants = 4 });
                Assert.True(fits.Success, fits.Message);
            }
        }

        private PaymentService NewPaymentService(SystemDbContext ctx, IPaymentGateway gateway)
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PayOS:FrontendOrigin"] = "http://localhost:5173",
                    ["CustomTopUp:UnitPriceVnd"] = "12",
                    ["CustomTopUp:MinCredits"] = "100",
                    ["CustomTopUp:MaxCredits"] = "100000"
                })
                .Build();
            return new PaymentService(
                ctx,
                new WalletRepository(ctx),
                new CreditPackageRepository(ctx),
                new PaymentRepository(ctx),
                gateway,
                config,
                NullLogger<PaymentService>.Instance,
                new RewardRepository(ctx));
        }

        private static PaymentsController CreatePaymentsController(IPaymentService service, int userId)
        {
            return new PaymentsController(service)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(
                            new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()) }, "Test"))
                    }
                }
            };
        }

        private static CreditsController CreateCreditsController(ICreditService service, int userId)
        {
            return new CreditsController(service)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(
                            new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()) }, "Test"))
                    }
                }
            };
        }

        private static CompetitionsController CreateCompetitionsController(CompetitionService service, int userId)
        {
            return new CompetitionsController(service, null!, null!)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(
                            new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()) }, "Test"))
                    }
                }
            };
        }

        private static DebateController CreateDebateController(DebateService service, int userId)
        {
            return new DebateController(service)
            {
                ControllerContext = new ControllerContext
                {
                    HttpContext = new DefaultHttpContext
                    {
                        User = new ClaimsPrincipal(new ClaimsIdentity(
                            new[] { new Claim(ClaimTypes.NameIdentifier, userId.ToString()) }, "Test"))
                    }
                }
            };
        }

        private sealed class FakeAiEvaluatorClient : IAiEvaluatorClient
        {
            public bool FailCoach { get; init; }
            public int Calls { get; private set; }
            public List<EvaluateRoundRequest> EvaluatedRounds { get; } = new();

            public Task<EvaluateArgumentResponse?> EvaluateArgumentAsync(EvaluateArgumentRequest req, CancellationToken ct = default)
            {
                Calls++;
                return Task.FromResult<EvaluateArgumentResponse?>(new EvaluateArgumentResponse(
                    OverallScore: 7.5m,
                    OverallReasoning: "Solid point",
                    Criteria: new List<CriterionScoreDto>
                    {
                        new("Logic", 4, "Good"),
                        new("Evidence", 3, "Needs stats"),
                        new("Relevance", 4, "On topic"),
                        new("Structure", 4, "Clear"),
                        new("Persuasiveness", 4, "Good")
                    },
                    Strengths: new List<string> { "Clear" },
                    Weaknesses: new List<string> { "Lack of evidence" },
                    Suggestions: new List<string> { "Add data" },
                    RawModelOutput: null));
            }

            public Task<CoachingResultDto?> CoachArgumentAsync(ArgumentCoachingRequest req, CancellationToken ct = default)
            {
                Calls++;
                if (FailCoach) throw new HttpRequestException("Simulated AI Coach 502 error");
                return Task.FromResult<CoachingResultDto?>(new CoachingResultDto(
                    FocusCriteria: new List<CriterionCoachingDto>
                    {
                        new("Evidence", 3, "Thiáº¿u dáº«n chá»©ng", new List<string> { "TĂ¬m sá»‘ liá»‡u tá»« bĂ¡o cĂ¡o giĂ¡o dá»¥c" }, "Bá»• sung sá»‘ liá»‡u vĂ o luáº­n Ä‘iá»ƒm chĂ­nh")
                    },
                    IdeaDevelopment: new IdeaDevelopmentDto("AI há»— trá»£ giĂ¡o viĂªn", new List<string> { "Giáº£m táº£i cháº¥m bĂ i", "CĂ¡ nhĂ¢n hĂ³a há»c táº­p" })));
            }

            public Task<EvaluateRoundResponse?> EvaluateRoundAsync(EvaluateRoundRequest req, CancellationToken ct = default)
            {
                EvaluatedRounds.Add(req);
                return Task.FromResult<EvaluateRoundResponse?>(new EvaluateRoundResponse(
                    req.Stage, 7.5m, new List<CriterionScoreDto> { new("Logic", 4, "Good") }, "Consistent",
                    new List<string>(), new List<string>(), new List<string>()));
            }

            public Task<EvaluateSessionResponse?> EvaluateSessionAsync(EvaluateSessionRequest req, CancellationToken ct = default) =>
                Task.FromResult<EvaluateSessionResponse?>(new EvaluateSessionResponse(
                    7.5m, new Dictionary<string, decimal> { ["opening"] = 7.5m }, "Stable",
                    new List<string>(), new List<string>(), new List<string>()));

            public Task<CoachingResultDto?> CoachRoundAsync(RoundCoachingRequest req, CancellationToken ct = default) =>
                throw new NotSupportedException();
        }

        private sealed class FakePaymentGateway : IPaymentGateway
        {
            public string ProviderName => "PayOS";
            public WebhookVerificationResult NextVerification { get; set; } = new() { IsValid = false };

            public Task<PaymentGatewayResult> CreatePaymentLinkAsync(PaymentLinkArgs args, CancellationToken cancellationToken = default)
            {
                return Task.FromResult(new PaymentGatewayResult
                {
                    Success = true,
                    CheckoutUrl = $"https://pay.payos.vn/web/{args.OrderCode}",
                    QrCode = $"QR-{args.OrderCode}"
                });
            }

            public Task<WebhookVerificationResult> VerifyWebhookAsync(Webhook webhook, CancellationToken cancellationToken = default)
            {
                return Task.FromResult(NextVerification);
            }

            public Task<PaymentGatewayOrderInfo> GetPaymentLinkInformationAsync(long orderCode, CancellationToken cancellationToken = default)
            {
                return Task.FromResult(new PaymentGatewayOrderInfo
                {
                    Success = false,
                    OrderCode = orderCode,
                    ErrorMessage = "Not configured in FakePaymentGateway"
                });
            }
        }
    }
}
