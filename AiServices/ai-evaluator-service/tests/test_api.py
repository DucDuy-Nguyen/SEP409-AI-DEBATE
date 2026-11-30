"""
Test cap API (endpoint), dung FastAPI TestClient. Chi test validation/routing —
KHONG goi LLM that, vi FastAPI validate Pydantic body TRUOC khi request toi
evaluate_argument(), nen cac case loi input se tra ve 422 ma khong can API key.
"""
import os

os.environ.setdefault("OPENAI_API_KEY", "sk-test-placeholder-not-real")

from fastapi.testclient import TestClient

from app.main import app

client = TestClient(app)


def test_health_check_returns_ok():
    response = client.get("/health")
    assert response.status_code == 200
    body = response.json()
    assert body["status"] == "ok"
    assert "llm_provider" in body


def test_evaluate_missing_required_field_returns_422():
    # Thieu field bat buoc "motion" -> FastAPI/Pydantic tu choi truoc khi cham LLM
    payload = {
        "side": "pro",
        "argument_text": "Some argument text.",
    }
    response = client.post("/evaluate", json=payload)
    assert response.status_code == 422


def test_evaluate_blank_argument_text_returns_422():
    payload = {
        "motion": "THBT social media does more harm than good",
        "side": "pro",
        "argument_text": "   ",
    }
    response = client.post("/evaluate", json=payload)
    assert response.status_code == 422


def test_evaluate_invalid_side_value_returns_422():
    # "side" chi chap nhan "pro" hoac "con" (DebateSide enum)
    payload = {
        "motion": "THBT social media does more harm than good",
        "side": "team_a",
        "argument_text": "Some argument text.",
    }
    response = client.post("/evaluate", json=payload)
    assert response.status_code == 422


def test_delivery_analytics_included_in_user_prompt():
    from app.prompts.evaluator_prompt import build_user_prompt
    from app.schemas import ArgumentEvaluationRequest, DebateSide, DeliveryAnalytics

    req = ArgumentEvaluationRequest(
        motion="THBT mạng xã hội gây hại nhiều hơn lợi",
        side=DebateSide.PRO,
        argument_text="Mạng xã hội làm giảm tương tác trực tiếp.",
        delivery_analytics=DeliveryAnalytics(
            dominant_emotion="neutral",
            composure_score=88.5,
            eye_contact_rate=92.0,
            wpm=135.0,
            pace_evaluation="Chuẩn tranh biện (110-170 WPM)",
            filler_count=1,
            overall_demeanor_score=89.0,
        ),
    )
    prompt = build_user_prompt(req)
    assert "MULTIMODAL DELIVERY ANALYTICS" in prompt
    assert "88.5/100" in prompt
    assert "135.0 WPM" in prompt


# ---------------------------------------------------------------------------
# [EVA-13] motion khong duoc rong / toan khoang trang o ca 3 request
# ---------------------------------------------------------------------------
_BLANK_MOTIONS = ["", "   ", chr(9) + chr(10) + " "]


def _round_payload(motion: str) -> dict:
    return {"motion": motion, "side": "pro", "stage": "rebuttal", "turns": [{"speaker": "learner", "text": "Mot luot noi."}]}


def _round_result_dict(version: str) -> dict:
    from app.schemas import CriterionScore, DebateStage, RoundEvaluationResult

    criteria = [CriterionScore(name=n, score=3, reasoning="x") for n in ("Logic", "Evidence", "Relevance", "Structure", "Persuasiveness")]
    result = RoundEvaluationResult(
        stage=DebateStage.OPENING, round_score=6.0, criteria=criteria, consistency_note="ok", scoring_version=version
    )
    return result.model_dump(mode="json")


def test_evaluate_blank_motion_returns_422():
    for motion in _BLANK_MOTIONS:
        response = client.post("/evaluate", json={"motion": motion, "side": "pro", "argument_text": "Noi dung."})
        assert response.status_code == 422, repr(motion)


def test_evaluate_round_blank_motion_returns_422():
    for motion in _BLANK_MOTIONS:
        assert client.post("/evaluate/round", json=_round_payload(motion)).status_code == 422, repr(motion)


def test_evaluate_session_blank_motion_returns_422():
    for motion in _BLANK_MOTIONS:
        body = {"motion": motion, "side": "pro", "rounds": [_round_result_dict("v2_4x25")]}
        assert client.post("/evaluate/session", json=body).status_code == 422, repr(motion)


# ---------------------------------------------------------------------------
# [EVA-34] Session tra 422 (message ro rang) khi cac round khac scoring_version
# ---------------------------------------------------------------------------
def test_evaluate_session_mixed_scoring_versions_returns_422_with_clear_message():
    body = {"motion": "THBT mang xa hoi", "side": "pro", "rounds": [_round_result_dict("v1_5x20"), _round_result_dict("v2_4x25")]}

    response = client.post("/evaluate/session", json=body)

    assert response.status_code == 422
    message = response.json()["detail"][0]["msg"]
    assert "scoring_version khac nhau" in message
    assert "rounds[0]=v1_5x20" in message and "rounds[1]=v2_4x25" in message


def test_openapi_describes_motion_and_session_rounds_constraints():
    schemas = client.get("/openapi.json").json()["components"]["schemas"]

    for name in ("ArgumentEvaluationRequest", "RoundEvaluationRequest", "SessionEvaluationRequest"):
        motion = schemas[name]["properties"]["motion"]
        assert motion["minLength"] == 1
        assert "khong duoc rong" in motion["description"]
    rounds = schemas["SessionEvaluationRequest"]["properties"]["rounds"]["description"]
    assert "scoring_version" in rounds and "422" in rounds
