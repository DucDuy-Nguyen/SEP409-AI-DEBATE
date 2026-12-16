"""
Service Coaching (Argument-level va Round-level): goi y SAU KHI da cham —
phuong phap cai thien cho cac tieu chi yeu + huong phat trien chinh y cua learner.

Nhan lai ket qua /evaluate hoac /evaluate/round da co (khong cham lai) -> 1 lan
goi LLM. Viec CHON tieu chi nao can goi y va CON SO current_score deu do code
quyet dinh, LLM chi viet phan giai thich — cung nguyen tac voi overall_score/
round_score (xem docs/AI_DEVELOPMENT_LOG.md muc 3.8).
"""
import logging

from app.config import Settings, get_settings
from app.prompts.coaching_prompt import build_coaching_prompt, build_round_coaching_prompt
from app.prompts.evaluator_prompt import RUBRIC
from app.schemas import (
    ArgumentCoachingRequest,
    CoachingResult,
    CriterionCoaching,
    CriterionScore,
    EvidenceCitation,
    IdeaDevelopment,
    RoundCoachingRequest,
    TurnSpeaker,
)
from app.services.json_utils import EvaluationParseError, call_llm_with_retry
from app.services.llm_client import LLMClient, get_llm_client
from app.services.scoring import PRIORITY_CRITERION
from app.services.text_guard import guard_texts

logger = logging.getLogger(__name__)

__all__ = ["EvaluationParseError", "coach_argument", "coach_round"]

WEAK_SCORE_THRESHOLD = 3
MAX_FOCUS_CRITERIA = 3
COACHING_RAG_TOP_K = 3
COACHING_RAG_CANDIDATE_K = 5
COACHING_RAG_MIN_SIMILARITY = 0.58
COACHING_CITATION_MAX_CHARS = 300


def _retrieve_coaching_facts(query: str, topic: str | None, settings: Settings) -> list:
    """
    Lay toi da COACHING_RAG_CANDIDATE_K ung vien fact da approved vuot nguong cosine
    COACHING_RAG_MIN_SIMILARITY (uu tien pure vector tren motion de tranh nhieu OR keyword).
    Ho tro mo rong across-topic neu topic chinh khong du fact phu hop (VD de lien nganh ChatGPT + Giao duc).
    Loi/tat RAG -> tra [] (khong lam hong coaching).
    """
    if not settings.rag_enabled or not query.strip():
        return []
    try:
        from app.rag.embedder import get_default_embedder
        from app.rag.store import FactStore

        embedder = get_default_embedder()
        query_embedding = embedder.encode([query.strip()])[0]
        with FactStore(settings.rag_database_url, connect_timeout=2) as store:
            candidates = []
            seen_ids = set()
            if topic:
                for f in store.vector_search(query_embedding, topic, k=COACHING_RAG_CANDIDATE_K):
                    if f.score >= COACHING_RAG_MIN_SIMILARITY and f.fact_id not in seen_ids:
                        candidates.append(f)
                        seen_ids.add(f.fact_id)

            # Fallback/merge across all approved topics when topic-scoped hits are scarce
            if len(candidates) < COACHING_RAG_TOP_K:
                for f in store.vector_search(query_embedding, None, k=COACHING_RAG_CANDIDATE_K):
                    if f.score >= COACHING_RAG_MIN_SIMILARITY and f.fact_id not in seen_ids:
                        candidates.append(f)
                        seen_ids.add(f.fact_id)

            candidates.sort(key=lambda f: f.score, reverse=True)
            return candidates[:COACHING_RAG_CANDIDATE_K]
    except Exception as exc:
        logger.warning("RAG retrieval for coaching skipped (%s): %s", topic, exc)
        return []


def _filter_by_llm_selection(retrieved_facts: list, parsed: dict) -> list:
    """
    Tang 2: Loc danh sach ung vien RAG theo `relevant_fact_indices` (1-based) do chinh LLM 120b chon.
    - Neu LLM tra ve list (ke ca `[]`), chi giu dung cac index hop le (toi da COACHING_RAG_TOP_K).
    - Neu key khong ton tai (tuong thich nguoc mock/test cu), giu top COACHING_RAG_TOP_K.
    """
    if not retrieved_facts:
        return []
    if "relevant_fact_indices" not in parsed:
        return retrieved_facts[:COACHING_RAG_TOP_K]
    raw_indices = parsed.get("relevant_fact_indices")
    if not isinstance(raw_indices, list):
        return retrieved_facts[:COACHING_RAG_TOP_K]

    selected = []
    seen = set()
    for idx in raw_indices:
        if isinstance(idx, int) and 1 <= idx <= len(retrieved_facts) and idx not in seen:
            selected.append(retrieved_facts[idx - 1])
            seen.add(idx)
            if len(selected) >= COACHING_RAG_TOP_K:
                break
    return selected


def _to_citations(retrieved_facts: list) -> list[EvidenceCitation]:
    citations = []
    for f in retrieved_facts:
        raw_cit = (getattr(f, "citation", None) or "").strip()
        raw_url = (getattr(f, "url", None) or "").strip()
        full_cit = (
            f"{raw_cit} - {raw_url}"
            if raw_url and "http://" not in raw_cit and "https://" not in raw_cit and raw_cit
            else (raw_cit or raw_url or None)
        )
        citations.append(
            EvidenceCitation(
                fact_id=str(f.fact_id),
                content=str(f.content)[:COACHING_CITATION_MAX_CHARS],
                citation=full_cit,
                url=raw_url or None,
            )
        )
    return citations


