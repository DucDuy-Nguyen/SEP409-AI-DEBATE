using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using SystemService.BLL.DTOs.Competition.Judge;
using SystemService.BLL.DTOs.Identity;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Identity;
using SystemService.BLL.Services.Identity.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Identity;
using Xunit;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer;

/// <summary>
/// Judges invited by personal email: a JudgeOnly account (no password) is created for a new email and gets a
/// one-use set-password link; existing accounts are reused; JudgeOnly accounts are locked 3 days after their last competition.
/// </summary>
public class JudgeAccountServiceTests
{
    private const int Owner = 1, Player = 2, Member = 3, Admin = 4, Comp = 10;
    private static readonly string Key = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"); // generated: no key in the repo
    private readonly string _dbName = $"JudgeAccounts_{Guid.NewGuid():N}";
    private readonly FakeEmail _email = new();

    private SystemDbContext Db() => new(new DbContextOptionsBuilder<SystemDbContext>()
        .UseInMemoryDatabase(_dbName)
        .ConfigureWarnings(w => w.Ignore(Microsoft.EntityFrameworkCore.Diagnostics.InMemoryEventId.TransactionIgnoredWarning))
        .Options);

    private static IConfiguration Config() => new ConfigurationBuilder()
        .AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Key"] = Key, ["App:FrontendBaseUrl"] = "https://adpp.test" })
        .Build();

    private async Task<T> With<T>(Func<JudgeAccountService, Task<T>> call)
    {
        await using var db = Db();
        return await call(new JudgeAccountService(db, Config(), _email));
    }

    private async Task SeedAsync(string status = "OpenRegistration")
    {
        await using var db = Db();
        var organizer = new Role { RoleId = 1, RoleName = "Organizer" };
        var admin = new Role { RoleId = 2, RoleName = "Admin" };
        db.Roles.AddRange(organizer, admin);
        db.Users.AddRange(
            new User { UserId = Owner, Email = "owner@test.local", FullName = "Owner", PasswordHash = "x", IsActive = true },
            new User { UserId = Player, Email = "player@test.local", FullName = "Player", PasswordHash = "x", IsActive = true },
            new User { UserId = Member, Email = "member@test.local", FullName = "Member", PasswordHash = "x", IsActive = true },
            new User { UserId = Admin, Email = "admin@test.local", FullName = "Admin", PasswordHash = "x", IsActive = true });
        db.UserRoles.Add(new UserRole { UserId = Admin, RoleId = 2 });
        db.Competitions.Add(new CompetitionEntity
        {
            CompetitionId = Comp, Title = "Cup", CompetitionType = "INDIVIDUAL", CreatedBy = Owner, Status = status,
            RegistrationStart = DateTime.UtcNow.AddDays(-1), RegistrationEnd = DateTime.UtcNow.AddDays(1), StartDate = DateTime.UtcNow.AddDays(2)
        });
        db.CompetitionRegistrations.Add(new CompetitionRegistration { CompetitionId = Comp, UserId = Player, Status = "Approved" });
        await db.SaveChangesAsync();
    }

    private static InviteJudgesRequest Invite(params (string Email, string? Name)[] judges) => new()
    {
        Judges = judges.Select(j => new InviteJudgeItem { Email = j.Email, FullName = j.Name }).ToList()
    };

    private static string TokenOf(string link) => Uri.UnescapeDataString(link[(link.IndexOf("token=", StringComparison.Ordinal) + 6)..]);

