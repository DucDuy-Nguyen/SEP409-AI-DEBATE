using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.Services.Debate.Implementations;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Repositories.Debate.Implementations;
using SystemService.DAL.Repositories.Identity.Implementations;
using Xunit;

namespace SystemService.Tests.Debate
{
    public class DebateChallengeSyncTests
    {
        private sealed class SpyRealtimeNotifier : IDebateRealtimeNotifier
        {
            public List<(List<int> Users, string Action, ChallengeResponse Challenge)> ChallengeUpdates { get; } = new();
            public List<(int SessionId, string Status)> SessionStatusUpdates { get; } = new();

            public Task NotifyUserJoinedAsync(int sessionId, int userId, string fullName, string side, CancellationToken ct = default) => Task.CompletedTask;
            public Task NotifyUserLeftAsync(int sessionId, int userId, string fullName, CancellationToken ct = default) => Task.CompletedTask;
            public Task NotifyParticipantKickedAsync(int sessionId, int targetUserId, string targetFullName, int hostUserId, string hostFullName, string reason, CancellationToken ct = default) => Task.CompletedTask;
            public Task NotifyArgumentSubmittedAsync(int sessionId, object argumentData, object? turnData, CancellationToken ct = default) => Task.CompletedTask;
            public Task NotifySessionStartedAsync(int sessionId, object sessionData, CancellationToken ct = default) => Task.CompletedTask;
            public Task NotifyRoundStartedAsync(int sessionId, object roundData, CancellationToken ct = default) => Task.CompletedTask;
            public Task NotifyPublicRoomsChangedAsync(int sessionId, string action, CancellationToken ct = default) => Task.CompletedTask;
            public void ScheduleTeamCallEnd(int sessionId, int roundNumber, DateTime endsAtUtc) { }

            public Task NotifySessionStatusChangedAsync(int sessionId, string status, string? reason = null, CancellationToken ct = default)
            {
                SessionStatusUpdates.Add((sessionId, status));
                return Task.CompletedTask;
            }

            public Task NotifyChallengeUpdatedAsync(IEnumerable<int> targetUserIds, object challengePayload, string action, CancellationToken ct = default)
            {
                if (challengePayload is ChallengeResponse dto)
                {
                    ChallengeUpdates.Add((targetUserIds.ToList(), action, dto));
                }
                return Task.CompletedTask;
            }
        }

