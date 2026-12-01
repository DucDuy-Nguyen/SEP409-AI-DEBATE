using System;

namespace SystemService.BLL.DTOs.Competition.Management
{
    public class CompetitionResponse
    {
        public int CompetitionId { get; set; }
        public string Title { get; set; } = null!;
        public string? Description { get; set; }
        public int CreatedBy { get; set; }
        public string CompetitionType { get; set; } = null!;
        public int? FormatId { get; set; }
        public int? MaxParticipants { get; set; }
        public DateTime RegistrationStart { get; set; }
        public DateTime RegistrationEnd { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public string Status { get; set; } = null!;
        public bool IsPublic { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? UpdatedAt { get; set; }
        /// <summary>No-show rule: minutes after a match's scheduled time before an absent side forfeits.</summary>
        public int ForfeitAfterMinutes { get; set; }
        /// <summary>Spectators may watch the match rooms.</summary>
        public bool AllowSpectators { get; set; }
        /// <summary>Actual start (null until the organiser starts it). StartDate is the planned start.</summary>
        public DateTime? StartedAt { get; set; }
        /// <summary>Actual end (null until the final is confirmed). EndDate is the planned end.</summary>
        public DateTime? CompletedAt { get; set; }
        public string? Scale { get; set; }
        public long CreditsCharged { get; set; }
        public long? RemainingCredits { get; set; }
    }
}
