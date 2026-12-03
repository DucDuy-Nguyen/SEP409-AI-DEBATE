using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using SystemService.BLL.DTOs.Competition.Admin;
using SystemService.BLL.DTOs.Competition.Management;
using ApiResponseList = System.Collections.Generic.List<SystemService.BLL.DTOs.Competition.Management.CompetitionListItemResponse>;
using SystemService.BLL.DTOs.Competition.Review;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Competition.Review;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Implementations;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Repositories.Competition.Implementations;
using SystemService.DAL.Repositories.Identity.Implementations;
using SystemService.Tests.Debate;
using Xunit;
using static SystemService.Tests.Debate.ApiResponseAssert;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer
{
    /// <summary>
    /// Report 5, WF-02: CMP-10 (organizer attaches papers and submits; the competition is locked and gets an expected
    /// review date) and CMP-11 (admin rejects with a reason, the organizer resubmits, the admin approves, registration opens).
    /// </summary>
    public class CompetitionReviewTests : IDisposable
    {
        private const int Organizer = Outsider;
        private const int AdminId = 50;

        private readonly DebateTestHarness _harness = new();
        private readonly MemoryStorage _storage = new();
        private readonly ServiceProvider _provider;

        public CompetitionReviewTests()
        {
            using (var context = _harness.CreateContext())
            {
                var role = new Role { RoleId = 9, RoleName = "Admin" };
                context.Roles.Add(role);
                context.Users.Add(new User { UserId = AdminId, FullName = "Admin", Email = "admin@test.local", IsActive = true });
                context.UserRoles.Add(new UserRole { UserId = AdminId, RoleId = role.RoleId });
                context.SaveChanges();
            }

            // Wired like Program.cs
            var services = new ServiceCollection();
            services.AddScoped(_ => _harness.CreateContext());
            services.AddSingleton<IMediaStorage>(_storage);
            services.AddSingleton(new CompetitionReviewOptions { ExpectedWorkingDays = 3 });
            services.AddScoped<INotificationService, NotificationService>();
            services.AddScoped<ICompetitionReviewService, CompetitionReviewService>();
            services.AddScoped<IAdminCompetitionService, AdminCompetitionService>();
            _provider = services.BuildServiceProvider();
        }

        public void Dispose()
        {
            _provider.Dispose();
            _harness.Dispose();
        }

        [Fact]
        public async Task CMP10_OrganizerUploadsAndSubmits_CompetitionIsLockedWithAnExpectedReviewDate()
        {
            int id = AddCompetition();

            // Not approved yet: registration does not open, the competition is not public, outsiders cannot open it by id
            Assert.False((await Competitions().GetByIdAsync(id, default, UserA)).Success);
            Assert.True((await Competitions().GetByIdAsync(id, default, Organizer)).Success);
            Assert.True((await Competitions().GetByIdAsync(id, default, null, viewerIsAdmin: true)).Success);
            var refusedOpen = await Competitions().OpenRegistrationAsync(id, Organizer);
            Assert.Equal(CompetitionErrorCodes.Conflict, refusedOpen.Errors);
            Assert.DoesNotContain(Succeeds(await Competitions().GetListAsync(new CompetitionQueryRequest())), c => c.CompetitionId == id);
            var adminRow = Assert.Single(Succeeds(await Competitions().GetListAsync(new CompetitionQueryRequest(), default, viewerIsAdmin: true)), c => c.CompetitionId == id);
            Assert.Equal(CompetitionApprovalStatuses.NotSubmitted, adminRow.ApprovalStatus); // admins manage every competition

            // Upload: an unsupported file is refused, a PDF is stored
            Assert.Equal(CompetitionErrorCodes.BadRequest, (await UploadAsync(Organizer, id, "application/x-msdownload", "setup.exe")).Errors);
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await UploadAsync(UserA, id, "application/pdf", "plan.pdf")).Errors);
            var uploaded = Succeeds(await UploadAsync(Organizer, id, "application/pdf", "../../Ke hoach.pdf", "COMPETITION_PLAN"));
            Assert.Equal(("Ke hoach.pdf", "COMPETITION_PLAN"), (uploaded.FileName, uploaded.DocumentType));
            Assert.Single(_storage.Files);

            // A file whose content is not what its type claims is refused
            var fake = Encoding.ASCII.GetBytes("MZ-not-a-pdf");
            Assert.Equal(CompetitionErrorCodes.BadRequest, (await Review().UploadDocumentAsync(Organizer, id, null, null, "x.pdf", "application/pdf", fake.Length, new MemoryStream(fake))).Errors);
            Assert.Single(_storage.Files);

            // Submit: Pending, due 3 working days later, admins notified
            var before = DateTime.UtcNow;
            var review = Succeeds(await Review().SubmitAsync(Organizer, id, new SubmitCompetitionReviewRequest { Note = "Nhờ duyệt sớm" }));
            Assert.Equal(CompetitionApprovalStatuses.Pending, review.ApprovalStatus);
            Assert.False(review.CanEdit);
            Assert.Equal(ReviewSchedule.AddWorkingDays(review.SubmittedAt!.Value, 3), review.ExpectedReviewBy);
            Assert.True(review.ExpectedReviewBy >= before.AddDays(3)); // at least 3 calendar days
            var adminBell = Assert.Single(Notifications(AdminId));
            Assert.Equal(NotificationTypes.CompetitionReviewSubmitted, adminBell.Type);

            // Locked while pending: no new papers, no edits, still no registration
            Assert.Equal(CompetitionErrorCodes.Conflict, (await UploadAsync(Organizer, id, "application/pdf", "more.pdf")).Errors);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Competitions().PatchAsync(id, Organizer, new PatchCompetitionRequest { Title = "Renamed" })).Errors);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Competitions().OpenRegistrationAsync(id, Organizer)).Errors);

            // The admin can read and download the paper
            var detail = Succeeds(await Review().GetForAdminAsync(id));
            Assert.Equal("Nhờ duyệt sớm", detail.Review.RequestNote);
            Assert.Equal(("Cup", Organizer, true), (detail.Competition.Title, detail.Organizer.UserId, detail.Competition.AllowSpectators)); // { competition, organizer, review }
            var file = Succeeds(await Review().OpenDocumentAsync(AdminId, true, id, uploaded.DocumentId));
            Assert.Equal("%PDF-pdf-body", new StreamReader(file.Stream).ReadToEnd());
            Assert.Equal(1, Succeeds(await Review().ListForAdminAsync(null, null, 1, 20)).PendingCount);
        }

        [Fact]
        public async Task CMP11_AdminRejectsWithAReason_OrganizerResubmits_AdminApproves_RegistrationOpens()
        {
            int id = AddCompetition();
            Succeeds(await UploadAsync(Organizer, id, "application/pdf", "plan.pdf"));
            Succeeds(await Review().SubmitAsync(Organizer, id, new SubmitCompetitionReviewRequest()));

            // A rejection needs a reason
            Assert.Equal(CompetitionErrorCodes.BadRequest, (await Review().RejectAsync(AdminId, id, new CompetitionReviewDecisionRequest { Note = "  " })).Errors);
            var rejected = Succeeds(await Review().RejectAsync(AdminId, id, new CompetitionReviewDecisionRequest { Note = "Thiếu kế hoạch tổ chức" }));
            Assert.Equal((CompetitionApprovalStatuses.Rejected, "Thiếu kế hoạch tổ chức", "Admin"), (rejected.ApprovalStatus, rejected.ReviewNote, rejected.ReviewedByName));
            Assert.True(rejected.CanEdit);
            var rejectedBell = Assert.Single(Notifications(Organizer));
            Assert.Equal((NotificationTypes.CompetitionReviewRejected, $"/organizer/competitions/{id}/review"), (rejectedBell.Type, rejectedBell.Link));
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Competitions().OpenRegistrationAsync(id, Organizer)).Errors);

            // Fixed and sent again, then approved
            Succeeds(await UploadAsync(Organizer, id, "application/pdf", "plan-v2.pdf", "COMPETITION_PLAN"));
            Succeeds(await Review().SubmitAsync(Organizer, id, new SubmitCompetitionReviewRequest()));
            var approved = Succeeds(await Review().ApproveAsync(AdminId, id, new CompetitionReviewDecisionRequest()));
            Assert.Equal(CompetitionApprovalStatuses.Approved, approved.ApprovalStatus);
            Assert.Null(approved.ReviewNote); // the earlier rejection reason is cleared
            Assert.Contains(Notifications(Organizer), n => n.Type == NotificationTypes.CompetitionApproved);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Review().ApproveAsync(AdminId, id, new CompetitionReviewDecisionRequest())).Errors); // once

            // Registration opens and the competition is public
            Assert.True((await Competitions().OpenRegistrationAsync(id, Organizer)).Success);
            Assert.Contains(Succeeds(await Competitions().GetListAsync(new CompetitionQueryRequest())), c => c.CompetitionId == id);
        }

        [Fact]
        public async Task AdminModeration_BlockFreezesAndHides_HideOnlyHides_NoEditEndpoint()
        {
            int id = AddCompetition();
            using (var context = _harness.CreateContext())
            {
                context.Competitions.Single(c => c.CompetitionId == id).ApprovalStatus = CompetitionApprovalStatuses.Approved;
                context.SaveChanges();
            }
            var admin = _provider.CreateScope().ServiceProvider.GetRequiredService<IAdminCompetitionService>();
            bool InPublicList(ApiResponseList list) => list.Any(c => c.CompetitionId == id);

            // Block needs a reason; then the competition is frozen, out of the public list, and the organizer is told
            Assert.Equal(CompetitionErrorCodes.BadRequest, (await admin.BlockAsync(AdminId, id, " ")).Errors);
            var blocked = Succeeds(await admin.BlockAsync(AdminId, id, "Nội dung vi phạm"));
            Assert.Equal((true, "Nội dung vi phạm", "Admin"), (blocked.IsBlocked, blocked.BlockReason, blocked.BlockedByName));
            Assert.False(InPublicList(Succeeds(await Competitions().GetListAsync(new CompetitionQueryRequest()))));
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Competitions().OpenRegistrationAsync(id, Organizer)).Errors);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Competitions().PatchAsync(id, Organizer, new PatchCompetitionRequest { Title = "X" })).Errors);
            Assert.True(Succeeds(await Competitions().GetByIdAsync(id, default, Organizer)).IsBlocked);
            Assert.Contains(Notifications(Organizer), n => n.Type == NotificationTypes.CompetitionBlocked);
            Assert.Equal(id, Assert.Single(Succeeds(await admin.ListAsync(new AdminCompetitionQuery { Visibility = "blocked" })).Items).CompetitionId);
            // nor bracket, judges or match actions
            Assert.Equal(CompetitionErrorCodes.Conflict, (await new CompetitionTournamentService(_harness.CreateContext()).GenerateBracketAsync(id, Organizer)).Errors);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await new CompetitionOrganizerService(_harness.CreateContext()).AddJudgeAsync(id, Organizer, new SystemService.BLL.DTOs.Competition.Organizer.CompetitionUserRefRequest { UserId = UserA })).Errors);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await new CompetitionTournamentService(_harness.CreateContext()).FinalizeMatchAsync(id, 1, Organizer, new SystemService.BLL.DTOs.Competition.Tournament.FinalizeMatchRequest())).Errors);
            Assert.Null(Succeeds(await Competitions().GetByIdAsync(id, default, UserA)).BlockReason); // the reason is not public

            // Unblock: back to normal
            Succeeds(await admin.UnblockAsync(AdminId, id));
            Assert.True(InPublicList(Succeeds(await Competitions().GetListAsync(new CompetitionQueryRequest()))));

            // Hide: only out of the public list; the organizer can still run it and anyone with the link can open it
            Succeeds(await admin.HideAsync(AdminId, id, null));
            Assert.False(InPublicList(Succeeds(await Competitions().GetListAsync(new CompetitionQueryRequest()))));
            Assert.True(InPublicList(Succeeds(await Competitions().GetListAsync(new CompetitionQueryRequest(), default, viewerIsAdmin: true))));
            Assert.True((await Competitions().GetByIdAsync(id, default, UserA)).Success);
            Assert.True((await Competitions().OpenRegistrationAsync(id, Organizer)).Success);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await admin.HideAsync(AdminId, id, null)).Errors);
            Succeeds(await admin.UnhideAsync(AdminId, id));
            Assert.True(InPublicList(Succeeds(await Competitions().GetListAsync(new CompetitionQueryRequest()))));

            // The admin detail is read-only data: competition, review, moderation and people
            var detail = Succeeds(await admin.GetAsync(id));
            Assert.Equal(("Cup", "Outsider", false, false), (detail.Competition.Title, detail.Organizer.FullName, detail.Moderation.IsBlocked, detail.Moderation.IsHidden));
            Assert.DoesNotContain(typeof(SystemService.Controllers.Competition.AdminCompetitionsController).GetMethods(),
                m => m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.HttpPutAttribute), false).Length > 0
                     || m.GetCustomAttributes(typeof(Microsoft.AspNetCore.Mvc.HttpPatchAttribute), false).Length > 0);
        }

        [Fact]
        public async Task PublicList_ShowsUpcomingAndOngoingOnly_PastOnRequest_AdminsSeeAll()
        {
            var ids = new Dictionary<string, int>();
            foreach (var status in new[] { "Draft", "OpenRegistration", "RegistrationClosed", "Ongoing", "Completed", "Cancelled" })
            {
                int id = AddCompetition();
                using var context = _harness.CreateContext();
                var competition = context.Competitions.Single(c => c.CompetitionId == id);
                competition.Status = status;
                competition.ApprovalStatus = CompetitionApprovalStatuses.Approved;
                context.SaveChanges();
                ids[status] = id;
            }
            async Task<int[]> ListAsync(CompetitionQueryRequest query, bool admin = false)
                => Succeeds(await Competitions().GetListAsync(query, default, admin)).Select(c => c.CompetitionId).OrderBy(i => i).ToArray();
            int[] Of(params string[] statuses) => statuses.Select(s => ids[s]).OrderBy(i => i).ToArray();

            Assert.Equal(Of("Draft", "OpenRegistration", "RegistrationClosed", "Ongoing"), await ListAsync(new CompetitionQueryRequest()));
            Assert.Equal(Of("Completed", "Cancelled"), await ListAsync(new CompetitionQueryRequest { Scope = "past" }));
            Assert.Equal(ids.Values.OrderBy(i => i).ToArray(), await ListAsync(new CompetitionQueryRequest { Scope = "ALL" }));
            Assert.Equal(Of("Completed"), await ListAsync(new CompetitionQueryRequest { Status = "Completed" })); // an explicit status wins
            Assert.Equal(ids.Values.OrderBy(i => i).ToArray(), await ListAsync(new CompetitionQueryRequest(), admin: true));
            Assert.False((await Competitions().GetListAsync(new CompetitionQueryRequest { Scope = "soon" })).Success);
        }

        [Theory]
        [InlineData("2026-12-04T03:00:00Z", "2026-12-09T03:00:00Z")] // Friday 10:00 VN -> Wednesday 10:00 VN
        [InlineData("2026-12-05T03:00:00Z", "2026-12-09T03:00:00Z")] // Saturday counts from Monday
        [InlineData("2026-12-01T03:00:00Z", "2026-12-04T03:00:00Z")] // Tuesday -> Friday
        public void ExpectedReviewDate_SkipsWeekendsInVietnamTime(string submitted, string expected)
            => Assert.Equal(DateTime.Parse(expected).ToUniversalTime(), ReviewSchedule.AddWorkingDays(DateTime.Parse(submitted).ToUniversalTime(), 3));

        [Fact]
        public void ExpectedReviewDate_SkipsConfiguredHolidays()
            // Tuesday 1/12 10:00 VN, Thursday 3/12 off -> Wed 2, Fri 4, Mon 7
            => Assert.Equal(DateTime.Parse("2026-12-07T03:00:00Z").ToUniversalTime(),
                ReviewSchedule.AddWorkingDays(DateTime.Parse("2026-12-01T03:00:00Z").ToUniversalTime(), 3, new[] { new DateTime(2026, 12, 3) }));

        // ---------------------------------------------------------------- helpers

        private ICompetitionReviewService Review() => _provider.CreateScope().ServiceProvider.GetRequiredService<ICompetitionReviewService>();

        private CompetitionService Competitions()
        {
            var context = _harness.CreateContext();
            return new CompetitionService(new CompetitionRepository(context), new DebateFormatRepository(context), new UserRepository(context),
                new CompetitionRegistrationRepository(context), new CompetitionTeamRepository(context));
        }

        private Task<SystemService.BLL.Common.Responses.ApiResponse<CompetitionDocumentDto>> UploadAsync(
            int user, int competitionId, string contentType, string fileName, string? type = null)
        {
            var bytes = Encoding.ASCII.GetBytes("%PDF-pdf-body");
            return Review().UploadDocumentAsync(user, competitionId, type, null, fileName, contentType, bytes.Length, new MemoryStream(bytes));
        }

        private List<SystemService.DAL.Entities.Notifications.Notification> Notifications(int userId)
        {
            using var context = _harness.CreateContext();
            return context.Notifications.Where(n => n.UserId == userId).OrderBy(n => n.NotificationId).ToList();
        }

        /// <summary>A competition as CreateAsync leaves it: Draft, not submitted.</summary>
        private int AddCompetition()
        {
            using var context = _harness.CreateContext();
            var now = DateTime.UtcNow;
            var competition = new CompetitionEntity
            {
                Title = "Cup", CreatedBy = Organizer, CompetitionType = "INDIVIDUAL", Status = "Draft",
                ApprovalStatus = CompetitionApprovalStatuses.NotSubmitted, IsPublic = true,
                RegistrationStart = now.AddDays(10), RegistrationEnd = now.AddDays(20), StartDate = now.AddDays(25),
            };
            context.Competitions.Add(competition);
            context.SaveChanges();
            return competition.CompetitionId;
        }

        private sealed class MemoryStorage : IMediaStorage
        {
            public Dictionary<string, byte[]> Files { get; } = new();

            public async Task SaveAsync(string key, Stream content, CancellationToken ct = default)
            {
                using var buffer = new MemoryStream();
                await content.CopyToAsync(buffer, ct);
                lock (Files) Files[key] = buffer.ToArray();
            }

            public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
                => Task.FromResult<Stream?>(Files.TryGetValue(key, out var b) ? new MemoryStream(b) : null);

            public Task DeleteAsync(string key, CancellationToken ct = default)
            {
                lock (Files) Files.Remove(key);
                return Task.CompletedTask;
            }
        }
    }
}
