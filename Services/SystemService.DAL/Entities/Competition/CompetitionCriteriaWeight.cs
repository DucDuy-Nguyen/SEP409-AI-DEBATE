using System;
using SystemService.DAL.Entities.Debate;

namespace SystemService.DAL.Entities.Competition
{
    /// <summary>
    /// The share (percent of the match score) of one scoring criterion in one competition, set by its organizer.
    /// No rows = the default weights of DebateScoreWeight. When present, the rows cover every active criterion and add up to 100.
    /// </summary>
    public class CompetitionCriteriaWeight
    {
        public int CompetitionId { get; set; }
        public int CriteriaId { get; set; }
        public decimal WeightPercent { get; set; }
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        public Competition Competition { get; set; } = null!;
        public DebateCriteria Criteria { get; set; } = null!;
    }
}
