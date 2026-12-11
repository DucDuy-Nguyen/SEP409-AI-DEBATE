using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using PayOS.Models.Webhooks;
using SystemService.BLL.DTOs.AI;
using SystemService.BLL.DTOs.Competition.Tournament;
using SystemService.BLL.DTOs.Identity.Admin;
using SystemService.BLL.Services.AI.Implementations;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Identity.Implementations;
using SystemService.BLL.Services.Identity.Interfaces;
using SystemService.BLL.Services.Payment.Implementations;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Entities.Payment;
using SystemService.DAL.Repositories.Debate.Implementations;
using SystemService.DAL.Repositories.Identity.Implementations;
using SystemService.DAL.Repositories.Payment.Implementations;
using Xunit;

namespace SystemService.Tests.Admin;

public class AuditMonitoringTests
{
    private static SystemDbContext CreateInMemoryDb()
    {
        var options = new DbContextOptionsBuilder<SystemDbContext>()
            .UseInMemoryDatabase($"AuditMonitoring_{Guid.NewGuid():N}")
            .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
            .Options;
        return new SystemDbContext(options);
    }

    [Fact]
    public async Task AssignUserRolesAsync_ValidChange_RecordsAuditLogWithBeforeAndAfterRoles()
    {
        await using var db = CreateInMemoryDb();
        db.Roles.AddRange(
            new Role { RoleId = 1, RoleName = "Admin" },
            new Role { RoleId = 3, RoleName = "Member" },
            new Role { RoleId = 5, RoleName = "Organizer" });
        db.Users.AddRange(
            new User { UserId = 1, Email = "admin@test.local", FullName = "Admin", PasswordHash = "x" },
            new User { UserId = 2, Email = "debater@test.local", FullName = "Debater", PasswordHash = "x" });
        db.UserRoles.AddRange(
            new UserRole { UserId = 1, RoleId = 1 },
            new UserRole { UserId = 2, RoleId = 3 });
        await db.SaveChangesAsync();

        var audit = new AuditMonitoringService(db);
        var adminService = new AdminService(
            new UserRepository(db),
            new RoleRepository(db),
            new DebateRepository(db),
            new TopicRepository(db),
            db,
            audit);

        var resp = await adminService.AssignUserRolesAsync(1, 2, new AssignRolesRequest { RoleIds = new List<int> { 5 } });
        Assert.True(resp.Success);

        var log = await db.AuditLogs.SingleAsync();
        Assert.Equal("USER_ROLE_UPDATED", log.Action);
        Assert.Equal("User", log.EntityType);
        Assert.Equal("2", log.EntityId);
        Assert.Contains("Member", log.DetailsJson);
        Assert.Contains("Organizer", log.DetailsJson);
    }

    [Fact]
    public async Task AssignUserRolesAsync_InvalidRole_DoesNotRecordAuditLog()
    {
        await using var db = CreateInMemoryDb();
        db.Roles.Add(new Role { RoleId = 3, RoleName = "Member" });
        db.Users.Add(new User { UserId = 2, Email = "debater@test.local", FullName = "Debater", PasswordHash = "x" });
        db.UserRoles.Add(new UserRole { UserId = 2, RoleId = 3 });
        await db.SaveChangesAsync();

        var audit = new AuditMonitoringService(db);
        var adminService = new AdminService(
            new UserRepository(db),
            new RoleRepository(db),
            new DebateRepository(db),
            new TopicRepository(db),
            db,
            audit);

        var resp = await adminService.AssignUserRolesAsync(1, 2, new AssignRolesRequest { RoleIds = new List<int> { 99999 } });
        Assert.False(resp.Success);
        Assert.Empty(await db.AuditLogs.ToListAsync());
    }