    [Fact]
    public async Task Invite_NewEmail_CreatesAJudgeOnlyAccount_WithASetPasswordLink()
    {
        await SeedAsync();
        var response = await With(s => s.InviteAsync(Comp, Owner, Invite(("  New.Judge@Mail.com ", "Cô Lan"))));

        Assert.True(response.Success, response.Message);
        var result = Assert.Single(response.Data!.Results);
        Assert.Equal(("new.judge@mail.com", InviteJudgeOutcomes.AccountCreated, true), (result.Email, result.Outcome, result.SetupLinkSent));
        Assert.NotNull(result.UserId);

        await using var db = Db();
        var user = await db.Users.Include(u => u.UserRoles).ThenInclude(r => r.Role).SingleAsync(u => u.Email == "new.judge@mail.com");
        Assert.Equal((OrganizerVerificationStatuses.JudgeOnly, (string?)null, true, false),
            (user.OrganizerVerificationStatus, user.PasswordHash, user.IsActive, user.IsEmailVerified));
        Assert.Equal("Organizer", Assert.Single(user.UserRoles).Role.RoleName);
        Assert.True(await db.CompetitionJudges.AnyAsync(j => j.CompetitionId == Comp && j.UserId == user.UserId));
        // a JudgeOnly account may judge but not organise
        Assert.True(OrganizerVerificationStatuses.IsBlockedFromOrganizerActions(user.OrganizerVerificationStatus));

        var mail = Assert.Single(_email.Sent);
        Assert.Equal(("new.judge@mail.com", "Cup"), (mail.To, mail.Competition));
        Assert.StartsWith("https://adpp.test/judge-setup?token=", mail.Link);
    }

    [Fact]
    public async Task Invite_ExistingAccounts_AreReused_NoLinkForThemAndNoDuplicates()
    {
        await SeedAsync();
        var response = (await With(s => s.InviteAsync(Comp, Owner, Invite(
            ("member@test.local", null),
            ("MEMBER@test.local", null),       // duplicate in the list
            ("player@test.local", null),       // a competitor
            ("admin@test.local", null),        // an admin
            ("owner@test.local", null),        // the organizer
            ("not-an-email", "X"),
            ("nobody@test.local", null)))))    // new email without a name
            .Data!.Results;

        Assert.Equal(new[] { InviteJudgeOutcomes.Added, InviteJudgeOutcomes.Failed, InviteJudgeOutcomes.Failed, InviteJudgeOutcomes.Failed,
            InviteJudgeOutcomes.Failed, InviteJudgeOutcomes.Failed, InviteJudgeOutcomes.Failed }, response.Select(r => r.Outcome));
        Assert.Equal((Member, false), (response[0].UserId, response[0].SetupLinkSent));

        var again = Assert.Single((await With(s => s.InviteAsync(Comp, Owner, Invite(("member@test.local", null))))).Data!.Results);
        Assert.Equal(InviteJudgeOutcomes.AlreadyJudge, again.Outcome);

        await using var db = Db();
        Assert.Equal(1, await db.CompetitionJudges.CountAsync());
        Assert.False(await db.Users.AnyAsync(u => u.Email == "nobody@test.local"));
        var mail = Assert.Single(_email.Sent); // only the first invitation of the member
        Assert.Null(mail.Link);
    }

    [Fact]
    public async Task Invite_AnOrganizerTierAccount_IsRefused_ItOnlyOrganises()
    {
        await SeedAsync();
        await using (var db = Db())
        {
            db.Users.Add(new User { UserId = 5, Email = "org2@test.local", FullName = "Org 2", PasswordHash = "x", IsActive = true,
                OrganizerVerificationStatus = OrganizerVerificationStatuses.Verified, CanJudgeMatches = true });
            db.UserRoles.Add(new UserRole { UserId = 5, RoleId = 1 });
            await db.SaveChangesAsync();
        }
        var result = Assert.Single((await With(s => s.InviteAsync(Comp, Owner, Invite(("org2@test.local", null))))).Data!.Results);
        Assert.Equal(InviteJudgeOutcomes.Failed, result.Outcome);
        Assert.Contains("chỉ tổ chức", result.Message);
        await using var check = Db();
        Assert.False(await check.CompetitionJudges.AnyAsync());
    }

