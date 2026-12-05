using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace SystemService.BLL.DTOs.Competition.Tournament;

/// <summary>
/// The bracket tree. Before the draw (no bracket yet) IsPreview is true: the tree is sized for the approved entrants,
/// round-1 slots are "Draw" (seat decided by the draw) or "Bye", match ids are 0, and Entrants lists who is in
/// (registration order, Seed null). A "Draw" seat is not tied to anyone: the draw is random, so the preview never
/// places a person. Only offered while the competition has not started (Draft, OpenRegistration, RegistrationClosed).
/// </summary>
public sealed record BracketResponse(int CompetitionId, IReadOnlyList<RoundResponse> Rounds, int? ChampionUserId, int? ChampionTeamId,
    bool IsPreview = false, string? CompetitionType = null, string? CompetitionStatus = null, int BracketSize = 0, int EntrantCount = 0,
    BracketEntrantResponse? Champion = null, IReadOnlyList<BracketEntrantResponse>? Entrants = null);
public sealed record RoundResponse(int RoundNumber, string Status, IReadOnlyList<MatchResponse> Matches, string? RoundName = null);
public sealed record MatchResponse(int MatchId, int BracketPosition, int? NextMatchId, string Status, int? ProUserId, int? ProTeamId, int? ConUserId, int? ConTeamId, int? WinnerUserId, int? WinnerTeamId, int? DebateSessionId = null, string? DebateSessionStatus = null, int? AssignedJudgeUserId = null,
    BracketSlotResponse? Pro = null, BracketSlotResponse? Con = null, DateTime? ScheduledAt = null,
    MatchCheckInResponse? CheckIn = null, string? DecisionType = null);

/// <summary>
/// Who is here for a ready match. A side is ready when all its players checked in. OpensAt / Deadline are null when
/// the match is not scheduled (check-in open, no automatic forfeit). After Deadline a side that is not ready forfeits.
/// Side = the caller's side (check-in response only). ReadyUserIds = the players who pressed Ready (check-in is
/// "Ready": the topic is revealed when every player of both sides is ready and the debate is prepared).
/// </summary>
public sealed record MatchCheckInResponse(int MatchId, string? Side, bool ProReady, bool ConReady, DateTime? OpensAt, DateTime? Deadline,
    IReadOnlyList<int>? ReadyUserIds = null, int TotalPlayers = 0);

/// <summary>PUT matches/{id}/timing: null = the competition's default (MatchPrepSeconds / MatchTurnSeconds / MatchTurnPrepSeconds).</summary>
public sealed record SetMatchTimingRequest(int? PrepSeconds, int? TurnSeconds, int? TurnPrepSeconds = null);

/// <summary>
/// Timing of a match. PrepSeconds / TurnSeconds = the match's own values (null = competition default);
/// Effective* = what applies. Locked once the topic is revealed (the debate started).
/// </summary>
public sealed record MatchTimingResponse(int MatchId, int? PrepSeconds, int? TurnSeconds, int EffectivePrepSeconds, int EffectiveTurnSeconds, bool Locked,
    int? TurnPrepSeconds = null, int EffectiveTurnPrepSeconds = 60);

/// <summary>POST matches/{id}/forfeit: the side that forfeits (PRO or CON) and why.</summary>
public sealed record ForfeitMatchRequest(string ForfeitSide, string? Reason);

/// <summary>A player (INDIVIDUAL) or a team (TEAM) shown on the bracket.</summary>
public sealed record BracketEntrantResponse(int? UserId, int? TeamId, string DisplayName, string? AvatarUrl, int? Seed,
    IReadOnlyList<MatchMemberResponse> Members);

/// <summary>
/// One side of a match. Kind: "Entrant" (Entrant is set), "Bye" (no opponent, the other side advances),
/// "TBD" (winner of the previous match, not known yet), "Draw" (preview: seat decided by the draw; Seed is the seat's
/// seed number in the standard pairing 1-vs-N, not a person).
/// </summary>
public sealed record BracketSlotResponse(string Kind, int? Seed, BracketEntrantResponse? Entrant, decimal? Score, bool IsWinner);
public sealed record MatchDetailResponse(
    int MatchId,
    int RoundId,
    int RoundNumber,
    int BracketPosition,
    int? NextMatchId,
    string Status,
    MatchTopicResponse? Topic,
    MatchDebateSessionResponse? DebateSession,
    MatchSideResponse? ProSide,
    MatchSideResponse? ConSide,
    int? WinnerUserId,
    int? WinnerTeamId,
    DateTime? ScheduledAt = null,
    bool IsTopicHidden = false,
    MatchTimingResponse? Timing = null);
