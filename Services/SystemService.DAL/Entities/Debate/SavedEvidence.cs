using System;
using SystemService.DAL.Entities.Identity;

namespace SystemService.DAL.Entities.Debate
{
    /// <summary>
    /// A piece of evidence a learner saved from the evidence bank. The fact lives in the AI Evaluator's fact base
    /// (Postgres); a copy is kept here so the saved list still shows it if the fact is later edited or removed there.
    /// </summary>
    public class SavedEvidence
    {
        public int SavedEvidenceId { get; set; }
        public int UserId { get; set; }
        /// <summary>fact_card.id in the AI Evaluator fact base.</summary>
        public Guid FactId { get; set; }
        public string Topic { get; set; } = null!;
        public string Content { get; set; } = null!;
        public string? Citation { get; set; }
        public string? Publisher { get; set; }
        public string? Url { get; set; }
        public DateOnly? PublishedDate { get; set; }
        public DateTime SavedAt { get; set; } = DateTime.UtcNow;

        public User User { get; set; } = null!;
    }
}
