using System;

namespace SystemService.DAL.Entities.Identity
{
    /// <summary>
    /// A user agreed to a version of a set of terms (PARTICIPANT or ORGANIZER). Rows are only added, never changed, so
    /// they show who agreed to what and when. A participant agrees for each competition they enter (CompetitionId set).
    /// </summary>
    public class TermsAcceptance
    {
        public long TermsAcceptanceId { get; set; }
        public int UserId { get; set; }
        public string TermsType { get; set; } = null!;
        public string Version { get; set; } = null!;
        public int? CompetitionId { get; set; }
        public DateTime AcceptedAt { get; set; } = DateTime.UtcNow;

        public User User { get; set; } = null!;
    }
}