public sealed record MatchTopicResponse(int TopicId, string Title);
public sealed record MatchDebateSessionResponse(int DebateSessionId, string Status);
public sealed record MatchSideResponse(string Side, int? UserId, string? DisplayName, int? TeamId, string? TeamName, IReadOnlyList<MatchMemberResponse> Members);
public sealed record MatchMemberResponse(int UserId, string DisplayName);
public sealed record AssignJudgeRequest(int? JudgeUserId);

/// <summary>PUT matches/{id}/schedule: the planned time (UTC); null clears it.</summary>
public sealed record ScheduleMatchRequest(DateTime? ScheduledAt);

/// <summary>
/// POST bracket body (optional). No Seats: random draw. Seats: the organiser's own placement, round-1 seats from top
/// to bottom (seat 2k is PRO and 2k+1 is CON of match k+1). A null seat is a BYE. Length = the bracket size (the
/// smallest power of two >= entrants); each eligible entrant exactly once; no match may have two BYEs.
/// </summary>
public sealed class GenerateBracketRequest
{
    public List<BracketSeatInput?>? Seats { get; set; }
}

/// <summary>UserId for INDIVIDUAL competitions, TeamId for TEAM competitions.</summary>
public sealed class BracketSeatInput
{
    public int? UserId { get; set; }
    public int? TeamId { get; set; }
}

// Legacy ScoreInput for backward compatibility
public sealed record ScoreInput(long MatchParticipantId, int CriteriaId, decimal Score, string? Feedback);

// Phase 3 Per-round Score Input
public sealed record RoundScoreInput(
    int? RoundId,
    long MatchParticipantId,
    int CriteriaId,
    decimal Score,
    string? Feedback = null
);

public sealed record RoundRubricReviewDto(
    int RoundId,
    int RoundNumber,
    string Stage,
    long MatchParticipantId,
    string Side,
    int CriteriaId,
    string CriterionCode,
    string CriteriaName,
    decimal AiScore,
    string? AiFeedback
);

public sealed record MatchParticipantReview(
    long MatchParticipantId,
    string Side,
    int? UserId,
    int? TeamId,
    decimal? FinalScore,
    string? DisplayName = null,
    string? TeamName = null,
    bool IsWinner = false
);

public sealed record CriterionReview(
    int CriteriaId,
    string Name,
    decimal MaxScore,
    decimal Weight,
    string? CriterionCode = null
);

public sealed record MatchReviewResponse(
    int MatchId,
    string Status,
    int? AssignedJudgeUserId,
    int? DebateSessionId,
    string? AiSuggestedWinnerSide,
    decimal? AiScorePro,
    decimal? AiScoreCon,
    IReadOnlyList<MatchParticipantReview> Participants,
    IReadOnlyList<CriterionReview> Criteria,
    string EvaluationStatus = "Pending",
    string? EvaluationError = null,
    string? AiSummary = null,
    string? AiOverallFeedback = null,
    decimal? AiConfidenceScore = null,
    IReadOnlyList<RoundRubricReviewDto>? RoundRubrics = null,
    string? DecisionType = null,
    string? DecisionReason = null,
    int? FinalizedByUserId = null,
    // Totals ACCEPT would decide with (AI rubric Σ score × weight, else the AI overall scores); null = no AI result yet.
    // AcceptTooClose: within CloseScoreMargin, ACCEPT is refused (SCORES_TOO_CLOSE) and the judge must re-score.
    decimal? AcceptScorePro = null,
    decimal? AcceptScoreCon = null,
    bool AcceptTooClose = false,
    decimal CloseScoreMargin = SystemService.BLL.Services.Competition.CompetitionStaff.CloseScoreMargin
);

public sealed class FinalizeMatchRequest
{
    public string DecisionType { get; init; } = "ACCEPT";
    public string? DecisionReason { get; init; }
    public IReadOnlyList<RoundScoreInput>? Scores { get; init; }
    public long? WinnerMatchParticipantId { get; init; }
    public IReadOnlyList<ScoreInput>? LegacyScores { get; init; }

