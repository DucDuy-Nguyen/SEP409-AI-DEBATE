"""
Hau kiem loi van (app/services/text_guard.py): tu cam (B4) va giong criteria_summary theo diem trung binh (A3).
Diem so khong bao gio doi. FakeLLMClient, khong goi API that.
"""
import json
import os

import pytest

os.environ.setdefault("OPENAI_API_KEY", "sk-test-placeholder-not-real")

from app.prompts.session_prompt import build_session_evaluation_prompt, criterion_averages
from app.schemas import (
    CriterionScore,
    CriterionSummary,
    DebateSide,
    DebateStage,
    RoundEvaluationResult,
    SessionEvaluationRequest,
    SessionEvaluationResult,
)
from app.services import text_guard
from app.services.llm_client import LLMClient
from app.services.session_evaluator import evaluate_session
from app.services.text_guard import banned_terms, guard_texts, replace_banned, tone_issue

NAMES = ["Logic", "Evidence", "Relevance", "Structure", "Persuasiveness"]


class FakeLLMClient(LLMClient):
    def __init__(self, responses: list[str]):
        self._responses = list(responses)
        self.calls: list[tuple[str, str]] = []

    def generate(self, system_prompt: str, user_prompt: str) -> str:
        self.calls.append((system_prompt, user_prompt))
        if not self._responses:
            raise RuntimeError("FakeLLMClient: het response")
        return self._responses.pop(0)


@pytest.fixture
def audit(monkeypatch):
    records = []
    monkeypatch.setattr(text_guard, "record_llm_attempt", lambda *a: records.append(a))
    return records


def _rewrite(items: dict[str, str]) -> str:
    return json.dumps({"items": [{"id": k, "text": v} for k, v in items.items()]}, ensure_ascii=False)


def _round(stage: DebateStage, scores: list[int], note: str = "Ban giu vung lap truong.") -> RoundEvaluationResult:
    criteria = [CriterionScore(name=n, score=s, reasoning=f"Nhan xet {n} vong {stage.value}.") for n, s in zip(NAMES, scores)]
    return RoundEvaluationResult(stage=stage, round_score=7.0, criteria=criteria, consistency_note=note)


def _session_request() -> SessionEvaluationRequest:
    # Phe Phan doi phien 171: Logic 3/1/4, Evidence 2/1/3, Relevance 4/2/5, Structure 3/2/5, Persuasiveness 3/1/4
    return SessionEvaluationRequest(
        motion="Hoc sinh nen duoc dung ChatGPT",
        side=DebateSide.CON,
        rounds=[
            _round(DebateStage.OPENING, [3, 2, 4, 3, 3]),
            _round(DebateStage.REBUTTAL, [1, 1, 2, 2, 1]),
            _round(DebateStage.CLOSING, [4, 3, 5, 5, 4]),
        ],
    )


# ---------------- tu cam (B4) ----------------


@pytest.mark.parametrize("text,found", [
    ("Learner đưa ra lập luận hợp lý.", ["Learner"]),
    ("Dùng claim‑reason‑example và why‑because‑so.", ["why‑because‑so", "claim", "reason", "example"]),
    ("Thiếu Rebuttal và examples cụ thể.", ["examples", "Rebuttal"]),
    ("Bạn đưa ra lý do rõ ràng; phần phản biện tốt.", []),
    ("Reasonable nhưng không phải từ cấm.", []),  # chi bat ca tu, khong bat mot phan tu
    ("Bạn duy trì relevance cao nhưng thiếu Evidence.", ["Evidence", "relevance"]),
    ("Logic chặt chẽ, con số rõ.", []),  # "Logic" la tu muon; "con" la tu tieng Viet
])
def test_banned_terms_detection(text, found):
    assert banned_terms(text) == found


def test_replace_banned_keeps_capitalisation():
    assert replace_banned("Learner dùng claim‑reason‑example; learner cần why-because-so.") == (
        "Bạn dùng luận điểm‑lý do‑ví dụ; bạn cần Vì sao – Bởi vì – Cho nên."
    )


