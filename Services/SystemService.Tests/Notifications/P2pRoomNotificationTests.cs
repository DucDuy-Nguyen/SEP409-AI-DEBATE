using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.DTOs.Notifications;
using SystemService.BLL.Services.Debate.Implementations;
using SystemService.BLL.Services.Notifications;
using SystemService.BLL.Services.Notifications.Implementations;
using SystemService.BLL.Services.Notifications.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Repositories.Debate.Implementations;
using SystemService.DAL.Repositories.Identity.Implementations;
using Xunit;

namespace SystemService.Tests.Notifications
{
    public class P2pRoomNotificationTests
    {
        private sealed class SpyPusher : INotificationRealtimePusher
        {
            public List<(int UserId, NotificationDto Notification)> Pushed { get; } = new();

            public Task PushCreatedAsync(int userId, NotificationDto notification, CancellationToken cancellationToken = default)
            {
                Pushed.Add((userId, notification));
                return Task.CompletedTask;
            }
        }

        private static SystemDbContext CreateDb()
        {
            var opts = new DbContextOptionsBuilder<SystemDbContext>()
                .UseInMemoryDatabase($"P2pNotif_{Guid.NewGuid():N}")
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            return new SystemDbContext(opts);
        }

        private static async Task SeedAsync(SystemDbContext db)
        {
            db.Users.AddRange(
                new User { UserId = 1, UserCode = "aaaa1", FullName = "Người A", Email = "a@test.com", PasswordHash = "x", IsActive = true },
                new User { UserId = 2, UserCode = "bbbb2", FullName = "Người B", Email = "b@test.com", PasswordHash = "x", IsActive = true },
                new User { UserId = 3, UserCode = "cccc3", FullName = "Người C", Email = "c@test.com", PasswordHash = "x", IsActive = true },
                new User { UserId = 4, UserCode = "dddd4", FullName = "Người D", Email = "d@test.com", PasswordHash = "x", IsActive = true },
                new User { UserId = 5, UserCode = "eeee5", FullName = "Người ngoài E", Email = "e@test.com", PasswordHash = "x", IsActive = true }
            );
            db.DebateFormats.AddRange(
                new DebateFormat { FormatId = 2, FormatName = "1 vs 1", RoundDurationSeconds = 180 },
                new DebateFormat { FormatId = 3, FormatName = "2 vs 2", RoundDurationSeconds = 180 }
            );
            db.Topics.Add(new Topic { TopicId = 10, Title = "Chủ đề P2P", Category = "Technology", Difficulty = "Medium", IsActive = true, CreatedBy = 1 });
            await db.SaveChangesAsync();
        }

        [Fact]
        public async Task JoinP2p1v1_NotifiesHostAndRoomReady_NeverNotifiesUnrelatedOrFailedJoin()
        {
            await using var db = CreateDb();
            await SeedAsync(db);

            var pusher = new SpyPusher();
            var notifSvc = new NotificationService(db, scopeFactory: null, pusher: pusher);
            var debateSvc = new DebateService(new DebateRepository(db), new UserRepository(db), notifications: notifSvc);

            var created = await debateSvc.CreateP2pSessionAsync(1, new CreateP2pSessionRequest
            {
                TopicId = 10,
                Title = "Phòng 1v1",
                Topic = "Chủ đề P2P",
                UserSide = DebateSide.PRO,
                IsPublic = true,
            });
            Assert.True(created.Success);
            var sessionId = created.Data!.SessionId;

            // B joins 1v1 -> A receives P2P_ROOM_JOINED, A & B receive P2P_ROOM_READY; E receives nothing
            var joined = await debateSvc.JoinP2pSessionAsync(2, sessionId, new JoinSessionRequest());
            Assert.True(joined.Success);

            Assert.Contains(pusher.Pushed, p => p.UserId == 1 && p.Notification.Type == NotificationTypes.P2pRoomJoined);
            Assert.DoesNotContain(pusher.Pushed, p => p.UserId == 2 && p.Notification.Type == NotificationTypes.P2pRoomJoined);
            Assert.Contains(pusher.Pushed, p => p.UserId == 1 && p.Notification.Type == NotificationTypes.P2pRoomReady);
            Assert.Contains(pusher.Pushed, p => p.UserId == 2 && p.Notification.Type == NotificationTypes.P2pRoomReady);
            Assert.DoesNotContain(pusher.Pushed, p => p.UserId == 5);

            // C tries to join full room -> fails and creates ZERO notifications
            int countBefore = pusher.Pushed.Count;
            var fullJoin = await debateSvc.JoinP2pSessionAsync(3, sessionId, new JoinSessionRequest());
            Assert.False(fullJoin.Success);
            Assert.Equal(countBefore, pusher.Pushed.Count);

            // A cancels room -> B receives P2P_ROOM_CANCELLED, A does not
            var left = await debateSvc.LeaveSessionAsync(1, sessionId);
            Assert.True(left.Success);
            Assert.Contains(pusher.Pushed, p => p.UserId == 2 && p.Notification.Type == NotificationTypes.P2pRoomCancelled);
            Assert.DoesNotContain(pusher.Pushed, p => p.UserId == 1 && p.Notification.Type == NotificationTypes.P2pRoomCancelled);
        }

