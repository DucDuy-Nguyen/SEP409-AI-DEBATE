using System.Collections.Generic;
using System;

namespace SystemService.BLL.DTOs.Competition.Organizer
{
    /// <summary>Selects a user by UserId, else by UserCode (public id, e.g. "k7m2p"), else by email.</summary>
    public class CompetitionUserRefRequest
    {
        public int? UserId { get; set; }
        public string? UserCode { get; set; }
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
        /// <summary>Cover image (CompetitionImages.UrlOf); null when the organizer has not uploaded one.</summary>
        public string? ImageUrl { get; set; }
        public string CompetitionType { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        /// <summary>Admin review: NotSubmitted, Pending, Approved or Rejected.</summary>
        public string ApprovalStatus { get; set; } = string.Empty;
        public DateTime? ExpectedReviewBy { get; set; }
        public string MyRole { get; set; } = string.Empty;
        public int? MaxParticipants { get; set; }
        public DateTime RegistrationStart { get; set; }
        public DateTime RegistrationEnd { get; set; }
        public DateTime StartDate { get; set; }
        public DateTime? EndDate { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? CompletedAt { get; set; }
        public DateTime CreatedAt { get; set; }
        /// <summary>Registrations waiting for the owner: individual registrations, or submitted teams for a TEAM competition.</summary>
        public int PendingRegistrations { get; set; }
        /// <summary>Approved registrations (INDIVIDUAL) or active teams (TEAM).</summary>
        public int Participants { get; set; }
        public int JudgeCount { get; set; }
        /// <summary>Matches in "Evaluating" that this user may score.</summary>
        public int MatchesAwaitingReview { get; set; }
        public DateTime? ImageUpdatedAt { get; set; }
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
        /// <summary>The match room is open (Ready or Ongoing) and may be watched live.</summary>
        public bool CanWatch { get; set; }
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

    /// <summary>The organizer's view of the teams of a TEAM (2v2) competition.</summary>
    public class OrganizerTeamsDto
    {
        public int CompetitionId { get; set; }
        public string CompetitionStatus { get; set; } = string.Empty;
        /// <summary>Teams the competition can take (MaxParticipants / 2); null = no limit.</summary>
        public int? Capacity { get; set; }
        public int ApprovedCount { get; set; }
        /// <summary>Number of teams per status (Forming, Pending, Active, Rejected, Withdrawn, Removed).</summary>
        public Dictionary<string, int> Counts { get; set; } = new();
        /// <summary>The current user is the creator and submitted teams can be approved or rejected now.</summary>
        public bool CanReview { get; set; }
        /// <summary>The current user is the creator and teams can still be removed (before the bracket and the start).</summary>
        public bool CanRemove { get; set; }
        public List<OrganizerTeamDto> Teams { get; set; } = new();
    }

    public class OrganizerTeamDto
    {
        public int TeamId { get; set; }
        public string TeamName { get; set; } = string.Empty;
        /// <summary>Forming, Pending (waiting for review), Active (approved), Rejected, Withdrawn or Removed.</summary>
        public string Status { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
        public TeamPlayerDto Captain { get; set; } = new();
        /// <summary>The teammate, once they accepted the invitation.</summary>
        public TeamPlayerDto? Member { get; set; }
        /// <summary>Captain + teammate: the team can be submitted / approved.</summary>
        public bool IsComplete { get; set; }
        /// <summary>The user the captain is waiting on (pending invitation), if any.</summary>
        public TeamPlayerDto? InvitedUser { get; set; }
    }

    public class TeamPlayerDto
    {
        public int UserId { get; set; }
        public string? UserCode { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string? AvatarUrl { get; set; }
        public bool IsActive { get; set; }
    }
}
