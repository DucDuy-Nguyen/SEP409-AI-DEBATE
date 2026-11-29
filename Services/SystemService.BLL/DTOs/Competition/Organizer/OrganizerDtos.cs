using System;

namespace SystemService.BLL.DTOs.Competition.Organizer
{
    /// <summary>Selects a user by UserId or, if UserId is missing, by email.</summary>
    public class CompetitionUserRefRequest
    {
        public int? UserId { get; set; }
        public string? Email { get; set; }
    }

    public class AddCompetitionParticipantRequest : CompetitionUserRefRequest
    {
        /// <summary>Optional note stored on the registration (max 500).</summary>
        public string? Note { get; set; }
    }

    /// <summary>A competition the current user organises: MyRole is "Owner" (creator) or "Judge" (on the panel).</summary>
    public class ManagedCompetitionDto
    {
        public int CompetitionId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string CompetitionType { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public string MyRole { get; set; } = string.Empty;
        public int? MaxParticipants { get; set; }
        public DateTime RegistrationStart { get; set; }
        public DateTime RegistrationEnd { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? CompletedAt { get; set; }
        public DateTime CreatedAt { get; set; }
        /// <summary>Pending individual registrations (owner's to-do).</summary>
        public int PendingRegistrations { get; set; }
        /// <summary>Approved registrations (INDIVIDUAL) or active teams (TEAM).</summary>
        public int Participants { get; set; }
        public int JudgeCount { get; set; }
        /// <summary>Matches in "Evaluating" that this user may score.</summary>
        public int MatchesAwaitingReview { get; set; }
    }

    public class OrganizerMatchesQuery
    {
        public int? CompetitionId { get; set; }
        /// <summary>One match status. Empty = Scheduled, Ready, Ongoing and Evaluating (unfinished matches).</summary>
        public string? Status { get; set; }
    }

    /// <summary>A match the current user may judge, for the organiser's review queue.</summary>
    public class OrganizerMatchDto
    {
        public int MatchId { get; set; }
        public int CompetitionId { get; set; }
        public string CompetitionTitle { get; set; } = string.Empty;
        public int RoundNumber { get; set; }
        public string RoundName { get; set; } = string.Empty;
        public int BracketPosition { get; set; }
        public string Status { get; set; } = string.Empty;
        public string EvaluationStatus { get; set; } = string.Empty;
        public int? DebateSessionId { get; set; }
        public string? ProName { get; set; }
        public string? ConName { get; set; }
        public int? AssignedJudgeUserId { get; set; }
        public string? AssignedJudgeName { get; set; }
        /// <summary>"Owner" or "Judge" for this match.</summary>
        public string MyRole { get; set; } = string.Empty;
        /// <summary>True when the match is in "Evaluating" and this user may finalize it now.</summary>
        public bool CanFinalize { get; set; }
        public DateTime? CompletedAt { get; set; }
        /// <summary>How a Completed match was decided: ACCEPT, OVERRIDE, MANUAL_FINALIZE or FORFEIT.</summary>
        public string? DecisionType { get; set; }
        /// <summary>"PRO" / "CON" once Completed (the graded-matches history).</summary>
        public string? WinnerSide { get; set; }
        /// <summary>Official totals once Completed (null for a forfeit).</summary>
        public decimal? ProScore { get; set; }
        public decimal? ConScore { get; set; }
        /// <summary>Planned time of the match (null = not scheduled yet).</summary>
        public DateTime? ScheduledAt { get; set; }
        /// <summary>
        /// The debate is prepared and waiting and both sides checked in: this user (owner or panel judge) can start it
        /// with POST api/debate/{DebateSessionId}/start and then judges the match.
        /// </summary>
        public bool CanStart { get; set; }
        /// <summary>Who is here (Ready matches only).</summary>
        public SystemService.BLL.DTOs.Competition.Tournament.MatchCheckInResponse? CheckIn { get; set; }
        /// <summary>POST matches/{id}/forfeit is allowed (Ready or Ongoing).</summary>
        public bool CanForfeit { get; set; }
        public string? DebateSessionStatus { get; set; }
    }

    /// <summary>A user the owner can add as a judge or participant.</summary>
    public class CompetitionCandidateDto
    {
        public int UserId { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string? AvatarUrl { get; set; }
    }
}
