using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace SystemService.BLL.DTOs.AI
{
    public record DeliveryAnalyticsDto(
        [property: JsonPropertyName("dominant_emotion")] string DominantEmotion = "neutral",
        [property: JsonPropertyName("eye_contact_rate")] decimal? EyeContactRate = null,
        [property: JsonPropertyName("composure_score")] decimal? ComposureScore = null,
        [property: JsonPropertyName("confidence_score")] decimal? ConfidenceScore = null,
        [property: JsonPropertyName("wpm")] decimal? Wpm = null,
        [property: JsonPropertyName("pace_evaluation")] string? PaceEvaluation = null,
        [property: JsonPropertyName("pace_score")] decimal? PaceScore = null,
        [property: JsonPropertyName("filler_count")] int? FillerCount = null,
        [property: JsonPropertyName("fluency_score")] decimal? FluencyScore = null,
        [property: JsonPropertyName("overall_demeanor_score")] decimal? OverallDemeanorScore = null,
        [property: JsonPropertyName("emotion_breakdown")] Dictionary<string, decimal>? EmotionBreakdown = null
    );

    public record EvaluateArgumentRequest(
        [property: JsonPropertyName("motion")] string Motion,
        [property: JsonPropertyName("side")] string Side,
        [property: JsonPropertyName("stage")] string Stage,
        [property: JsonPropertyName("argument_text")] string ArgumentText,
        [property: JsonPropertyName("opponent_argument_text")] string? OpponentArgumentText = null,
        [property: JsonPropertyName("delivery_analytics")] DeliveryAnalyticsDto? DeliveryAnalytics = null,
        [property: JsonPropertyName("topic"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Topic = null
    );

    public record CriterionScoreDto(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("score")] int Score,
        [property: JsonPropertyName("reasoning")] string Reasoning,
        [property: JsonPropertyName("code")] string? Code = null
    );

    public record EvaluateArgumentResponse(
        [property: JsonPropertyName("overall_score")] decimal OverallScore,
        [property: JsonPropertyName("overall_reasoning")] string OverallReasoning,
        [property: JsonPropertyName("criteria")] List<CriterionScoreDto> Criteria,
        [property: JsonPropertyName("strengths")] List<string> Strengths,
        [property: JsonPropertyName("weaknesses")] List<string> Weaknesses,
        [property: JsonPropertyName("suggestions")] List<string> Suggestions,
        [property: JsonPropertyName("raw_model_output")] string? RawModelOutput,
        [property: JsonPropertyName("delivery_analytics")] DeliveryAnalyticsDto? DeliveryAnalytics = null
    );

    public record RoundTurnDto(
        [property: JsonPropertyName("speaker")] string Speaker,
        [property: JsonPropertyName("text")] string Text,
        [property: JsonPropertyName("delivery_analytics")] DeliveryAnalyticsDto? DeliveryAnalytics = null
    );

    public record EvaluateRoundRequest(
        [property: JsonPropertyName("motion")] string Motion,
        [property: JsonPropertyName("side")] string Side,
        [property: JsonPropertyName("stage")] string Stage,
        [property: JsonPropertyName("turns")] List<RoundTurnDto> Turns,
        // Chu de kho fact (education|technology|society); null -> evaluator khong kiem chung so lieu
        [property: JsonPropertyName("topic")] string? Topic = null,
        // false: khong kiem chung round nay (phe AI trong AI practice)
        [property: JsonPropertyName("check_evidence")] bool CheckEvidence = true,
        // Score weight preset (ScoringPresets); null lets the evaluator use balanced
        [property: JsonPropertyName("weight_preset"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? WeightPreset = null
    );

    // Ket qua kiem chung so lieu (RAG) — map 1-1 voi app/schemas.py cua ai-evaluator-service.
    // Field nullable bo qua khi ghi null: round response duoc gui lai /evaluate/session, ma cac field `str` / `list`
    // ben Python khong nhan null (bo qua thi Python dung gia tri mac dinh).
    public record EvidenceCitationDto(
        [property: JsonPropertyName("fact_id")] string FactId,
        [property: JsonPropertyName("content")] string Content,
        [property: JsonPropertyName("citation"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Citation = null,
        [property: JsonPropertyName("stance"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Stance = null
    );

    public record EvidenceClaimDto(
        [property: JsonPropertyName("claim")] string Claim,
        [property: JsonPropertyName("label")] string Label,
        [property: JsonPropertyName("reason")] string Reason,
        [property: JsonPropertyName("citations"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<EvidenceCitationDto>? Citations = null
    );

    public record EvidenceCheckSummaryDto(
        // checked | no_claims | unavailable | no_fact_base
        [property: JsonPropertyName("status")] string Status,
        [property: JsonPropertyName("claims"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<EvidenceClaimDto>? Claims = null,
        [property: JsonPropertyName("counts"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Dictionary<string, int>? Counts = null,
        [property: JsonPropertyName("evidence_score_before"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? EvidenceScoreBefore = null,
        [property: JsonPropertyName("evidence_score_after"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? EvidenceScoreAfter = null,
        [property: JsonPropertyName("rule_applied"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? RuleApplied = null,
        // Ly do khi status = unavailable: chi luu RawResponseJson + log, KHONG tra ve FE
        [property: JsonPropertyName("error"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Error = null,
        [property: JsonPropertyName("version"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Version = null
    );

    public record TurnEvidenceCheckDto(
        [property: JsonPropertyName("turn_index")] int TurnIndex,
        [property: JsonPropertyName("excerpt")] string Excerpt,
        [property: JsonPropertyName("evidence_check")] EvidenceCheckSummaryDto EvidenceCheck
    );

    public record EvaluateRoundResponse(
        [property: JsonPropertyName("stage")] string Stage,
        [property: JsonPropertyName("round_score")] decimal RoundScore,
        [property: JsonPropertyName("criteria")] List<CriterionScoreDto> Criteria,
        [property: JsonPropertyName("consistency_note")] string ConsistencyNote,
        [property: JsonPropertyName("strengths")] List<string> Strengths,
        [property: JsonPropertyName("weaknesses")] List<string> Weaknesses,
        [property: JsonPropertyName("suggestions")] List<string> Suggestions,
        // Judgement cu / evaluator ban cu khong co cac field duoi -> null
        [property: JsonPropertyName("evidence_checks"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<TurnEvidenceCheckDto>? EvidenceChecks = null,
        [property: JsonPropertyName("evidence_score_before"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? EvidenceScoreBefore = null,
        [property: JsonPropertyName("evidence_score_after"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? EvidenceScoreAfter = null,
        [property: JsonPropertyName("evidence_rule_applied"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EvidenceRuleApplied = null,
        // Weights round_score was added up with; sent back to /evaluate/session, which needs one preset for all rounds
        [property: JsonPropertyName("weight_preset"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? WeightPreset = null
    );

    public record EvaluateSessionRequest(
        [property: JsonPropertyName("motion")] string Motion,
        [property: JsonPropertyName("side")] string Side,
        [property: JsonPropertyName("rounds")] List<EvaluateRoundResponse> Rounds,
        // Stages the side did not speak in: each counts 0 in overall_score (never also in Rounds)
        [property: JsonPropertyName("skipped_stages"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<string>? SkippedStages = null
    );

    public record EvaluateSessionResponse(
        [property: JsonPropertyName("overall_score")] decimal OverallScore,
        [property: JsonPropertyName("stage_breakdown")] Dictionary<string, decimal> StageBreakdown,
        [property: JsonPropertyName("progress_trend")] string ProgressTrend,
        [property: JsonPropertyName("overall_strengths")] List<string> OverallStrengths,
        [property: JsonPropertyName("overall_weaknesses")] List<string> OverallWeaknesses,
        [property: JsonPropertyName("overall_suggestions")] List<string> OverallSuggestions,
        [property: JsonPropertyName("raw_model_output")] string? RawModelOutput = null,
        // Stages counted 0 in overall_score; judgements stored before this field have none
        [property: JsonPropertyName("skipped_stages"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<string>? SkippedStages = null,
        // One line per criterion for the whole session, matching its average score; empty or absent -> show each round's note
        [property: JsonPropertyName("criteria_summary"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<CriterionSummaryDto>? CriteriaSummary = null
    );

    // Score: average /5 over the rounds the side spoke in (1 decimal), computed by the evaluator, not the LLM
    public record CriterionSummaryDto(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("score")] decimal Score,
        [property: JsonPropertyName("note")] string Note
    );

    // Extra advice on the criterion the learner prioritised (AI practice score preset)
    public record PriorityDetailDto(
        [property: JsonPropertyName("where_to_fix")] string WhereToFix,
        [property: JsonPropertyName("drill")] string Drill,
        [property: JsonPropertyName("checklist")] List<string> Checklist
    );

    public record CriterionCoachingDto(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("current_score")] int CurrentScore,
        [property: JsonPropertyName("diagnosis")] string Diagnosis,
        [property: JsonPropertyName("methods")] List<string> Methods,
        [property: JsonPropertyName("application")] string Application,
        // Only on the prioritised criterion, which always comes first
        [property: JsonPropertyName("priority_detail"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PriorityDetailDto? PriorityDetail = null
    );

    public record IdeaDevelopmentDto(
        [property: JsonPropertyName("core_claim")] string CoreClaim,
        [property: JsonPropertyName("directions")] List<string> Directions,
        [property: JsonPropertyName("evidence_to_look_for")] List<string>? EvidenceToLookFor = null
    );

    public record CoachingResultDto(
        [property: JsonPropertyName("focus_criteria")] List<CriterionCoachingDto> FocusCriteria,
        [property: JsonPropertyName("idea_development")] IdeaDevelopmentDto IdeaDevelopment,
        [property: JsonPropertyName("raw_model_output")] string? RawModelOutput = null,
        [property: JsonPropertyName("suggested_evidence"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] List<EvidenceCitationDto>? SuggestedEvidence = null,
        // Logic | Evidence | Persuasiveness when the session has a priority preset, else null
        [property: JsonPropertyName("priority_criterion"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PriorityCriterion = null
    );

    public record ArgumentCoachingRequest(
        [property: JsonPropertyName("request")] EvaluateArgumentRequest Request,
        [property: JsonPropertyName("evaluation")] EvaluateArgumentResponse Evaluation,
        // Score preset of the AI practice session; null lets the evaluator use balanced (no priority criterion)
        [property: JsonPropertyName("weight_preset"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? WeightPreset = null
    );

    public record RoundCoachingRequest(
        [property: JsonPropertyName("request")] EvaluateRoundRequest Request,
        [property: JsonPropertyName("evaluation")] EvaluateRoundResponse Evaluation
    );
}
