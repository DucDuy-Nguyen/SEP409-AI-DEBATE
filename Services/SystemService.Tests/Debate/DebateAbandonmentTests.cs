using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SystemService.BLL.Common.Debate;
using SystemService.BLL.DTOs.Debate;
using SystemService.BLL.Services.Competition.Interfaces;
using SystemService.BLL.Services.Debate.Implementations;
using SystemService.BLL.Services.Debate.Interfaces;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Repositories.Debate.Implementations;
using SystemService.DAL.Repositories.Identity.Implementations;
using Xunit;
using static SystemService.Tests.Debate.DebateTestHarness;

namespace SystemService.Tests.Debate
{
    public class DebateAbandonmentTests : IDisposable
    {
        private readonly DebateTestHarness _harness = new();

        public void Dispose() => _harness.Dispose();

        // ── Pure Evaluator Tests (1v1 & 2v2, Priority & Deadlines) ──

        [Fact]
        public void Evaluator_1v1_VoluntaryLeave_60s_UnexpectedDisconnect_180s()
        {
            var now = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);
            var participants = new List<DebateParticipant>
            {
                new() { UserId = 1, ParticipantType = ParticipantType.USER, Side = DebateSide.PRO, ConnectionStatus = PlayerConnectionStatus.LeftMatch, DisconnectReason = PlayerDisconnectReason.VoluntaryLeave, AbsentSinceUtc = now },
                new() { UserId = 2, ParticipantType = ParticipantType.USER, Side = DebateSide.CON, ConnectionStatus = PlayerConnectionStatus.Connected }
            };

            var r1 = DebateAbandonmentEvaluator.Evaluate(participants, AbandonmentConditionType.None, null, null, now);
            Assert.Equal(AbandonmentConditionType.OnePlayerAbsent, r1.ConditionType);
            Assert.Equal(DebateSide.PRO, r1.TargetForfeitSide);
            Assert.Equal(now.AddSeconds(60), r1.DeadlineUtc);

            participants[0].ConnectionStatus = PlayerConnectionStatus.Disconnected;
            participants[0].DisconnectReason = PlayerDisconnectReason.UnexpectedDisconnect;
            var r2 = DebateAbandonmentEvaluator.Evaluate(participants, AbandonmentConditionType.None, null, null, now);
            Assert.Equal(AbandonmentConditionType.OnePlayerAbsent, r2.ConditionType);
            Assert.Equal(now.AddSeconds(180), r2.DeadlineUtc);
        }

        [Fact]
        public void Evaluator_1v1_BothAbsent_30sVoluntary_150sWithUnexpected()
        {
            var now = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);
            var participants = new List<DebateParticipant>
            {
                new() { UserId = 1, ParticipantType = ParticipantType.USER, Side = DebateSide.PRO, ConnectionStatus = PlayerConnectionStatus.LeftMatch, DisconnectReason = PlayerDisconnectReason.VoluntaryLeave, AbsentSinceUtc = now },
                new() { UserId = 2, ParticipantType = ParticipantType.USER, Side = DebateSide.CON, ConnectionStatus = PlayerConnectionStatus.LeftMatch, DisconnectReason = PlayerDisconnectReason.VoluntaryLeave, AbsentSinceUtc = now.AddSeconds(5) }
            };

            var rVol = DebateAbandonmentEvaluator.Evaluate(participants, AbandonmentConditionType.None, null, null, now.AddSeconds(5));
            Assert.Equal(AbandonmentConditionType.BothSidesAbsent, rVol.ConditionType);
            Assert.Null(rVol.TargetForfeitSide);
            Assert.Equal(now.AddSeconds(35), rVol.DeadlineUtc);