# ---------------- giong theo diem (A3) ----------------


@pytest.mark.parametrize("note,score,bad", [
    ("Tính thuyết phục ở mức cao nhờ đề xuất cân bằng.", 2.7, True),  # 2.5-3.4 ma khong neu diem thieu
    ("Bạn đưa ra lập luận hợp lý.", 2.0, True),  # duoi 2.5: cau dau khong neu ly do bi tru
    ("Bạn chưa đưa bằng chứng ở vòng phản biện, dù vòng kết luận có dẫn UNESCO.", 2.0, False),
    ("Vòng phản biện thiếu lập luận; các vòng khác tốt.", 2.0, False),
    ("Lập luận ở vòng kết luận hợp lý, nhưng vòng phản biện chưa có chuỗi suy luận.", 2.7, False),
    ("Tính liên quan rất tốt, bám sát đề tài.", 3.7, True),  # tu 3.5 thieu diem co the lam tot hon
    ("Tính liên quan tốt; có thể phản biện sát hơn ở vòng 2.", 3.7, False),
    ("Tính thuyết phục chưa cao vì thiếu dẫn chứng.", 2.0, False),  # "Tính thuyết phục" la ten tieu chi
    ("Bạn đưa ra luận điểm rõ ràng, dù còn một số chỗ lỏng lẻo.", 4.0, False),
])
def test_tone_issue(note, score, bad):
    assert (tone_issue(note, score) is not None) is bad


# ---------------- guard_texts ----------------


def _summary_result(notes: dict[str, tuple[float, str]], **extra) -> SessionEvaluationResult:
    return SessionEvaluationResult(
        overall_score=6.0, stage_breakdown={}, progress_trend=extra.get("trend", "Bạn tiến bộ ở vòng cuối."),
        overall_strengths=extra.get("strengths", []),
        criteria_summary=[CriterionSummary(name=n, score=s, note=t) for n, (s, t) in notes.items()],
    )


def _tone(result: SessionEvaluationResult) -> dict:
    return {("criteria_summary", i, "note"): c.score for i, c in enumerate(result.criteria_summary)}


def test_nothing_to_fix_makes_no_call(audit):
    result = _summary_result({"Logic": (2.7, "Lập luận vòng cuối hợp lý, nhưng vòng phản biện chưa có lập luận.")})
    client = FakeLLMClient([])
    assert guard_texts(result, client, "session_rewrite", _tone(result)) is result
    assert client.calls == [] and audit == []


def test_bad_tone_and_banned_word_are_rewritten_once_and_logged(audit):
    result = _summary_result(
        {"Persuasiveness": (2.7, "Thuyết phục ở mức cao nhờ đề xuất cân bằng.")},
        strengths=["Learner giữ quan điểm nhất quán."],
    )
    fixed = {
        "0": "Bạn giữ quan điểm nhất quán.",
        "1": "Vòng kết luận thuyết phục nhờ đề xuất cân bằng, nhưng vòng phản biện chưa có lập luận.",
    }
    client = FakeLLMClient([_rewrite(fixed)])

    out = guard_texts(result, client, "session_rewrite", _tone(result))

    assert len(client.calls) == 1
    assert out.overall_strengths == [fixed["0"]]
    assert out.criteria_summary[0].note == fixed["1"]
    assert out.criteria_summary[0].score == 2.7  # diem khong doi
    assert [a[0] for a in audit] == ["session_rewrite"]  # ghi eval_audit voi nhan rieng
    asks = json.loads(client.calls[0][1])["items"]
    assert "Learner" in asks[0]["yeu_cau"] and "2.5-3.4" in asks[1]["yeu_cau"]


def test_banned_word_left_after_rewrite_is_replaced(audit):
    result = _summary_result({}, trend="Learner tiến bộ dần qua các vòng.")
    client = FakeLLMClient([_rewrite({"0": "Learner vẫn tiến bộ dần qua các vòng."})])

    out = guard_texts(result, client, "session_rewrite")

    assert out.progress_trend == "Bạn vẫn tiến bộ dần qua các vòng."
    assert len(client.calls) == 1  # dung 1 lan sinh lai


