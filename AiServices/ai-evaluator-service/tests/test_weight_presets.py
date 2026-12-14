"""
Preset trong so learner chon cho phien AI practice (app/services/scoring.py WEIGHT_PRESETS).
Preset chi doi phep cong round_score; LLM van cham 5 tieu chi. KHONG goi API.
"""
import json

import pytest
from pydantic import ValidationError

from app.prompts.evaluator_prompt import RUBRIC
from app.schemas import (
    ArgumentTurn,
    CriterionScore,
    DebateSide,
    DebateStage,
    RoundEvaluationRequest,
    RoundEvaluationResult,
    SessionEvaluationRequest,
    TurnSpeaker,
)
from app.services.round_evaluator import evaluate_round
from app.services.scoring import WEIGHT_PRESETS, compute_weighted_score
from tests.test_round_evaluator import VALID_ROUND_PAYLOAD, FakeLLMClient

NAMES = ["Logic", "Evidence", "Relevance", "Structure", "Persuasiveness"]


def _criteria(scores: list[int]) -> list[CriterionScore]:
    return [CriterionScore(name=n, score=s, reasoning="x") for n, s in zip(NAMES, scores)]


def _request(preset: str | None = None) -> RoundEvaluationRequest:
    extra = {} if preset is None else {"weight_preset": preset}
    return RoundEvaluationRequest(
        motion="THBT mang xa hoi gay hai nhieu hon loi",
        side=DebateSide.PRO,
        stage=DebateStage.OPENING,
        turns=[ArgumentTurn(speaker=TurnSpeaker.LEARNER, text="Mang xa hoi lam giam tap trung.")],
        **extra,
    )


def test_balanced_preset_is_the_rubric_and_every_preset_sums_to_one():
    assert WEIGHT_PRESETS["balanced"] == {r["name"]: r["weight"] for r in RUBRIC}
    for weights in WEIGHT_PRESETS.values():
        assert sum(weights.values()) == pytest.approx(1.0)


@pytest.mark.parametrize("preset", list(WEIGHT_PRESETS))
def test_every_preset_keeps_the_2_to_10_scale(preset):
    assert compute_weighted_score(_criteria([1, 1, 1, 1, 1]), preset) == 2.0
    assert compute_weighted_score(_criteria([5, 5, 5, 5, 5]), preset) == 10.0


def test_presets_reward_the_criterion_they_prioritise():
    strong_logic = _criteria([5, 2, 3, 3, 3])
    strong_evidence = _criteria([2, 5, 3, 3, 3])
    strong_persuasion = _criteria([3, 3, 3, 3, 5])

    assert compute_weighted_score(strong_logic, "logic") > compute_weighted_score(strong_logic, "balanced")
    assert compute_weighted_score(strong_evidence, "evidence") > compute_weighted_score(strong_evidence, "balanced")
    assert compute_weighted_score(strong_persuasion, "persuasion") > compute_weighted_score(strong_persuasion, "balanced")
    # 2 x (0.4x5 + 0.2x2 + 0.2x3 + 0.2x3) = 7.2
    assert compute_weighted_score(strong_logic, "logic") == 7.2


def test_round_default_preset_is_balanced():
    result = evaluate_round(_request(), llm_client=FakeLLMClient([json.dumps(VALID_ROUND_PAYLOAD)]))

    assert result.weight_preset == "balanced"
    assert result.round_score == 8.0


def test_round_uses_the_requested_preset():
    result = evaluate_round(_request("logic"), llm_client=FakeLLMClient([json.dumps(VALID_ROUND_PAYLOAD)]))

    # Logic 4, Evidence 3, Relevance 5, Structure 4: 2 x (0.4x4 + 0.2x3 + 0.2x5 + 0.2x4) = 8.0
    assert result.weight_preset == "logic"
    assert result.round_score == compute_weighted_score(result.criteria, "logic") == 8.0
    persuasion = evaluate_round(_request("persuasion"), llm_client=FakeLLMClient([json.dumps(VALID_ROUND_PAYLOAD)]))
    # 2 x (0.2x4 + 0.2x3 + 0.2x5 + 0.1x4 + 0.3x4) = 8.0 ; same scores, so check the weights were used
    assert persuasion.round_score == compute_weighted_score(persuasion.criteria, "persuasion")


def test_unknown_preset_is_rejected():
    with pytest.raises(ValidationError):
        _request("speed")


def _round(stage: DebateStage, preset: str) -> RoundEvaluationResult:
    return RoundEvaluationResult(
        stage=stage, round_score=7.0, criteria=_criteria([4, 3, 4, 4, 3]),
        consistency_note="ok", weight_preset=preset,
    )


def test_session_rejects_rounds_with_different_presets():
    with pytest.raises(ValidationError) as exc:
        SessionEvaluationRequest(
            motion="m", side=DebateSide.PRO,
            rounds=[_round(DebateStage.OPENING, "logic"), _round(DebateStage.REBUTTAL, "balanced")],
        )
    assert "weight_preset khac nhau" in str(exc.value)


def test_session_accepts_rounds_sharing_a_preset_and_old_rounds_default_to_balanced():
    SessionEvaluationRequest(
        motion="m", side=DebateSide.PRO,
        rounds=[_round(DebateStage.OPENING, "evidence"), _round(DebateStage.REBUTTAL, "evidence")],
    )
    legacy = RoundEvaluationResult.model_validate(
        {"stage": "opening", "round_score": 7.0, "criteria": [c.model_dump() for c in _criteria([4, 3, 4, 4, 3])],
         "consistency_note": "ok"}
    )
    assert legacy.weight_preset == "balanced"
