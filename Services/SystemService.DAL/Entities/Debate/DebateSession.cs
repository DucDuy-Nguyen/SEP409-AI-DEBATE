using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using SystemService.DAL.Entities.Debate.Enums;
using SystemService.DAL.Entities.Identity;

namespace SystemService.DAL.Entities.Debate
{
    public class DebateSession
    {
        public int DebateSessionId { get; set; }
        public string? RoomCode { get; set; }
        public int TopicId { get; set; }
        public int FormatId { get; set; }
        public int CreatedBy { get; set; }
        public SessionStatus Status { get; set; } = SessionStatus.Waiting;
        // Chosen for this session; null falls back to the topic's difficulty.
        public string? Difficulty { get; set; }
        // AI practice only: score weight preset the learner picked (ScoringPresets). Null means balanced.
        public string? ScoringPreset { get; set; }
        // Controls whether AI practice rounds use RAG retrieval (150 credits) or pure LLM evaluation (110 credits).
        public bool? EnableRag { get; set; } = true;
        [NotMapped]
        public int TurnTimeLimitSeconds { get; set; } = 180;
        /// <summary>Length of one round (each speaker turn gets half of it). Null on rooms made before the column: the format's.</summary>
        public int? RoundDurationSeconds { get; set; }
        /// <summary>Preparation before each speaker turn (between and within rounds). Null: DebatePreparation.Seconds.</summary>
        public int? TurnPrepSeconds { get; set; }
        public DateTime? StartTime { get; set; }
        public DateTime? EndTime { get; set; }
        public bool IsPaused { get; set; }
        public DateTime? PausedAtUtc { get; set; }
        public AbandonmentConditionType AbandonmentType { get; set; } = AbandonmentConditionType.None;
        public DateTime? AbandonmentDeadlineUtc { get; set; }
        public DebateSide? AbandonmentTargetSide { get; set; }
        public MatchCompletionReason CompletionReason { get; set; } = MatchCompletionReason.None;
        public DebateSide? WinnerSide { get; set; }
        public string? EndReason { get; set; }
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
        public DateTime? UpdatedAt { get; set; }

        public Topic Topic { get; set; } = null!;
        public DebateFormat Format { get; set; } = null!;
        public User CreatedByUser { get; set; } = null!;
        public ICollection<DebateParticipant> Participants { get; set; } = new List<DebateParticipant>();
        public ICollection<DebateRound> DebateRounds { get; set; } = new List<DebateRound>();
        public ICollection<AIJudgement> AIJudgements { get; set; } = new List<AIJudgement>();
    }
}
