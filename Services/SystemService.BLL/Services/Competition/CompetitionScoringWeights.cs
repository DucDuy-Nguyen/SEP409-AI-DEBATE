using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using SystemService.DAL.Context;
using SystemService.DAL.Entities.Debate;

namespace SystemService.BLL.Services.Competition
{
    /// <summary>
    /// The weights a competition scores its matches with: total = Σ score × Weight. An organizer sets percents
    /// (CompetitionCriteriaWeights, adding up to 100); a percent p becomes Weight = p / 100 × (active criteria),
    /// so equal shares give Weight 1 — the scale (and the 0.5 close-score margin) stays that of the defaults.
    /// </summary>
    public static class CompetitionScoringWeights
    {
        /// <summary>Statuses in which the organizer may no longer change the weights: matches are (being) scored.</summary>
        public static readonly string[] LockedStatuses = { "Ongoing", "Completed", "Cancelled" };

        public static decimal ToWeight(decimal percent, int activeCriteria) => percent / 100m * activeCriteria;

        /// <summary>
        /// The criteria (active ones, or all for showing old results), detached, with Weight replaced by this
        /// competition's own weight when its organizer set one. Detached on purpose: nothing here may be saved
        /// back into the shared DebateScoreWeight table.
        /// </summary>
        public static async Task<List<DebateCriteria>> CriteriaForAsync(SystemDbContext db, int competitionId,
            bool activeOnly, CancellationToken ct)
        {
            var criteria = await db.DebateCriteria.AsNoTracking()
                .Where(c => !activeOnly || c.IsActive)
                .OrderBy(c => c.CriteriaId)
                .ToListAsync(ct);
            var percents = await db.CompetitionCriteriaWeights.AsNoTracking()
                .Where(w => w.CompetitionId == competitionId)
                .ToDictionaryAsync(w => w.CriteriaId, w => w.WeightPercent, ct);
            if (percents.Count == 0) return criteria;

            // Percents were checked against the criteria active when saved. If an admin deactivates one later, its
            // scores leave the totals (as with the defaults) and the remaining shares add up to less than 100: that
            // criterion no longer counts, which can change a winner or the 0.5 margin. Deactivate only between competitions.
            int active = await db.DebateCriteria.CountAsync(c => c.IsActive, ct);
            foreach (var c in criteria)
                if (percents.TryGetValue(c.CriteriaId, out var percent))
                    c.Weight = ToWeight(percent, active);
            return criteria;
        }
    }
}
