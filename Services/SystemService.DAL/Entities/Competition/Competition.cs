using System;
using System.Collections.Generic;
using SystemService.DAL.Entities.Identity;
using SystemService.DAL.Entities.Debate;

namespace SystemService.DAL.Entities.Competition
{
    public class Competition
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
        /// <summary>When the organiser actually started it (StartDate is only the planned time).</summary>
        public DateTime? StartedAt { get; set; }
        /// <summary>When the final was confirmed (EndDate is only the planned time).</summary>
        public DateTime? CompletedAt { get; set; }
        public string Status { get; set; } = "Draft";
        public bool IsPublic { get; set; } = true;
        /// <summary>No-show rule: a side not checked in this many minutes after ScheduledAt forfeits the match.</summary>
        public int ForfeitAfterMinutes { get; set; } = 10;
        /// <summary>Anyone who may see the competition may watch its match rooms (otherwise players and staff only).</summary>
        public bool AllowSpectators { get; set; } = true;
        /// <summary>Default preparation time of a match, from the topic reveal to round 1 (a match may override it).</summary>
        public int MatchPrepSeconds { get; set; } = 300;
        /// <summary>Default time of one speaker turn of a match (a match may override it).</summary>
        public int MatchTurnSeconds { get; set; } = 180;
        /// <summary>Default preparation before each speaker turn of a match, between and within rounds (a match may override it).</summary>
        public int MatchTurnPrepSeconds { get; set; } = 60;
        /// <summary>Cover image in the media storage (null = none); type and upload time (the URL version).</summary>
        public string? ImageKey { get; set; }
        public string? ImageContentType { get; set; }
        public DateTime? ImageUpdatedAt { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }

        /// <summary>
        /// Admin review (CompetitionApprovalStatuses). New competitions start NotSubmitted (CompetitionService.CreateAsync);
        /// the default Approved covers competitions made before the review existed.
        /// </summary>
        public string ApprovalStatus { get; set; } = CompetitionApprovalStatuses.Approved;
        public DateTime? SubmittedForReviewAt { get; set; }
        /// <summary>When the admins are expected to have decided (submission + the configured working days).</summary>
        public DateTime? ExpectedReviewBy { get; set; }
        /// <summary>What the organizer wrote to the admins when submitting.</summary>
        public string? ReviewRequestNote { get; set; }
        public DateTime? ReviewedAt { get; set; }
        public int? ReviewedBy { get; set; }
        /// <summary>The admin's note on approval, or the reason of a rejection.</summary>
        public string? ReviewNote { get; set; }

        /// <summary>
        /// Admin moderation. Hidden: left out of the public lists, otherwise unchanged. Blocked: also left out, and frozen
        /// (no status change, edit, registration, roster change or match start) until an admin unblocks it.
        /// </summary>
        public bool IsHidden { get; set; }
        public DateTime? HiddenAt { get; set; }
        public int? HiddenBy { get; set; }
        public string? HiddenReason { get; set; }
        public bool IsBlocked { get; set; }
        public DateTime? BlockedAt { get; set; }
        public int? BlockedBy { get; set; }
        public string? BlockReason { get; set; }

        public User Creator { get; set; } = null!;
        public DebateFormat? Format { get; set; }
        public ICollection<CompetitionRegistration> Registrations { get; set; } = new List<CompetitionRegistration>();
        public ICollection<CompetitionTeam> Teams { get; set; } = new List<CompetitionTeam>();
        public ICollection<CompetitionJudge> Judges { get; set; } = new List<CompetitionJudge>();
        public ICollection<CompetitionRound> Rounds { get; set; } = new List<CompetitionRound>();
        public ICollection<CompetitionMatch> Matches { get; set; } = new List<CompetitionMatch>();
        public ICollection<CompetitionDocument> Documents { get; set; } = new List<CompetitionDocument>();
    }
}