def test_failed_rewrite_falls_back_without_breaking_the_result(audit):
    result = _summary_result({"Logic": (2.0, "Bạn đưa ra lập luận hợp lý.")}, trend="Learner tiến bộ.")
    client = FakeLLMClient(["khong phai json"])

    out = guard_texts(result, client, "session_rewrite", _tone(result))

    assert out.progress_trend == "Bạn tiến bộ."
    assert out.criteria_summary[0].note == "Bạn đưa ra lập luận hợp lý."  # giong sai van giu, chi log
    assert audit[0][-1] is not None  # loi parse duoc ghi vao audit


def test_criterion_names_are_never_touched(audit):
    # "Evidence" trong field name la quy uoc ky thuat, khong phai loi van
    result = RoundEvaluationResult(
        stage=DebateStage.OPENING, round_score=7.0, consistency_note="Bạn nhất quán.",
        criteria=[CriterionScore(name="Evidence", score=3, reasoning="Có ví dụ nhưng chưa có số liệu.")],
    )
    client = FakeLLMClient([])
    assert guard_texts(result, client, "round_rewrite") is result and client.calls == []


# ---------------- criteria_summary cua Session (A2) ----------------


def test_criterion_averages_match_the_fe_rounding():
    assert criterion_averages(_session_request()) == {
        "Logic": 2.7, "Evidence": 2.0, "Relevance": 3.7, "Structure": 3.3, "Persuasiveness": 2.7,
    }


def test_session_prompt_gets_scores_and_round_notes_of_every_criterion():
    _, user_prompt = build_session_evaluation_prompt(_session_request())
    assert "- Persuasiveness (Tính thuyết phục): trung binh 2.7/5" in user_prompt
    assert "+ Phan bien 1/5: Nhan xet Logic vong rebuttal." in user_prompt


def _session_payload(notes: dict[str, str] | None) -> str:
    payload = {
        "progress_trend": "Bạn giảm sút ở vòng phản biện rồi hồi phục ở vòng kết luận.",
        "overall_strengths": ["Giữ quan điểm nhất quán."],
        "overall_weaknesses": ["Vòng phản biện chưa có lập luận."],
        "overall_suggestions": ["Chuẩn bị sẵn 2 ý phản biện."],
    }
    if notes is not None:
        payload["criteria_summary"] = [{"name": n, "note": t} for n, t in notes.items()]
    return json.dumps(payload, ensure_ascii=False)


GOOD_NOTES = {
    "Logic": "Vòng kết luận có chuỗi suy luận, nhưng vòng phản biện chưa đưa ra lập luận nào.",
    "Evidence": "Bạn thiếu số liệu ở mở đầu và phản biện; chỉ vòng kết luận có dẫn UNESCO.",
    "Relevance": "Các ý bám sát đề tài; có thể phản biện trực tiếp hơn ở vòng phản biện.",
    "Structure": "Cấu trúc vòng kết luận rõ, nhưng vòng phản biện thiếu phần triển khai.",
    "Persuasiveness": "Vòng kết luận thuyết phục, nhưng vòng phản biện chưa có lý lẽ.",
}


def test_session_returns_criteria_summary_with_code_scores(audit):
    client = FakeLLMClient([_session_payload(GOOD_NOTES)])

    result = evaluate_session(_session_request(), llm_client=client)

    assert [(c.name, c.score) for c in result.criteria_summary] == [
        ("Logic", 2.7), ("Evidence", 2.0), ("Relevance", 3.7), ("Structure", 3.3), ("Persuasiveness", 2.7),
    ]
    assert len(client.calls) == 1 and audit == []


@pytest.mark.parametrize("notes,kept", [
    (None, []),
    ({"Structure": GOOD_NOTES["Structure"], "Logic": GOOD_NOTES["Logic"], "Khac": "ten la"}, ["Logic", "Structure"]),
])
def test_missing_or_partial_criteria_summary_keeps_only_valid_criteria(notes, kept, audit):
    result = evaluate_session(_session_request(), llm_client=FakeLLMClient([_session_payload(notes)]))
    assert [c.name for c in result.criteria_summary] == kept  # thu tu RUBRIC
    assert result.progress_trend  # bao cao Session van tra ve