    [Fact]
    public async Task Invite_OnlyTheOwner_BeforeTheEnd()
    {
        await SeedAsync();
        Assert.Equal(CompetitionErrorCodes.Forbidden, (await With(s => s.InviteAsync(Comp, Member, Invite(("a@b.com", "A"))))).Errors);
        Assert.Equal(CompetitionErrorCodes.NotFound, (await With(s => s.InviteAsync(999, Owner, Invite(("a@b.com", "A"))))).Errors);
        Assert.Equal(CompetitionErrorCodes.BadRequest, (await With(s => s.InviteAsync(Comp, Owner, Invite()))).Errors);
        var bad = new InviteJudgesRequest { Judges = { new InviteJudgeItem { Email = "a@b.com", FullName = "A" } }, FrontendOrigin = "https://evil.example" };
        Assert.Equal(CompetitionErrorCodes.BadRequest, (await With(s => s.InviteAsync(Comp, Owner, bad))).Errors);

        await using (var db = Db())
        {
            (await db.Competitions.SingleAsync()).Status = "Completed";
            await db.SaveChangesAsync();
        }
        Assert.Equal(CompetitionErrorCodes.Conflict, (await With(s => s.InviteAsync(Comp, Owner, Invite(("a@b.com", "A"))))).Errors);
    }

    [Fact]
    public async Task SetupLink_SetsThePassword_Once_AndNotAfterItExpires()
    {
        await SeedAsync();
        await With(s => s.InviteAsync(Comp, Owner, Invite(("judge@mail.com", "Judge"))));
        var token = TokenOf(_email.Sent.Single().Link!);

        var info = await With(s => s.GetSetupInfoAsync(token));
        Assert.Equal(("judge@mail.com", "Judge"), (info.Data!.Email, info.Data.FullName));
        Assert.False((await With(s => s.CompleteSetupAsync(new CompleteJudgeSetupRequest { Token = token, NewPassword = "short" }))).Success);

        var done = await With(s => s.CompleteSetupAsync(new CompleteJudgeSetupRequest { Token = token, NewPassword = "Judge@123" }));
        Assert.True(done.Success, done.Message);
        await using (var db = Db())
        {
            var user = await db.Users.SingleAsync(u => u.Email == "judge@mail.com");
            Assert.True(BCrypt.Net.BCrypt.Verify("Judge@123", user.PasswordHash));
            Assert.True(user.IsEmailVerified);
        }

        // used: the hash changed, so the same link no longer matches
        Assert.False((await With(s => s.CompleteSetupAsync(new CompleteJudgeSetupRequest { Token = token, NewPassword = "Other@123" }))).Success);
        Assert.False((await With(s => s.GetSetupInfoAsync(token))).Success);

        // a password is set: being invited again sends no new link
        await using (var db = Db())
        {
            db.Competitions.Add(new CompetitionEntity { CompetitionId = 11, Title = "Cup 2", CompetitionType = "INDIVIDUAL", CreatedBy = Owner, Status = "OpenRegistration",
                RegistrationStart = DateTime.UtcNow, RegistrationEnd = DateTime.UtcNow.AddDays(1), StartDate = DateTime.UtcNow.AddDays(2) });
            await db.SaveChangesAsync();
        }
        var second = Assert.Single((await With(s => s.InviteAsync(11, Owner, Invite(("judge@mail.com", null))))).Data!.Results);
        Assert.Equal((InviteJudgeOutcomes.Added, false), (second.Outcome, second.SetupLinkSent));
    }

    [Fact]
    public async Task SetupLink_ExpiredForgedOrMalformed_IsRefused()
    {
        await SeedAsync();
        await With(s => s.InviteAsync(Comp, Owner, Invite(("judge@mail.com", "Judge"))));
        int userId;
        await using (var db = Db()) userId = (await db.Users.SingleAsync(u => u.Email == "judge@mail.com")).UserId;

        var expired = JudgeSetupTokens.Create(userId, null, Key, DateTime.UtcNow - JudgeSetupTokens.Lifetime - TimeSpan.FromMinutes(1));
        var forged = JudgeSetupTokens.Create(userId, null, Guid.NewGuid().ToString("N"), DateTime.UtcNow);
        var otherUser = JudgeSetupTokens.Create(Member, "x", Key, DateTime.UtcNow); // not a JudgeOnly account
        foreach (var token in new[] { expired, forged, otherUser, "", "abc", $"{userId}.99999999999999999.x", $"{userId}.1.x" })
            Assert.False((await With(s => s.GetSetupInfoAsync(token))).Success, token);
    }

