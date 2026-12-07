"""
Unit test cho Report 5 (template Report5_Unit_Test) - AI Evaluator Service.

Moi test case co ma UTCIDxx khop voi sheet tuong ung trong file Excel.
Ket qua mong doi (expected) duoc viet tu dac ta trong docstring/BR (4 tieu chi x 25%,
luat dieu chinh Evidence, ...), KHONG lay tu output cua code.

Chay:  python -m pytest tests/test_ut_report5.py -v
"""
import pytest
from pydantic import ValidationError

from app.rag.chunker import chunk_text
from app.schemas import CriterionScore
from app.services.evidence_evaluator import adjust_evidence
from app.services.json_utils import EvaluationParseError, call_llm_with_retry, extract_json
from app.services.scoring import compute_weighted_score

RAISES = "raises"
RETURNS = "returns"


# ---------------------------------------------------------------- helpers
def _criteria(logic, evidence, relevance, structure, persuasiveness, names=None):
    names = names or ["Logic", "Evidence", "Relevance", "Structure", "Persuasiveness"]
    scores = [logic, evidence, relevance, structure, persuasiveness]
    return [CriterionScore(name=n, score=s, reasoning="ly do") for n, s in zip(names, scores)]


class FakeLLM:
    """generate_fn gia: tra lan luot cac output trong `outputs`, ghi lai prompt da nhan."""

    def __init__(self, outputs):
        self.outputs = list(outputs)
        self.prompts = []

    def __call__(self, prompt):
        self.prompts.append(prompt)
        item = self.outputs.pop(0)
        if isinstance(item, Exception):
            raise item
        return item


def _build_ok(parsed, raw):
    if "score" not in parsed:
        raise TypeError("thieu field score")
    return parsed


def _build_flaky(fail_with):
    """build_result_fn loi o lan dau (fail_with), lan sau tra ket qua."""
    state = {"n": 0}

    def build(parsed, raw):
        state["n"] += 1
        if state["n"] == 1:
            raise fail_with
        return parsed

    return build


def _validation_error():
    try:
        CriterionScore(name="Logic", score=9, reasoning="x")
    except ValidationError as e:
        return e


def _retry(outputs, max_attempts=2, build=_build_ok):
    llm = FakeLLM(outputs)
    result = call_llm_with_retry(llm, "system", "user", build, max_attempts=max_attempts)
    return {"result": result, "calls": len(llm.prompts), "reminded": "[NHAC LAI]" in llm.prompts[-1]}


def _retry_calls(outputs, max_attempts=2, build=_build_ok, exc=EvaluationParseError):
    """Cho truong hop nem loi: tra so lan goi LLM truoc khi loi."""
    llm = FakeLLM(outputs)
    with pytest.raises(exc):
        call_llm_with_retry(llm, "system", "user", build, max_attempts=max_attempts)
    return len(llm.prompts)


S1, S2, S3, S4, S5 = "Câu một.", "Câu hai.", "Câu ba.", "Câu bốn.", "Câu năm."
VALID = '{"score": 4}'


