using System;
using System.Collections.Generic;
using SystemService.BLL.DTOs.Competition.Tournament;

namespace SystemService.BLL.DTOs.Competition.Organizer
{
    /// <summary>GET api/organizer/competitions/{id}/sessions: every match of the competition, as the session manager shows it.</summary>
    public class CompetitionSessionsDto
    {
        public int CompetitionId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public int ForfeitAfterMinutes { get; set; }
        /// <summary>"Owner" or "Judge".</summary>
        public string MyRole { get; set; } = string.Empty;
        public DateTime ServerTime { get; set; }
        public List<MatchSessionDto> Matches { get; set; } = new();
    }

    public class MatchSessionDto
    {
        public int MatchId { get; set; }
        public int RoundNumber { get; set; }
        public string RoundName { get; set; } = string.Empty;
        public int BracketPosition { get; set; }
        public string Status { get; set; } = string.Empty;
        public DateTime? ScheduledAt { get; set; }
        public DateTime? CheckInOpensAt { get; set; }
        /// <summary>Scheduled time + ForfeitAfterMinutes: a side not ready by then forfeits (when the other one is).</summary>
        public DateTime? CheckInDeadline { get; set; }
        public int? DebateSessionId { get; set; }
        public string? DebateSessionStatus { get; set; }
        public int? AssignedJudgeUserId { get; set; }
        public string? AssignedJudgeName { get; set; }
        /// <summary>Public id of the user (e.g. "47th5"), shown instead of the numeric id.</summary>
        public string? AssignedJudgeUserCode { get; set; }
        public string? DecisionType { get; set; }
        public SessionSideDto? Pro { get; set; }
        public SessionSideDto? Con { get; set; }
        /// <summary>Both sides pressed "ready" (checked in).</summary>
        public bool BothReady { get; set; }
        /// <summary>Both sides have the room open right now.</summary>
        public bool BothOnline { get; set; }
        /// <summary>Ready, both sides known, no debate yet: POST api/competitions/matches/{id}/prepare-debate.</summary>
        public bool CanPrepare { get; set; }
        /// <summary>Debate waiting and both ready: POST api/debate/{DebateSessionId}/start (the caller then judges it).</summary>
        public bool CanStart { get; set; }
        public bool CanForfeit { get; set; }
        /// <summary>The debate is running or done: the room can be watched.</summary>
        public bool CanWatch { get; set; }
    }

    public class SessionSideDto
    {
        public string Side { get; set; } = string.Empty;
        public string? DisplayName { get; set; }
        public int? TeamId { get; set; }
        public bool Ready { get; set; }
        public bool Online { get; set; }
        /// <summary>The match is Completed and this side won (false before that).</summary>
        public bool IsWinner { get; set; }
        /// <summary>The official total once Completed (null before, and for a forfeit).</summary>
        public decimal? FinalScore { get; set; }
        public List<SessionPlayerDto> Players { get; set; } = new();
    }

    public class SessionPlayerDto
    {
        public int UserId { get; set; }
        /// <summary>Public id of the user (e.g. "47th5"), shown instead of the numeric id.</summary>
        public string? UserCode { get; set; }
        public string FullName { get; set; } = string.Empty;
        public string? AvatarUrl { get; set; }
        /// <summary>Has the debate room open now.</summary>
        public bool Online { get; set; }
        /// <summary>Pressed "ready" (check-in).</summary>
        public bool Ready { get; set; }
        public DateTime? ReadyAt { get; set; }
    }

    /// <summary>GET api/debate/{sessionId}/competition-match: the competition match of a debate room, for the room page.</summary>
    public class SessionCompetitionMatchDto
    {
        public int CompetitionId { get; set; }
        public string CompetitionTitle { get; set; } = string.Empty;
        public int MatchId { get; set; }
        public string RoundName { get; set; } = string.Empty;
        public string Status { get; set; } = string.Empty;
        public DateTime? ScheduledAt { get; set; }
        /// <summary>The caller's side, null when the caller does not play in it.</summary>
        public string? MySide { get; set; }
        /// <summary>Organiser or panel judge (may start / forfeit / watch).</summary>
        public bool IsStaff { get; set; }
        public MatchCheckInResponse? CheckIn { get; set; }
        public bool MyReady { get; set; }
        /// <summary>The caller may press "ready" now (POST api/competitions/{id}/matches/{matchId}/check-in).</summary>
        public bool CanReady { get; set; }
    }
}
