using System;
using System.Linq;
using System.Threading.Tasks;
using SystemService.BLL.DTOs.Competition.Topics;
using SystemService.BLL.Services.Competition;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Implementations;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Repositories.Competition.Implementations;
using SystemService.DAL.Repositories.Debate.Implementations;
using SystemService.DAL.Repositories.Identity.Implementations;
using SystemService.Tests.Debate;
using Xunit;
using static SystemService.Tests.Debate.ApiResponseAssert;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer
{
    /// <summary>A competition's own topics: written by its organizer after approval, secret to outsiders, locked once used.</summary>
    public class CompetitionTopicTests : IDisposable
    {
        private const int Organizer = Outsider;
        private const int Judge = UserB;
        private const int AdminId = 50;
        private readonly DebateTestHarness _harness = new();

        public void Dispose() => _harness.Dispose();

        [Fact]
        public async Task OrganizerWritesTopicsAfterApproval_OnlyStaffSeeThem_TheCatalogueNeverDoes()
        {
            int id = AddCompetition(CompetitionApprovalStatuses.NotSubmitted);
            var request = new SaveCompetitionTopicRequest { Title = "Nên cấm điện thoại trong trường học", ProGuide = "Ủng hộ cấm", AcceptPolicy = true, RoundNumber = 1 };

            // Not approved yet: no topics
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().CreateAsync(Organizer, id, request)).Errors);
            Approve(id);

            // The policy must be accepted, the organizer only, no duplicate title
            Assert.Equal(CompetitionErrorCodes.BadRequest, (await Service().CreateAsync(Organizer, id, new SaveCompetitionTopicRequest { Title = "X", AcceptPolicy = false })).Errors);
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Service().CreateAsync(UserA, id, request)).Errors);
            var topic = Succeeds(await Service().CreateAsync(Organizer, id, request));
            Assert.Equal((1, "Medium", false, true), (topic.RoundNumber, topic.Difficulty, topic.IsLocked, topic.IsUsable));
            Assert.NotNull(topic.PolicyAcceptedAt);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().CreateAsync(Organizer, id, request)).Errors);

            // Organizer, judges and admins see the set; a player does not
            Assert.True(Succeeds(await Service().ListAsync(Organizer, false, id)).CanManage);
            Assert.Single(Succeeds(await Service().ListAsync(Judge, false, id)).Topics);
            Assert.False(Succeeds(await Service().ListAsync(Judge, false, id)).CanManage);
            Assert.Single(Succeeds(await Service().ListAsync(AdminId, true, id)).Topics);
            Assert.Equal(CompetitionErrorCodes.Forbidden, (await Service().ListAsync(UserA, false, id)).Errors);

            // Never in the catalogue, never pickable for practice by id, never reused by title
            using var context = _harness.CreateContext();
            var (catalogue, total) = await new TopicRepository(context).GetTopicsAsync();
            Assert.DoesNotContain(catalogue, t => t.TopicId == topic.TopicId);
            Assert.Null(await new TopicRepository(context).GetByIdAsync(topic.TopicId));
            Assert.Null(await new DebateRepository(context).GetTopicByIdAsync(topic.TopicId));
            var practice = await new DebateRepository(context).GetOrCreateTopicAsync(request.Title, null, "education", "Medium", UserA);
            Assert.NotEqual(topic.TopicId, practice.TopicId);
            Assert.Null(practice.CompetitionId);
        }

        [Fact]
        public async Task UsedTopicIsLocked_AdminBlockTakesItOutOfUse_AndTellsTheOrganizer()
        {
            int id = AddCompetition(CompetitionApprovalStatuses.Approved);
            var used = Succeeds(await Service().CreateAsync(Organizer, id, new SaveCompetitionTopicRequest { Title = "Đề đã dùng", AcceptPolicy = true }));
            var spare = Succeeds(await Service().CreateAsync(Organizer, id, new SaveCompetitionTopicRequest { Title = "Đề dự phòng", AcceptPolicy = true }));
            using (var context = _harness.CreateContext())
            {
                context.DebateSessions.Add(new DebateSession { TopicId = used.TopicId, FormatId = 2, CreatedBy = Organizer });
                context.SaveChanges();
            }

            var edit = new SaveCompetitionTopicRequest { Title = "Sửa", AcceptPolicy = true };
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().UpdateAsync(Organizer, id, used.TopicId, edit)).Errors);
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().DeleteAsync(Organizer, id, used.TopicId)).Errors);
            Assert.True(Succeeds(await Service().ListAsync(Organizer, false, id)).Topics.Single(t => t.TopicId == used.TopicId).IsLocked);

            // Admin block: reason required, the topic is unusable and frozen, the organizer is notified
            Assert.Equal(CompetitionErrorCodes.BadRequest, (await Service().BlockAsync(AdminId, id, spare.TopicId, "")).Errors);
            var blocked = Succeeds(await Service().BlockAsync(AdminId, id, spare.TopicId, "Nội dung nhạy cảm"));
            Assert.Equal((true, false, "Nội dung nhạy cảm"), (blocked.IsBlockedByAdmin, blocked.IsUsable, blocked.AdminBlockReason));
            Assert.Equal(CompetitionErrorCodes.Conflict, (await Service().UpdateAsync(Organizer, id, spare.TopicId, edit)).Errors);
            using (var context = _harness.CreateContext())
                Assert.Contains(context.Notifications, n => n.UserId == Organizer && n.Type == NotificationTypes.CompetitionTopicBlocked);

            // Unblocked and unused: editable and deletable again
            Succeeds(await Service().UnblockAsync(AdminId, id, spare.TopicId));
            Assert.Equal("Sửa", Succeeds(await Service().UpdateAsync(Organizer, id, spare.TopicId, edit)).Title);
            Succeeds(await Service().DeleteAsync(Organizer, id, spare.TopicId));
        }

        [Fact]
        public async Task ACompetitionFromTheReviewFlow_NeedsAUsableTopicToStart()
        {
            int id = AddCompetition(CompetitionApprovalStatuses.Approved, status: "RegistrationClosed", submitted: true);
            var context = _harness.CreateContext();
            var competitions = new CompetitionService(new CompetitionRepository(context), new DebateFormatRepository(context), new UserRepository(context),
                new CompetitionRegistrationRepository(context), new CompetitionTeamRepository(context), dbContext: context);

            var refused = await competitions.StartCompetitionAsync(id, Organizer);
            Assert.Equal(CompetitionErrorCodes.Conflict, refused.Errors);
            Assert.Contains("đề thi", refused.Message);
        }

        // ---------------------------------------------------------------- helpers

        private CompetitionTopicService Service()
        {
            var context = _harness.CreateContext();
            return new CompetitionTopicService(context, new NotificationService(context));
        }

        private void Approve(int id)
        {
            using var context = _harness.CreateContext();
            context.Competitions.Single(c => c.CompetitionId == id).ApprovalStatus = CompetitionApprovalStatuses.Approved;
            context.SaveChanges();
        }

        private int AddCompetition(string approval, string status = "Draft", bool submitted = false)
        {
            using var context = _harness.CreateContext();
            var now = DateTime.UtcNow;
            var competition = new CompetitionEntity
            {
                Title = "Cup", CreatedBy = Organizer, CompetitionType = "INDIVIDUAL", Status = status, ApprovalStatus = approval,
                SubmittedForReviewAt = submitted ? now.AddDays(-5) : null,
                RegistrationStart = now.AddDays(-3), RegistrationEnd = now.AddDays(-1), StartDate = now.AddDays(2),
            };
            context.Competitions.Add(competition);
            context.SaveChanges();
            context.CompetitionJudges.Add(new CompetitionJudge { CompetitionId = competition.CompetitionId, UserId = Judge });
            context.SaveChanges();
            return competition.CompetitionId;
        }
    }
}
