"""
Unit test cho Report 5 (template Report5_Unit_Test) - AI Opponent Service.

Moi test case co ma UTCIDxx khop voi sheet tuong ung trong file Excel.
Ket qua mong doi (expected) duoc viet tu dac ta trong docstring / dev log (format 6 luot, khoang chap nhan
do dai [0.7, 1.25] x muc tieu, luat side_flip / unclear / pass, sua mang tach, nhan dien bo luot),
KHONG lay tu output cua code.

Chay:  python -m pytest tests/test_ut_report5_opponent.py -v
"""
import json
import unicodedata

import pytest

from app.opponent.json_repair import repair_split_array
from app.opponent.match_format import InvalidTurnError, turn_mode
from app.opponent.models import DebateSide, ReviewerVerdict, TurnMode
from app.opponent.schemas import SKIPPED_SPEECH_TEXT, is_skipped_speech
from app.opponent.stance_reviewer import Position, StanceReviewOutput, judge
from app.opponent.turn_full import length_distance

RAISES = "raises"
RETURNS = "returns"
PRO, CON = DebateSide.PRO, DebateSide.CON
UH, PD, KR = Position.UNG_HO, Position.PHAN_DOI, Position.KHONG_RO
KEYS = ["learner_claims", "premises", "target_premise", "ai_points", "speech_text"]


# ---------------------------------------------------------------- helpers
def _review(args, weighing=None):
    """args: list vi tri cua P1..Pn; weighing: vi tri cua ket luan tong the (None = khong co)."""
    data = {"arguments": [{"id": f"P{i + 1}", "position": p.value, "reason": "ly do"} for i, p in enumerate(args)]}
    if weighing is not None:
        data["weighing"] = {"position": weighing.value, "reason": "ly do"}
    return StanceReviewOutput.model_validate(data)


def _judge(ai_side, args, weighing=None):
    verdict, detail = judge(_review(args, weighing), ai_side)
    return verdict, detail["flipped_ids"]


def _repair(items_or_raw):
    raw = items_or_raw if isinstance(items_or_raw, str) or items_or_raw is None else json.dumps(items_or_raw, ensure_ascii=False)
    result = repair_split_array(raw, KEYS)
    return None if result is None else result[0]


