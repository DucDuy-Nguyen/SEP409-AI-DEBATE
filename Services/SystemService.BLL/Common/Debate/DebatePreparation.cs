using System;
using System.Linq;
using SystemService.DAL.Entities.Debate;
using SystemService.DAL.Entities.Debate.Enums;

namespace SystemService.BLL.Common.Debate
{
    /// <summary>
    /// Every speaker gets a preparation minute before each of their turns (after hearing the previous speaker): before
    /// Round 1, between rounds and between the turns of a round. The AI speaks at once (no minute for its turns).
    /// DebateRound.StartTime is the start of the current turn of the round: set 60 s ahead whenever the turn passes to
    /// a person, and no argument is accepted before it. No column of its own: the preparation end is that StartTime.
    /// An AI practice may skip it (POST /debate/{id}/skip-preparation).
    /// </summary>
    public static class DebatePreparation
    {
        public const int Seconds = 60;

        public static readonly string[] RoundLabels = { "Mở đầu", "Phản biện", "Kết luận" };

        /// <summary>The start of a round that becomes the current one at <paramref name="now"/>: after its preparation.</summary>
        public static DateTime RoundStart(DateTime now) => now.AddSeconds(Seconds);

        /// <summary>Preparation before each speaker turn of this debate: a competition match sets its own (TurnPrepSeconds).</summary>
        public static int TurnSecondsOf(DebateSession session) => session.TurnPrepSeconds is >= 0 ? session.TurnPrepSeconds.Value : Seconds;

        /// <summary>The start of the next speaker turn of <paramref name="session"/> passed to a person at <paramref name="now"/>.</summary>
        public static DateTime RoundStart(DebateSession session, DateTime now) => now.AddSeconds(TurnSecondsOf(session));

        /// <summary>
        /// Length of the current preparation: the turn preparation, except before round 1 of a competition match, where
        /// it runs from the topic reveal (session StartTime) to round 1 (the match's preparation time).
        /// </summary>
        public static int CurrentSeconds(DebateSession session)
        {
            var turn = TurnSecondsOf(session);
            var first = session.DebateRounds.FirstOrDefault(r => r.RoundNumber == 1);
            // No argument yet in the whole debate (the rounds are loaded with their arguments, as before)
            if (session.StartTime.HasValue && first?.StartTime != null && session.DebateRounds.Sum(r => r.Arguments.Count) == 0)
            {
                var seconds = Math.Max(0, (int)Math.Round((first.StartTime.Value - session.StartTime.Value).TotalSeconds));
                // A competition match (its own turn preparation) shows its reveal preparation, even shorter than a turn's;
                // other rooms keep at least the usual minute (an AI practice that skipped it)
                if (session.TurnPrepSeconds.HasValue || seconds > turn) return seconds;
            }
            return turn;
        }

        /// <summary>The round under way or in its preparation: started (StartTime set) and not ended.</summary>
        public static DebateRound? CurrentRound(DebateSession session) =>
            session.DebateRounds
                .Where(r => r.StartTime.HasValue && !r.EndTime.HasValue)
                .OrderBy(r => r.RoundNumber)
                .FirstOrDefault();

        /// <summary>When the preparation of the current round ends (its start), or null when no round is current.</summary>
        public static DateTime? EndsAt(DebateSession session)
        {
            if (session.StartTime == null || session.Status == SessionStatus.Waiting)
            {
                return null;
            }
            return AsUtc(CurrentRound(session)?.StartTime);
        }

        /// <summary>
        /// The times are stored in UTC, but SQL Server gives them back with Kind Unspecified, which JSON writes without
        /// "Z": a browser then reads them as local time (7 h off in Vietnam). Mark them UTC before they go out.
        /// </summary>
        public static DateTime? AsUtc(DateTime? value) =>
            value.HasValue ? DateTime.SpecifyKind(value.Value, DateTimeKind.Utc) : null;

        public static bool IsPreparing(DebateSession session, DateTime now)
        {
            var endsAt = EndsAt(session);
            return session.Status == SessionStatus.InProgress && endsAt.HasValue && endsAt.Value > now;
        }

        public static string RoundLabel(int roundNumber) =>
            roundNumber >= 1 && roundNumber <= RoundLabels.Length ? RoundLabels[roundNumber - 1] : $"Vòng {roundNumber}";

        public const string InProgressMessage = "Đang trong thời gian chuẩn bị, vòng tiếp theo chưa bắt đầu.";
    }
}
