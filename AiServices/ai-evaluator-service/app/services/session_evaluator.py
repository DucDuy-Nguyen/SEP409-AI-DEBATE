"""
Service tong hop bao cao Session (ca phien tranh bien), cap do CAO NHAT trong
3 cap do cham diem cua ADPP: Argument -> Round -> Session (file nay).

overall_score va stage_breakdown duoc TINH TOAN HOC (trung binh round_score
da co san) — khong goi LLM cham lai, de dam bao minh bach + kiem chung duoc
(auditable) va khong ton chi phi API cho phan da co du lieu. LLM chi tong hop
phan nhan xet dinh tinh (progress_trend, overall_strengths/weaknesses/suggestions).

skipped_stages (2026-11, docs/AI_DEVELOPMENT_LOG.md muc 3.18): moi giai doan learner khong phat bieu tinh 0 diem trong
overall_score, khong xuat hien trong stage_breakdown. Khong truyen thi diem va prompt khong doi.
"""
import logging

from app.config import Settings, get_settings
from app.prompts.session_prompt import build_session_evaluation_prompt, criterion_averages
from app.schemas import CriterionSummary, DebateStage, SessionEvaluationRequest, SessionEvaluationResult
from app.services.json_utils import EvaluationParseError, call_llm_with_retry
from app.services.llm_client import LLMClient, get_llm_client
from app.services.text_guard import guard_texts

logger = logging.getLogger(__name__)

__all__ = ["EvaluationParseError", "evaluate_session"]


def _compute_stage_breakdown(req: SessionEvaluationRequest) -> dict[str, float]:
    """Neu co nhieu round cung stage (vi du 2 luot Rebuttal), lay trung binh cho stage do."""
    scores_by_stage: dict[str, list[float]] = {}
    for r in req.rounds:
        scores_by_stage.setdefault(r.stage.value, []).append(r.round_score)
    return {stage: round(sum(scores) / len(scores), 2) for stage, scores in scores_by_stage.items()}


def _compute_overall_score(req: SessionEvaluationRequest) -> float:
    # Moi giai doan bo trong tinh 0 diem: vong co noi te nhat van duoc 2.0 (moi tieu chi toi thieu 1), nen 0 luon thap hon.
    scores = [r.round_score for r in req.rounds]
    return round(sum(scores) / (len(scores) + len(req.skipped_stages)), 2)


def _criteria_summary(raw, averages: dict[str, float]) -> list[CriterionSummary]:
    """criteria_summary cua LLM, diem lay tu code, theo thu tu RUBRIC. Chi giu tieu chi co ten dung va note khong rong;
    tieu chi thieu thi FE hien nhan xet tung vong cho rieng tieu chi do. Khong bao gio lam hong bao cao Session."""
    if not averages:
        return []
    notes = {}
    for item in raw if isinstance(raw, list) else []:
        if isinstance(item, dict) and isinstance(item.get("name"), str) and isinstance(item.get("note"), str) \
                and item["note"].strip():
            notes.setdefault(item.get("name"), item["note"].strip())
    missing = [name for name in averages if name not in notes]
    if missing:
        logger.warning("criteria_summary thieu %s (LLM tra %s)", missing, sorted(map(str, notes)))
    return [CriterionSummary(name=name, score=score, note=notes[name]) for name, score in averages.items() if name in notes]


def _build_session_result(
    parsed: dict,
    raw_text: str,
    overall_score: float,
    stage_breakdown: dict[str, float],
    scoring_version: str,
    skipped_stages: list[DebateStage],
    averages: dict[str, float] | None = None,
) -> SessionEvaluationResult:
    progress_trend = parsed.get("progress_trend")
    if not progress_trend:
        raise EvaluationParseError("LLM khong tra ve 'progress_trend' — day la field bat buoc cho Session")

    return SessionEvaluationResult(
        overall_score=overall_score,
        stage_breakdown=stage_breakdown,
        skipped_stages=skipped_stages,
        progress_trend=progress_trend,
        overall_strengths=parsed.get("overall_strengths", []),
        overall_weaknesses=parsed.get("overall_weaknesses", []),
        overall_suggestions=parsed.get("overall_suggestions", []),
        criteria_summary=_criteria_summary(parsed.get("criteria_summary"), averages or {}),
        raw_model_output=raw_text,
        scoring_version=scoring_version,
    )


def evaluate_session(
    req: SessionEvaluationRequest,
    settings: Settings | None = None,
    llm_client: LLMClient | None = None,
) -> SessionEvaluationResult:
    settings = settings or get_settings()
    client = llm_client or get_llm_client(settings)

    overall_score = _compute_overall_score(req)
    stage_breakdown = _compute_stage_breakdown(req)

    averages = criterion_averages(req)
    system_prompt, user_prompt = build_session_evaluation_prompt(req)

    result = call_llm_with_retry(
        generate_fn=lambda up: client.generate(system_prompt, up),
        system_prompt=system_prompt,
        user_prompt=user_prompt,
        build_result_fn=lambda parsed, raw: _build_session_result(
            parsed, raw, overall_score, stage_breakdown, req.rounds[0].scoring_version, req.skipped_stages, averages
        ),
        audit_label="session",
    )
    tone = {("criteria_summary", i, "note"): c.score for i, c in enumerate(result.criteria_summary)}
    return guard_texts(result, client, "session_rewrite", tone)
