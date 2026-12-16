"""
Tinh diem tong (overall_score cua Argument, round_score cua Round) tu diem cac tieu chi,
THEO TRONG SO TRONG RUBRIC (app/prompts/evaluator_prompt.py).

Quyet dinh thiet ke (docs/AI_DEVELOPMENT_LOG.md muc 3.13-3.14, phuong an B): diem tong chi tinh tu
Logic, Evidence, Relevance, Structure (moi tieu chi 25%). Persuasiveness van duoc cham va tra ve
trong `criteria` nhu mot nhan dinh tong the, nhung co trong so 0 nen KHONG cong vao diem tong.

    diem tong = 2 x Sum(w_i x diem tieu chi i)    # thang 0-10, san 2.0
"""
from typing import get_args

from app.prompts.evaluator_prompt import RUBRIC
from app.schemas import (
    SCORING_VERSION_CURRENT,
    SCORING_VERSION_LEGACY,
    WEIGHT_PRESET_DEFAULT,
    CriterionScore,
    WeightPreset,
)
from app.services.json_utils import EvaluationParseError

__all__ = [
    "SCORING_VERSION_CURRENT",
    "SCORING_VERSION_LEGACY",
    "PRIORITY_CRITERION",
    "WEIGHT_PRESETS",
    "compute_weighted_score",
]

MAX_CRITERION_SCORE = 5
SCALE_MAX = 10

# Learner chon 1 preset khi tao phien AI practice de uu tien tieu chi minh muon luyen. Preset chi doi
# phep cong diem tong; LLM van cham 5 tieu chi nhu nhau. Moi preset cong lai bang 1.0.
WEIGHT_PRESETS: dict[str, dict[str, float]] = {
    "balanced": {r["name"]: r["weight"] for r in RUBRIC},
    "logic": {"Logic": 0.40, "Evidence": 0.20, "Relevance": 0.20, "Structure": 0.20, "Persuasiveness": 0.0},
    "evidence": {"Logic": 0.20, "Evidence": 0.40, "Relevance": 0.20, "Structure": 0.20, "Persuasiveness": 0.0},
    "persuasion": {"Logic": 0.20, "Evidence": 0.20, "Relevance": 0.20, "Structure": 0.10, "Persuasiveness": 0.30},
}

# Tieu chi learner uu tien theo preset (balanced: khong uu tien). Coaching giai thich ky hon cho tieu chi nay.
PRIORITY_CRITERION: dict[str, str] = {"logic": "Logic", "evidence": "Evidence", "persuasion": "Persuasiveness"}

assert set(WEIGHT_PRESETS) == set(get_args(WeightPreset)), "WEIGHT_PRESETS phai khop WeightPreset"
for _name, _weights in WEIGHT_PRESETS.items():
    assert set(_weights) == {r["name"] for r in RUBRIC}, f"Preset {_name} phai co du 5 tieu chi"
    assert abs(sum(_weights.values()) - 1.0) < 1e-6, f"Preset {_name} phai cong lai bang 1.0"


def compute_weighted_score(criteria: list[CriterionScore], preset: str = WEIGHT_PRESET_DEFAULT) -> float:
    """Tinh diem tong 0-10 theo trong so cua preset (mac dinh = RUBRIC). Nem EvaluationParseError (de
    call_llm_with_retry tu thu lai) neu ten tieu chi LLM tra ve khong khop RUBRIC hoac bi trung."""
    by_name = {c.name: c.score for c in criteria}
    rubric_names = [r["name"] for r in RUBRIC]
    if len(by_name) != len(criteria) or set(by_name) != set(rubric_names):
        raise EvaluationParseError(
            f"Ten tieu chi LLM tra ve {[c.name for c in criteria]} khong khop rubric {rubric_names}"
        )
    weights = WEIGHT_PRESETS[preset]
    weighted = sum(weights[r["name"]] * by_name[r["name"]] for r in RUBRIC)
    return round(weighted / MAX_CRITERION_SCORE * SCALE_MAX, 2)
