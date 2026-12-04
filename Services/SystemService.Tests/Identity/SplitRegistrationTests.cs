using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Responses;
using SystemService.BLL.DTOs.Competition.Management;
using SystemService.BLL.DTOs.Identity.Auth;
using SystemService.BLL.DTOs.Payment;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Identity.Implementations;
using SystemService.BLL.Services.Identity.Interfaces;
using SystemService.BLL.Services.Payment.Implementations;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Entities.Payment;
using SystemService.DAL.Repositories.Competition.Implementations;
using SystemService.DAL.Repositories.Debate.Implementations;
using SystemService.DAL.Repositories.Identity.Implementations;
using SystemService.DAL.Repositories.Payment.Implementations;
using SystemService.Tests.Debate;

namespace SystemService.Tests.Identity
{
    public class SplitRegistrationTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();

        public void Dispose() => _harness.Dispose();

        private sealed class FakeOtpService : IOtpService
        {
            public string LastOtp { get; } = "123456";
            public List<(string Email, string Type)> SentOtps { get; } = new();

            public Task<ApiResponse<object>> SendOtpAsync(string email, string type, CancellationToken cancellationToken = default)
            {
                SentOtps.Add((email, type));
                return Task.FromResult(ApiResponse<object>.SuccessResponse(new { }, "OTP sent."));
            }

            public Task<ApiResponse<object>> VerifyOtpAsync(string email, string code, string type, CancellationToken cancellationToken = default)
                => Task.FromResult(code == LastOtp
                    ? ApiResponse<object>.SuccessResponse(new { }, "Valid")
                    : ApiResponse<object>.FailureResponse("Invalid"));

            public Task<bool> ValidateAndConsumeOtpAsync(string email, string code, string type, CancellationToken cancellationToken = default)
                => Task.FromResult(code == LastOtp);
        }