# ---------------------------------------------------------------- cases
# Moi case: id, type (N/A/B), inputs {nhom dieu kien: gia tri hien thi}, call, kind, expected
CASES = {
    "compute_weighted_score": [
        dict(id="UTCID01", type="B", inputs={"Logic": "5", "Evidence": "5", "Relevance": "5", "Structure": "5", "Persuasiveness": "5"},
             call=lambda: compute_weighted_score(_criteria(5, 5, 5, 5, 5)), kind=RETURNS, expected=10.0),
        dict(id="UTCID02", type="B", inputs={"Logic": "1", "Evidence": "1", "Relevance": "1", "Structure": "1", "Persuasiveness": "1"},
             call=lambda: compute_weighted_score(_criteria(1, 1, 1, 1, 1)), kind=RETURNS, expected=2.0),
        dict(id="UTCID03", type="N", inputs={"Logic": "4", "Evidence": "3", "Relevance": "5", "Structure": "2", "Persuasiveness": "5"},
             call=lambda: compute_weighted_score(_criteria(4, 3, 5, 2, 5)), kind=RETURNS, expected=7.0),
        dict(id="UTCID04", type="N", inputs={"Logic": "3", "Evidence": "3", "Relevance": "3", "Structure": "3", "Persuasiveness": "1"},
             call=lambda: compute_weighted_score(_criteria(3, 3, 3, 3, 1)), kind=RETURNS, expected=6.0),
        dict(id="UTCID05", type="N", inputs={"Logic": "3", "Evidence": "3", "Relevance": "3", "Structure": "3", "Persuasiveness": "5"},
             call=lambda: compute_weighted_score(_criteria(3, 3, 3, 3, 5)), kind=RETURNS, expected=6.0),
        dict(id="UTCID06", type="N", inputs={"Logic": "5", "Evidence": "4", "Relevance": "4", "Structure": "4", "Persuasiveness": "3"},
             call=lambda: compute_weighted_score(_criteria(5, 4, 4, 4, 3)), kind=RETURNS, expected=8.5),
        dict(id="UTCID07", type="N", inputs={"Logic": "2", "Evidence": "3", "Relevance": "3", "Structure": "3", "Persuasiveness": "3"},
             call=lambda: compute_weighted_score(_criteria(2, 3, 3, 3, 3)), kind=RETURNS, expected=5.5),
        dict(id="UTCID08", type="N", inputs={"Logic": "1", "Evidence": "5", "Relevance": "1", "Structure": "5", "Persuasiveness": "3"},
             call=lambda: compute_weighted_score(_criteria(1, 5, 1, 5, 3)), kind=RETURNS, expected=6.0),
        dict(id="UTCID09", type="B", inputs={"Logic": "1", "Evidence": "1", "Relevance": "1", "Structure": "2", "Persuasiveness": "5"},
             call=lambda: compute_weighted_score(_criteria(1, 1, 1, 2, 5)), kind=RETURNS, expected=2.5),
        dict(id="UTCID10", type="N", inputs={"Criteria list": "Đủ 5 tiêu chí, đảo thứ tự", "Logic": "4", "Evidence": "3", "Relevance": "5", "Structure": "2", "Persuasiveness": "5"},
             call=lambda: compute_weighted_score(list(reversed(_criteria(4, 3, 5, 2, 5)))), kind=RETURNS, expected=7.0),
        dict(id="UTCID11", type="A", inputs={"Criteria list": "Thiếu Persuasiveness (4 tiêu chí)"},
             call=lambda: compute_weighted_score(_criteria(3, 3, 3, 3, 3)[:4]), kind=RAISES, expected=EvaluationParseError),
        dict(id="UTCID12", type="A", inputs={"Criteria list": "Trùng tên Logic"},
             call=lambda: compute_weighted_score(_criteria(3, 3, 3, 3, 3, names=["Logic", "Logic", "Relevance", "Structure", "Persuasiveness"])),
             kind=RAISES, expected=EvaluationParseError),
        dict(id="UTCID13", type="A", inputs={"Criteria list": "Sai tên (\"logic\" chữ thường)"},
             call=lambda: compute_weighted_score(_criteria(3, 3, 3, 3, 3, names=["logic", "Evidence", "Relevance", "Structure", "Persuasiveness"])),
             kind=RAISES, expected=EvaluationParseError),
        dict(id="UTCID14", type="A", inputs={"Criteria list": "Rỗng []"},
             call=lambda: compute_weighted_score([]), kind=RAISES, expected=EvaluationParseError),
        dict(id="UTCID15", type="A", inputs={"Criteria list": "Thừa tiêu chí thứ 6 (Clarity)"},
             call=lambda: compute_weighted_score(_criteria(3, 3, 3, 3, 3) + [CriterionScore(name="Clarity", score=3, reasoning="x")]),
             kind=RAISES, expected=EvaluationParseError),
    ],
    "adjust_evidence": [
        dict(id="UTCID01", type="N", inputs={"base": "3", "labels": "[] (không có claim)", "bonus": "False"},
             call=lambda: adjust_evidence(3, [])[0], kind=RETURNS, expected=3),
        dict(id="UTCID02", type="N", inputs={"base": "3", "labels": "[S, S]", "bonus": "False"},
             call=lambda: adjust_evidence(3, ["SUPPORTED", "SUPPORTED"], False)[0], kind=RETURNS, expected=3),
        dict(id="UTCID03", type="N", inputs={"base": "3", "labels": "[S, S]", "bonus": "True"},
             call=lambda: adjust_evidence(3, ["SUPPORTED", "SUPPORTED"], True)[0], kind=RETURNS, expected=4),
        dict(id="UTCID04", type="B", inputs={"base": "5", "labels": "[S, S]", "bonus": "True"},
             call=lambda: adjust_evidence(5, ["SUPPORTED", "SUPPORTED"], True)[0], kind=RETURNS, expected=5),
        dict(id="UTCID05", type="B", inputs={"base": "3", "labels": "[S, NF] (n_s = n/2)", "bonus": "True"},
             call=lambda: adjust_evidence(3, ["SUPPORTED", "NOT_FOUND"], True)[0], kind=RETURNS, expected=4),
        dict(id="UTCID06", type="N", inputs={"base": "3", "labels": "[S, NF, NF] (n_s < n/2)", "bonus": "True"},
             call=lambda: adjust_evidence(3, ["SUPPORTED", "NOT_FOUND", "NOT_FOUND"], True)[0], kind=RETURNS, expected=3),
        dict(id="UTCID07", type="N", inputs={"base": "4", "labels": "[NF, NF, NF]", "bonus": "False"},
             call=lambda: adjust_evidence(4, ["NOT_FOUND"] * 3)[0], kind=RETURNS, expected=4),
        dict(id="UTCID08", type="N", inputs={"base": "5", "labels": "[C]", "bonus": "False"},
             call=lambda: adjust_evidence(5, ["CONTRADICTED"])[0], kind=RETURNS, expected=2),
        dict(id="UTCID09", type="N", inputs={"base": "5", "labels": "[C, S, S] (n_c < n/2)", "bonus": "False"},
             call=lambda: adjust_evidence(5, ["CONTRADICTED", "SUPPORTED", "SUPPORTED"])[0], kind=RETURNS, expected=3),
        dict(id="UTCID10", type="B", inputs={"base": "3", "labels": "[C, S] (n_c = n/2)", "bonus": "False"},
             call=lambda: adjust_evidence(3, ["CONTRADICTED", "SUPPORTED"])[0], kind=RETURNS, expected=1),
        dict(id="UTCID11", type="B", inputs={"base": "1", "labels": "[C, C]", "bonus": "False"},
             call=lambda: adjust_evidence(1, ["CONTRADICTED", "CONTRADICTED"])[0], kind=RETURNS, expected=1),
        dict(id="UTCID12", type="N", inputs={"base": "4", "labels": "[CF, CF]", "bonus": "False"},
             call=lambda: adjust_evidence(4, ["CONFLICTING", "CONFLICTING"])[0], kind=RETURNS, expected=4),
        dict(id="UTCID13", type="N", inputs={"base": "4", "labels": "[CF, C, S, S]", "bonus": "False"},
             call=lambda: adjust_evidence(4, ["CONFLICTING", "CONTRADICTED", "SUPPORTED", "SUPPORTED"])[0], kind=RETURNS, expected=3),
        dict(id="UTCID14", type="A", inputs={"base": "5", "labels": "[C, S]", "bonus": "True"},
             call=lambda: adjust_evidence(5, ["CONTRADICTED", "SUPPORTED"], True)[0], kind=RETURNS, expected=2),
        dict(id="UTCID15", type="B", inputs={"base": "1", "labels": "[S]", "bonus": "True"},
             call=lambda: adjust_evidence(1, ["SUPPORTED"], True)[0], kind=RETURNS, expected=2),
    ],
    "extract_json": [
        dict(id="UTCID01", type="N", inputs={"raw_text": "'{\"a\": 1}'"},
             call=lambda: extract_json('{"a": 1}'), kind=RETURNS, expected={"a": 1}),
        dict(id="UTCID02", type="N", inputs={"raw_text": "Fence ```json ... ```"},
             call=lambda: extract_json('```json\n{"a": 1}\n```'), kind=RETURNS, expected={"a": 1}),
        dict(id="UTCID03", type="N", inputs={"raw_text": "Fence ``` ... ``` (không ghi json)"},
             call=lambda: extract_json('```\n{"a": 1}\n```'), kind=RETURNS, expected={"a": 1}),
        dict(id="UTCID04", type="N", inputs={"raw_text": "Text thừa trước/sau JSON"},
             call=lambda: extract_json('Kết quả: {"a": 1} xong.'), kind=RETURNS, expected={"a": 1}),
        dict(id="UTCID05", type="N", inputs={"raw_text": "Khoảng trắng/xuống dòng 2 đầu"},
             call=lambda: extract_json('  \n {"a": 1} \n '), kind=RETURNS, expected={"a": 1}),
        dict(id="UTCID06", type="N", inputs={"raw_text": "JSON lồng nhau"},
             call=lambda: extract_json('{"a": {"b": [1, 2]}}'), kind=RETURNS, expected={"a": {"b": [1, 2]}}),
        dict(id="UTCID07", type="N", inputs={"raw_text": "Chuỗi tiếng Việt có dấu"},
             call=lambda: extract_json('{"reasoning": "Lập luận chặt chẽ"}'), kind=RETURNS, expected={"reasoning": "Lập luận chặt chẽ"}),
        dict(id="UTCID08", type="B", inputs={"raw_text": "'{}' (object rỗng)"},
             call=lambda: extract_json("{}"), kind=RETURNS, expected={}),
        dict(id="UTCID09", type="B", inputs={"raw_text": "Fence mở nhưng không đóng"},
             call=lambda: extract_json('```json\n{"a": 1}'), kind=RETURNS, expected={"a": 1}),
        dict(id="UTCID10", type="A", inputs={"raw_text": "'' (chuỗi rỗng)"},
             call=lambda: extract_json(""), kind=RAISES, expected=EvaluationParseError),
        dict(id="UTCID11", type="A", inputs={"raw_text": "Chỉ có text, không có JSON"},
             call=lambda: extract_json("không có json"), kind=RAISES, expected=EvaluationParseError),
        dict(id="UTCID12", type="A", inputs={"raw_text": "JSON bị cắt cụt '{\"a\": 1'"},
             call=lambda: extract_json('{"a": 1'), kind=RAISES, expected=EvaluationParseError),
        dict(id="UTCID13", type="A", inputs={"raw_text": "Dấu phẩy thừa '{\"a\": 1,}'"},
             call=lambda: extract_json('{"a": 1,}'), kind=RAISES, expected=EvaluationParseError),
        dict(id="UTCID14", type="A", inputs={"raw_text": "2 object nối bằng text"},
             call=lambda: extract_json('{"a": 1} và {"b": 2}'), kind=RAISES, expected=EvaluationParseError),
        dict(id="UTCID15", type="A", inputs={"raw_text": "Mảng JSON '[1, 2, 3]' (không phải object)"},
             call=lambda: extract_json("[1, 2, 3]"), kind=RAISES, expected=EvaluationParseError),
    ],
    "chunk_text": [
        dict(id="UTCID01", type="N", inputs={"text": "5 câu", "sentences_per_chunk": "3", "overlap": "1"},
             call=lambda: chunk_text(" ".join([S1, S2, S3, S4, S5]), 3, 1), kind=RETURNS,
             expected=[f"{S1} {S2} {S3}", f"{S3} {S4} {S5}"]),
        dict(id="UTCID02", type="N", inputs={"text": "3 câu", "sentences_per_chunk": "3", "overlap": "1"},
             call=lambda: chunk_text(" ".join([S1, S2, S3])), kind=RETURNS, expected=[f"{S1} {S2} {S3}"]),
        dict(id="UTCID03", type="N", inputs={"text": "4 câu", "sentences_per_chunk": "3", "overlap": "1"},
             call=lambda: chunk_text(" ".join([S1, S2, S3, S4]), 3, 1), kind=RETURNS,
             expected=[f"{S1} {S2} {S3}", f"{S3} {S4}"]),
        dict(id="UTCID04", type="B", inputs={"text": "'' (rỗng)", "sentences_per_chunk": "3", "overlap": "1"},
             call=lambda: chunk_text(""), kind=RETURNS, expected=[]),
        dict(id="UTCID05", type="B", inputs={"text": "Chỉ khoảng trắng/xuống dòng", "sentences_per_chunk": "3", "overlap": "1"},
             call=lambda: chunk_text("   \n  "), kind=RETURNS, expected=[]),
        dict(id="UTCID06", type="B", inputs={"text": "1 câu", "sentences_per_chunk": "3", "overlap": "1"},
             call=lambda: chunk_text(S1), kind=RETURNS, expected=[S1]),
        dict(id="UTCID07", type="B", inputs={"text": "3 câu", "sentences_per_chunk": "1", "overlap": "0"},
             call=lambda: chunk_text(" ".join([S1, S2, S3]), 1, 0), kind=RETURNS, expected=[S1, S2, S3]),
        dict(id="UTCID08", type="N", inputs={"text": "Số thập phân 3.5", "sentences_per_chunk": "1", "overlap": "0"},
             call=lambda: chunk_text("Tỉ lệ là 3.5 phần trăm. Câu hai.", 1, 0), kind=RETURNS,
             expected=["Tỉ lệ là 3.5 phần trăm.", "Câu hai."]),
        dict(id="UTCID09", type="N", inputs={"text": "Số 1.000.000", "sentences_per_chunk": "1", "overlap": "0"},
             call=lambda: chunk_text("Có 1.000.000 người tham gia.", 1, 0), kind=RETURNS, expected=["Có 1.000.000 người tham gia."]),
        dict(id="UTCID10", type="N", inputs={"text": "Viết tắt \"TP.\"", "sentences_per_chunk": "1", "overlap": "0"},
             call=lambda: chunk_text("TP. HCM có 9 triệu dân. Hà Nội có 8 triệu dân.", 1, 0), kind=RETURNS,
             expected=["TP. HCM có 9 triệu dân.", "Hà Nội có 8 triệu dân."]),
        dict(id="UTCID11", type="N", inputs={"text": "Tên viết tắt \"Nguyễn V. An\"", "sentences_per_chunk": "1", "overlap": "0"},
             call=lambda: chunk_text("Ông Nguyễn V. An phát biểu. Xong.", 1, 0), kind=RETURNS,
             expected=["Ông Nguyễn V. An phát biểu.", "Xong."]),
        dict(id="UTCID12", type="N", inputs={"text": "2 dòng không dấu câu", "sentences_per_chunk": "1", "overlap": "0"},
             call=lambda: chunk_text("Dòng một\nDòng hai", 1, 0), kind=RETURNS, expected=["Dòng một", "Dòng hai"]),
        dict(id="UTCID13", type="A", inputs={"text": "3 câu", "sentences_per_chunk": "0", "overlap": "0"},
             call=lambda: chunk_text(S1, 0, 0), kind=RAISES, expected=ValueError),
        dict(id="UTCID14", type="B", inputs={"text": "3 câu", "sentences_per_chunk": "3", "overlap": "3 (= sentences_per_chunk)"},
             call=lambda: chunk_text(S1, 3, 3), kind=RAISES, expected=ValueError),
        dict(id="UTCID15", type="A", inputs={"text": "3 câu", "sentences_per_chunk": "3", "overlap": "-1"},
             call=lambda: chunk_text(S1, 3, -1), kind=RAISES, expected=ValueError),
    ],
    "call_llm_with_retry": [
        dict(id="UTCID01", type="N", inputs={"LLM output": "Lần 1 JSON hợp lệ", "max_attempts": "2"},
             call=lambda: _retry([VALID]), kind=RETURNS, expected={"result": {"score": 4}, "calls": 1, "reminded": False}),
        dict(id="UTCID02", type="N", inputs={"LLM output": "Lần 1 JSON trong fence ```json", "max_attempts": "2"},
             call=lambda: _retry(["```json\n" + VALID + "\n```"]), kind=RETURNS, expected={"result": {"score": 4}, "calls": 1, "reminded": False}),
        dict(id="UTCID03", type="N", inputs={"LLM output": "Lần 1 không phải JSON, lần 2 hợp lệ", "max_attempts": "2"},
             call=lambda: _retry(["xin lỗi", VALID]), kind=RETURNS, expected={"result": {"score": 4}, "calls": 2, "reminded": True}),
        dict(id="UTCID04", type="N", inputs={"LLM output": "Lần 1 sai schema (ValidationError), lần 2 hợp lệ", "max_attempts": "2"},
             call=lambda: _retry([VALID, VALID], build=_build_flaky(_validation_error())), kind=RETURNS,
             expected={"result": {"score": 4}, "calls": 2, "reminded": True}),
        dict(id="UTCID05", type="N", inputs={"LLM output": "Lần 1 thiếu field (TypeError), lần 2 hợp lệ", "max_attempts": "2"},
             call=lambda: _retry(['{"x": 1}', VALID]), kind=RETURNS, expected={"result": {"score": 4}, "calls": 2, "reminded": True}),
        dict(id="UTCID06", type="A", inputs={"LLM output": "Cả 2 lần không phải JSON", "max_attempts": "2"},
             call=lambda: _retry_calls(["abc", "def"]), kind=RETURNS, expected=2),
        dict(id="UTCID07", type="A", inputs={"LLM output": "Cả 2 lần thiếu field (TypeError)", "max_attempts": "2"},
             call=lambda: _retry_calls(['{"x": 1}', '{"x": 2}']), kind=RETURNS, expected=2),
        dict(id="UTCID08", type="A", inputs={"LLM output": "generate_fn nem RuntimeError (lỗi mạng)", "max_attempts": "2"},
             call=lambda: _retry_calls([RuntimeError("network"), VALID], exc=RuntimeError), kind=RETURNS, expected=1),
        dict(id="UTCID09", type="B", inputs={"LLM output": "Lần 1 không phải JSON", "max_attempts": "1"},
             call=lambda: _retry_calls(["abc", VALID], max_attempts=1), kind=RETURNS, expected=1),
        dict(id="UTCID10", type="B", inputs={"LLM output": "2 lần lỗi, lần 3 hợp lệ", "max_attempts": "3"},
             call=lambda: _retry(["a", "b", VALID], max_attempts=3), kind=RETURNS, expected={"result": {"score": 4}, "calls": 3, "reminded": True}),
        dict(id="UTCID11", type="B", inputs={"LLM output": "(không gọi)", "max_attempts": "0"},
             call=lambda: _retry_calls([VALID], max_attempts=0), kind=RETURNS, expected=0),
    ],
}

ALL = [(fn, c) for fn, cases in CASES.items() for c in cases]


@pytest.mark.parametrize("fn,case", ALL, ids=[f"{fn}-{c['id']}" for fn, c in ALL])
def test_unit_case(fn, case):
    if case["kind"] == RAISES:
        with pytest.raises(case["expected"]):
            case["call"]()
    else:
        assert case["call"]() == case["expected"]