def _select_focus_criteria(criteria: list[CriterionScore], priority: str | None = None) -> list[CriterionScore]:
    """
    Tieu chi co score <= 3, sap tang dan theo diem (hoa diem thi theo thu tu
    RUBRIC), toi da 3. Neu bai da tot (moi tieu chi >= 4) thi van lay 1 tieu chi
    thap nhat de learner co huong nang cao. CHI xet cac tieu chi co trong so > 0 trong RUBRIC
    (tu 2026-10 Persuasiveness chi la nhan dinh tong the, khong tinh diem, nen khong lam focus —
    loi khuyen cho no se lap lai Evidence/Logic).
    Co `priority` (learner chon preset): tieu chi do LUON dung dau (ke ca diem cao, ke ca Persuasiveness),
    sau do toi da 2 tieu chi yeu khac.
    """
    if priority:
        first = [c for c in criteria if c.name == priority][:1]
        others = [c for c in _select_focus_criteria(criteria) if c.name != priority and c.score <= WEAK_SCORE_THRESHOLD]
        if first:
            return first + others[: MAX_FOCUS_CRITERIA - 1]
    rubric_order = {c["name"]: i for i, c in enumerate(RUBRIC)}
    counted = {c["name"] for c in RUBRIC if c["weight"] > 0}
    criteria = [c for c in criteria if c.name in counted]
    ranked = sorted(criteria, key=lambda c: (c.score, rubric_order.get(c.name, len(RUBRIC))))
    weak = [c for c in ranked if c.score <= WEAK_SCORE_THRESHOLD]
    return weak[:MAX_FOCUS_CRITERIA] if weak else ranked[:1]


def _build_coaching_result(
    parsed: dict,
    raw_text: str,
    focus: list[CriterionScore],
    retrieved_facts: list | None = None,
    priority: str | None = None,
) -> CoachingResult:
    focus_scores = {c.name: c.score for c in focus}
    returned = parsed.get("focus_criteria", [])
    returned_names = [item.get("name") if isinstance(item, dict) else None for item in returned]

    if returned_names != [c.name for c in focus]:
        raise EvaluationParseError(
            f"LLM tra ve tieu chi {returned_names}, ky vong dung {[c.name for c in focus]}"
        )

    # current_score LUON lay tu ket qua cham da co, bo qua moi con so LLM tu dua ra.
    # priority_detail chi giu o tieu chi uu tien; thieu thi coi nhu LLM tra sai de retry.
    focus_criteria = [
        CriterionCoaching(**{
            **item,
            "current_score": focus_scores[item["name"]],
            "priority_detail": item.get("priority_detail") if item["name"] == priority else None,
        })
        for item in returned
    ]
    if priority and not any(c.name == priority and c.priority_detail for c in focus_criteria):
        raise EvaluationParseError(f"LLM khong tra ve 'priority_detail' cho tieu chi uu tien {priority}")

    idea = IdeaDevelopment(**(parsed.get("idea_development") or {}))
    if not idea.core_claim.strip() or not idea.directions:
        raise EvaluationParseError("LLM khong tra ve du 'idea_development' (core_claim + directions)")

    selected_facts = _filter_by_llm_selection(retrieved_facts or [], parsed)

    return CoachingResult(
        focus_criteria=focus_criteria,
        idea_development=idea,
        suggested_evidence=_to_citations(selected_facts),
        raw_model_output=raw_text,
        priority_criterion=priority,
    )


def _run_coaching(
    system_prompt: str,
    user_prompt: str,
    focus: list[CriterionScore],
    client: LLMClient,
    retrieved_facts: list | None = None,
    priority: str | None = None,
) -> CoachingResult:
    result = call_llm_with_retry(
        generate_fn=lambda up: client.generate(system_prompt, up),
        system_prompt=system_prompt,
        user_prompt=user_prompt,
        build_result_fn=lambda parsed, raw: _build_coaching_result(parsed, raw, focus, retrieved_facts, priority),
        audit_label="coaching",
    )
    return guard_texts(result, client, "coaching_rewrite")


def coach_argument(
    req: ArgumentCoachingRequest,
    settings: Settings | None = None,
    llm_client: LLMClient | None = None,
) -> CoachingResult:
    settings = settings or get_settings()
    client = llm_client or get_llm_client(settings)

    priority = PRIORITY_CRITERION.get(req.weight_preset)
    focus = _select_focus_criteria(req.evaluation.criteria, priority)
    # Use clean motion as vector query so noisy learner speech never drifts RAG off-topic
    query = req.request.motion.strip()
    retrieved_facts = _retrieve_coaching_facts(query, req.request.topic, settings)
    system_prompt, user_prompt = build_coaching_prompt(
        req, [c.name for c in focus], retrieved_facts=retrieved_facts, priority_name=priority
    )
    return _run_coaching(system_prompt, user_prompt, focus, client, retrieved_facts, priority)


def coach_round(
    req: RoundCoachingRequest,
    settings: Settings | None = None,
    llm_client: LLMClient | None = None,
) -> CoachingResult:
    settings = settings or get_settings()
    client = llm_client or get_llm_client(settings)

    priority = PRIORITY_CRITERION.get(req.request.weight_preset)
    focus = _select_focus_criteria(req.evaluation.criteria, priority)
    query = req.request.motion.strip()
    retrieved_facts = _retrieve_coaching_facts(query, req.request.topic, settings)
    system_prompt, user_prompt = build_round_coaching_prompt(
        req, [c.name for c in focus], retrieved_facts=retrieved_facts, priority_name=priority
    )
    return _run_coaching(system_prompt, user_prompt, focus, client, retrieved_facts, priority)
