using System;
using SystemService.DAL.Entities.Debate.Enums;

namespace SystemService.BLL.DTOs.Debate
{
    public class ChallengeUserSummaryDto
    {
        public int UserId { get; set; }
        /// <summary>Public id of the user (e.g. "47th5"), shown instead of the numeric id.</summary>
        public string? UserCode { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
    }

    public class ChallengeResponse
    {
        public int ChallengeId { get; set; }
        public ChallengeUserSummaryDto Challenger { get; set; } = null!;
        public ChallengeUserSummaryDto Challenged { get; set; } = null!;
        public int TopicId { get; set; }
        public string Topic { get; set; } = string.Empty;
        public DebateSide ChallengerPreferredSide { get; set; }
        public int TurnTimeLimitSeconds { get; set; }
        public ChallengeStatus Status { get; set; }
        public int? DebateSessionId { get; set; }
        /// <summary>Live status of the linked DebateSession (Waiting, InProgress, Completed, Cancelled), or null if no session exists.</summary>
        public SessionStatus? SessionStatus { get; set; }
        /// <summary>Authoritative display lifecycle status derived from ChallengeStatus + DebateSession.Status.</summary>
        public string EffectiveStatus { get; set; } = "Pending";
        /// <summary>True only when a linked DebateSession exists and is still Waiting or InProgress.</summary>
        public bool CanEnterRoom { get; set; }
        /// <summary>True when the challenge or its linked session was Cancelled or Expired so users can send a fresh rematch.</summary>
        public bool CanRematch { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? RespondedAt { get; set; }
        public DateTime? ExpiresAt { get; set; }
    }
}