    public FinalizeMatchRequest() { }

    [JsonConstructor]
    public FinalizeMatchRequest(
        string? decisionType = null,
        string? decisionReason = null,
        IReadOnlyList<RoundScoreInput>? scores = null,
        long? winnerMatchParticipantId = null)
    {
        DecisionType = decisionType ?? "ACCEPT";
        DecisionReason = decisionReason;
        Scores = scores;
        WinnerMatchParticipantId = winnerMatchParticipantId;
    }

    // Legacy constructor for existing integration tests
    public FinalizeMatchRequest(
        IReadOnlyList<ScoreInput> legacyScores,
        long winnerMatchParticipantId,
        string? decisionReason)
    {
        DecisionType = "OVERRIDE";
        WinnerMatchParticipantId = winnerMatchParticipantId;
        DecisionReason = decisionReason;
        LegacyScores = legacyScores;
    }
}

/// <summary>
/// GET matches/{id}/result: the official result of a decided match (Status Completed), for anyone who may view the
/// competition. ScoreSource: AI (the judge accepted the AI rubric), JUDGE (OVERRIDE / MANUAL_FINALIZE: the judge's own
/// rubric) or NONE (FORFEIT: no debate was scored). The AI analysis (strengths, weaknesses...) is shown whenever the AI
/// evaluated the debate, also when the judge overrode its scores (then it is advice, not the official score).
/// </summary>
public sealed record MatchResultResponse(
    int MatchId,
    int CompetitionId,
    int RoundNumber,
    string? RoundName,
    string Status,
    string? DecisionType,
    string? DecisionReason,
    DateTime? CompletedAt,
    string? WinnerSide,
    string ScoreSource,
    int? DebateSessionId,
    MatchTopicResponse? Topic,
    IReadOnlyList<CriterionReview> Criteria,
    MatchResultSideResponse? Pro,
    MatchResultSideResponse? Con,
    string? AiSummary,
    string? AiOverallFeedback);

/// <summary>
/// One side's result. FinalScore = sum over rounds and criteria of score x weight (the official total).
/// IsMe: the caller plays on this side. AiAnalysis is null when the AI did not evaluate the debate.
/// </summary>
public sealed record MatchResultSideResponse(
    string Side,
    long MatchParticipantId,
    int? UserId,
    int? TeamId,
    string? DisplayName,
    IReadOnlyList<MatchMemberResponse> Members,
    decimal? FinalScore,
    bool IsWinner,
    bool IsMe,
    IReadOnlyList<CriterionTotalResponse> CriteriaTotals,
    IReadOnlyList<RoundResultResponse> Rounds,
    SideAnalysisResponse? AiAnalysis);

/// <summary>A criterion over all rounds: Score = sum of round scores, MaxScore = criterion max x scored rounds, WeightedScore = Score x Weight.</summary>
public sealed record CriterionTotalResponse(int CriteriaId, string? CriterionCode, string Name, decimal Score, decimal MaxScore, decimal Weight, decimal WeightedScore);

/// <summary>
/// One debate round (opening, rebuttal, closing) for one side: the official score of each criterion with its feedback,
/// WeightedScore = sum of score x weight, and the AI's notes on the round (empty when not evaluated).
/// </summary>
public sealed record RoundResultResponse(
    int? DebateRoundId,
    int RoundNumber,
    string Stage,
    decimal WeightedScore,
    IReadOnlyList<RoundCriterionScoreResponse> Criteria,
    decimal? AiRoundScore,
    string? ConsistencyNote,
    IReadOnlyList<string> Strengths,
    IReadOnlyList<string> Weaknesses,
    IReadOnlyList<string> Suggestions);

public sealed record RoundCriterionScoreResponse(int CriteriaId, string? CriterionCode, string Name, decimal Score, decimal MaxScore, string? Feedback);

/// <summary>The AI's view of the whole debate for one side (0-10 scale), StageBreakdown by stage.</summary>
public sealed record SideAnalysisResponse(
    decimal OverallScore,
    IReadOnlyDictionary<string, decimal> StageBreakdown,
    IReadOnlyList<string> SkippedStages,
    string? ProgressTrend,
    IReadOnlyList<string> Strengths,
    IReadOnlyList<string> Weaknesses,
    IReadOnlyList<string> Suggestions);
