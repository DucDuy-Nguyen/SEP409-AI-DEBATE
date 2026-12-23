using System;
using System.Collections.Generic;
using SystemService.DAL.Entities.Debate.Enums;

namespace SystemService.BLL.DTOs.Debate
{
    public class DebateHistoryParticipantDto
    {
        public int UserId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public string? AvatarUrl { get; set; }
        public string? UserCode { get; set; }
        /// <summary>"PRO" or "CON"</summary>
        public string TeamSide { get; set; } = "PRO";
        public bool IsCurrentUser { get; set; }
    }

    public class DebateHistoryItemDto
    {
        public int SessionId { get; set; }
        public string? RoomCode { get; set; }
        public int TopicId { get; set; }
        public string Title { get; set; } = null!;
        public string Topic { get; set; } = null!;
        public int FormatId { get; set; }
        public string? FormatName { get; set; }
        public DebateType DebateType { get; set; }
        public SessionStatus Status { get; set; }
        public DebateSide UserSide { get; set; }
        public int MaxParticipants { get; set; }
        public int ParticipantCount { get; set; }
        public bool IsTeamDebate { get; set; }
        public bool IsCompetition { get; set; }
        public int? RoundDurationSeconds { get; set; }
        public List<string> TeammateNames { get; set; } = new();
        public List<string> OpponentNames { get; set; } = new();
        public string? OpponentUserCode { get; set; }
        public List<DebateHistoryParticipantDto> Teammates { get; set; } = new();
        public List<DebateHistoryParticipantDto> Opponents { get; set; } = new();
        public List<DebateHistoryParticipantDto> ProTeam { get; set; } = new();
        public List<DebateHistoryParticipantDto> ConTeam { get; set; } = new();
        public string? WinnerSide { get; set; }
        public decimal? ProScore { get; set; }
        public decimal? ConScore { get; set; }
        public string? AiSummary { get; set; }
        public string? CancelReason { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? EndedAt { get; set; }
        public string? Difficulty { get; set; }
        /// <summary>
        /// Difficulty chosen for this AI practice session (DebateSession.Difficulty). Null for every other session type
        /// and for AI sessions created before it was stored; never filled from the topic (that is <see cref="Difficulty"/>).
        /// </summary>
        public string? SessionDifficulty { get; set; }
        public bool IsPreparing { get; set; }
        public bool HasEvaluation { get; set; }
        public int ArgumentCount { get; set; }
    }
}
