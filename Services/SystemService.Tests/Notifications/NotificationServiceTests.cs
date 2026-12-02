using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using SystemService.BLL.DTOs.Competition.Registration;
using SystemService.BLL.DTOs.Notifications;
using SystemService.BLL.Services.Competition.Implementations;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Implementations;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Repositories.Competition.Implementations;
using SystemService.Tests.Debate;
using Xunit;
using static SystemService.Tests.Debate.ApiResponseAssert;
using static SystemService.Tests.Debate.DebateTestHarness;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Notifications
{
    /// <summary>The bell: stored per recipient, pushed live, read and cleared by its owner only.</summary>
    public class NotificationServiceTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();
        private readonly RecordingPusher _pusher = new();

        public void Dispose() => _harness.Dispose();

        private NotificationService Service(SystemDbContext? context = null, IServiceScopeFactory? scopes = null)
            => new(context ?? _harness.CreateContext(), scopes, _pusher);

        private static NotificationMessage Message(string title = "Hello") =>
            new(NotificationTypes.CompetitionStarted, title, "Body", "/debater/competitions/7", new { competitionId = 7 });

        [Fact]
        public async Task Notify_StoresOneRowPerRecipient_PushesEach_AndListsNewestFirst()
        {
            await Service().NotifyAsync(new[] { UserA, UserB, UserA, 0 }, Message("First"));
            await Service().NotifyAsync(UserA, Message("Second"));

            Assert.Equal(new[] { UserA, UserB, UserA }, _pusher.Pushed.Select(p => p.UserId));
            Assert.All(_pusher.Pushed, p => Assert.True(p.Notification.NotificationId > 0));

            var list = Succeeds(await Service().ListAsync(UserA, 1, 20, unreadOnly: false));
            Assert.Equal(new[] { "Second", "First" }, list.Items.Select(i => i.Title));
            Assert.Equal((2, 2), (list.TotalCount, list.UnreadCount));
            var first = list.Items[1];
            Assert.Equal(("/debater/competitions/7", NotificationTypes.CompetitionStarted), (first.Link, first.Type));
            Assert.Equal(7, first.Data!.Value.GetProperty("competitionId").GetInt32());
            Assert.Single(Succeeds(await Service().ListAsync(UserB, 1, 20, unreadOnly: false)).Items);
        }

        [Fact]
        public async Task ReadAndDelete_OnlyTouchTheOwnersNotifications()
        {
            await Service().NotifyAsync(UserA, Message("A1"));
            await Service().NotifyAsync(UserA, Message("A2"));
            long id = Succeeds(await Service().ListAsync(UserA, 1, 20, false)).Items.Last().NotificationId;

            FailsWith(await Service().MarkReadAsync(UserB, id), NotificationService.NotFoundCode);
            FailsWith(await Service().DeleteAsync(UserB, id), NotificationService.NotFoundCode);

            var read = Succeeds(await Service().MarkReadAsync(UserA, id));
            Assert.True(read.IsRead);
            Assert.NotNull(read.ReadAt);
            Assert.Equal(1, Succeeds(await Service().GetUnreadCountAsync(UserA)).UnreadCount);
            Assert.Single(Succeeds(await Service().ListAsync(UserA, 1, 20, unreadOnly: true)).Items);

            var all = Succeeds(await Service().MarkAllReadAsync(UserA));
            Assert.Equal((1, 0), (all.Updated, all.UnreadCount));

            Succeeds(await Service().DeleteAsync(UserA, id));
            Assert.Equal(1, Succeeds(await Service().ListAsync(UserA, 1, 20, false)).TotalCount);
        }

        [Fact]
        public async Task List_ClampsThePage()
        {
            for (int i = 0; i < 3; i++) await Service().NotifyAsync(UserA, Message($"N{i}"));

            var page = Succeeds(await Service().ListAsync(UserA, 0, 500, false));
            Assert.Equal((1, NotificationService.MaxPageSize, 3, false), (page.Page, page.PageSize, page.Items.Count, page.HasNextPage));
            var second = Succeeds(await Service().ListAsync(UserA, 2, 2, false));
            Assert.Equal("N0", Assert.Single(second.Items).Title);
        }

        [Fact]
        public async Task NotifyTeam_ReachesCaptainAndMember_ButNotWhoDidIt()
        {
            int teamId;
            using (var context = _harness.CreateContext())
            {
                var team = new CompetitionTeam { CompetitionId = 1, TeamName = "Owls", CaptainUserId = UserA, Status = "Forming" };
                context.CompetitionTeams.Add(team);
                context.SaveChanges();
                context.CompetitionTeamMembers.Add(new CompetitionTeamMember { TeamId = team.TeamId, UserId = UserB });
                context.SaveChanges();
                teamId = team.TeamId;
            }

            await Service().NotifyTeamAsync(teamId, Message("Both"));
            await Service().NotifyTeamAsync(teamId, Message("Member only"), exceptUserId: UserA);

            Assert.Equal(new[] { "Both" }, Succeeds(await Service().ListAsync(UserA, 1, 20, false)).Items.Select(i => i.Title));
            Assert.Equal(new[] { "Member only", "Both" }, Succeeds(await Service().ListAsync(UserB, 1, 20, false)).Items.Select(i => i.Title));
        }

        [Fact]
        public async Task MatchAiReviewReady_TellsTheOrganizerAndTheAssignedJudge()
        {
            int matchId;
            using (var context = _harness.CreateContext())
            {
                var competition = new CompetitionEntity
                {
                    Title = "Spring Cup", CreatedBy = UserA, CompetitionType = "INDIVIDUAL", Status = "Ongoing",
                    RegistrationStart = DateTime.UtcNow.AddDays(-3), RegistrationEnd = DateTime.UtcNow.AddDays(-2), StartDate = DateTime.UtcNow.AddDays(-1),
                };
                context.Competitions.Add(competition);
                context.SaveChanges();
                var match = new CompetitionMatch { CompetitionId = competition.CompetitionId, MatchNumber = 1, Status = "Evaluating", AssignedJudgeUserId = UserB };
                context.CompetitionMatches.Add(match);
                context.SaveChanges();
                matchId = match.CompetitionMatchId;
            }

            await Service().NotifyMatchAiReviewReadyAsync(matchId);
            await Service().NotifyMatchAiReviewReadyAsync(99999); // no such match: nothing, no error

            foreach (var user in new[] { UserA, UserB })
            {
                var item = Assert.Single(Succeeds(await Service().ListAsync(user, 1, 20, false)).Items);
                Assert.Equal(NotificationTypes.MatchAiReviewReady, item.Type);
                Assert.Contains("Spring Cup", item.Message);
                Assert.EndsWith($"/matches/{matchId}/review", item.Link);
            }
            Assert.Empty(Succeeds(await Service().ListAsync(Outsider, 1, 20, false)).Items);
        }

        [Fact]
        public async Task AFailingPush_KeepsTheNotification_AndNeverThrows()
        {
            _pusher.Fail = true;

            await Service().NotifyAsync(UserA, Message());

            Assert.Equal(1, Succeeds(await Service().GetUnreadCountAsync(UserA)).UnreadCount);
        }

        [Fact]
        public async Task WithAScopeFactory_ItSavesOnItsOwnContext_NeverTheCallersPendingChanges()
        {
            var services = new ServiceCollection();
            services.AddScoped(_ => _harness.CreateContext());
            using var provider = services.BuildServiceProvider();
            using var callers = _harness.CreateContext();
            callers.Users.Single(u => u.UserId == UserA).FullName = "Not saved";

            await Service(callers, provider.GetRequiredService<IServiceScopeFactory>()).NotifyAsync(UserA, Message());

            using var check = _harness.CreateContext();
            Assert.Equal("Learner A", check.Users.Single(u => u.UserId == UserA).FullName);
            Assert.Equal(1, check.Notifications.Count(n => n.UserId == UserA));
        }

        [Fact]
        public async Task ReviewingARegistration_TellsTheLearner_WithTheReason()
        {
            int competitionId;
            long approveId, rejectId;
            using (var context = _harness.CreateContext())
            {
                var competition = new CompetitionEntity
                {
                    Title = "Autumn Cup", CreatedBy = Outsider, CompetitionType = "INDIVIDUAL", Status = "OpenRegistration",
                    RegistrationStart = DateTime.UtcNow.AddDays(-1), RegistrationEnd = DateTime.UtcNow.AddDays(1), StartDate = DateTime.UtcNow.AddDays(2),
                };
                context.Competitions.Add(competition);
                context.SaveChanges();
                var a = new CompetitionRegistration { CompetitionId = competition.CompetitionId, UserId = UserA, Status = "Pending" };
                var b = new CompetitionRegistration { CompetitionId = competition.CompetitionId, UserId = UserB, Status = "Pending" };
                context.CompetitionRegistrations.AddRange(a, b);
                context.SaveChanges();
                (competitionId, approveId, rejectId) = (competition.CompetitionId, a.RegistrationId, b.RegistrationId);
            }

            using (var context = _harness.CreateContext())
            {
                var registrations = new CompetitionRegistrationService(
                    new CompetitionRegistrationRepository(context), new CompetitionRepository(context), Service());
                Succeeds(await registrations.ApproveAsync(competitionId, approveId, Outsider));
                Succeeds(await registrations.RejectAsync(competitionId, rejectId, Outsider, new RejectRegistrationRequest { Reason = "Hết chỗ" }));
            }

            var approved = Assert.Single(Succeeds(await Service().ListAsync(UserA, 1, 20, false)).Items);
            Assert.Equal((NotificationTypes.RegistrationApproved, $"/debater/competitions/{competitionId}?tab=registration"), (approved.Type, approved.Link));
            var rejected = Assert.Single(Succeeds(await Service().ListAsync(UserB, 1, 20, false)).Items);
            Assert.Equal(NotificationTypes.RegistrationRejected, rejected.Type);
            Assert.Contains("Lý do: Hết chỗ", rejected.Message);
        }

        [Fact]
        public async Task SchedulingAMatch_TellsBothPlayersOnce_SavingTheSameTimeAgainDoesNot()
        {
            int competitionId, matchId;
            using (var context = _harness.CreateContext())
            {
                var competition = new CompetitionEntity
                {
                    Title = "Winter Cup", CreatedBy = Outsider, CompetitionType = "INDIVIDUAL", Status = "Ongoing",
                    RegistrationStart = DateTime.UtcNow.AddDays(-3), RegistrationEnd = DateTime.UtcNow.AddDays(-2), StartDate = DateTime.UtcNow.AddDays(-1),
                };
                context.Competitions.Add(competition);
                context.SaveChanges();
                var round = new CompetitionRound { CompetitionId = competition.CompetitionId, RoundNumber = 1, RoundName = "Round 1", Status = "Ongoing" };
                context.CompetitionRounds.Add(round);
                context.SaveChanges();
                var match = new CompetitionMatch { CompetitionId = competition.CompetitionId, CompetitionRoundId = round.CompetitionRoundId, MatchNumber = 1, Status = "Ready" };
                match.Participants.Add(new MatchParticipant { UserId = UserA, Side = "PRO" });
                match.Participants.Add(new MatchParticipant { UserId = UserB, Side = "CON" });
                context.CompetitionMatches.Add(match);
                context.SaveChanges();
                (competitionId, matchId) = (competition.CompetitionId, match.CompetitionMatchId);
            }
            var when = DateTime.UtcNow.AddDays(1);

            for (int i = 0; i < 2; i++)
            {
                using var context = _harness.CreateContext();
                Succeeds(await new CompetitionOrganizerService(context, notifications: Service()).ScheduleMatchAsync(competitionId, matchId, Outsider, when));
            }

            foreach (var user in new[] { UserA, UserB })
            {
                var item = Assert.Single(Succeeds(await Service().ListAsync(user, 1, 20, false)).Items);
                Assert.Equal(NotificationTypes.MatchScheduled, item.Type);
                Assert.Contains("Winter Cup", item.Message);
            }
        }

        [Fact]
        public async Task SendingATeamInvitation_ThroughDI_StoresAndPushesItToTheInvitee()
        {
            int competitionId, teamId;
            using (var context = _harness.CreateContext())
            {
                var competition = new CompetitionEntity
                {
                    Title = "Team Cup", CreatedBy = Outsider, CompetitionType = "TEAM", Status = "OpenRegistration",
                    RegistrationStart = DateTime.UtcNow.AddDays(-1), RegistrationEnd = DateTime.UtcNow.AddDays(1), StartDate = DateTime.UtcNow.AddDays(2),
                };
                context.Competitions.Add(competition);
                context.SaveChanges();
                var team = new CompetitionTeam { CompetitionId = competition.CompetitionId, TeamName = "Owls", CaptainUserId = UserA, Status = "Forming" };
                context.CompetitionTeams.Add(team);
                context.SaveChanges();
                (competitionId, teamId) = (competition.CompetitionId, team.TeamId);
            }

            // Wired like Program.cs: the services get INotificationService from DI through their optional parameter
            var services = new ServiceCollection();
            services.AddScoped(_ => _harness.CreateContext());
            services.AddScoped<SystemService.DAL.Repositories.Competition.Interfaces.ICompetitionTeamRequestRepository, CompetitionTeamRequestRepository>();
            services.AddScoped<SystemService.DAL.Repositories.Competition.Interfaces.ICompetitionTeamRepository, CompetitionTeamRepository>();
            services.AddScoped<SystemService.DAL.Repositories.Competition.Interfaces.ICompetitionRepository, CompetitionRepository>();
            services.AddScoped<SystemService.DAL.Repositories.Identity.Interfaces.IUserRepository, SystemService.DAL.Repositories.Identity.Implementations.UserRepository>();
            services.AddSingleton<INotificationRealtimePusher>(_pusher);
            services.AddScoped<INotificationService, NotificationService>();
            services.AddScoped<SystemService.BLL.Services.Competition.Interfaces.ICompetitionTeamRequestService, CompetitionTeamRequestService>();
            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();

            var sent = await scope.ServiceProvider.GetRequiredService<SystemService.BLL.Services.Competition.Interfaces.ICompetitionTeamRequestService>()
                .SendInvitationAsync(competitionId, teamId, UserA, new SystemService.BLL.DTOs.Competition.Team.SendTeamInvitationRequest { UserId = UserB });
            Assert.True(sent.Success, sent.Message);

            var item = Assert.Single(Succeeds(await Service().ListAsync(UserB, 1, 20, false)).Items);
            Assert.Equal(NotificationTypes.TeamInvitationReceived, item.Type);
            Assert.Contains("Owls", item.Message);
            Assert.Equal($"/debater/competitions/{competitionId}?tab=teams", item.Link);
            Assert.Equal(UserB, Assert.Single(_pusher.Pushed).UserId);
        }

        [Fact]
        public async Task A1v1Challenge_NotifiesTheChallenged_AndTheRefusalNotifiesTheChallenger()
        {
            var services = new ServiceCollection();
            services.AddScoped(_ => _harness.CreateContext());
            services.AddScoped<SystemService.DAL.Repositories.Debate.Interfaces.IDebateChallengeRepository, SystemService.DAL.Repositories.Debate.Implementations.DebateChallengeRepository>();
            services.AddScoped<SystemService.DAL.Repositories.Debate.Interfaces.IDebateRepository, SystemService.DAL.Repositories.Debate.Implementations.DebateRepository>();
            services.AddScoped<SystemService.DAL.Repositories.Identity.Interfaces.IUserRepository, SystemService.DAL.Repositories.Identity.Implementations.UserRepository>();
            services.AddSingleton<INotificationRealtimePusher>(_pusher);
            services.AddScoped<INotificationService, NotificationService>();
            services.AddScoped<SystemService.BLL.Services.Debate.Interfaces.IDebateChallengeService, SystemService.BLL.Services.Debate.Implementations.DebateChallengeService>();
            using var provider = services.BuildServiceProvider();
            using var scope = provider.CreateScope();
            var challenges = scope.ServiceProvider.GetRequiredService<SystemService.BLL.Services.Debate.Interfaces.IDebateChallengeService>();

            var challenge = Succeeds(await challenges.CreateChallengeAsync(UserA, new SystemService.BLL.DTOs.Debate.CreateChallengeRequest
            {
                ChallengedUserId = UserB, Topic = "Students should not have homework", Category = "education",
                ChallengerPreferredSide = SystemService.DAL.Entities.Debate.Enums.DebateSide.PRO
            }));

            var received = Assert.Single(Succeeds(await Service().ListAsync(UserB, 1, 20, false)).Items);
            Assert.Equal(NotificationTypes.ChallengeReceived, received.Type);
            Assert.Contains("Students should not have homework", received.Message);
            Assert.Equal(UserB, Assert.Single(_pusher.Pushed).UserId);

            Succeeds(await challenges.RejectChallengeAsync(UserB, challenge.ChallengeId));
            var declined = Assert.Single(Succeeds(await Service().ListAsync(UserA, 1, 20, false)).Items);
            Assert.Equal(NotificationTypes.ChallengeDeclined, declined.Type);
        }

        private sealed class RecordingPusher : INotificationRealtimePusher
        {
            public List<(int UserId, NotificationDto Notification)> Pushed { get; } = new();
            public bool Fail { get; set; }

            public Task PushCreatedAsync(int userId, NotificationDto notification, CancellationToken ct = default)
            {
                if (Fail) throw new InvalidOperationException("hub down");
                lock (Pushed) Pushed.Add((userId, notification));
                return Task.CompletedTask;
            }
        }
    }
}
