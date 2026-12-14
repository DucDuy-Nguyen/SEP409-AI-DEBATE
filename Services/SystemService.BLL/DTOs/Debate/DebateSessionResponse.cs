using System;
using System.Collections.Generic;
using SystemService.DAL.Entities.Debate.Enums;

namespace SystemService.BLL.DTOs.Debate
{
    public class DebateSessionResponse
    {
        public int SessionId { get; set; }
        public string? RoomCode { get; set; }
        public bool IsPublic { get; set; }
        public string Title { get; set; } = null!;
        public string Topic { get; set; } = null!;
        public string Motion { get; set; } = string.Empty;
        // Chu de kho fact de FE gui `topic` cho AI Evaluator (education|environment|technology|society), null neu Category khac
        public string? EvidenceTopic { get; set; }
        // What PRO / CON have to do in this debate (DebateSideGuide), to show each debater their task
        public string ProGuide { get; set; } = string.Empty;
        public string ConGuide { get; set; } = string.Empty;
        public DebateType DebateType { get; set; }
        // Seats of the room, from its format (1v1 = 2, 2v2 = 4), not the people already in it: a 2v2 that has only
        // its creator yet is still a team debate. DebateType does not tell (2v2 reports P2pMatch).
        public int MaxParticipants { get; set; }
        public bool IsTeamDebate { get; set; }
        public string? Difficulty { get; set; }
        // AI practice score weight preset (ScoringPresets); balanced for every other session
        public string ScoringPreset { get; set; } = "balanced";
        public bool EnableRag { get; set; } = true;
        public DebateStage CurrentStage { get; set; }
        public DebateSide CurrentTurnSide { get; set; }
        public SessionStatus Status { get; set; }
        public int CreatedByUserId { get; set; }
        public DateTime CreatedAt { get; set; }
        public DateTime? StartedAt { get; set; }
        public DateTime? EndedAt { get; set; }

        // Pause / abandonment state for P2P 1v1 & 2v2 matches
        public bool IsPaused { get; set; }
        public DateTime? PausedAtUtc { get; set; }
        public string AbandonmentType { get; set; } = "None";
        public DateTime? AbandonmentDeadlineUtc { get; set; }
        public string? AbandonmentTargetSide { get; set; }
        public string CompletionReason { get; set; } = "None";
        public string? WinnerSide { get; set; }
        public string? EndReason { get; set; }
        public bool CanRejoin { get; set; }

        // Preparation minute before each round (see DebatePreparation): the current round (CurrentTurn.TurnOrder) starts
        // at PreparationEndsAt (UTC), no argument is accepted before. Compare it with ServerTime (UTC, when this response
        // was made), not with the browser clock. Past PreparationEndsAt = the current round is under way since then.
        public int PreparationSeconds { get; set; }
        public DateTime? PreparationEndsAt { get; set; }
        public bool IsPreparing { get; set; }
        // Only an AI practice may skip the preparation (POST /debate/{id}/skip-preparation).
        public bool CanSkipPreparation { get; set; }
        public int TotalRounds { get; set; }
        public DateTime ServerTime { get; set; }
        // Competition match room (GET /debate/{id} only): the ids to check in with (POST /competitions/{id}/matches/{matchId}/check-in).
        public int? CompetitionId { get; set; }
        public int? CompetitionMatchId { get; set; }
        // The topic is not revealed yet (Title, Topic, Motion and the guides are blank): it is revealed when every player is ready.
        public bool IsTopicHidden { get; set; }
        public long? CurrentUserBalance { get; set; }
        public int? LastSubmittedArgumentId { get; set; }

        public List<ParticipantDto> Participants { get; set; } = new List<ParticipantDto>();
        public TurnDto? CurrentTurn { get; set; }
    }

    public class ParticipantDto
    {
        public int ParticipantId { get; set; }
        public int? UserId { get; set; }
        /// <summary>Public id of the user (e.g. "47th5"), shown instead of the numeric id.</summary>
        public string? UserCode { get; set; }
        public string SpeakerName { get; set; } = null!;
        public bool IsAI { get; set; }
        public DebateSide Side { get; set; }
        public DateTime JoinedAt { get; set; }
        public string? AvatarUrl { get; set; }
        public string ConnectionStatus { get; set; } = "Connected";
        public string DisconnectReason { get; set; } = "None";
        public DateTime? AbsentSinceUtc { get; set; }
    }

    public class TurnDto
    {
        public int TurnId { get; set; }
        public DebateStage Stage { get; set; }
        public DebateSide Side { get; set; }
        public int TurnOrder { get; set; }

        // 0-based index into DebateTurnOrder for 1v1 sessions (send as turnIndex to /ai-arguments); null for 2v2.
        public int? TurnIndex { get; set; }
        // "Mở đầu" / "Phản biện" / "Kết luận" for TurnOrder (round number) 1 / 2 / 3.
        public string RoundLabel { get; set; } = string.Empty;
        public int TimeLimitSeconds { get; set; }
        public TurnStatus Status { get; set; }
        public DateTime? StartedAt { get; set; }
        // In 2v2: designated mandatory speaker for this turn (Round 2 = teammate of R1 speaker; Round 3 = voted/random speaker; or handed-off teammate).
        public int? ExpectedSpeakerUserId { get; set; }
        public string? ExpectedSpeakerName { get; set; }
        public bool IsMicHandedOff { get; set; }
        // In 2v2 Round 3 preparation: votes by userId -> candidateUserId for current user's side, plus whether final pick was random.
        public System.Collections.Generic.Dictionary<int, int>? Round3Votes { get; set; }
        public bool Round3SpeakerWasRandom { get; set; }
        // Finalized Round 3 speakers for both sides (voted or randomly assigned) so turn order board shows exact names for both teams.
        public int? Round3ProSpeakerUserId { get; set; }
        public string? Round3ProSpeakerName { get; set; }
        public int? Round3ConSpeakerUserId { get; set; }
        public string? Round3ConSpeakerName { get; set; }
    }
}
