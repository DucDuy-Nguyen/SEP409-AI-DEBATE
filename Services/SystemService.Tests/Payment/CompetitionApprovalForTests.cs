using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using SystemService.BLL.DTOs.Competition.Review;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.BLL.Services.Payment.Implementations;
using SystemService.BLL.Services.Payment.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Repositories.Payment.Implementations;
using Xunit;

namespace SystemService.Tests.Payment
{
    /// <summary>
    /// The organizer right is charged when an admin approves a competition, not when it is created: these helpers
    /// send a created competition through the approval so the tests can look at the charge.
    /// </summary>
    internal static class CompetitionApprovalForTests
    {
        public const int AdminId = 9001;

        private sealed class NoStorage : IMediaStorage
        {
            public Task SaveAsync(string key, Stream content, CancellationToken ct = default) => Task.CompletedTask;
            public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default) => Task.FromResult<Stream?>(null);
            public Task DeleteAsync(string key, CancellationToken ct = default) => Task.CompletedTask;
        }

        /// <summary>Marks the competition as submitted, then approves it (which charges the right). Asserts it worked.</summary>
        public static async Task ApproveAsync(SystemDbContext ctx, int competitionId, ICreditRealtimeNotifier? notifier = null)
        {
            var result = await TryApproveAsync(ctx, competitionId, notifier);
            Assert.True(result.Success, result.Message);
        }

        public static async Task<SystemService.BLL.Common.Responses.ApiResponse<CompetitionReviewResponse>> TryApproveAsync(
            SystemDbContext ctx, int competitionId, ICreditRealtimeNotifier? notifier = null)
        {
            var competition = ctx.Competitions.Single(c => c.CompetitionId == competitionId);
            competition.ApprovalStatus = CompetitionApprovalStatuses.Pending;
            await ctx.SaveChangesAsync();

            return await Review(ctx, notifier).ApproveAsync(AdminId, competitionId, new CompetitionReviewDecisionRequest());
        }

        /// <summary>The review service wired like Program.cs, with the entitlements that charge the right.</summary>
        public static CompetitionReviewService Review(SystemDbContext ctx, ICreditRealtimeNotifier? notifier = null)
            => new(ctx, new NoStorage(), entitlements:
                new EntitlementService(new EntitlementRepository(ctx), NullLogger<EntitlementService>.Instance, ctx, null, notifier));

        /// <summary>The scale of the entitlement charged for the competition, or null when none was charged.</summary>
        public static string? ChargedScale(SystemDbContext ctx, int competitionId)
        {
            var usage = ctx.PackageUsageTransactions.SingleOrDefault(u => u.ReferenceId == competitionId && u.Status == "CONSUMED");
            return usage == null ? null : ctx.UserPackageEntitlements.Single(e => e.EntitlementId == usage.EntitlementId).CompetitionScale;
        }
    }
}