        private static SystemDbContext CreateDb()
        {
            var opts = new DbContextOptionsBuilder<SystemDbContext>()
                .UseInMemoryDatabase($"ChallengeSync_{Guid.NewGuid():N}")
                .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning))
                .Options;
            return new SystemDbContext(opts);
        }

        private static async Task SeedBaseAsync(SystemDbContext db)
        {
            db.Users.AddRange(
                new User { UserId = 1, UserCode = "aaaa1", FullName = "Debater A", Email = "a@test.com", PasswordHash = "x", IsActive = true },
                new User { UserId = 2, UserCode = "bbbb2", FullName = "Debater B", Email = "b@test.com", PasswordHash = "x", IsActive = true },
                new User { UserId = 3, UserCode = "cccc3", FullName = "Unrelated C", Email = "c@test.com", PasswordHash = "x", IsActive = true }
            );
            db.DebateFormats.Add(new DebateFormat { FormatId = 2, FormatName = "1 vs 1", RoundDurationSeconds = 180 });
            db.Topics.Add(new Topic { TopicId = 10, Title = "Cấm công nghệ deepfake", Category = "Technology", Difficulty = "Medium", IsActive = true, CreatedBy = 1 });
            await db.SaveChangesAsync();
        }

        [Fact]
        public async Task LeaveSession_SyncsLinkedChallengeToCancelled_AndNotifiesOnlyBothPlayers()
        {
            await using var db = CreateDb();
            await SeedBaseAsync(db);

            var challengeRepo = new DebateChallengeRepository(db);
            var debateRepo = new DebateRepository(db);
            var userRepo = new UserRepository(db);
            var spy = new SpyRealtimeNotifier();

            var challengeSvc = new DebateChallengeService(challengeRepo, debateRepo, userRepo, notifications: null, realtimeNotifier: spy);
            var debateSvc = new DebateService(debateRepo, userRepo, realtimeNotifier: spy, challengeRepository: challengeRepo);

            var created = await challengeSvc.CreateChallengeAsync(1, new CreateChallengeRequest
            {
                ChallengedUserCode = "BBBB2",
                TopicId = 10,
                ChallengerPreferredSide = DebateSide.PRO,
                TurnTimeLimitSeconds = 180,
            });
            Assert.True(created.Success);

            var accepted = await challengeSvc.AcceptChallengeAsync(2, created.Data!.ChallengeId);
            Assert.True(accepted.Success);
            Assert.True(accepted.Data!.CanEnterRoom);
            var sessionId = accepted.Data.DebateSessionId!.Value;

            spy.ChallengeUpdates.Clear();

            // Player 1 leaves -> abandonment countdown starts; once countdown expires -> session Cancelled -> challenge synced to Cancelled
            var left = await debateSvc.LeaveSessionAsync(1, sessionId);
            Assert.True(left.Success);
            var expired = await debateSvc.ProcessExpiredAbandonmentAsync(sessionId, DateTime.UtcNow.AddSeconds(65));
            Assert.True(expired);

            var sent = await challengeSvc.GetSentChallengesAsync(1);
            var item = Assert.Single(sent.Data!);
            Assert.Equal(ChallengeStatus.Cancelled, item.Status);
            Assert.Equal("Cancelled", item.EffectiveStatus);
            Assert.Equal(SessionStatus.Cancelled, item.SessionStatus);
            Assert.False(item.CanEnterRoom);
            Assert.True(item.CanRematch);

            // SignalR ChallengeUpdated pushed ONLY to users 1 and 2 (never user 3)
            var push = Assert.Single(spy.ChallengeUpdates);
            Assert.Equal("SessionCancelled", push.Action);
            Assert.Contains(1, push.Users);
            Assert.Contains(2, push.Users);
            Assert.DoesNotContain(3, push.Users);
            Assert.False(push.Challenge.CanEnterRoom);
        }

        [Fact]
        public async Task GetSentChallenges_LegacyAcceptedWithCancelledSession_AutoSyncsAndBlocksEnterRoom()
        {
            await using var db = CreateDb();
            await SeedBaseAsync(db);

            var session = new DebateSession
            {
                DebateSessionId = 119,
                TopicId = 10,
                FormatId = 2,
                Status = SessionStatus.Cancelled,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow.AddHours(-2),
                EndTime = DateTime.UtcNow.AddHours(-1),
            };
            db.DebateSessions.Add(session);
            db.DebateChallenges.Add(new DebateChallenge
            {
                ChallengeId = 50,
                ChallengerUserId = 1,
                ChallengedUserId = 2,
                TopicId = 10,
                PreferredSide = DebateSide.PRO,
                TurnTimeLimitSeconds = 180,
                Status = ChallengeStatus.Accepted, // legacy out-of-sync state!
                DebateSessionId = 119,
                CreatedAt = DateTime.UtcNow.AddHours(-2),
                RespondedAt = DateTime.UtcNow.AddHours(-2),
            });
            await db.SaveChangesAsync();

            var challengeRepo = new DebateChallengeRepository(db);
            var debateRepo = new DebateRepository(db);
            var userRepo = new UserRepository(db);
            var challengeSvc = new DebateChallengeService(challengeRepo, debateRepo, userRepo);

            var sent = await challengeSvc.GetSentChallengesAsync(1);
            var item = Assert.Single(sent.Data!);
            Assert.Equal(ChallengeStatus.Cancelled, item.Status);
            Assert.Equal("Cancelled", item.EffectiveStatus);
            Assert.Equal(SessionStatus.Cancelled, item.SessionStatus);
            Assert.False(item.CanEnterRoom);
            Assert.True(item.CanRematch);
        }

        [Fact]
        public async Task GetSentChallenges_StaleWaitingRoom_ExpiresChallengeAndCancelsSession()
        {
            await using var db = CreateDb();
            await SeedBaseAsync(db);

            var session = new DebateSession
            {
                DebateSessionId = 120,
                TopicId = 10,
                FormatId = 2,
                Status = SessionStatus.Waiting,
                CreatedBy = 1,
                CreatedAt = DateTime.UtcNow.AddMinutes(-45),
            };
            db.DebateSessions.Add(session);
            db.DebateChallenges.Add(new DebateChallenge
            {
                ChallengeId = 51,
                ChallengerUserId = 1,
                ChallengedUserId = 2,
                TopicId = 10,
                PreferredSide = DebateSide.PRO,
                TurnTimeLimitSeconds = 180,
                Status = ChallengeStatus.Accepted,
                DebateSessionId = 120,
                CreatedAt = DateTime.UtcNow.AddMinutes(-50),
                RespondedAt = DateTime.UtcNow.AddMinutes(-45),
            });
            await db.SaveChangesAsync();

            var config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Debate:P2pWaitingExpiryMinutes"] = "30" })
                .Build();
            var spy = new SpyRealtimeNotifier();
            var challengeSvc = new DebateChallengeService(
                new DebateChallengeRepository(db),
                new DebateRepository(db),
                new UserRepository(db),
                notifications: null,
                realtimeNotifier: spy,
                configuration: config);

            var sent = await challengeSvc.GetSentChallengesAsync(1);
            var item = Assert.Single(sent.Data!);
            Assert.Equal(ChallengeStatus.Expired, item.Status);
            Assert.Equal("Expired", item.EffectiveStatus);
            Assert.False(item.CanEnterRoom);
            Assert.True(item.CanRematch);

            var storedSession = await db.DebateSessions.FindAsync(120);
            Assert.Equal(SessionStatus.Cancelled, storedSession!.Status);
            Assert.Contains(spy.ChallengeUpdates, u => u.Action == "Expired");
        }

        [Fact]
        public void BuildChallengeResponse_CompletedSession_ReturnsCompletedAndDisablesEnterRoom()
        {
            var challenge = new DebateChallenge
            {
                ChallengeId = 52,
                ChallengerUserId = 1,
                ChallengedUserId = 2,
                TopicId = 10,
                Status = ChallengeStatus.Accepted,
                DebateSessionId = 121,
                DebateSession = new DebateSession { DebateSessionId = 121, Status = SessionStatus.Completed },
            };

            var dto = DebateChallengeService.BuildChallengeResponse(challenge);
            Assert.Equal("Completed", dto.EffectiveStatus);
            Assert.Equal(SessionStatus.Completed, dto.SessionStatus);
            Assert.False(dto.CanEnterRoom);
            Assert.False(dto.CanRematch);
        }
    }
}