    [Fact]
    public async Task AssignUserRolesAsync_MultipleRoles_RejectedAndDoesNotRecordAuditLog()
    {
        await using var db = CreateInMemoryDb();
        db.Roles.AddRange(
            new Role { RoleId = 3, RoleName = "Debater" },
            new Role { RoleId = 4, RoleName = "Organizer" });
        db.Users.Add(new User { UserId = 2, Email = "debater@test.local", FullName = "Debater", PasswordHash = "x" });
        db.UserRoles.Add(new UserRole { UserId = 2, RoleId = 3 });
        await db.SaveChangesAsync();

        var audit = new AuditMonitoringService(db);
        var adminService = new AdminService(
            new UserRepository(db),
            new RoleRepository(db),
            new DebateRepository(db),
            new TopicRepository(db),
            db,
            audit);

        var resp = await adminService.AssignUserRolesAsync(1, 2, new AssignRolesRequest { RoleIds = new List<int> { 3, 4 } });
        Assert.False(resp.Success);
        Assert.Empty(await db.AuditLogs.ToListAsync());
        Assert.Equal(1, await db.UserRoles.CountAsync(ur => ur.UserId == 2));
    }

    [Fact]
    public async Task FinalizeMatchResultAsync_Override_RecordsAuditLogWithAiAndOfficialResult()
    {
        await using var db = CreateInMemoryDb();
        db.Users.AddRange(
            new User { UserId = 1, Email = "org@test.local", FullName = "Org", PasswordHash = "x" },
            new User { UserId = 2, Email = "p1@test.local", FullName = "P1", PasswordHash = "x" },
            new User { UserId = 3, Email = "p2@test.local", FullName = "P2", PasswordHash = "x" },
            new User { UserId = 4, Email = "judge@test.local", FullName = "Judge", PasswordHash = "x", OrganizerVerificationStatus = "JudgeOnly" });
        db.Topics.Add(new Topic { TopicId = 1, Title = "AI", Category = "Tech", Difficulty = "Medium" });
        db.DebateFormats.Add(new DebateFormat { FormatId = 2, FormatName = "1v1", MaxParticipants = 2, TotalRounds = 1 });
        db.DebateCriteria.Add(new DebateCriteria { CriteriaId = 1, CriterionCode = "LOGIC", CriteriaName = "Logic", Weight = 1.0m, MaxScore = 5, IsActive = true });
        db.DebateSessions.Add(new DebateSession { DebateSessionId = 10, TopicId = 1, FormatId = 2, CreatedBy = 2, Status = SessionStatus.Completed });
        db.AIJudgements.Add(new AIJudgement { JudgementId = 1, DebateSessionId = 10, OverallScorePro = 8.5m, OverallScoreCon = 7.0m, CreatedAt = DateTime.UtcNow });
        db.Competitions.Add(new DAL.Entities.Competition.Competition
        {
            CompetitionId = 1, Title = "Comp", CompetitionType = "INDIVIDUAL", CreatedBy = 1, Status = "Ongoing",
            RegistrationStart = DateTime.UtcNow.AddDays(-2), RegistrationEnd = DateTime.UtcNow.AddDays(-1), StartDate = DateTime.UtcNow
        });
        db.CompetitionRounds.Add(new CompetitionRound { CompetitionRoundId = 1, CompetitionId = 1, RoundNumber = 1, RoundName = "Final", Status = "Active" });
        db.CompetitionMatches.Add(new CompetitionMatch
        {
            CompetitionMatchId = 100, CompetitionId = 1, CompetitionRoundId = 1, DebateSessionId = 10,
            MatchNumber = 1, BracketPosition = 1, Status = "Evaluating", EvaluationStatus = "Completed", AssignedJudgeUserId = 4
        });
        db.MatchParticipants.AddRange(
            new MatchParticipant { MatchParticipantId = 1, CompetitionMatchId = 100, UserId = 2, Side = "PRO" },
            new MatchParticipant { MatchParticipantId = 2, CompetitionMatchId = 100, UserId = 3, Side = "CON" });
        await db.SaveChangesAsync();

        var service = new CompetitionTournamentService(db);
        var resp = await service.FinalizeMatchAsync(1, 100, 4, new FinalizeMatchRequest(
            legacyScores: new List<ScoreInput>
            {
                new(1, 1, 3, null),
                new(2, 1, 5, null)
            },
            winnerMatchParticipantId: 2,
            decisionReason: "CON had stronger rebuttal evidence"));

        Assert.True(resp.Success);
        var log = await db.AuditLogs.SingleAsync();
        Assert.Equal("MATCH_RESULT_OVERRIDDEN", log.Action);
        Assert.Equal("CompetitionMatch", log.EntityType);
        Assert.Equal("100", log.EntityId);
        Assert.Contains("\"aiSuggestedWinnerSide\":\"PRO\"", log.DetailsJson);
        Assert.Contains("\"officialWinnerSide\":\"CON\"", log.DetailsJson);
        Assert.Contains("CON had stronger rebuttal evidence", log.DetailsJson);
    }