        [Fact]
        public async Task Join2v2_NotifiesExistingMembersIncrementally_AndSendsReadyAtFourPlayers()
        {
            await using var db = CreateDb();
            await SeedAsync(db);

            var pusher = new SpyPusher();
            var notifSvc = new NotificationService(db, scopeFactory: null, pusher: pusher);
            var debateSvc = new DebateService(new DebateRepository(db), new UserRepository(db), notifications: notifSvc);

            var created = await debateSvc.Create2v2SessionAsync(1, new Create2v2SessionRequest
            {
                TopicId = 10,
                Title = "[2v2] Chủ đề P2P",
                Topic = "Chủ đề P2P",
                UserSide = DebateSide.PRO,
                IsPublic = true,
            });
            Assert.True(created.Success);
            var sessionId = created.Data!.SessionId;

            // B joins (2/4): only A gets P2P_ROOM_JOINED, no READY yet
            Assert.True((await debateSvc.Join2v2SessionAsync(2, sessionId, new Join2v2SessionRequest { PreferredSide = DebateSide.PRO })).Success);
            Assert.Single(pusher.Pushed, p => p.UserId == 1 && p.Notification.Type == NotificationTypes.P2pRoomJoined);
            Assert.DoesNotContain(pusher.Pushed, p => p.Notification.Type == NotificationTypes.P2pRoomReady);

            // C joins (3/4): A & B get P2P_ROOM_JOINED, still no READY
            pusher.Pushed.Clear();
            Assert.True((await debateSvc.Join2v2SessionAsync(3, sessionId, new Join2v2SessionRequest { PreferredSide = DebateSide.CON })).Success);
            Assert.Equal(new[] { 1, 2 }, pusher.Pushed.Where(p => p.Notification.Type == NotificationTypes.P2pRoomJoined).Select(p => p.UserId).OrderBy(x => x).ToArray());
            Assert.DoesNotContain(pusher.Pushed, p => p.Notification.Type == NotificationTypes.P2pRoomReady);

            // D joins (4/4): A, B, C get P2P_ROOM_JOINED AND all 4 get P2P_ROOM_READY
            pusher.Pushed.Clear();
            Assert.True((await debateSvc.Join2v2SessionAsync(4, sessionId, new Join2v2SessionRequest { PreferredSide = DebateSide.CON })).Success);
            Assert.Equal(new[] { 1, 2, 3 }, pusher.Pushed.Where(p => p.Notification.Type == NotificationTypes.P2pRoomJoined).Select(p => p.UserId).OrderBy(x => x).ToArray());
            Assert.Equal(new[] { 1, 2, 3, 4 }, pusher.Pushed.Where(p => p.Notification.Type == NotificationTypes.P2pRoomReady).Select(p => p.UserId).OrderBy(x => x).ToArray());
            Assert.DoesNotContain(pusher.Pushed, p => p.UserId == 5);
        }

        [Fact]
        public async Task Leave1v1_WaitingAndInProgress_NotifiesRemainingPlayerOnce_AndAllowsRejoin()
        {
            await using var db = CreateDb();
            await SeedAsync(db);

            var pusher = new SpyPusher();
            var notifSvc = new NotificationService(db, scopeFactory: null, pusher: pusher);
            var debateSvc = new DebateService(new DebateRepository(db), new UserRepository(db), notifications: notifSvc);

            var created = await debateSvc.CreateP2pSessionAsync(1, new CreateP2pSessionRequest
            {
                TopicId = 10,
                Title = "[1v1] Chủ đề P2P",
                Topic = "Chủ đề P2P",
                UserSide = DebateSide.PRO,
                IsPublic = true,
            });
            var sessionId = created.Data!.SessionId;
            Assert.True((await debateSvc.JoinP2pSessionAsync(2, sessionId, new JoinSessionRequest())).Success);

            // B leaves while Waiting -> A gets P2P_PLAYER_LEFT, B gets nothing; retry sends 0 duplicates
            pusher.Pushed.Clear();
            Assert.True((await debateSvc.LeaveSessionAsync(2, sessionId)).Success);
            Assert.Single(pusher.Pushed, p => p.UserId == 1 && p.Notification.Type == NotificationTypes.P2pPlayerLeft);
            Assert.DoesNotContain(pusher.Pushed, p => p.UserId == 2);

            int countAfterFirstLeave = pusher.Pushed.Count;
            Assert.False((await debateSvc.LeaveSessionAsync(2, sessionId)).Success);
            Assert.Equal(countAfterFirstLeave, pusher.Pushed.Count);

            // B rejoins and A starts the debate -> B leaves while InProgress -> A gets P2P_PLAYER_FORFEITED
            Assert.True((await debateSvc.JoinP2pSessionAsync(2, sessionId, new JoinSessionRequest())).Success);
            Assert.True((await debateSvc.StartDebateSessionAsync(1, sessionId)).Success);
            pusher.Pushed.Clear();
            Assert.True((await debateSvc.LeaveSessionAsync(2, sessionId)).Success);
            Assert.Single(pusher.Pushed, p => p.UserId == 1 && p.Notification.Type == NotificationTypes.P2pPlayerForfeited);
            Assert.DoesNotContain(pusher.Pushed, p => p.UserId == 2);
        }

