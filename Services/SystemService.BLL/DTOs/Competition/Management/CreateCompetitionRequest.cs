using System;

namespace SystemService.BLL.DTOs.Competition.Management
{
    public class CreateCompetitionRequest
    {
        public string Title { get; set; } = null!;
        public string? Description { get; set; }
        public string CompetitionType { get; set; } = null!; // INDIVIDUAL or TEAM
        public int? FormatId { get; set; }
        public int? MaxParticipants { get; set; }
        public DateTime RegistrationStart { get; set; }
        public DateTime RegistrationEnd { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public bool IsPublic { get; set; } = true;
        /// <summary>No-show rule in minutes after the scheduled time (1-120, default 10).</summary>
        public int? ForfeitAfterMinutes { get; set; }
        /// <summary>Let spectators watch the match rooms (default true). Off: players, organizer and judges only.</summary>
        public bool AllowSpectators { get; set; } = true;
        public string? RequestId { get; set; }
    }
}