    private sealed class TimeoutHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new TaskCanceledException("Simulated timeout");
    }

    private sealed class FakeInvalidSignatureGateway : IPaymentGateway
    {
        public string ProviderName => "PayOS";
        public Task<PaymentGatewayResult> CreatePaymentLinkAsync(PaymentLinkArgs args, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
        public Task<WebhookVerificationResult> VerifyWebhookAsync(Webhook webhook, CancellationToken cancellationToken = default)
            => Task.FromResult(new WebhookVerificationResult { IsValid = false, ErrorMessage = "Invalid signature" });
        public Task<PaymentGatewayOrderInfo> GetPaymentLinkInformationAsync(long orderCode, CancellationToken cancellationToken = default)
            => throw new NotImplementedException();
    }

    [Fact]
    public async Task AiOpponentClient_Timeout_RecordsSanitizedMonitoringEvent()
    {
        var dbName = $"MonAi_{Guid.NewGuid():N}";
        var services = new ServiceCollection();
        services.AddDbContext<SystemDbContext>(o => o.UseInMemoryDatabase(dbName));
        services.AddScoped<IAuditMonitoringService, AuditMonitoringService>();
        using var sp = services.BuildServiceProvider();

        var client = new AiOpponentClient(
            new HttpClient(new TimeoutHandler()) { BaseAddress = new Uri("http://localhost:8002") },
            NullLogger<AiOpponentClient>.Instance,
            sp.GetRequiredService<IServiceScopeFactory>());

        await Assert.ThrowsAsync<TaskCanceledException>(() =>
            client.GenerateCounterSpeechAsync("s-1", new GenerateTurnRequest(1, new List<LearnerSpeechDto>())));

        using var scope = sp.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
        var ev = await db.MonitoringEvents.SingleAsync();
        Assert.Equal("AI_OPPONENT", ev.Source);
        Assert.Equal("AI_TIMEOUT", ev.ErrorCode);
        Assert.Equal(504, ev.HttpStatus);
    }

    [Fact]
    public async Task ProcessPayOSWebhookAsync_InvalidSignature_RecordsMonitoringEventWithoutSecrets()
    {
        await using var db = CreateInMemoryDb();
        db.Wallets.Add(new Wallet { WalletId = 1, UserId = 5, Balance = 100 });
        db.PaymentTransactions.Add(new PaymentTransaction
        {
            PaymentId = 1, UserId = 5, WalletId = 1, Amount = 20000, Currency = "VND",
            CreditAmount = 100, Provider = "PayOS", ProviderOrderCode = 123456, Status = "Pending"
        });
        await db.SaveChangesAsync();

        var audit = new AuditMonitoringService(db);
        var paymentService = new PaymentService(
            db,
            new WalletRepository(db),
            new CreditPackageRepository(db),
            new PaymentRepository(db),
            new FakeInvalidSignatureGateway(),
            new ConfigurationBuilder().Build(),
            NullLogger<PaymentService>.Instance,
            auditMonitoring: audit);

        var webhook = new Webhook { Code = "00", Success = true, Signature = "bad_sig_secret_123" };
        var resp = await paymentService.ProcessPayOSWebhookAsync(webhook);

        Assert.False(resp.Success);
        var tx = await db.PaymentTransactions.SingleAsync();
        Assert.Equal("Pending", tx.Status);
        Assert.Equal(100, (await db.Wallets.SingleAsync()).Balance);

        var ev = await db.MonitoringEvents.SingleAsync();
        Assert.Equal("PAYOS", ev.Source);
        Assert.Equal("PAYOS_INVALID_SIGNATURE", ev.ErrorCode);
        Assert.Equal(400, ev.HttpStatus);
        Assert.DoesNotContain("bad_sig_secret_123", ev.Message);
    }
}
