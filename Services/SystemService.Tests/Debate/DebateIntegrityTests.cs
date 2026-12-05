using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.Services.Debate.Implementations;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Entities.Identity;
using Xunit;
using CompetitionEntity = SystemService.DAL.Entities.Competition.Competition;

namespace SystemService.Tests.Debate
{
    public class DebateIntegrityTests
    {
        private sealed class SpyIntegrityNotifier : IDebateIntegrityRealtimeNotifier
        {
            public List<(List<int> Targets, DebateIntegrityEventResponse Event)> Sent { get; } = new();

            public Task NotifyJudgesAsync(
                IEnumerable<int> targetUserIds,
                DebateIntegrityEventResponse integrityEvent,
                CancellationToken cancellationToken = default)
            {
                Sent.Add((targetUserIds.ToList(), integrityEvent));
                return Task.CompletedTask;
            }
        }

        private static SystemDbContext CreateDb()
        {
            var opts = new DbContextOptionsBuilder<SystemDbContext>()
                .UseInMemoryDatabase($"DebateIntegrityTests_{Guid.NewGuid():N}")
                .Options;
            return new SystemDbContext(opts);
        }

        private static async Task<(DebateSession Session, DebateParticipant Participant)> SeedCompetitionSessionAsync(
            SystemDbContext db,
            int debaterUserId = 10,
            int organizerUserId = 20,
            int judgeUserId = 30)
        {
            db.Users.AddRange(
                new User { UserId = debaterUserId, FullName = "Thi Sinh A", Email = "a@test.com", PasswordHash = "x", IsActive = true },
                new User { UserId = organizerUserId, FullName = "To Chuc B", Email = "b@test.com", PasswordHash = "x", IsActive = true },
                new User { UserId = judgeUserId, FullName = "Giam Khao C", Email = "c@test.com", PasswordHash = "x", IsActive = true }
            );
            var comp = new CompetitionEntity
            {
                CompetitionId = 100,
                Title = "Giai Tranh Bien 2026",
                CompetitionType = "1v1",
                CreatedBy = organizerUserId,
                Status = "Ongoing",
                CreatedAt = DateTime.UtcNow,
            };
            db.Competitions.Add(comp);
            db.CompetitionJudges.Add(new CompetitionJudge
            {
                CompetitionId = 100,
                UserId = judgeUserId,
                AssignedAt = DateTime.UtcNow,
            });
            var session = new DebateSession
            {
                DebateSessionId = 500,
                TopicId = 1,
                FormatId = 1,
                Status = SessionStatus.InProgress,
                StartTime = DateTime.UtcNow.AddMinutes(-5),
                CreatedBy = debaterUserId,
                CreatedAt = DateTime.UtcNow.AddMinutes(-5),
            };
            db.DebateSessions.Add(session);
            var participant = new DebateParticipant
            {
                ParticipantId = 1,
                DebateSessionId = 500,
                UserId = debaterUserId,
                Side = DebateSide.PRO,
                ParticipantType = ParticipantType.USER,
            };
            db.DebateParticipants.Add(participant);
            db.CompetitionMatches.Add(new CompetitionMatch
            {
                CompetitionMatchId = 700,
                CompetitionId = 100,
                CompetitionRoundId = 1,
                DebateSessionId = 500,
                Status = "Ongoing",
            });
            await db.SaveChangesAsync();
            return (session, participant);
        }

        [Fact]
        public async Task RecordEvent_IsIdempotentByClientKey_UpdatesDurationAndNotifiesOnlyAssignedJudgeAndOrganizerOnce()
        {
            await using var db = CreateDb();
            await SeedCompetitionSessionAsync(db);
            var spy = new SpyIntegrityNotifier();
            var svc = new DebateIntegrityService(db, spy);

            var start = DateTime.UtcNow.AddSeconds(-12);
            var first = await svc.RecordEventAsync(500, 10, new RecordIntegrityEventRequest
            {
                ClientEventKey = "evt-r1-1",
                RoundId = 1,
                EventType = "MULTIPLE_FACES",
                DetectedFaceCount = 2,
                StartedAt = start,
                DurationSeconds = 10,
            });

            Assert.True(first.Success);
            Assert.Equal("PENDING", first.Data!.ReviewStatus);
            Assert.Single(spy.Sent);
            Assert.Contains(20, spy.Sent[0].Targets); // Organizer
            Assert.Contains(30, spy.Sent[0].Targets); // Assigned Judge
            Assert.DoesNotContain(10, spy.Sent[0].Targets); // Never sent to debater

            // Retry / update end time with same ClientEventKey -> updates same row, NO duplicate row, NO duplicate SignalR!
            var second = await svc.RecordEventAsync(500, 10, new RecordIntegrityEventRequest
            {
                ClientEventKey = "evt-r1-1",
                RoundId = 1,
                EventType = "MULTIPLE_FACES",
                DetectedFaceCount = 3,
                StartedAt = start,
                EndedAt = start.AddSeconds(15),
                DurationSeconds = 15,
            });

            Assert.True(second.Success);
            Assert.Equal(first.Data.EventId, second.Data!.EventId);
            Assert.Equal(3, second.Data.DetectedFaceCount);
            Assert.Equal(15, second.Data.DurationSeconds);
            Assert.NotNull(second.Data.EndedAt);
            Assert.Single(db.DebateIntegrityEvents);
            Assert.Single(spy.Sent);
        }

        [Fact]
        public async Task ReviewEvent_AllowsAssignedJudgeAndRejectsDebater()
        {
            await using var db = CreateDb();
            await SeedCompetitionSessionAsync(db);
            var svc = new DebateIntegrityService(db);

            var rec = await svc.RecordEventAsync(500, 10, new RecordIntegrityEventRequest
            {
                ClientEventKey = "evt-r2-1",
                RoundId = 2,
                EventType = "MULTIPLE_FACES",
                DetectedFaceCount = 2,
                StartedAt = DateTime.UtcNow.AddSeconds(-12),
                DurationSeconds = 12,
            });

            // Debater cannot review own event
            var forbidden = await svc.ReviewEventAsync(500, rec.Data!.EventId, 10, false, new ReviewIntegrityEventRequest
            {
                ReviewStatus = "DISMISSED",
                ReviewNote = "Tu bo qua",
            });
            Assert.False(forbidden.Success);

            // Assigned Judge can confirm/dismiss with note
            var reviewed = await svc.ReviewEventAsync(500, rec.Data.EventId, 30, false, new ReviewIntegrityEventRequest
            {
                ReviewStatus = "DISMISSED",
                ReviewNote = "Nguoi nha di ngang qua phia sau",
            });
            Assert.True(reviewed.Success);
            Assert.Equal("DISMISSED", reviewed.Data!.ReviewStatus);
            Assert.Equal(30, reviewed.Data.ReviewedBy);
            Assert.Equal("Nguoi nha di ngang qua phia sau", reviewed.Data.ReviewNote);
        }

        [Fact]
        public async Task GetSummary_WithNoEvents_ReturnsNullRatioInsteadOfFake100Percent()
        {
            await using var db = CreateDb();
            await SeedCompetitionSessionAsync(db);
            var svc = new DebateIntegrityService(db);

            var summary = await svc.GetSessionSummaryAsync(500, 10, false);
            Assert.True(summary.Success);
            Assert.Null(summary.Data!.SingleFaceRatio);
            Assert.Empty(summary.Data.Events);
        }
    }
}
