using System;
using System.Collections.Generic;
using System.Linq;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;

namespace SystemService.BLL.Common.Debate
{
    /// <summary>
    /// Centralized timeout constants for P2P 1v1 and 2v2 Leave / Disconnect / Reconnect handling.
    /// </summary>
    public static class DebateAbandonmentPolicy
    {
        public const int UnexpectedDisconnectBonusSeconds = 120;

        // 1v1 Case 1 & 2v2 Case 1: one player on one side absent while opponent side is complete.
        public const int OnePlayerVoluntaryLeaveSeconds = 60;
        public const int OnePlayerUnexpectedDisconnectSeconds = OnePlayerVoluntaryLeaveSeconds + UnexpectedDisconnectBonusSeconds; // 180s

        // 1v1 Case 2 & 2v2 Case 2: both sides have at least one absent player (including all players absent).
        public const int BothSidesVoluntaryLeaveSeconds = 30;
        public const int BothSidesUnexpectedDisconnectSeconds = BothSidesVoluntaryLeaveSeconds + UnexpectedDisconnectBonusSeconds; // 150s

        // 2v2 Case 3: all players on one team absent while opponent team is complete.
        public const int WholeTeamVoluntaryLeaveSeconds = 15;
        public const int WholeTeamUnexpectedDisconnectSeconds = WholeTeamVoluntaryLeaveSeconds + UnexpectedDisconnectBonusSeconds; // 135s

        public static int DurationSeconds(AbandonmentConditionType type, bool hasUnexpectedDisconnect) => type switch
        {
            AbandonmentConditionType.BothSidesAbsent =>
                hasUnexpectedDisconnect ? BothSidesUnexpectedDisconnectSeconds : BothSidesVoluntaryLeaveSeconds,
            AbandonmentConditionType.WholeTeamAbsent =>
                hasUnexpectedDisconnect ? WholeTeamUnexpectedDisconnectSeconds : WholeTeamVoluntaryLeaveSeconds,
            AbandonmentConditionType.OnePlayerAbsent =>
                hasUnexpectedDisconnect ? OnePlayerUnexpectedDisconnectSeconds : OnePlayerVoluntaryLeaveSeconds,
            _ => 0
        };
    }

    public sealed record AbandonmentEvaluationResult(
        AbandonmentConditionType ConditionType,
        DateTime? DeadlineUtc,
        DebateSide? TargetForfeitSide,
        bool HasUnexpectedDisconnect,
        bool ShouldPause);

    /// <summary>
    /// Pure, deterministic abandonment evaluator shared by both Debate 1v1 and Debate 2v2.
    /// Enforces strict priority order:
    ///   1. BothSidesAbsent
    ///   2. WholeTeamAbsent (2v2)
    ///   3. OnePlayerAbsent
    /// Uses each player's persisted AbsentSinceUtc so deadlines never reset infinitely.
    /// </summary>
    public static class DebateAbandonmentEvaluator
    {
        public static bool IsAbsent(DebateParticipant participant)
            => participant.ConnectionStatus == PlayerConnectionStatus.Disconnected
            || participant.ConnectionStatus == PlayerConnectionStatus.LeftMatch;

