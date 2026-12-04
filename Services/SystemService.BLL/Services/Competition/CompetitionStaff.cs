using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Competition;

namespace SystemService.BLL.Services.Competition
{
    /// <summary>
    /// Who may organise and judge a competition.
    /// The owner (creator) runs the competition and may judge every match. A judge is another organiser that the owner
    /// added to the competition's panel (CompetitionJudges). That judge may review and score the matches the owner
    /// assigned to them (CompetitionMatch.AssignedJudgeUserId).
    /// </summary>
    public static class CompetitionStaff
    {
        /// <summary>
        /// Roles that may judge. Anyone who has created a competition also counts as an organiser.
        /// Admin is not one of them: running the platform and running competitions are separate roles.
        /// </summary>
        public static readonly string[] OrganizerRoles = { "Organizer" };

        /// <summary>Registration and team statuses that mean the user takes part in the competition.</summary>
        public static readonly string[] ActiveRegistrationStatuses = { "Pending", "Approved" };
        public static readonly string[] ActiveTeamStatuses = SystemService.DAL.Entities.Competition.CompetitionTeamStatuses.Holding;

        /// <summary>No-show rule bounds (Competition.ForfeitAfterMinutes).</summary>
        public const int DefaultForfeitMinutes = 10;
        public const int MinForfeitMinutes = 1;
        public const int MaxForfeitMinutes = 120;

        /// <summary>Match timing bounds (Competition.MatchPrepSeconds / MatchTurnSeconds and the per-match override).</summary>
        public const int MinPrepSeconds = 60;
        public const int MaxPrepSeconds = 900;
        public const int MinTurnSeconds = 60;
        public const int MaxTurnSeconds = 600;
        public const int MinTurnPrepSeconds = 0;
        public const int MaxTurnPrepSeconds = 300;

        public static string? ValidateTiming(int? prepSeconds, int? turnSeconds, int? turnPrepSeconds = null)
        {
            if (turnPrepSeconds is < MinTurnPrepSeconds or > MaxTurnPrepSeconds)
                return $"TurnPrepSeconds must be between {MinTurnPrepSeconds} and {MaxTurnPrepSeconds}.";
            if (prepSeconds is < MinPrepSeconds or > MaxPrepSeconds)
                return $"PrepSeconds must be between {MinPrepSeconds} and {MaxPrepSeconds}.";
            if (turnSeconds is < MinTurnSeconds or > MaxTurnSeconds)
                return $"TurnSeconds must be between {MinTurnSeconds} and {MaxTurnSeconds}.";
            return null;
        }

        /// <summary>Players may check in from this long before the scheduled time.</summary>
        public static readonly TimeSpan CheckInOpensBefore = TimeSpan.FromMinutes(30);

        /// <summary>
        /// Totals this close (or equal) do not decide a match: the judge must score it again (OVERRIDE, or
        /// MANUAL_FINALIZE when the AI evaluation failed) until the gap is larger. Terms: participant.md, "Cách chấm điểm".
        /// </summary>
        public const decimal CloseScoreMargin = 0.5m;

        /// <summary>Match statuses whose result is final. After that a match can no longer change judge.</summary>
        public static readonly string[] ClosedMatchStatuses = { "Bye", "Completed", "Cancelled" };

        /// <summary>The owner, or the judge assigned to this match.</summary>
        public static bool CanJudgeMatch(DAL.Entities.Competition.Competition competition, CompetitionMatch match, int actorId)
            => competition.CreatedBy == actorId || match.AssignedJudgeUserId == actorId;

        public const string BlockedMessage = "Giải đấu đang bị quản trị viên tạm khóa.";

        /// <summary>An admin blocked the competition: every organiser, judge and player action on it is refused.</summary>
        public static Task<bool> IsBlockedAsync(SystemDbContext db, int competitionId, CancellationToken ct)
            => db.Competitions.AnyAsync(c => c.CompetitionId == competitionId && c.IsBlocked, ct);

        /// <summary>An active user with an organiser role, or one who has created a competition.</summary>
        public static Task<bool> IsOrganizerAsync(SystemDbContext db, int userId, CancellationToken ct)
            => db.Users.AnyAsync(u => u.UserId == userId && u.IsActive
                && (u.UserRoles.Any(ur => OrganizerRoles.Contains(ur.Role.RoleName))
                    || db.Competitions.Any(c => c.CreatedBy == u.UserId)), ct);

        /// <summary>Users who play in this match: the players, or the captain and members of both teams.</summary>
        public static async Task<List<int>> MatchUserIdsAsync(SystemDbContext db, int matchId, CancellationToken ct)
        {
            var sides = await db.MatchParticipants.Where(p => p.CompetitionMatchId == matchId)
                .Select(p => new { p.UserId, p.TeamId }).ToListAsync(ct);
            var teamIds = sides.Where(s => s.TeamId.HasValue).Select(s => s.TeamId!.Value).ToList();
            var captains = await db.CompetitionTeams.Where(t => teamIds.Contains(t.TeamId)).Select(t => t.CaptainUserId).ToListAsync(ct);
            var members = await db.CompetitionTeamMembers.Where(m => teamIds.Contains(m.TeamId)).Select(m => m.UserId).ToListAsync(ct);
            return sides.Where(s => s.UserId.HasValue).Select(s => s.UserId!.Value)
                .Concat(captains).Concat(members).Distinct().ToList();
        }

        /// <summary>Registered (pending or approved), or captain or member of a team that has not withdrawn.</summary>
        public static async Task<bool> IsCompetitorAsync(SystemDbContext db, int competitionId, int userId, CancellationToken ct)
            => await db.CompetitionRegistrations.AnyAsync(r => r.CompetitionId == competitionId && r.UserId == userId
                    && ActiveRegistrationStatuses.Contains(r.Status), ct)
               || await db.CompetitionTeams.AnyAsync(t => t.CompetitionId == competitionId && ActiveTeamStatuses.Contains(t.Status)
                    && (t.CaptainUserId == userId || t.TeamMembers.Any(m => m.UserId == userId)), ct);
    }
}
