"""Unit tests for RAG-augmented AI Coaching (fact_card retrieval + fail-safe fallback)."""

from __future__ import annotations

import json
from uuid import uuid4

from app.config import Settings
from app.rag.schemas import RetrievedFact
from app.schemas import (
    ArgumentCoachingRequest,
    ArgumentEvaluationRequest,
    ArgumentEvaluationResult,
    CriterionScore,
    DebateSide,
    DebateStage,
)
from app.services import coaching as coaching_service


class _CapturingLLM:
    def __init__(self, reply: dict):
        self.reply = reply
        self.calls: list[tuple[str, str]] = []

    def generate(self, system_prompt: str, user_prompt: str) -> str:
        self.calls.append((system_prompt, user_prompt))
        return json.dumps(self.reply, ensure_ascii=False)


def _sample_req(topic: str | None = "education") -> ArgumentCoachingRequest:
    return ArgumentCoachingRequest(
        request=ArgumentEvaluationRequest(
            motion="AI should replace traditional teachers",
            side=DebateSide.PRO,
            stage=DebateStage.OPENING,
            argument_text="AI giup ca nhan hoa viec hoc cua hoc sinh hieu qua hon.",
            topic=topic,
        ),
        evaluation=ArgumentEvaluationResult(
            overall_score=7.0,
            overall_reasoning="Lap luan ro nhung thieu so lieu.",
            criteria=[
                CriterionScore(name="Logic", score=4, reasoning="Tot"),
                CriterionScore(name="Evidence", score=2, reasoning="Thieu so lieu"),
                CriterionScore(name="Relevance", score=4, reasoning="Dung de"),
                CriterionScore(name="Structure", score=4, reasoning="Mach lac"),
                CriterionScore(name="Persuasiveness", score=3, reasoning="Kha"),
            ],
            strengths=["Ro y"],
            weaknesses=["Thieu dan chung"],
            suggestions=["Bo sung so lieu"],
        ),
    )


def _sample_llm_reply() -> dict:
    return {
        "focus_criteria": [
            {
                "name": "Evidence",
                "diagnosis": "Bai noi thieu so lieu thuc te.",
                "methods": ["Chen so lieu tu bao cao uy tin"],
                "application": "Bo sung so lieu UNESCO GEM 2024 vao luan diem chinh.",
            }
        ],
        "idea_development": {
            "core_claim": "AI giup ca nhan hoa viec hoc.",
            "directions": ["Phan tich toc do tiep thu khac nhau cua hoc sinh"],
            "evidence_to_look_for": ["Bao cao UNESCO GEM 2024 ve AI trong giao duc"],
        },
    }


def test_coaching_with_rag_disabled_skips_retrieval():
    llm = _CapturingLLM(_sample_llm_reply())
    res = coaching_service.coach_argument(
        _sample_req("education"),
        settings=Settings(rag_enabled=False),
        llm_client=llm,
    )
    assert res.suggested_evidence == []
    assert len(llm.calls) == 1
    assert "[DAN CHUNG DA KIEM DUYET" not in llm.calls[0][1]


def test_coaching_with_rag_enabled_injects_facts_and_returns_citations(monkeypatch):
    fact = RetrievedFact(
        fact_id=uuid4(),
        content="Theo UNESCO GEM 2024, chi 10% truong hoc co huong dan chinh thuc ve AI.",
        citation="UNESCO GEM Report 2024",
        score=0.88,
    )
    monkeypatch.setattr(coaching_service, "_retrieve_coaching_facts", lambda q, t, s: [fact])
    llm = _CapturingLLM(_sample_llm_reply())

    res = coaching_service.coach_argument(
        _sample_req("education"),
        settings=Settings(rag_enabled=True),
        llm_client=llm,
    )
    assert len(res.suggested_evidence) == 1
    assert res.suggested_evidence[0].fact_id == str(fact.fact_id)
    assert res.suggested_evidence[0].citation == "UNESCO GEM Report 2024"
    assert "[DAN CHUNG DA KIEM DUYET" in llm.calls[0][1]
    assert "UNESCO GEM 2024" in llm.calls[0][1]
    assert "CO DAN CHUNG DA KIEM DUYET" in llm.calls[0][0]


def test_coaching_rag_error_falls_back_safely(monkeypatch):
    def _boom(*args, **kwargs):
        raise RuntimeError("pg down")

    monkeypatch.setattr("app.rag.embedder.get_default_embedder", _boom)
    llm = _CapturingLLM(_sample_llm_reply())

    res = coaching_service.coach_argument(
        _sample_req("education"),
        settings=Settings(rag_enabled=True),
        llm_client=llm,
    )
    assert res.suggested_evidence == []
    assert len(res.focus_criteria) == 1


def test_coaching_llm_filters_out_off_topic_facts(monkeypatch):
    good = RetrievedFact(
        fact_id=uuid4(),
        content="Theo UNESCO GEM 2024, chi 10% truong hoc co chinh sach ve AI/ChatGPT.",
        citation="UNESCO GEM 2024",
        score=0.79,
    )
    off_topic = RetrievedFact(
        fact_id=uuid4(),
        content="Hoc sinh lop 12 Ha Noi thi thu tot nghiep THPT.",
        citation="Dan Tri",
        score=0.60,
    )
    monkeypatch.setattr(coaching_service, "_retrieve_coaching_facts", lambda q, t, s: [good, off_topic])
    reply = {**_sample_llm_reply(), "relevant_fact_indices": [1]}
    llm = _CapturingLLM(reply)

    res = coaching_service.coach_argument(
        _sample_req("education"),
        settings=Settings(rag_enabled=True),
        llm_client=llm,
    )
    assert len(res.suggested_evidence) == 1
    assert res.suggested_evidence[0].fact_id == str(good.fact_id)


def test_coaching_llm_can_reject_all_candidates_when_none_relevant(monkeypatch):
    off_topic = RetrievedFact(
        fact_id=uuid4(),
        content="Hoc sinh gioi quoc gia o Dak Nong duoc tao dieu kien on luyen.",
        citation="Dan Tri",
        score=0.59,
    )
    monkeypatch.setattr(coaching_service, "_retrieve_coaching_facts", lambda q, t, s: [off_topic])
    reply = {**_sample_llm_reply(), "relevant_fact_indices": []}
    llm = _CapturingLLM(reply)

    res = coaching_service.coach_argument(
        _sample_req("education"),
        settings=Settings(rag_enabled=True),
        llm_client=llm,
    )
    assert res.suggested_evidence == []
