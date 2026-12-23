using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using SystemService.BLL.Common.Payment;
using SystemService.BLL.DTOs.Competition.Review;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Payment.Implementations;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.Controllers.Competition;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Entities.Payment;
using Xunit;
using Xunit.Abstractions;

namespace SystemService.Tests.Organizer
{
    /// <summary>
    /// Opt-in: ADPP_RUN_SQLSERVER_TESTS=1 and ADPP_SQLSERVER_LOCAL_TEST_CONNECTION_STRING pointing at a throwaway local
    /// SQL Server built with Scripts/SQL/AIDebate-V1.0.sql. Anything but localhost is refused.
    /// </summary>
    public sealed class LocalSqlServerFactAttribute : FactAttribute
    {
        public const string ConnectionVariable = "ADPP_SQLSERVER_LOCAL_TEST_CONNECTION_STRING";

        public LocalSqlServerFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("ADPP_RUN_SQLSERVER_TESTS") != "1"
                || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionVariable)))
                Skip = $"Opt in with ADPP_RUN_SQLSERVER_TESTS=1 and {ConnectionVariable} (a local throwaway SQL Server).";
        }
    }

    /// <summary>
    /// The SystemService host as Program.cs builds it (its DI, its SchemaBootstrap), on the local test database.
    /// Only the background workers are left out, so nothing but the test touches the data.
    /// </summary>
    public sealed class LocalSystemServiceFactory : WebApplicationFactory<CompetitionsController>
    {
        public string ConnectionString { get; }

        public LocalSystemServiceFactory()
        {
            ConnectionString = Environment.GetEnvironmentVariable(LocalSqlServerFactAttribute.ConnectionVariable) ?? "";
            if (ConnectionString.Length == 0)
                throw new InvalidOperationException($"{LocalSqlServerFactAttribute.ConnectionVariable} is not set.");
            // Checked BEFORE the host is built (it runs SchemaBootstrap on start). The environment variable outranks
            // appsettings.json, and user secrets are not loaded outside Development, so the app can only see this database.
            EnsureLocal(ConnectionString);
            _previousDefaultConnection = Environment.GetEnvironmentVariable(DefaultConnectionVariable);
            Environment.SetEnvironmentVariable(DefaultConnectionVariable, ConnectionString);
        }

        private const string DefaultConnectionVariable = "ConnectionStrings__DefaultConnection";
        private readonly string? _previousDefaultConnection;

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Environment.SetEnvironmentVariable(DefaultConnectionVariable, _previousDefaultConnection);
        }

        public static void EnsureLocal(string connectionString)
        {
            var source = new SqlConnectionStringBuilder(connectionString).DataSource.Trim().ToLowerInvariant();
            string host = source.Split(',')[0].Replace("tcp:", "");
            if (host is not ("localhost" or "127.0.0.1" or "(local)" or "."))
                throw new InvalidOperationException($"Refusing to run against '{host}': only a local throwaway SQL Server is allowed.");
        }

        public static string Masked(string connectionString)
        {
            var b = new SqlConnectionStringBuilder(connectionString);
            if (!string.IsNullOrEmpty(b.Password)) b.Password = "***";
            return b.ConnectionString;
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            // Not "Development": the developer's user secrets (which may point at a shared database) are not loaded
            builder.UseEnvironment("IntegrationTest");
            builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
            builder.UseSetting("Jwt:Key", Convert.ToBase64String(RandomNumberGenerator.GetBytes(48)));
            builder.ConfigureServices(services => services.RemoveAll<IHostedService>());
        }
    }

    public sealed class OrganizerRightApprovalSqlServerTests : IClassFixture<LocalSystemServiceFactory>
    {
        private const int Iterations = 20;
        private readonly LocalSystemServiceFactory _factory;
        private readonly ITestOutputHelper _output;

        public OrganizerRightApprovalSqlServerTests(LocalSystemServiceFactory factory, ITestOutputHelper output)
        {
            _factory = factory;
            _output = output;
        }

        // ------------------------------------------------------------------ cases

        [LocalSqlServerFact]
        public async Task A_ApprovingOneCompetition_ApprovesIt_AndChargesExactlyOneRight()
        {
            await AssertHostIsWiredAsync();
            var org = await SeedOrganizerAsync(rights: 1);
            int id = await SeedPendingCompetitionAsync(org.UserId);

            var res = await ReviewIn(_factory.Services.CreateScope()).ApproveAsync(org.AdminId, id, new CompetitionReviewDecisionRequest());

            Assert.True(res.Success, res.Message);
            var state = await ReadAsync(org, id);
            Assert.Equal(CompetitionApprovalStatuses.Approved, state.Statuses[id]);
            Assert.Equal(0, state.Remaining);
            Assert.Equal(1, state.ConsumedUsages);
            Assert.Equal(new[] { id }, state.ChargedCompetitions);
        }

        [LocalSqlServerFact]
        public async Task B_TwoAdminsApproveTheSameCompetitionAtOnce_OnlyOneSucceeds_AndOneRightIsCharged_x20()
        {
            await AssertHostIsWiredAsync();
            for (int i = 0; i < Iterations; i++)
            {
                var org = await SeedOrganizerAsync(rights: 2); // a second right would be charged if the lock failed
                int id = await SeedPendingCompetitionAsync(org.UserId);

                var results = await RaceAsync(org.AdminId, id, org.SecondAdminId, id);

                Assert.Single(results, r => r.Success);
                var loser = Assert.Single(results, r => !r.Success);
                Assert.Contains("không ở trạng thái chờ duyệt", loser.Message);
                var state = await ReadAsync(org, id);
                Assert.Equal(CompetitionApprovalStatuses.Approved, state.Statuses[id]);
                Assert.Equal(1, state.Remaining);
                Assert.Equal(1, state.ConsumedUsages);
                _output.WriteLine($"B #{i + 1}: winner ok, loser '{loser.Message}', remaining {state.Remaining}, usages {state.ConsumedUsages}");
            }
        }

        [LocalSqlServerFact]
        public async Task C_OneRight_TwoAdminsApproveTwoDifferentCompetitionsAtOnce_OnlyOneIsApproved_RightsNeverNegative_x20()
        {
            await AssertHostIsWiredAsync();
            for (int i = 0; i < Iterations; i++)
            {
                var org = await SeedOrganizerAsync(rights: 1);
                int first = await SeedPendingCompetitionAsync(org.UserId);
                int second = await SeedPendingCompetitionAsync(org.UserId);

                var results = await RaceAsync(org.AdminId, first, org.SecondAdminId, second);

                Assert.Single(results, r => r.Success);
                var loser = Assert.Single(results, r => !r.Success);
                Assert.Contains("không còn quyền tổ chức giải", loser.Message);
                var state = await ReadAsync(org, first, second);
                Assert.Single(state.Statuses.Values, s => s == CompetitionApprovalStatuses.Approved);
                Assert.Single(state.Statuses.Values, s => s == CompetitionApprovalStatuses.Pending);
                Assert.Equal(0, state.Remaining);
                Assert.Equal(1, state.ConsumedUsages);
                int approved = state.Statuses.Single(s => s.Value == CompetitionApprovalStatuses.Approved).Key;
                Assert.Equal(new[] { approved }, state.ChargedCompetitions);
                _output.WriteLine($"C #{i + 1}: approved {(approved == first ? "first" : "second")}, loser '{loser.Message}', remaining {state.Remaining}");
            }
        }

        [LocalSqlServerFact]
        public async Task D_SavingTheApprovalFails_TheStatusAndTheRightAreBothRolledBack()
        {
            await AssertHostIsWiredAsync();
            var org = await SeedOrganizerAsync(rights: 1);
            int id = await SeedPendingCompetitionAsync(org.UserId);
            string check = $"CK_ForceApprovalFailure_{id}";

            // Refuses the UPDATE that approves this competition only. The right has already been charged (and saved)
            // when that UPDATE runs, so only the transaction can undo the charge.
            await ExecAsync($"ALTER TABLE [Competitions] ADD CONSTRAINT [{check}] CHECK (NOT (CompetitionId = {id} AND ApprovalStatus = N'Approved'));");
            Exception? error;
            try
            {
                using var scope = _factory.Services.CreateScope();
                error = await Record.ExceptionAsync(() =>
                    ReviewIn(scope).ApproveAsync(org.AdminId, id, new CompetitionReviewDecisionRequest()));
            }
            finally
            {
                await ExecAsync($"ALTER TABLE [Competitions] DROP CONSTRAINT [{check}];");
            }

            // The failure is the forced one, on saving the approval (547 = CHECK constraint violated)
            var dbError = Assert.IsType<DbUpdateException>(error);
            var sqlError = Assert.IsType<SqlException>(dbError.InnerException);
            Assert.Equal(547, sqlError.Number);
            Assert.Contains(check, sqlError.Message);
            _output.WriteLine($"D: approval failed as forced: SqlException {sqlError.Number}: {sqlError.Message}");
            var state = await ReadAsync(org, id);
            Assert.Equal(CompetitionApprovalStatuses.Pending, state.Statuses[id]);
            Assert.Equal(1, state.Remaining);
            Assert.Equal(0, state.ConsumedUsages);

            // Once the failure is gone the same approval goes through and charges once
            var retry = await ReviewIn(_factory.Services.CreateScope()).ApproveAsync(org.AdminId, id, new CompetitionReviewDecisionRequest());
            Assert.True(retry.Success, retry.Message);
            state = await ReadAsync(org, id);
            Assert.Equal(0, state.Remaining);
            Assert.Equal(1, state.ConsumedUsages);
        }

        [LocalSqlServerFact]
        public async Task E_Rejecting_ChargesNothing()
        {
            await AssertHostIsWiredAsync();
            var org = await SeedOrganizerAsync(rights: 1);
            int id = await SeedPendingCompetitionAsync(org.UserId);

            var res = await ReviewIn(_factory.Services.CreateScope())
                .RejectAsync(org.AdminId, id, new CompetitionReviewDecisionRequest { Note = "Thiếu kế hoạch tổ chức" });

            Assert.True(res.Success, res.Message);
            var state = await ReadAsync(org, id);
            Assert.Equal(CompetitionApprovalStatuses.Rejected, state.Statuses[id]);
            Assert.Equal(1, state.Remaining);
            Assert.Equal(0, state.ConsumedUsages);
        }

        // ------------------------------------------------------------------ helpers

        private sealed record Organizer(int UserId, int AdminId, int SecondAdminId, long EntitlementId);

        private sealed record State(Dictionary<int, string> Statuses, int Remaining, int ConsumedUsages, int[] ChargedCompetitions);

        /// <summary>The service as the app's DI builds it, with the entitlements that charge the right (not null).</summary>
        private static ICompetitionReviewService ReviewIn(IServiceScope scope)
        {
            var review = scope.ServiceProvider.GetRequiredService<ICompetitionReviewService>();
            var concrete = Assert.IsType<CompetitionReviewService>(review);
            var field = typeof(CompetitionReviewService).GetField("_entitlements", BindingFlags.NonPublic | BindingFlags.Instance)!;
            var injected = field.GetValue(concrete);
            Assert.NotNull(injected);
            // The very IEntitlementService the app registers for this scope (Program.cs), not a stand-in
            Assert.Same(scope.ServiceProvider.GetRequiredService<IEntitlementService>(), injected);
            Assert.IsType<EntitlementService>(injected);
            return review;
        }

        private async Task AssertHostIsWiredAsync()
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
            string cs = db.Database.GetConnectionString()!;
            LocalSystemServiceFactory.EnsureLocal(cs);
            _output.WriteLine($"DB: {LocalSystemServiceFactory.Masked(cs)}");
            Assert.True(db.Database.IsSqlServer());
            await using var conn = new SqlConnection(cs);
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT @@SERVERNAME, DB_NAME(), (SELECT is_read_committed_snapshot_on FROM sys.databases WHERE name = DB_NAME())";
            await using var r = await cmd.ExecuteReaderAsync();
            await r.ReadAsync();
            _output.WriteLine($"Server {r.GetString(0)}, database {r.GetString(1)}, READ_COMMITTED_SNAPSHOT {r.GetBoolean(2)}");
            ReviewIn(scope);
        }

        private async Task<List<ApiResult>> RaceAsync(int adminA, int competitionA, int adminB, int competitionB)
        {
            using var scopeA = _factory.Services.CreateScope();
            using var scopeB = _factory.Services.CreateScope();
            var reviewA = ReviewIn(scopeA);
            var reviewB = ReviewIn(scopeB);
            using var gate = new Barrier(2);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            async Task<(ApiResult Result, TimeSpan Start, TimeSpan End)> Run(ICompetitionReviewService review, int admin, int competition)
            {
                gate.SignalAndWait();
                var start = clock.Elapsed;
                var res = await review.ApproveAsync(admin, competition, new CompetitionReviewDecisionRequest());
                return (new ApiResult(res.Success, res.Message), start, clock.Elapsed);
            }
            var done = await Task.WhenAll(Task.Run(() => Run(reviewA, adminA, competitionA)), Task.Run(() => Run(reviewB, adminB, competitionB)));
            // Both calls were running at the same moment: each one started before the other had finished
            bool overlapped = done[0].Start < done[1].End && done[1].Start < done[0].End;
            Assert.True(overlapped, $"The two approvals did not overlap: {done[0].Start}-{done[0].End} / {done[1].Start}-{done[1].End}");
            _output.WriteLine($"  overlap: A {done[0].Start.TotalMilliseconds:F0}-{done[0].End.TotalMilliseconds:F0} ms, B {done[1].Start.TotalMilliseconds:F0}-{done[1].End.TotalMilliseconds:F0} ms");
            return done.Select(x => x.Result).ToList();
        }

        private sealed record ApiResult(bool Success, string? Message);

        private async Task<Organizer> SeedOrganizerAsync(int rights)
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
            string token = Guid.NewGuid().ToString("N")[..12];
            User NewUser(string role) => new()
            {
                FullName = $"ADPP right test {role}",
                Email = $"adpp-right-{token}-{role}@example.invalid",
                PasswordHash = "integration-test-placeholder",
                IsActive = true,
                OrganizerVerificationStatus = role == "organizer" ? "Verified" : "None"
            };
            var users = new[] { NewUser("organizer"), NewUser("admin1"), NewUser("admin2") };
            db.Users.AddRange(users);
            await db.SaveChangesAsync();

            int packageId = await db.ServicePackages.Where(p => p.PackageCode == "ORGANIZER_SMALL").Select(p => p.PackageId).SingleAsync();
            var ent = new UserPackageEntitlement
            {
                UserId = users[0].UserId,
                PackageId = packageId,
                GrantSource = PackageConstants.GrantSourceAdmin,
                EntitlementType = PackageConstants.EntitlementTypeOrganizerRight,
                GrantedUses = rights,
                RemainingUses = rights,
                CompetitionScale = "SMALL",
                PurchasedAt = DateTime.UtcNow
            };
            db.UserPackageEntitlements.Add(ent);
            await db.SaveChangesAsync();
            return new Organizer(users[0].UserId, users[1].UserId, users[2].UserId, ent.EntitlementId);
        }

        private async Task<int> SeedPendingCompetitionAsync(int organizerId)
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
            var now = DateTime.UtcNow;
            var c = new Competition
            {
                Title = $"Right test {Guid.NewGuid():N}"[..30],
                CreatedBy = organizerId,
                CompetitionType = "INDIVIDUAL",
                MaxParticipants = 8, // SMALL
                RegistrationStart = now.AddDays(1),
                RegistrationEnd = now.AddDays(2),
                StartDate = now.AddDays(3),
                EndDate = now.AddDays(4),
                Status = "Draft",
                ApprovalStatus = CompetitionApprovalStatuses.Pending,
                SubmittedForReviewAt = now
            };
            db.Competitions.Add(c);
            await db.SaveChangesAsync();
            return c.CompetitionId;
        }

        private async Task<State> ReadAsync(Organizer org, params int[] competitionIds)
        {
            using var scope = _factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<SystemDbContext>();
            var statuses = await db.Competitions.AsNoTracking().Where(c => competitionIds.Contains(c.CompetitionId))
                .ToDictionaryAsync(c => c.CompetitionId, c => c.ApprovalStatus);
            int remaining = await db.UserPackageEntitlements.AsNoTracking()
                .Where(e => e.EntitlementId == org.EntitlementId).Select(e => e.RemainingUses).SingleAsync();
            Assert.True(remaining >= 0);
            var usages = await db.PackageUsageTransactions.AsNoTracking()
                .Where(u => u.UserId == org.UserId && u.Status == PackageConstants.UsageStatusConsumed).ToListAsync();
            return new State(statuses, remaining, usages.Count,
                usages.Select(u => (int)u.ReferenceId).OrderBy(x => x).ToArray());
        }

        private async Task ExecAsync(string sql)
        {
            using var scope = _factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<SystemDbContext>().Database.ExecuteSqlRawAsync(sql);
        }
    }
}