        [Fact]
        public async Task Leave2v2_NotifiesTeammatesAndOpponentsSeparately_AndHostCancelPreservesParticipants()
        {
            await using var db = CreateDb();
            await SeedAsync(db);

            var pusher = new SpyPusher();
            var notifSvc = new NotificationService(db, scopeFactory: null, pusher: pusher);
            var debateSvc = new DebateService(new DebateRepository(db), new UserRepository(db), notifications: notifSvc);

            var created = await debateSvc.Create2v2SessionAsync(1, new Create2v2SessionRequest
            {
                TopicId = 10,
                Title = "[2v2] Chủ đề P2P",
                Topic = "Chủ đề P2P",
                UserSide = DebateSide.PRO,
                IsPublic = true,
            });
            var sessionId = created.Data!.SessionId;
            Assert.True((await debateSvc.Join2v2SessionAsync(2, sessionId, new Join2v2SessionRequest { PreferredSide = DebateSide.PRO })).Success);
            Assert.True((await debateSvc.Join2v2SessionAsync(3, sessionId, new Join2v2SessionRequest { PreferredSide = DebateSide.CON })).Success);
            Assert.True((await debateSvc.Join2v2SessionAsync(4, sessionId, new Join2v2SessionRequest { PreferredSide = DebateSide.CON })).Success);

            // Player 2 (PRO) leaves Waiting 2v2 -> Player 1 (PRO teammate) gets P2P_TEAMMATE_LEFT; Players 3 & 4 (CON) get P2P_OPPONENT_LEFT; Player 2 gets nothing
            pusher.Pushed.Clear();
            Assert.True((await debateSvc.LeaveSessionAsync(2, sessionId)).Success);
            Assert.Single(pusher.Pushed, p => p.UserId == 1 && p.Notification.Type == NotificationTypes.P2pTeammateLeft);
            Assert.Equal(new[] { 3, 4 }, pusher.Pushed.Where(p => p.Notification.Type == NotificationTypes.P2pOpponentLeft).Select(p => p.UserId).OrderBy(x => x).ToArray());
            Assert.DoesNotContain(pusher.Pushed, p => p.UserId == 2);

            // Host (Player 1) leaves -> cancels room -> remaining members 3 & 4 get P2P_ROOM_CANCELLED; participants remain in DB for history
            pusher.Pushed.Clear();
            Assert.True((await debateSvc.LeaveSessionAsync(1, sessionId)).Success);
            Assert.Equal(new[] { 3, 4 }, pusher.Pushed.Where(p => p.Notification.Type == NotificationTypes.P2pRoomCancelled).Select(p => p.UserId).OrderBy(x => x).ToArray());
            Assert.DoesNotContain(pusher.Pushed, p => p.UserId == 1);

            // Retry host leave on already Cancelled session sends 0 duplicate notifications
            int countAfterHostLeave = pusher.Pushed.Count;
            Assert.True((await debateSvc.LeaveSessionAsync(1, sessionId)).Success);
            Assert.Equal(countAfterHostLeave, pusher.Pushed.Count);

            // Remaining participants (1, 3, 4) are preserved on the Cancelled session for match history
            var stored = await db.DebateSessions.FindAsync(sessionId);
            Assert.NotNull(stored);
            Assert.Equal(SystemService.DAL.Entities.Debate.Enums.SessionStatus.Cancelled, stored!.Status);
            var historyParticipantIds = db.DebateParticipants.Where(p => p.DebateSessionId == sessionId).Select(p => p.UserId).ToList();
            Assert.Contains(1, historyParticipantIds);
            Assert.Contains(3, historyParticipantIds);
            Assert.Contains(4, historyParticipantIds);
        }
    }
}