            participants[1].ConnectionStatus = PlayerConnectionStatus.Disconnected;
            participants[1].DisconnectReason = PlayerDisconnectReason.UnexpectedDisconnect;
            var rMix = DebateAbandonmentEvaluator.Evaluate(participants, AbandonmentConditionType.None, null, null, now.AddSeconds(5));
            Assert.Equal(AbandonmentConditionType.BothSidesAbsent, rMix.ConditionType);
            Assert.Equal(now.AddSeconds(155), rMix.DeadlineUtc);
        }

        [Fact]
        public void Evaluator_2v2_WholeTeamAbsent_15sVoluntary_135sWithUnexpected()
        {
            var now = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);
            var participants = new List<DebateParticipant>
            {
                new() { UserId = 1, ParticipantType = ParticipantType.USER, Side = DebateSide.PRO, ConnectionStatus = PlayerConnectionStatus.LeftMatch, DisconnectReason = PlayerDisconnectReason.VoluntaryLeave, AbsentSinceUtc = now },
                new() { UserId = 2, ParticipantType = ParticipantType.USER, Side = DebateSide.PRO, ConnectionStatus = PlayerConnectionStatus.LeftMatch, DisconnectReason = PlayerDisconnectReason.VoluntaryLeave, AbsentSinceUtc = now.AddSeconds(4) },
                new() { UserId = 3, ParticipantType = ParticipantType.USER, Side = DebateSide.CON, ConnectionStatus = PlayerConnectionStatus.Connected },
                new() { UserId = 4, ParticipantType = ParticipantType.USER, Side = DebateSide.CON, ConnectionStatus = PlayerConnectionStatus.Connected }
            };

            var rVol = DebateAbandonmentEvaluator.Evaluate(participants, AbandonmentConditionType.None, null, null, now.AddSeconds(4));
            Assert.Equal(AbandonmentConditionType.WholeTeamAbsent, rVol.ConditionType);
            Assert.Equal(DebateSide.PRO, rVol.TargetForfeitSide);
            Assert.Equal(now.AddSeconds(19), rVol.DeadlineUtc);

            participants[1].ConnectionStatus = PlayerConnectionStatus.Disconnected;
            participants[1].DisconnectReason = PlayerDisconnectReason.UnexpectedDisconnect;
            var rUnexp = DebateAbandonmentEvaluator.Evaluate(participants, AbandonmentConditionType.None, null, null, now.AddSeconds(4));
            Assert.Equal(AbandonmentConditionType.WholeTeamAbsent, rUnexp.ConditionType);
            Assert.Equal(now.AddSeconds(139), rUnexp.DeadlineUtc);
        }

        [Fact]
        public void Evaluator_PriorityOrder_BothSidesBeatsWholeTeamBeatsOnePlayer()
        {
            var t0 = new DateTime(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);
            var participants = new List<DebateParticipant>
            {
                new() { UserId = 1, ParticipantType = ParticipantType.USER, Side = DebateSide.PRO, ConnectionStatus = PlayerConnectionStatus.LeftMatch, DisconnectReason = PlayerDisconnectReason.VoluntaryLeave, AbsentSinceUtc = t0 },
                new() { UserId = 2, ParticipantType = ParticipantType.USER, Side = DebateSide.PRO, ConnectionStatus = PlayerConnectionStatus.LeftMatch, DisconnectReason = PlayerDisconnectReason.VoluntaryLeave, AbsentSinceUtc = t0.AddSeconds(2) },
                new() { UserId = 3, ParticipantType = ParticipantType.USER, Side = DebateSide.CON, ConnectionStatus = PlayerConnectionStatus.LeftMatch, DisconnectReason = PlayerDisconnectReason.VoluntaryLeave, AbsentSinceUtc = t0.AddSeconds(3) },
                new() { UserId = 4, ParticipantType = ParticipantType.USER, Side = DebateSide.CON, ConnectionStatus = PlayerConnectionStatus.Connected }
            };

            // Both PRO (2 absent) and CON (1 absent) -> Priority 1: BothSidesAbsent!
            var result = DebateAbandonmentEvaluator.Evaluate(participants, AbandonmentConditionType.None, null, null, t0.AddSeconds(3));
            Assert.Equal(AbandonmentConditionType.BothSidesAbsent, result.ConditionType);
            Assert.Null(result.TargetForfeitSide);

            // CON player 3 reconnects -> drops to Priority 2: WholeTeamAbsent (PRO)
            participants[2].ConnectionStatus = PlayerConnectionStatus.Connected;
            participants[2].DisconnectReason = PlayerDisconnectReason.None;
            participants[2].AbsentSinceUtc = null;
            var afterConReconnect = DebateAbandonmentEvaluator.Evaluate(participants, result.ConditionType, result.DeadlineUtc, result.TargetForfeitSide, t0.AddSeconds(5));
            Assert.Equal(AbandonmentConditionType.WholeTeamAbsent, afterConReconnect.ConditionType);
            Assert.Equal(DebateSide.PRO, afterConReconnect.TargetForfeitSide);

            // PRO player 2 reconnects -> drops to Priority 3: OnePlayerAbsent (PRO player 1, anchored to t0 so clock does NOT reset!)
            participants[1].ConnectionStatus = PlayerConnectionStatus.Connected;
            participants[1].DisconnectReason = PlayerDisconnectReason.None;
            participants[1].AbsentSinceUtc = null;
            var afterPro2Reconnect = DebateAbandonmentEvaluator.Evaluate(participants, afterConReconnect.ConditionType, afterConReconnect.DeadlineUtc, afterConReconnect.TargetForfeitSide, t0.AddSeconds(10));
            Assert.Equal(AbandonmentConditionType.OnePlayerAbsent, afterPro2Reconnect.ConditionType);
            Assert.Equal(t0.AddSeconds(60), afterPro2Reconnect.DeadlineUtc);
        }

        // ── Service Integration Tests (Host Transfer, Pause/Resume, Rejoin, Forfeit/Cancel, Idempotency) ──

        [Fact]
        public async Task HostLeavingWaitingRoom_TransfersHostToEarliestConnectedMember_DoesNotCancel()
        {
            var presence = new FakePresence(new[] { UserB });
            var notifier = new RecordingNotifier();
            var svc = CreateService(presence, notifier);

            var created = ApiResponseAssert.Succeeds(await svc.CreateP2pSessionAsync(UserA, new CreateP2pSessionRequest
            {
                Category = "education",
                Title = "Host Transfer Test",
                Topic = "Topic",
                UserSide = DebateSide.PRO,
                IsAI = false
            }));
            ApiResponseAssert.Succeeds(await svc.JoinP2pSessionAsync(UserB, created.SessionId, new JoinSessionRequest { PreferredSide = DebateSide.CON }));

            var left = ApiResponseAssert.Succeeds(await svc.LeaveSessionAsync(UserA, created.SessionId));

            var stored = _harness.LoadSession(created.SessionId);
            Assert.Equal(SessionStatus.Waiting, stored.Status);
            Assert.Equal(UserB, stored.CreatedBy);
            Assert.Single(left.Participants);
            Assert.Equal(UserB, left.Participants.Single().UserId);
            Assert.Equal(1, notifier.HostChangedCount);
            Assert.Equal(UserB, left.CreatedByUserId);
        }

        [Fact]
        public async Task HostLeavingInProgress1v1_PausesAndForfeitsHostAfter60s_NoImmediateCancel()
        {
            var notifier = new RecordingNotifier();
            var svc = CreateService(new FakePresence(Array.Empty<int>()), notifier);
            int sessionId = await _harness.StartP2pSessionAsync(DebateSide.PRO);

            var res = ApiResponseAssert.Succeeds(await svc.LeaveSessionAsync(UserA, sessionId));
            Assert.Equal(SessionStatus.InProgress, res.Status);
            Assert.True(res.IsPaused);
            Assert.Equal("OnePlayerAbsent", res.AbandonmentType);
            Assert.NotNull(res.AbandonmentDeadlineUtc);
            Assert.Equal(1, notifier.PlayerLeftCount);
            Assert.Equal(1, notifier.MatchPausedCount);

            // Submitting argument while paused is blocked
            ApiResponseAssert.FailsWith(await svc.SubmitArgumentAsync(UserB, sessionId, new SubmitArgumentRequest { Content = "Try speaking" }), DebateErrorCodes.SessionPaused);

            // Before deadline: does not finalize
            var deadline = _harness.LoadSession(sessionId).AbandonmentDeadlineUtc!.Value;
            Assert.False(await svc.ProcessExpiredAbandonmentAsync(sessionId, deadline.AddSeconds(-1)));

            // At deadline: cancels match (no winner/loser); idempotent on second call
            Assert.True(await svc.ProcessExpiredAbandonmentAsync(sessionId, deadline.AddSeconds(1)));
            Assert.False(await svc.ProcessExpiredAbandonmentAsync(sessionId, deadline.AddSeconds(5)));

            var finalSession = _harness.LoadSession(sessionId);
            Assert.Equal(SessionStatus.Cancelled, finalSession.Status);
            Assert.Equal(MatchCompletionReason.CancelledDueToAbandonment, finalSession.CompletionReason);
            Assert.Null(finalSession.WinnerSide);
            Assert.Equal(1, notifier.MatchCancelledCount);

            // Rejoin after cancellation is rejected
            ApiResponseAssert.FailsWith(await svc.RejoinSessionAsync(UserA, sessionId), DebateErrorCodes.SessionCancelled);
        }

        [Fact]
        public async Task RejoinBeforeDeadline_RestoresPlayer_ResumesTimerWithoutReset_NoDuplicateParticipant()
        {
            var notifier = new RecordingNotifier();
            var svc = CreateService(new FakePresence(Array.Empty<int>()), notifier);
            int sessionId = await _harness.StartP2pSessionAsync(DebateSide.PRO);

            var initialRoundStart = _harness.LoadSession(sessionId).DebateRounds.First(r => r.RoundNumber == 1).StartTime!.Value;

            // UserA unexpectedly disconnects
            var tDisconnect = DateTime.UtcNow.AddSeconds(-20);
            await svc.HandlePlayerDisconnectedAsync(sessionId, UserA, tDisconnect);
            Assert.Equal(1, notifier.PlayerDisconnectedCount);
            Assert.True(_harness.LoadSession(sessionId).IsPaused);

            // UserA rejoins before 180s deadline
            var rejoined = ApiResponseAssert.Succeeds(await svc.RejoinSessionAsync(UserA, sessionId));
            Assert.False(rejoined.IsPaused);
            Assert.Equal("None", rejoined.AbandonmentType);
            Assert.Null(rejoined.AbandonmentDeadlineUtc);
            Assert.Equal(2, rejoined.Participants.Count); // no duplicate participant
            Assert.Equal(1, notifier.PlayerReconnectedCount);
            Assert.Equal(1, notifier.MatchResumedCount);

            // Round StartTime shifted forward by pause duration (~20s), preserving remaining time
            var resumedRoundStart = _harness.LoadSession(sessionId).DebateRounds.First(r => r.RoundNumber == 1).StartTime!.Value;
            Assert.True(resumedRoundStart > initialRoundStart.AddSeconds(10));

            // Race condition check: worker running after reconnect does NOT forfeit
            Assert.False(await svc.ProcessExpiredAbandonmentAsync(sessionId, DateTime.UtcNow.AddMinutes(10)));
            Assert.Equal(SessionStatus.InProgress, _harness.LoadSession(sessionId).Status);
        }

        [Fact]
        public async Task BothPlayersLeave1v1_CancelsMatchWithNoWinner()
        {
            var notifier = new RecordingNotifier();
            var svc = CreateService(new FakePresence(Array.Empty<int>()), notifier);
            int sessionId = await _harness.StartP2pSessionAsync(DebateSide.PRO);

            ApiResponseAssert.Succeeds(await svc.LeaveSessionAsync(UserA, sessionId));
            ApiResponseAssert.Succeeds(await svc.LeaveSessionAsync(UserB, sessionId));

            var mid = _harness.LoadSession(sessionId);
            Assert.Equal(AbandonmentConditionType.BothSidesAbsent, mid.AbandonmentType);
            Assert.NotNull(mid.AbandonmentDeadlineUtc);

            Assert.True(await svc.ProcessExpiredAbandonmentAsync(sessionId, mid.AbandonmentDeadlineUtc!.Value.AddSeconds(1)));

            var ended = _harness.LoadSession(sessionId);
            Assert.Equal(SessionStatus.Cancelled, ended.Status);
            Assert.Equal(MatchCompletionReason.CancelledDueToAbandonment, ended.CompletionReason);
            Assert.Null(ended.WinnerSide);
            Assert.Equal(1, notifier.MatchCancelledCount);

            // Rejoin after cancellation is rejected
            ApiResponseAssert.FailsWith(await svc.RejoinSessionAsync(UserA, sessionId), DebateErrorCodes.SessionCancelled);
        }

        private DebateService CreateService(IDebateRoomPresence presence, IDebateRealtimeNotifier notifier)
        {
            var db = _harness.CreateContext();
            return new DebateService(
                new DebateRepository(db),
                new UserRepository(db),
                realtimeNotifier: notifier,
                roomPresence: presence);
        }

        private sealed class FakePresence : IDebateRoomPresence
        {
            private readonly IReadOnlyCollection<int> _ids;
            public FakePresence(IReadOnlyCollection<int> ids) => _ids = ids;
            public IReadOnlyCollection<int> OnlineUserIds(int debateSessionId) => _ids;
        }

        private sealed class RecordingNotifier : IDebateRealtimeNotifier
        {
            public int HostChangedCount { get; private set; }
            public int PlayerLeftCount { get; private set; }
            public int PlayerDisconnectedCount { get; private set; }
            public int PlayerReconnectedCount { get; private set; }
            public int MatchPausedCount { get; private set; }
            public int MatchResumedCount { get; private set; }
            public int MatchForfeitedCount { get; private set; }
            public int MatchCancelledCount { get; private set; }

            public Task NotifyUserJoinedAsync(int sessionId, int userId, string fullName, string side, CancellationToken ct = default) => Task.CompletedTask;
            public Task NotifyUserLeftAsync(int sessionId, int userId, string fullName, CancellationToken ct = default) => Task.CompletedTask;
            public Task NotifyParticipantKickedAsync(int sessionId, int targetUserId, string targetFullName, int hostUserId, string hostFullName, string reason, CancellationToken ct = default) => Task.CompletedTask;
            public Task NotifyArgumentSubmittedAsync(int sessionId, object argumentData, object? turnData, CancellationToken ct = default) => Task.CompletedTask;
            public Task NotifySessionStartedAsync(int sessionId, object sessionData, CancellationToken ct = default) => Task.CompletedTask;
            public Task NotifySessionStatusChangedAsync(int sessionId, string status, string? reason = null, CancellationToken ct = default) => Task.CompletedTask;
            public Task NotifyRoundStartedAsync(int sessionId, object roundData, CancellationToken ct = default) => Task.CompletedTask;
            public Task NotifyPublicRoomsChangedAsync(int sessionId, string action, CancellationToken ct = default) => Task.CompletedTask;
            public void ScheduleTeamCallEnd(int sessionId, int roundNumber, DateTime endsAtUtc) { }

            public Task NotifyRoomHostChangedAsync(int sessionId, object payload, CancellationToken ct = default) { HostChangedCount++; return Task.CompletedTask; }
            public Task NotifyPlayerLeftMatchAsync(int sessionId, object payload, CancellationToken ct = default) { PlayerLeftCount++; return Task.CompletedTask; }
            public Task NotifyPlayerDisconnectedAsync(int sessionId, object payload, CancellationToken ct = default) { PlayerDisconnectedCount++; return Task.CompletedTask; }
            public Task NotifyPlayerReconnectedAsync(int sessionId, object payload, CancellationToken ct = default) { PlayerReconnectedCount++; return Task.CompletedTask; }
            public Task NotifyMatchPausedAsync(int sessionId, object payload, CancellationToken ct = default) { MatchPausedCount++; return Task.CompletedTask; }
            public Task NotifyMatchResumedAsync(int sessionId, object payload, CancellationToken ct = default) { MatchResumedCount++; return Task.CompletedTask; }
            public Task NotifyMatchForfeitedAsync(int sessionId, object payload, CancellationToken ct = default) { MatchForfeitedCount++; return Task.CompletedTask; }
            public Task NotifyMatchCancelledAsync(int sessionId, object payload, CancellationToken ct = default) { MatchCancelledCount++; return Task.CompletedTask; }
        }
    }
}