    [Fact]
    public async Task Lock_ThreeDaysAfterTheLastCompetitionEnded_AndReopenedWhenInvitedAgain()
    {
        await SeedAsync();
        await With(s => s.InviteAsync(Comp, Owner, Invite(("judge@mail.com", "Judge"))));
        int judgeId;
        var ended = DateTime.UtcNow.AddDays(-1);
        await using (var db = Db())
        {
            judgeId = (await db.Users.SingleAsync(u => u.Email == "judge@mail.com")).UserId;
            db.RefreshTokens.Add(new RefreshToken { UserId = judgeId, Token = "rt", ExpiresAt = DateTime.UtcNow.AddDays(7) });
            await db.SaveChangesAsync();
        }

        Assert.Equal(0, await With(s => s.LockFinishedJudgeAccountsAsync(DateTime.UtcNow.AddDays(30)))); // still running

        await using (var db = Db())
        {
            var competition = await db.Competitions.SingleAsync();
            competition.Status = "Completed";
            competition.CompletedAt = ended;
            await db.SaveChangesAsync();
        }
        Assert.Equal(0, await With(s => s.LockFinishedJudgeAccountsAsync(ended.AddDays(3).AddMinutes(-1))));
        Assert.Equal(1, await With(s => s.LockFinishedJudgeAccountsAsync(ended.AddDays(3).AddMinutes(1))));

        await using (var db = Db())
        {
            var judge = await db.Users.SingleAsync(u => u.UserId == judgeId);
            Assert.False(judge.IsActive);
            Assert.True(await db.RefreshTokens.AllAsync(t => t.IsRevoked));
            Assert.True(await db.Users.Where(u => u.UserId != judgeId).AllAsync(u => u.IsActive)); // other accounts untouched
            db.Competitions.Add(new CompetitionEntity { CompetitionId = 11, Title = "Cup 2", CompetitionType = "INDIVIDUAL", CreatedBy = Owner, Status = "OpenRegistration",
                RegistrationStart = DateTime.UtcNow, RegistrationEnd = DateTime.UtcNow.AddDays(1), StartDate = DateTime.UtcNow.AddDays(2) });
            await db.SaveChangesAsync();
        }

        var reopened = Assert.Single((await With(s => s.InviteAsync(11, Owner, Invite(("judge@mail.com", null))))).Data!.Results);
        Assert.Equal((InviteJudgeOutcomes.Added, judgeId), (reopened.Outcome, reopened.UserId));
        await using (var db = Db())
            Assert.True((await db.Users.SingleAsync(u => u.UserId == judgeId)).IsActive);
    }

    [Fact]
    public async Task AnOrganizerAccount_IsNeverLocked()
    {
        await SeedAsync();
        await using (var db = Db())
        {
            db.Users.Single(u => u.UserId == Owner).OrganizerVerificationStatus = OrganizerVerificationStatuses.Verified;
            db.Users.Single(u => u.UserId == Owner).CreatedAt = DateTime.UtcNow.AddDays(-30);
            await db.SaveChangesAsync();
        }
        Assert.Equal(0, await With(s => s.LockFinishedJudgeAccountsAsync(DateTime.UtcNow)));
    }

    private sealed class FakeEmail : IEmailService
    {
        public List<(string To, string Competition, string? Link)> Sent { get; } = new();

        public Task SendOtpEmailAsync(string toEmail, string otpCode, string purpose, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SendJudgeInvitationAsync(string toEmail, string fullName, string competitionTitle, string? setupLink,
            CancellationToken cancellationToken = default)
        {
            Sent.Add((toEmail, competitionTitle, setupLink));
            return Task.CompletedTask;
        }
    }
}
