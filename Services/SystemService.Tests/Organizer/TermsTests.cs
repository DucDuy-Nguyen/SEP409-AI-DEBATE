using System;
using System.Linq;
using System.Threading.Tasks;
using SystemService.BLL.DTOs.Competition.Management;
using SystemService.BLL.DTOs.Competition.Review;
using SystemService.BLL.DTOs.Terms;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Terms;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Repositories.Competition.Implementations;
using SystemService.DAL.Repositories.Identity.Implementations;
using SystemService.Tests.Debate;
using Xunit;
using static SystemService.Tests.Debate.ApiResponseAssert;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Organizer
{
    /// <summary>Organizers agree to the organizer terms before creating or submitting; participants agree per competition.</summary>
    public class TermsTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();

        public void Dispose() => _harness.Dispose();

        private TermsService Terms() => new(_harness.CreateContext());
        private static string Current(string type) => TermsCatalog.CurrentVersion(type);

        [Fact]
        public void BothTermsAreServedWithTitleVersionAndContent()
        {
            var organizer = Succeeds(Terms().Get("organizer"));
            Assert.Equal(("ORGANIZER", "Quy định dành cho ban tổ chức"), (organizer.Type, organizer.Title));
            Assert.Contains("3 ngày làm việc", organizer.Content);
            var participant = Succeeds(Terms().Get("PARTICIPANT"));
            Assert.Equal("Quy định dành cho thí sinh", participant.Title);
            Assert.Contains("24 giờ", participant.Content);
            Assert.False(Terms().Get("judge").Success);
        }

        [Fact]
        public async Task Organizer_MustAgreeToTheCurrentVersion_BeforeCreatingOrSubmitting()
        {
            var context = _harness.CreateContext();
            var competitions = new CompetitionService(new CompetitionRepository(context), new DebateFormatRepository(context), new UserRepository(context),
                new CompetitionRegistrationRepository(context), new CompetitionTeamRepository(context), terms: Terms());
            using (var setup = _harness.CreateContext()) // a verified Organizer: the terms are the only thing missing
            {
                setup.UserRoles.Add(new SystemService.DAL.Entities.Identity.UserRole { UserId = Outsider, Role = new SystemService.DAL.Entities.Identity.Role { RoleName = "Organizer" } });
                setup.Users.Single(u => u.UserId == Outsider).OrganizerVerificationStatus = "Verified";
                setup.SaveChanges();
            }
            var request = new CreateCompetitionRequest
            {
                Title = "Cup", CompetitionType = "INDIVIDUAL", MaxParticipants = 8,
                RegistrationStart = DateTime.UtcNow.AddDays(2), RegistrationEnd = DateTime.UtcNow.AddDays(4), StartDate = DateTime.UtcNow.AddDays(6),
            };

            var refused = await competitions.CreateAsync(Outsider, request);
            Assert.Equal(TermsErrorCodes.OrganizerTermsRequired, refused.Code);
            Assert.True(Succeeds(await Terms().GetMyStatusAsync(Outsider)).Organizer.NeedsAcceptance);

            // An old version is refused; the current one is recorded once
            Assert.Equal("TERMS_VERSION_OUTDATED", (await Terms().AcceptAsync(Outsider, "organizer", new AcceptTermsRequest { Version = "2020-01-01" })).Code);
            var accepted = Succeeds(await Terms().AcceptAsync(Outsider, "organizer", new AcceptTermsRequest { Version = Current(TermsCatalog.Organizer) }));
            Succeeds(await Terms().AcceptAsync(Outsider, "organizer", new AcceptTermsRequest { Version = Current(TermsCatalog.Organizer) }));
            using (var check = _harness.CreateContext())
                Assert.Single(check.TermsAcceptances.Where(a => a.UserId == Outsider));
            var status = Succeeds(await Terms().GetMyStatusAsync(Outsider)).Organizer;
            Assert.Equal((false, accepted.Version), (status.NeedsAcceptance, status.AcceptedVersion));

            var created = await competitions.CreateAsync(Outsider, request);
            Assert.True(created.Success, created.Message);
            Assert.True(await Terms().HasAcceptedOrganizerTermsAsync(Outsider));

            // Another organizer who never agreed cannot submit for review
            using var ctx = _harness.CreateContext();
            var other = new CompetitionEntity
            {
                Title = "Other", CreatedBy = UserA, CompetitionType = "INDIVIDUAL", Status = "Draft", ApprovalStatus = CompetitionApprovalStatuses.NotSubmitted,
                RegistrationStart = DateTime.UtcNow.AddDays(2), RegistrationEnd = DateTime.UtcNow.AddDays(4), StartDate = DateTime.UtcNow.AddDays(6),
            };
            ctx.Competitions.Add(other);
            ctx.SaveChanges();
            var review = new CompetitionReviewService(_harness.CreateContext(), new NullStorage(), terms: Terms());
            Assert.Equal(TermsErrorCodes.OrganizerTermsRequired, (await review.SubmitAsync(UserA, other.CompetitionId, new SubmitCompetitionReviewRequest())).Code);
        }

        [Fact]
        public async Task Participant_AgreesForEachCompetition_BeforeRegistering()
        {
            int first = AddOpenCompetition(), second = AddOpenCompetition();
            CompetitionRegistrationService Registrations()
            {
                var c = _harness.CreateContext();
                return new CompetitionRegistrationService(new CompetitionRegistrationRepository(c), new CompetitionRepository(c), terms: Terms());
            }
            var version = Current(TermsCatalog.Participant);

            Assert.Equal(TermsErrorCodes.ParticipantTermsRequired, (await Registrations().RegisterAsync(first, UserA)).Code);
            Assert.False((await Terms().AcceptAsync(UserA, "participant", new AcceptTermsRequest { Version = version })).Success); // which competition?
            Succeeds(await Terms().AcceptAsync(UserA, "participant", new AcceptTermsRequest { Version = version, CompetitionId = first }));

            Assert.True((await Registrations().RegisterAsync(first, UserA)).Success);
            // agreeing for one competition does not cover another
            Assert.Equal(TermsErrorCodes.ParticipantTermsRequired, (await Registrations().RegisterAsync(second, UserA)).Code);
        }

        private int AddOpenCompetition()
        {
            using var context = _harness.CreateContext();
            var now = DateTime.UtcNow;
            var competition = new CompetitionEntity
            {
                Title = "Open Cup", CreatedBy = Outsider, CompetitionType = "INDIVIDUAL", Status = "OpenRegistration", MaxParticipants = 8,
                RegistrationStart = now.AddDays(-1), RegistrationEnd = now.AddDays(2), StartDate = now.AddDays(4),
            };
            context.Competitions.Add(competition);
            context.SaveChanges();
            return competition.CompetitionId;
        }

        private sealed class NullStorage : SystemService.BLL.Services.Debate.Interfaces.IMediaStorage
        {
            public Task SaveAsync(string key, System.IO.Stream content, System.Threading.CancellationToken ct = default) => Task.CompletedTask;
            public Task<System.IO.Stream?> OpenReadAsync(string key, System.Threading.CancellationToken ct = default) => Task.FromResult<System.IO.Stream?>(null);
            public Task DeleteAsync(string key, System.Threading.CancellationToken ct = default) => Task.CompletedTask;
        }
    }
}