        private static AuthService CreateAuthService(SystemDbContext context, FakeOtpService otpService)
        {
            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:Key"] = "SuperSecretTestKeyForJwtGeneration1234567890!",
                    ["Jwt:Issuer"] = "AIDebatePlatform",
                    ["Jwt:Audience"] = "AIDebatePlatform",
                    ["Jwt:ExpireMinutes"] = "60",
                })
                .Build();

            var walletRepo = new WalletRepository(context);
            var rewardService = new RewardService(
                context,
                new RewardRepository(context),
                walletRepo,
                NullLogger<RewardService>.Instance);

            return new AuthService(
                new UserRepository(context),
                new RoleRepository(context),
                new RefreshTokenRepository(context),
                new TokenService(config),
                otpService,
                config,
                walletRepo,
                rewardService);
        }

        private static void EnsureRoles(SystemDbContext context)
        {
            foreach (var roleName in new[] { "Admin", "Organizer", "Debater" })
            {
                if (!context.Roles.Any(r => r.RoleName == roleName))
                {
                    context.Roles.Add(new Role { RoleName = roleName, Description = roleName });
                }
            }
            context.SaveChanges();
        }

        [Fact]
        public async Task RegisterAsync_Debater_AssignsMemberRole_AndNoFreeOrganizerEntitlements()
        {
            using var context = _harness.CreateContext();
            EnsureRoles(context);
            var otp = new FakeOtpService();
            var auth = CreateAuthService(context, otp);

            var res = await auth.RegisterAsync(new RegisterRequest
            {
                FullName = "Nguyen Van Debater",
                Email = "debater.new@example.com",
                Password = "Password123!",
                AccountType = "Debater"
            });

            Assert.True(res.Success);
            var user = context.Users.Single(u => u.Email == "debater.new@example.com");
            var roleNames = context.UserRoles
                .Where(ur => ur.UserId == user.UserId)
                .Select(ur => ur.Role.RoleName)
                .ToList();

            Assert.Equal(new[] { "Debater" }, roleNames);
            Assert.False(user.IsEmailVerified);
            Assert.Empty(context.UserPackageEntitlements.Where(e => e.UserId == user.UserId));
            Assert.Empty(context.PaymentTransactions.Where(p => p.UserId == user.UserId));
        }

        [Fact]
        public async Task RegisterAsync_Organizer_AssignsLecturerRole_SavesOrgInfo_AndGrantsNoEntitlements()
        {
            using var context = _harness.CreateContext();
            EnsureRoles(context);
            var otp = new FakeOtpService();
            var auth = CreateAuthService(context, otp);

            var res = await auth.RegisterAsync(new RegisterRequest
            {
                FullName = "Tran Thi Organizer",
                Email = "organizer.new@example.com",
                Password = "Password123!",
                AccountType = "Organizer",
                PhoneNumber = "0912345678",
                OrganizationType = "Trường học",
                OrganizationName = "Đại học FPT"
            });

            Assert.True(res.Success);
            var user = context.Users.Single(u => u.Email == "organizer.new@example.com");
            var roleNames = context.UserRoles
                .Where(ur => ur.UserId == user.UserId)
                .Select(ur => ur.Role.RoleName)
                .ToList();

            Assert.Equal(new[] { "Organizer" }, roleNames);
            Assert.Equal("0912345678", user.PhoneNumber);
            Assert.Equal("School", user.OrganizationType);
            Assert.Equal("Đại học FPT", user.OrganizationName);
            Assert.False(user.IsEmailVerified);
            Assert.Empty(context.UserPackageEntitlements.Where(e => e.UserId == user.UserId));
            Assert.Empty(context.PaymentTransactions.Where(p => p.UserId == user.UserId));

            var verify = await auth.VerifyRegisterOtpAsync(new VerifyRegisterOtpRequest
            {
                Email = "organizer.new@example.com",
                OtpCode = "123456"
            });
            Assert.True(verify.Success);
            Assert.True(context.Users.Single(u => u.UserId == user.UserId).IsEmailVerified);
        }

        [Fact]
        public async Task RegisterAsync_Organizer_IndividualAllowsEmptyOrgName_SchoolRequiresOrgName()
        {
            using var context = _harness.CreateContext();
            EnsureRoles(context);
            var auth = CreateAuthService(context, new FakeOtpService());

            var missingOrgRes = await auth.RegisterAsync(new RegisterRequest
            {
                FullName = "School Org",
                Email = "school.missing@example.com",
                Password = "Password123!",
                AccountType = "Organizer",
                PhoneNumber = "0912345678",
                OrganizationType = "School",
                OrganizationName = ""
            });
            Assert.False(missingOrgRes.Success);

            var individualRes = await auth.RegisterAsync(new RegisterRequest
            {
                FullName = "Solo Org",
                Email = "solo.org@example.com",
                Password = "Password123!",
                AccountType = "Organizer",
                PhoneNumber = "0912345678",
                OrganizationType = "Cá nhân",
                OrganizationName = ""
            });
            Assert.True(individualRes.Success);
        }

        [Theory]
        [InlineData("Admin")]
        [InlineData("SuperAdmin")]
        [InlineData("Administrator")]
        [InlineData("Judge")]
        [InlineData("Moderator")]
        [InlineData("Lecturer")]
        public async Task RegisterAsync_RejectsDisallowedAccountTypes_PreventingPrivilegeEscalation(string disallowedType)
        {
            using var context = _harness.CreateContext();
            EnsureRoles(context);
            var auth = CreateAuthService(context, new FakeOtpService());

            var res = await auth.RegisterAsync(new RegisterRequest
            {
                FullName = "Attacker",
                Email = $"attacker.{disallowedType}@example.com",
                Password = "Password123!",
                AccountType = disallowedType
            });

            Assert.False(res.Success);
            Assert.DoesNotContain(context.Users, u => u.Email == $"attacker.{disallowedType}@example.com");
        }

        [Fact]
        public async Task RegisterAsync_DuplicateEmail_ReturnsFailure()
        {
            using var context = _harness.CreateContext();
            EnsureRoles(context);
            var auth = CreateAuthService(context, new FakeOtpService());

            var first = await auth.RegisterAsync(new RegisterRequest
            {
                FullName = "First User",
                Email = "dup@example.com",
                Password = "Password123!",
                AccountType = "Debater"
            });
            Assert.True(first.Success);

            var second = await auth.RegisterAsync(new RegisterRequest
            {
                FullName = "Second User",
                Email = "dup@example.com",
                Password = "Password123!",
                AccountType = "Organizer",
                PhoneNumber = "0912345678",
                OrganizationType = "Individual"
            });
            Assert.False(second.Success);
        }

        [Fact]
        public async Task OrganizerRegisteredDirectly_WithoutEntitlement_CannotBypassCompetitionPayment()
        {
            using var context = _harness.CreateContext();
            EnsureRoles(context);
            var auth = CreateAuthService(context, new FakeOtpService());

            await auth.RegisterAsync(new RegisterRequest
            {
                FullName = "Unpaid Organizer",
                Email = "unpaid.org@example.com",
                Password = "Password123!",
                AccountType = "Organizer",
                PhoneNumber = "0912345678",
                OrganizationType = "Club",
                OrganizationName = "FPT Debate Club"
            });
            var orgUser = context.Users.Single(u => u.Email == "unpaid.org@example.com");

            var entitlementService = new EntitlementService(
                new EntitlementRepository(context),
                NullLogger<EntitlementService>.Instance);

            var competitionService = new CompetitionService(
                new CompetitionRepository(context),
                new DebateFormatRepository(context),
                new UserRepository(context),
                new CompetitionRegistrationRepository(context),
                new CompetitionTeamRepository(context),
                new WalletRepository(context),
                null,
                context,
                null,
                entitlementService);

            var createRes = await competitionService.CreateAsync(orgUser.UserId, new CreateCompetitionRequest
            {
                Title = "Unauthorized Free Comp",
                CompetitionType = "INDIVIDUAL",
                MaxParticipants = 8,
                RegistrationStart = DateTime.UtcNow.AddDays(1),
                RegistrationEnd = DateTime.UtcNow.AddDays(2),
                StartDate = DateTime.UtcNow.AddDays(3)
            });

            Assert.False(createRes.Success);
            Assert.Empty(context.Competitions);
        }

        [Theory]
        [InlineData("Admin")]
        [InlineData("SuperAdmin")]
        [InlineData("Judge")]
        public async Task GoogleLoginAsync_RejectsDisallowedAccountTypes_BeforeTokenUse(string disallowedType)
        {
            using var context = _harness.CreateContext();
            EnsureRoles(context);
            var auth = CreateAuthService(context, new FakeOtpService());

            var res = await auth.GoogleLoginAsync(new GoogleLoginRequest
            {
                IdToken = "fake-token",
                AccountType = disallowedType
            });

            Assert.False(res.Success);
            Assert.Contains("Invalid account type", res.Message);
        }

        [Fact]
        public async Task GoogleLoginAsync_InvalidIdToken_ReturnsFailure()
        {
            using var context = _harness.CreateContext();
            EnsureRoles(context);
            var auth = CreateAuthService(context, new FakeOtpService());

            var res = await auth.GoogleLoginAsync(new GoogleLoginRequest
            {
                IdToken = "invalid.jwt.token",
                AccountType = "Organizer"
            });

            Assert.False(res.Success);
            Assert.Contains("Invalid Google token", res.Message);
        }

        [Fact]
        public async Task UpgradeToOrganizerAsync_ReplacesDebaterRoleWithOrganizerRole_AndGrantsNoEntitlement()
        {
            using var context = _harness.CreateContext();
            EnsureRoles(context);
            var auth = CreateAuthService(context, new FakeOtpService());

            var reg = await auth.RegisterAsync(new RegisterRequest
            {
                FullName = "Debater Upgrading",
                Email = "upgrade.me@example.com",
                Password = "Password123!",
                AccountType = "Debater"
            });
            Assert.True(reg.Success);

            var user = context.Users.Single(u => u.Email == "upgrade.me@example.com");
            var upgradeRes = await auth.UpgradeToOrganizerAsync(user.UserId, new UpgradeToOrganizerRequest
            {
                PhoneNumber = "0901234567",
                OrganizationType = "School",
                OrganizationName = "FPT University"
            });

            Assert.True(upgradeRes.Success);
            Assert.NotNull(upgradeRes.Data);
            Assert.NotNull(upgradeRes.Data!.AccessToken);
            Assert.NotNull(upgradeRes.Data.User);
            Assert.Single(upgradeRes.Data.User!.Roles);
            Assert.Contains("Organizer", upgradeRes.Data.User.Roles);
            Assert.DoesNotContain("Debater", upgradeRes.Data.User.Roles);
            Assert.Equal(1, context.UserRoles.Count(ur => ur.UserId == user.UserId));

            var refreshed = context.Users.Single(u => u.UserId == user.UserId);
            Assert.Equal("0901234567", refreshed.PhoneNumber);
            Assert.Equal("School", refreshed.OrganizationType);
            Assert.Equal("FPT University", refreshed.OrganizationName);
            Assert.DoesNotContain(context.UserPackageEntitlements, e => e.UserId == user.UserId && e.EntitlementType == "ORGANIZER_RIGHT");
        }

        [Fact]
        public async Task PaymentService_EnforcesWorkspaceRoleCheck_AndFiltersHistoryByWorkspace()
        {
            using var context = _harness.CreateContext();
            EnsureRoles(context);
            var auth = CreateAuthService(context, new FakeOtpService());

            await auth.RegisterAsync(new RegisterRequest
            {
                FullName = "Member Only",
                Email = "member.only@example.com",
                Password = "Password123!",
                AccountType = "Debater"
            });
            await auth.RegisterAsync(new RegisterRequest
            {
                FullName = "Organizer Only",
                Email = "org.only@example.com",
                Password = "Password123!",
                AccountType = "Organizer",
                PhoneNumber = "0908887777",
                OrganizationType = "Individual"
            });

            var memberUser = context.Users.Single(u => u.Email == "member.only@example.com");
            var orgUser = context.Users.Single(u => u.Email == "org.only@example.com");

            context.ServicePackages.AddRange(
                new ServicePackage
                {
                    PackageCode = "DEBATER_BASIC",
                    PackageName = "Debater Basic",
                    PackageType = "DEBATER",
                    PriceVnd = 20000,
                    GrantedUses = 10,
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                },
                new ServicePackage
                {
                    PackageCode = "ORGANIZER_SMALL",
                    PackageName = "Organizer Small",
                    PackageType = "ORGANIZER",
                    PriceVnd = 49000,
                    GrantedUses = 1,
                    CompetitionScale = "SMALL",
                    IsActive = true,
                    CreatedAt = DateTime.UtcNow
                });

            context.PaymentTransactions.AddRange(
                new PaymentTransaction
                {
                    UserId = memberUser.UserId,
                    ProviderOrderCode = 90001,
                    Amount = 20000,
                    Currency = "VND",
                    PaymentPurpose = "SERVICE_PACKAGE",
                    Status = "PAID",
                    Provider = "PAYOS",
                    CreatedAt = DateTime.UtcNow
                },
                new PaymentTransaction
                {
                    UserId = memberUser.UserId,
                    ProviderOrderCode = 90002,
                    Amount = 49000,
                    Currency = "VND",
                    PaymentPurpose = "ORGANIZER_PACKAGE",
                    Status = "PAID",
                    Provider = "PAYOS",
                    CreatedAt = DateTime.UtcNow
                });
            await context.SaveChangesAsync();

            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>()).Build();
            var paymentService = new PaymentService(
                context,
                new WalletRepository(context),
                new CreditPackageRepository(context),
                new PaymentRepository(context),
                new StubPaymentGateway(),
                config,
                NullLogger<PaymentService>.Instance,
                servicePackageRepository: new ServicePackageRepository(context),
                entitlementRepository: new EntitlementRepository(context),
                userRepository: new UserRepository(context));

            var res1 = await paymentService.CreatePackagePurchasePaymentAsync(memberUser.UserId, new PackagePurchaseRequest
            {
                PackageCode = "ORGANIZER_SMALL",
                FrontendOrigin = "http://localhost:5173"
            });
            Assert.False(res1.Success);
            Assert.Equal("FORBIDDEN_PACKAGE_WORKSPACE", res1.Code);

            var res2 = await paymentService.CreatePackagePurchasePaymentAsync(orgUser.UserId, new PackagePurchaseRequest
            {
                PackageCode = "DEBATER_BASIC",
                FrontendOrigin = "http://localhost:5173"
            });
            Assert.False(res2.Success);
            Assert.Equal("FORBIDDEN_PACKAGE_WORKSPACE", res2.Code);

            var debaterHistory = await paymentService.GetMyPaymentsAsync(memberUser.UserId, workspace: "debater");
            Assert.True(debaterHistory.Success);
            Assert.Single(debaterHistory.Data!.Items);
            Assert.Equal("SERVICE_PACKAGE", debaterHistory.Data.Items[0].PaymentPurpose);

            var orgHistory = await paymentService.GetMyPaymentsAsync(memberUser.UserId, workspace: "organizer");
            Assert.True(orgHistory.Success);
            Assert.Single(orgHistory.Data!.Items);
            Assert.Equal("ORGANIZER_PACKAGE", orgHistory.Data.Items[0].PaymentPurpose);
        }

        private sealed class StubPaymentGateway : IPaymentGateway
        {
            public string ProviderName => "PAYOS";

            public Task<PaymentGatewayResult> CreatePaymentLinkAsync(
                PaymentLinkArgs args,
                CancellationToken cancellationToken = default)
                => Task.FromResult(new PaymentGatewayResult
                {
                    Success = true,
                    CheckoutUrl = "https://pay.test/checkout"
                });

            public Task<WebhookVerificationResult> VerifyWebhookAsync(
                PayOS.Models.Webhooks.Webhook webhook,
                CancellationToken cancellationToken = default)
                => Task.FromResult(new WebhookVerificationResult { IsValid = true });

            public Task<PaymentGatewayOrderInfo> GetPaymentLinkInformationAsync(
                long orderCode,
                CancellationToken cancellationToken = default)
                => Task.FromResult(new PaymentGatewayOrderInfo { Success = true, OrderCode = orderCode });
        }
    }
}