def test_session_summary_with_wrong_tone_is_rewritten_once(audit):
    notes = {**GOOD_NOTES, "Persuasiveness": "Lập luận của bạn thuyết phục ở mức cao nhờ đề xuất cân bằng."}
    fixed = "Vòng kết luận thuyết phục nhờ đề xuất cân bằng, nhưng vòng phản biện chưa có lý lẽ nào."
    client = FakeLLMClient([_session_payload(notes), _rewrite({"0": fixed})])

    result = evaluate_session(_session_request(), llm_client=client)

    assert result.criteria_summary[4].note == fixed and result.criteria_summary[4].score == 2.7
    assert len(client.calls) == 2 and [a[0] for a in audit] == ["session_rewrite"]


def test_rewrite_also_asks_to_translate_english_labels_in_the_same_text(audit):
    result = _summary_result({}, strengths=["Learner có Relevance cao với phe Pro."], trend="Bạn tiến bộ ở phe Con.")
    client = FakeLLMClient([_rewrite({"0": "Bạn có tính liên quan cao với phe Ủng hộ."})])

    out = guard_texts(result, client, "session_rewrite")

    asks = json.loads(client.calls[0][1])["items"]
    assert len(asks) == 1  # "phe Con" mot minh khong goi sinh lai
    assert "Pro" in asks[0]["yeu_cau"] and "Relevance" in asks[0]["yeu_cau"]  # Relevance: tu cam; Pro: nhac kem
    assert out.overall_strengths == ["Bạn có tính liên quan cao với phe Ủng hộ."]
    assert out.progress_trend == "Bạn tiến bộ ở phe Con."


def test_non_string_name_in_criteria_summary_does_not_break_the_session(audit):
    payload = json.loads(_session_payload(GOOD_NOTES))
    payload["criteria_summary"].append({"name": ["Logic"], "note": "ten khong phai chuoi"})
    result = evaluate_session(_session_request(), llm_client=FakeLLMClient([json.dumps(payload, ensure_ascii=False)]))
    assert [c.name for c in result.criteria_summary] == NAMES


def test_guard_error_returns_the_result_untouched(audit, monkeypatch):
    def boom(*a):
        raise ValueError("loi bat ngo")
    monkeypatch.setattr(text_guard, "_guard", boom)
    result = _summary_result({}, trend="Learner tiến bộ.")
    assert guard_texts(result, FakeLLMClient([]), "session_rewrite") is result


def test_con_is_never_hinted_as_a_side_label(audit):
    result = _summary_result({}, strengths=["Con người cần tự suy nghĩ, learner nói vậy."])
    client = FakeLLMClient([_rewrite({"0": "Con người cần tự suy nghĩ, bạn nói vậy."})])
    guard_texts(result, client, "session_rewrite")
    assert "Con" not in json.loads(client.calls[0][1])["items"][0]["yeu_cau"]


def test_coaching_priority_detail_is_guarded(audit):
    from tests.test_priority_coaching import _argument_request
    from tests.test_coaching import _payload
    from app.services.coaching import coach_argument

    payload = _payload(["Logic", "Evidence", "Structure"])
    payload["focus_criteria"][0]["priority_detail"] = {
        "where_to_fix": "Câu mở đầu thiếu claim.", "drill": "Viết 3 câu.", "checklist": ["Có lý do chưa?", "Có ví dụ chưa?"],
    }
    client = FakeLLMClient([json.dumps(payload, ensure_ascii=False), _rewrite({"0": "Câu mở đầu thiếu luận điểm."})])

    result = coach_argument(_argument_request([5, 1, 4, 2, 3], "logic"), llm_client=client)

    assert result.focus_criteria[0].priority_detail.where_to_fix == "Câu mở đầu thiếu luận điểm."
    assert [a[0] for a in audit] == ["coaching_rewrite"]
