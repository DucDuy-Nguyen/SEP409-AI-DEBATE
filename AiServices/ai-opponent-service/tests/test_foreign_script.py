"""
Chan bai noi chuyen sang chu Han / Kana / Hangul (moi version; tran do TBA1330 luot 2, v7_stream). LLM gia.
"""
import json

import pytest

from app.opponent import turn_full as tf
from app.opponent.match_format import TurnMode
from tests.conftest import FakeLLMClient, FakeStanceReviewer
from tests.test_turn_full import _words
from tests.test_turn_v7 import HARD, MEDIUM, SETTINGS, _case, _out7

PD = "phan_doi_kien_nghi"
VIETNAMESE = ("Mình hiểu ý của bạn, nhưng thực tế thời gian trên lớp có hạn. Giáo viên khó kèm từng em; "
              "ĐỨA TRẺ NÀO cũng cần ôn luyện đều đặn. Ừ, ở đây ỷ lại, ữ ẵ ẳ ẫ ặ ằ ắ ỡ ỗ ộ ợ ụ ự ỹ ỷ ỵ đĐ "
              "— “trích dẫn” … (ngoặc) 12% · v.v.")
HAN = "Mình hiểu ý của bạn, nhưng thực際上，课堂时间有限，老师只能照顾到大多数学生的进度。"
KANA = "Mình nghĩ rằng これは問題です và cần xem lại."
HANGUL = "Mình nghĩ rằng 이것은 문제입니다 và cần xem lại."
CASES = [(tf.FullTurnGeneratorV7, False), (tf.FullTurnGeneratorV7Stream, True)]


def _raw(stream, ctx, speech=None):
    raw = _out7(TurnMode.REBUTTAL, speech=speech or _words(ctx.target_words))
    if not stream:
        return raw
    data = json.loads(raw)
    text = data.pop("speech_text")
    return f"{json.dumps(data, ensure_ascii=False)}\n{tf.SPEECH_DELIMITER}\n{text}"


def test_vietnamese_with_diacritics_not_flagged():
    assert tf.foreign_script_chars(VIETNAMESE) == []
    assert tf.foreign_script_chars("，。、「」（）") == []  # chi dau cau CJK, khong co chu


@pytest.mark.parametrize("text,count", [(HAN, None), (KANA, 7), (HANGUL, 8)])
def test_han_kana_hangul_flagged(text, count):
    found = tf.foreign_script_chars(text)
    assert found and (count is None or len(found) == count)


@pytest.mark.parametrize("cls,stream", CASES)
async def test_foreign_script_rejected_then_next_attempt_accepted(cls, stream):
    ctx = _case(TurnMode.REBUTTAL, MEDIUM)
    mixed = HAN + " " + _words(ctx.target_words)
    fake = FakeLLMClient([_raw(stream, ctx, mixed), _raw(stream, ctx)])
    result = await cls(fake, SETTINGS, FakeStanceReviewer(PD)).generate(TurnMode.REBUTTAL, ctx)
    calls = [c for c in result.calls if c.purpose.value == "turn"]
    assert result.error is None and len(fake.calls) == 2
    assert tf.foreign_script_chars(result.text) == []
    assert calls[0].failure_kind == "foreign_script" and calls[0].retry_feedback is None
    assert calls[0].speech_checks["foreign_script"]["count"] > 0
    assert fake.calls[0]["user"] == fake.calls[1]["user"]  # sinh lai trung tinh: prompt goc
    assert fake.calls[0]["system"] == fake.calls[1]["system"]


@pytest.mark.parametrize("cls,stream", CASES)
async def test_foreign_script_on_every_attempt_fails_turn_without_cutting(cls, stream):
    ctx = _case(TurnMode.REBUTTAL, HARD)
    mixed = KANA + " " + _words(ctx.target_words)
    n = SETTINGS.turn_max_attempts
    fake = FakeLLMClient([_raw(stream, ctx, mixed)] * n)
    result = await cls(fake, SETTINGS, FakeStanceReviewer(PD)).generate(TurnMode.REBUTTAL, ctx)
    assert result.text is None and result.failure_kind == "foreign_script" and len(fake.calls) == n


@pytest.mark.parametrize("cls,stream", CASES)
async def test_clean_vietnamese_accepted_first_try(cls, stream):
    ctx = _case(TurnMode.REBUTTAL, MEDIUM)
    speech = VIETNAMESE + " " + _words(ctx.target_words - 60)
    fake = FakeLLMClient([_raw(stream, ctx, speech)])
    result = await cls(fake, SETTINGS, FakeStanceReviewer(PD)).generate(TurnMode.REBUTTAL, ctx)
    assert result.text is not None and len(fake.calls) == 1