        public static AbandonmentEvaluationResult Evaluate(
            IEnumerable<DebateParticipant> participants,
            AbandonmentConditionType previousType,
            DateTime? previousDeadlineUtc,
            DebateSide? previousTargetSide,
            DateTime nowUtc)
        {
            var humans = participants
                .Where(p => p.ParticipantType == ParticipantType.USER && p.UserId.HasValue)
                .ToList();

            var pro = humans.Where(p => p.Side == DebateSide.PRO).ToList();
            var con = humans.Where(p => p.Side == DebateSide.CON).ToList();

            var proAbsent = pro.Where(IsAbsent).ToList();
            var conAbsent = con.Where(IsAbsent).ToList();

            if (proAbsent.Count == 0 && conAbsent.Count == 0)
            {
                return new AbandonmentEvaluationResult(
                    AbandonmentConditionType.None,
                    null,
                    null,
                    false,
                    ShouldPause: false);
            }

            AbandonmentConditionType nextType;
            DebateSide? targetSide;
            bool hasUnexpected;
            DateTime conditionStartedAt;

            // Priority 1: Both sides have at least one absent player (covers 1v1 both-left & 2v2 both-sides-absent / all-4-left).
            if (proAbsent.Count > 0 && conAbsent.Count > 0)
            {
                nextType = AbandonmentConditionType.BothSidesAbsent;
                targetSide = null;
                var allAbsent = proAbsent.Concat(conAbsent).ToList();
                hasUnexpected = allAbsent.Any(p => p.DisconnectReason == PlayerDisconnectReason.UnexpectedDisconnect);

                // The moment both sides simultaneously had at least one absent player.
                var firstProAbsentAt = proAbsent.Min(p => p.AbsentSinceUtc ?? nowUtc);
                var firstConAbsentAt = conAbsent.Min(p => p.AbsentSinceUtc ?? nowUtc);
                conditionStartedAt = firstProAbsentAt >= firstConAbsentAt ? firstProAbsentAt : firstConAbsentAt;
            }
            // Priority 2: Entire team absent in 2v2 (>= 2 players on that side, all absent, opponent complete).
            else if ((pro.Count >= 2 && proAbsent.Count == pro.Count && conAbsent.Count == 0)
                  || (con.Count >= 2 && conAbsent.Count == con.Count && proAbsent.Count == 0))
            {
                nextType = AbandonmentConditionType.WholeTeamAbsent;
                var absentTeam = proAbsent.Count > 0 ? proAbsent : conAbsent;
                targetSide = proAbsent.Count > 0 ? DebateSide.PRO : DebateSide.CON;
                hasUnexpected = absentTeam.Any(p => p.DisconnectReason == PlayerDisconnectReason.UnexpectedDisconnect);

                // The moment the whole team became absent (when the last teammate left/disconnected).
                conditionStartedAt = absentTeam.Max(p => p.AbsentSinceUtc ?? nowUtc);
            }
            // Priority 3: One player absent on one side while opponent side is complete (1v1 Case 1 & 2v2 Case 1).
            else
            {
                nextType = AbandonmentConditionType.OnePlayerAbsent;
                var absentList = proAbsent.Count > 0 ? proAbsent : conAbsent;
                targetSide = proAbsent.Count > 0 ? DebateSide.PRO : DebateSide.CON;
                hasUnexpected = absentList.Any(p => p.DisconnectReason == PlayerDisconnectReason.UnexpectedDisconnect);
                conditionStartedAt = absentList.Min(p => p.AbsentSinceUtc ?? nowUtc);
            }

            int durationSec = DebateAbandonmentPolicy.DurationSeconds(nextType, hasUnexpected);
            var candidateDeadline = DateTime.SpecifyKind(conditionStartedAt.AddSeconds(durationSec), DateTimeKind.Utc);

            // Preserve earlier still-valid deadline when escalating or staying in the same condition
            // (so a stricter condition never accidentally grants more time than an already-expiring prior deadline).
            DateTime effectiveDeadline = candidateDeadline;
            if (previousDeadlineUtc.HasValue && previousType != AbandonmentConditionType.None)
            {
                var prevUtc = DateTime.SpecifyKind(previousDeadlineUtc.Value, DateTimeKind.Utc);
                bool sameCondition = previousType == nextType && previousTargetSide == targetSide;
                bool escalatingSeverity = PriorityRank(nextType) > PriorityRank(previousType);
                if ((sameCondition && !hasUnexpected) || escalatingSeverity)
                {
                    if (prevUtc < effectiveDeadline)
                    {
                        effectiveDeadline = prevUtc;
                    }
                }
            }

            return new AbandonmentEvaluationResult(
                nextType,
                effectiveDeadline,
                targetSide,
                hasUnexpected,
                ShouldPause: true);
        }

        private static int PriorityRank(AbandonmentConditionType type) => type switch
        {
            AbandonmentConditionType.BothSidesAbsent => 3,
            AbandonmentConditionType.WholeTeamAbsent => 2,
            AbandonmentConditionType.OnePlayerAbsent => 1,
            _ => 0
        };
    }
}