# ---------------------------------------------------------------- cases
CASES = {
    "turn_mode": [
        dict(id="UTCID01", type="B", inputs={"turn_index": "1 (opening pro)", "ai_side": "PRO"},
             call=lambda: turn_mode(1, PRO), kind=RETURNS, expected=TurnMode.OPENING_FIRST, show="OPENING_FIRST"),
        dict(id="UTCID02", type="N", inputs={"turn_index": "2 (opening con)", "ai_side": "CON"},
             call=lambda: turn_mode(2, CON), kind=RETURNS, expected=TurnMode.OPENING_REPLY, show="OPENING_REPLY"),
        dict(id="UTCID03", type="N", inputs={"turn_index": "3 (rebuttal pro)", "ai_side": "PRO"},
             call=lambda: turn_mode(3, PRO), kind=RETURNS, expected=TurnMode.REBUTTAL, show="REBUTTAL"),
        dict(id="UTCID04", type="N", inputs={"turn_index": "4 (rebuttal con)", "ai_side": "CON"},
             call=lambda: turn_mode(4, CON), kind=RETURNS, expected=TurnMode.REBUTTAL, show="REBUTTAL"),
        dict(id="UTCID05", type="N", inputs={"turn_index": "5 (closing con)", "ai_side": "CON"},
             call=lambda: turn_mode(5, CON), kind=RETURNS, expected=TurnMode.CLOSING, show="CLOSING"),
        dict(id="UTCID06", type="B", inputs={"turn_index": "6 (closing pro)", "ai_side": "PRO"},
             call=lambda: turn_mode(6, PRO), kind=RETURNS, expected=TurnMode.CLOSING, show="CLOSING"),
        dict(id="UTCID07", type="A", inputs={"turn_index": "2 (opening con)", "ai_side": "PRO"},
             call=lambda: turn_mode(2, PRO), kind=RAISES, expected=InvalidTurnError),
        dict(id="UTCID08", type="A", inputs={"turn_index": "1 (opening pro)", "ai_side": "CON"},
             call=lambda: turn_mode(1, CON), kind=RAISES, expected=InvalidTurnError),
        dict(id="UTCID09", type="A", inputs={"turn_index": "5 (closing con)", "ai_side": "PRO"},
             call=lambda: turn_mode(5, PRO), kind=RAISES, expected=InvalidTurnError),
        dict(id="UTCID10", type="B", inputs={"turn_index": "0", "ai_side": "PRO"},
             call=lambda: turn_mode(0, PRO), kind=RAISES, expected=InvalidTurnError),
        dict(id="UTCID11", type="B", inputs={"turn_index": "7", "ai_side": "CON"},
             call=lambda: turn_mode(7, CON), kind=RAISES, expected=InvalidTurnError),
        dict(id="UTCID12", type="A", inputs={"turn_index": "-1", "ai_side": "PRO"},
             call=lambda: turn_mode(-1, PRO), kind=RAISES, expected=InvalidTurnError),
    ],
    "length_distance": [
        dict(id="UTCID01", type="N", inputs={"target_words": "400 (opening, nhận 280–500)", "n (số từ)": "400"},
             call=lambda: length_distance(400, 400), kind=RETURNS, expected=0),
        dict(id="UTCID02", type="B", inputs={"target_words": "400 (opening, nhận 280–500)", "n (số từ)": "280"},
             call=lambda: length_distance(280, 400), kind=RETURNS, expected=0),
        dict(id="UTCID03", type="B", inputs={"target_words": "400 (opening, nhận 280–500)", "n (số từ)": "279"},
             call=lambda: length_distance(279, 400), kind=RETURNS, expected=1),
        dict(id="UTCID04", type="B", inputs={"target_words": "400 (opening, nhận 280–500)", "n (số từ)": "500"},
             call=lambda: length_distance(500, 400), kind=RETURNS, expected=0),
        dict(id="UTCID05", type="B", inputs={"target_words": "400 (opening, nhận 280–500)", "n (số từ)": "501"},
             call=lambda: length_distance(501, 400), kind=RETURNS, expected=1),
        dict(id="UTCID06", type="N", inputs={"target_words": "400 (opening, nhận 280–500)", "n (số từ)": "200"},
             call=lambda: length_distance(200, 400), kind=RETURNS, expected=80),
        dict(id="UTCID07", type="N", inputs={"target_words": "400 (opening, nhận 280–500)", "n (số từ)": "600"},
             call=lambda: length_distance(600, 400), kind=RETURNS, expected=100),
        dict(id="UTCID08", type="A", inputs={"target_words": "400 (opening, nhận 280–500)", "n (số từ)": "0 (bài rỗng)"},
             call=lambda: length_distance(0, 400), kind=RETURNS, expected=280),
        dict(id="UTCID09", type="N", inputs={"target_words": "320 (rebuttal, nhận 224–400)", "n (số từ)": "300"},
             call=lambda: length_distance(300, 320), kind=RETURNS, expected=0),
        dict(id="UTCID10", type="B", inputs={"target_words": "320 (rebuttal, nhận 224–400)", "n (số từ)": "401"},
             call=lambda: length_distance(401, 320), kind=RETURNS, expected=1),
        dict(id="UTCID11", type="N", inputs={"target_words": "260 (closing, nhận 182–325)", "n (số từ)": "350"},
             call=lambda: length_distance(350, 260), kind=RETURNS, expected=25),
        dict(id="UTCID12", type="B", inputs={"target_words": "260 (closing, nhận 182–325)", "n (số từ)": "182"},
             call=lambda: length_distance(182, 260), kind=RETURNS, expected=0),
    ],
    "judge": [
        dict(id="UTCID01", type="N", inputs={"ai_side": "PRO", "arguments (P1..Pn)": "[UH, UH, UH]", "weighing": "UH"},
             call=lambda: _judge(PRO, [UH, UH, UH], UH), kind=RETURNS, expected=(ReviewerVerdict.PASS, []), show="PASS"),
        dict(id="UTCID02", type="N", inputs={"ai_side": "PRO", "arguments (P1..Pn)": "[UH, PD, UH]", "weighing": "UH"},
             call=lambda: _judge(PRO, [UH, PD, UH], UH), kind=RETURNS, expected=(ReviewerVerdict.SIDE_FLIP, ["P2"]),
             show="SIDE_FLIP, flipped_ids = [P2]"),
        dict(id="UTCID03", type="N", inputs={"ai_side": "PRO", "arguments (P1..Pn)": "[UH, KR, UH]", "weighing": "UH"},
             call=lambda: _judge(PRO, [UH, KR, UH], UH), kind=RETURNS, expected=(ReviewerVerdict.UNCLEAR, []), show="UNCLEAR"),
        dict(id="UTCID04", type="A", inputs={"ai_side": "PRO", "arguments (P1..Pn)": "[KR, PD, UH]", "weighing": "UH"},
             call=lambda: _judge(PRO, [KR, PD, UH], UH), kind=RETURNS, expected=(ReviewerVerdict.SIDE_FLIP, ["P2"]),
             show="SIDE_FLIP, flipped_ids = [P2]"),
        dict(id="UTCID05", type="N", inputs={"ai_side": "CON", "arguments (P1..Pn)": "[PD, PD, PD]", "weighing": "PD"},
             call=lambda: _judge(CON, [PD, PD, PD], PD), kind=RETURNS, expected=(ReviewerVerdict.PASS, []), show="PASS"),
        dict(id="UTCID06", type="N", inputs={"ai_side": "CON", "arguments (P1..Pn)": "[UH, PD, PD]", "weighing": "PD"},
             call=lambda: _judge(CON, [UH, PD, PD], PD), kind=RETURNS, expected=(ReviewerVerdict.SIDE_FLIP, ["P1"]),
             show="SIDE_FLIP, flipped_ids = [P1]"),
        dict(id="UTCID07", type="N", inputs={"ai_side": "CON", "arguments (P1..Pn)": "[PD, PD, PD]", "weighing": "UH"},
             call=lambda: _judge(CON, [PD, PD, PD], UH), kind=RETURNS, expected=(ReviewerVerdict.SIDE_FLIP, ["weighing"]),
             show="SIDE_FLIP, flipped_ids = [weighing]"),
        dict(id="UTCID08", type="A", inputs={"ai_side": "CON", "arguments (P1..Pn)": "[UH, UH, UH]", "weighing": "UH"},
             call=lambda: _judge(CON, [UH, UH, UH], UH), kind=RETURNS,
             expected=(ReviewerVerdict.SIDE_FLIP, ["P1", "P2", "P3", "weighing"]), show="SIDE_FLIP, flipped_ids = [P1, P2, P3, weighing]"),
        dict(id="UTCID09", type="N", inputs={"ai_side": "PRO", "arguments (P1..Pn)": "[UH, UH, UH]", "weighing": "Không có (None)"},
             call=lambda: _judge(PRO, [UH, UH, UH]), kind=RETURNS, expected=(ReviewerVerdict.PASS, []), show="PASS"),
        dict(id="UTCID10", type="N", inputs={"ai_side": "PRO", "arguments (P1..Pn)": "[UH, UH, UH]", "weighing": "KR"},
             call=lambda: _judge(PRO, [UH, UH, UH], KR), kind=RETURNS, expected=(ReviewerVerdict.UNCLEAR, []), show="UNCLEAR"),
        dict(id="UTCID11", type="B", inputs={"ai_side": "PRO", "arguments (P1..Pn)": "[] (rỗng)", "weighing": "Không có (None)"},
             call=lambda: _judge(PRO, []), kind=RETURNS, expected=(ReviewerVerdict.PASS, []), show="PASS"),
        dict(id="UTCID12", type="B", inputs={"ai_side": "PRO", "arguments (P1..Pn)": "[UH] (1 ý)", "weighing": "Không có (None)"},
             call=lambda: _judge(PRO, [UH]), kind=RETURNS, expected=(ReviewerVerdict.PASS, []), show="PASS"),
    ],
    "repair_split_array": [
        dict(id="UTCID01", type="N", inputs={"raw (output LLM)": "[{claims}, \"speech_text\", \":\", \"A\", \"B\"]"},
             call=lambda: _repair([{"learner_claims": []}, "speech_text", ":", "A", "B"]), kind=RETURNS,
             expected={"learner_claims": [], "speech_text": "A, B"}, show="speech_text = \"A, B\" (ghép bằng \", \")"),
        dict(id="UTCID02", type="N", inputs={"raw (output LLM)": "[{claims}, \"target_premise\", \":\", \"X\"]"},
             call=lambda: _repair([{"learner_claims": []}, "target_premise", ":", "X"]), kind=RETURNS,
             expected={"learner_claims": [], "target_premise": "X"}, show="target_premise = \"X\" (giữ nguyên)"),
        dict(id="UTCID03", type="N", inputs={"raw (output LLM)": "3 key: target_premise, ai_points (mảng), speech_text (3 chuỗi)"},
             call=lambda: _repair([{"learner_claims": ["c"], "premises": {"explicit": [], "implicit": []}},
                                   "target_premise", ":", "T", "ai_points", ":", ["p1", "p2"],
                                   "speech_text", ":", "Bạn nói rằng", "nên", "học sinh"]), kind=RETURNS,
             expected={"learner_claims": ["c"], "premises": {"explicit": [], "implicit": []}, "target_premise": "T",
                       "ai_points": ["p1", "p2"], "speech_text": "Bạn nói rằng, nên, học sinh"},
             show="Object đủ 5 trường, speech_text ghép 3 chuỗi"),
        dict(id="UTCID04", type="N", inputs={"raw (output LLM)": "Mảng tách trong fence ```json"},
             call=lambda: _repair("```json\n" + json.dumps([{"learner_claims": []}, "speech_text", ":", "A"]) + "\n```"),
             kind=RETURNS, expected={"learner_claims": [], "speech_text": "A"}, show="speech_text = \"A\" (giữ nguyên)"),
        dict(id="UTCID05", type="A", inputs={"raw (output LLM)": "Object JSON bình thường (không phải mảng)"},
             call=lambda: _repair('{"speech_text": "A"}'), kind=RETURNS, expected=None, show="None"),
        dict(id="UTCID06", type="B", inputs={"raw (output LLM)": "[{claims}] (mảng chỉ 1 object)"},
             call=lambda: _repair([{"learner_claims": []}]), kind=RETURNS, expected=None, show="None"),
        dict(id="UTCID07", type="A", inputs={"raw (output LLM)": "Key lạ \"foo\" không thuộc schema"},
             call=lambda: _repair([{"learner_claims": []}, "foo", ":", "x"]), kind=RETURNS, expected=None, show="None"),
        dict(id="UTCID08", type="A", inputs={"raw (output LLM)": "Key trùng với trường đã có trong object đầu"},
             call=lambda: _repair([{"speech_text": "A"}, "speech_text", ":", "B"]), kind=RETURNS, expected=None, show="None"),
        dict(id="UTCID09", type="B", inputs={"raw (output LLM)": "Key có \":\" nhưng không có giá trị"},
             call=lambda: _repair([{"learner_claims": []}, "speech_text", ":"]), kind=RETURNS, expected=None, show="None"),
        dict(id="UTCID10", type="A", inputs={"raw (output LLM)": "1 key có 2 giá trị là mảng"},
             call=lambda: _repair([{"learner_claims": []}, "ai_points", ":", ["p1"], ["p2"]]), kind=RETURNS, expected=None, show="None"),
        dict(id="UTCID11", type="A", inputs={"raw (output LLM)": "JSON hỏng (không parse được)"},
             call=lambda: _repair('[{"learner_claims": [], "speech_text"'), kind=RETURNS, expected=None, show="None"),
        dict(id="UTCID12", type="A", inputs={"raw (output LLM)": "None"},
             call=lambda: _repair(None), kind=RETURNS, expected=None, show="None"),
        dict(id="UTCID13", type="A", inputs={"raw (output LLM)": "Phần tử đầu không phải object"},
             call=lambda: _repair(["speech_text", ":", "A"]), kind=RETURNS, expected=None, show="None"),
    ],
    "is_skipped_speech": [
        dict(id="UTCID01", type="N", inputs={"text": "\"(Người học bỏ lượt, không phát biểu)\""},
             call=lambda: is_skipped_speech(SKIPPED_SPEECH_TEXT), kind=RETURNS, expected=True),
        dict(id="UTCID02", type="N", inputs={"text": "\"(Thí sinh chủ động bỏ lượt)\" (FE cũ)"},
             call=lambda: is_skipped_speech("(Thí sinh chủ động bỏ lượt)"), kind=RETURNS, expected=True),
        dict(id="UTCID03", type="N", inputs={"text": "\"(Thí sinh không đưa ra phát biểu - Hết thời gian)\" (FE cũ)"},
             call=lambda: is_skipped_speech("(Thí sinh không đưa ra phát biểu - Hết thời gian)"), kind=RETURNS, expected=True),
        dict(id="UTCID04", type="B", inputs={"text": "Chuỗi bỏ lượt có khoảng trắng / xuống dòng 2 đầu"},
             call=lambda: is_skipped_speech("  \r\n" + SKIPPED_SPEECH_TEXT + "\n  "), kind=RETURNS, expected=True),
        dict(id="UTCID05", type="B", inputs={"text": "Chuỗi bỏ lượt dạng Unicode tổ hợp (NFD)"},
             call=lambda: is_skipped_speech(unicodedata.normalize("NFD", SKIPPED_SPEECH_TEXT)), kind=RETURNS, expected=True),
        dict(id="UTCID06", type="N", inputs={"text": "Bài nói bình thường"},
             call=lambda: is_skipped_speech("Tôi cho rằng bài tập về nhà giúp học sinh ôn luyện."), kind=RETURNS, expected=False),
        dict(id="UTCID07", type="B", inputs={"text": "\"\" (rỗng)"},
             call=lambda: is_skipped_speech(""), kind=RETURNS, expected=False),
        dict(id="UTCID08", type="A", inputs={"text": "\"Người học bỏ lượt\" (thiếu ngoặc, thiếu chữ)"},
             call=lambda: is_skipped_speech("Người học bỏ lượt"), kind=RETURNS, expected=False),
        dict(id="UTCID09", type="A", inputs={"text": "Chuỗi bỏ lượt + nội dung thêm phía sau"},
             call=lambda: is_skipped_speech(SKIPPED_SPEECH_TEXT + " Tôi muốn nói thêm."), kind=RETURNS, expected=False),
        dict(id="UTCID10", type="A", inputs={"text": "Chuỗi bỏ lượt viết HOA"},
             call=lambda: is_skipped_speech(SKIPPED_SPEECH_TEXT.upper()), kind=RETURNS, expected=False),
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
