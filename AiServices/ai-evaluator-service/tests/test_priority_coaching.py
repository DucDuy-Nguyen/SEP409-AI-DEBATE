"""
Coaching theo tieu chi uu tien (preset learner chon o phien AI practice): tieu chi uu tien luon dung dau
focus_criteria va co them priority_detail. Preset balanced giu nguyen hanh vi cu. FakeLLMClient, khong goi API that.
"""
import json
import os

import pytest

os.environ.setdefault("OPENAI_API_KEY", "sk-test-placeholder-not-real")

from fastapi.testclient import TestClient

from app.main import app
from app.prompts.coaching_prompt import build_round_coaching_prompt
from app.services.coaching import EvaluationParseError, _select_focus_criteria, coach_argument, coach_round
from app.services.scoring import PRIORITY_CRITERION
from tests.test_coaching import FakeLLMClient, _coaching_request, _evaluation, _payload, _round_coaching_request

DETAIL = {
    "where_to_fix": "Doan mo dau chua neu vi sao nguyen nhan dan den ket qua.",
    "drill": "Viet 3 cau 'vi... nen...' cho luan diem chinh.",
    "checklist": ["Moi khang dinh da co ly do chua?", "Ket luan co suy ra tu ly do khong?"],
}


def _with_detail(names: list[str], priority: str, detail: dict | None = DETAIL) -> str:
    payload = _payload(names)
    for item in payload["focus_criteria"]:
        item["priority_detail"] = detail  # LLM tra ca o tieu chi khac -> code phai bo
    return json.dumps(payload)


def _argument_request(scores: list[int], preset: str):
    req = _coaching_request(scores)
    return req.model_copy(update={"weight_preset": preset})


def _round_request(scores: list[int], preset: str):
    req = _round_coaching_request(scores)
    return req.model_copy(update={"request": req.request.model_copy(update={"weight_preset": preset})})


def test_presets_map_to_their_criterion():
    assert PRIORITY_CRITERION == {"logic": "Logic", "evidence": "Evidence", "persuasion": "Persuasiveness"}
    assert "balanced" not in PRIORITY_CRITERION


@pytest.mark.parametrize("priority,scores,expected", [
    ("Logic", [5, 1, 4, 2, 3], ["Logic", "Evidence", "Structure"]),  # Logic diem cao van dung dau
    ("Evidence", [2, 1, 4, 2, 3], ["Evidence", "Logic", "Structure"]),  # khong lap lai Evidence
    ("Persuasiveness", [2, 4, 4, 4, 5], ["Persuasiveness", "Logic"]),  # Persuasiveness duoc vao khi uu tien
    ("Logic", [5, 5, 5, 5, 5], ["Logic"]),  # bai tot: chi tieu chi uu tien
])
def test_priority_criterion_always_comes_first(priority, scores, expected):
    assert [c.name for c in _select_focus_criteria(_evaluation(scores).criteria, priority)] == expected


def test_no_priority_keeps_the_old_selection():
    criteria = _evaluation([2, 1, 4, 2, 3]).criteria
    assert _select_focus_criteria(criteria, None) == _select_focus_criteria(criteria)


def test_argument_coaching_with_priority_keeps_detail_only_on_that_criterion():
    req = _argument_request([5, 1, 4, 2, 3], "logic")
    client = FakeLLMClient([_with_detail(["Logic", "Evidence", "Structure"], "Logic")])

    result = coach_argument(req, llm_client=client)

    assert result.priority_criterion == "Logic"
    first, *rest = result.focus_criteria
    assert first.name == "Logic" and first.current_score == 5
    assert first.priority_detail and first.priority_detail.checklist == DETAIL["checklist"]
    assert all(c.priority_detail is None for c in rest)


def test_missing_priority_detail_is_retried():
    req = _argument_request([5, 1, 4, 2, 3], "logic")
    names = ["Logic", "Evidence", "Structure"]
    client = FakeLLMClient([json.dumps(_payload(names)), _with_detail(names, "Logic")])

    result = coach_argument(req, llm_client=client)

    assert client.call_count == 2 and result.focus_criteria[0].priority_detail is not None


def test_missing_priority_detail_twice_raises():
    req = _argument_request([5, 1, 4, 2, 3], "logic")
    bad = json.dumps(_payload(["Logic", "Evidence", "Structure"]))
    with pytest.raises(EvaluationParseError):
        coach_argument(req, llm_client=FakeLLMClient([bad, bad]))


def test_balanced_has_no_priority_and_drops_stray_detail():
    req = _argument_request([2, 1, 4, 2, 3], "balanced")
    client = FakeLLMClient([_with_detail(["Evidence", "Logic", "Structure"], "Logic")])

    result = coach_argument(req, llm_client=client)

    assert result.priority_criterion is None
    assert all(c.priority_detail is None for c in result.focus_criteria)


def test_round_coaching_reads_the_preset_from_the_round_request():
    req = _round_request([3, 1, 4, 4, 2], "persuasion")
    client = FakeLLMClient([_with_detail(["Persuasiveness", "Evidence", "Logic"], "Persuasiveness")])

    result = coach_round(req, llm_client=client)

    assert result.priority_criterion == "Persuasiveness"
    assert [c.name for c in result.focus_criteria] == ["Persuasiveness", "Evidence", "Logic"]
    assert result.focus_criteria[0].current_score == 2


def test_prompt_has_the_priority_block_only_with_a_priority():
    req = _round_request([3, 1, 4, 4, 2], "evidence")
    _, with_priority = build_round_coaching_prompt(req, ["Evidence", "Logic"], priority_name="Evidence")
    _, without = build_round_coaching_prompt(req, ["Evidence", "Logic"])
    assert "[TIEU CHI UU TIEN] Evidence" in with_priority and "priority_detail" in with_priority
    assert "TIEU CHI UU TIEN" not in without


def test_argument_endpoint_accepts_weight_preset(monkeypatch):
    import app.services.coaching as coaching

    client = FakeLLMClient([_with_detail(["Evidence", "Logic", "Structure"], "Evidence")])
    monkeypatch.setattr(coaching, "get_llm_client", lambda settings: client)
    body = json.loads(_argument_request([2, 1, 4, 2, 3], "evidence").model_dump_json())

    response = TestClient(app).post("/coaching/argument", json=body)

    assert response.status_code == 200
    data = response.json()
    assert data["priority_criterion"] == "Evidence"
    assert data["focus_criteria"][0]["priority_detail"]["drill"] == DETAIL["drill"]
