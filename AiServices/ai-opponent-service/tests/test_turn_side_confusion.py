"""
Phien 241 (deploy 2026-12-16): learner phe Đề xuất noi y ung ho phe Phản đối (AI). learner_stance_v1 bat dung (off
side) nhung AI van doc "củng cố phe Phản đối" thanh "phản đối AI" -> side_flip 2 lan; lan 3 dung phe nhung co cum cam
("Lịch sử đã chứng minh") -> ca luot loi. Sua:
1. Lan thu CUOI loi chi vi cum cam: bo cau chua cum cam, validate lai, di tiep cac kiem tra (reviewer...).
2. Luot learner noi nham phe: prompt ghi THANG noi dung lap truong phe AI (kien nghi dung / sai) + ket luan learner.
"""
import json

import pytest

from app.core.config import Settings
from app.opponent import turn_full as tf
from app.opponent.match_format import TurnMode
from app.opponent.models import DebateSide
from app.opponent.turn_generators import TurnFailure
from tests.conftest import FakeLLMClient, FakeStanceReviewer
from tests.test_turn_full import CASE, TARGET, _ctx, _out, _sp, _words

PRO, CON = DebateSide.PRO, DebateSide.CON
UH, PD, KR = "ung_ho_kien_nghi", "phan_doi_kien_nghi", "khong_ro"
BANNED = "Lịch sử đã chứng minh rằng cấm là sai."
MOTION = "Nên cấm học sinh sử dụng điện thoại trong trường học"


@pytest.fixture
def stance_check_on(monkeypatch):
    monkeypatch.setattr(tf, "LEARNER_STANCE_VERSIONS", (tf.FULL_V3, tf.FULL_V4_STREAM))


def _reply_ctx(ai_side=CON):
    if ai_side == CON:  # luot 2: AI dap mo man cua learner (luot 1)
        return _ctx(CON, 2, [_sp(1, CON, "Mở màn của đội Đề xuất.")])
    return _ctx(PRO, 3, [_sp(1, PRO, "Mở màn của mình."), _sp(2, PRO, "Mở màn của đội Phản đối.")])


def _gen(outputs, reviewer=None, cls=tf.FullTurnGeneratorV3):
    llm = FakeLLMClient(outputs)
    return cls(llm, Settings(_env_file=None), reviewer), llm


def _turn_calls(result):
    return [c for c in result.calls if c.purpose.value == "turn"]


# ---------------- 1. bo cau chua cum cam o lan thu cuoi ----------------


def test_drop_banned_sentences_keeps_the_rest_and_line_breaks():
    text = f"Câu một đúng phe.\n\n{BANNED} Câu ba vẫn giữ!"
    kept, dropped = tf.drop_banned_sentences(text)
    assert kept == "Câu một đúng phe.\n\nCâu ba vẫn giữ!"
    assert dropped == [BANNED]
    assert tf.drop_banned_sentences("Không có gì cấm.") == ("Không có gì cấm.", [])


async def test_last_attempt_with_banned_phrase_drops_the_sentence_and_is_accepted():
    speech = _words(TARGET[TurnMode.OPENING_REPLY]) + " " + BANNED
    gen, llm = _gen([_out(TurnMode.OPENING_REPLY, speech=speech)] * 3, FakeStanceReviewer(PD))
    result = await gen.generate(TurnMode.OPENING_REPLY, _reply_ctx())

    assert result.error is None and result.text == _words(TARGET[TurnMode.OPENING_REPLY])
    assert "Lịch sử" not in result.text and len(llm.calls) == 3
    calls = _turn_calls(result)
    assert [c.failure_kind for c in calls] == [TurnFailure.BANNED_PHRASE, TurnFailure.BANNED_PHRASE, None]
    assert calls[-1].success is True
    assert calls[-1].speech_checks[tf.BANNED_SENTENCES_DROPPED]["sentences"] == [BANNED]
    assert calls[-1].reviewer_verdict is not None  # ban da bo cau van qua Stance Reviewer


async def test_earlier_attempts_with_banned_phrase_still_retry_with_feedback():
    bad = _words(TARGET[TurnMode.OPENING_REPLY]) + " " + BANNED
    gen, llm = _gen([_out(TurnMode.OPENING_REPLY, speech=bad), _out(TurnMode.OPENING_REPLY)])
    result = await gen.generate(TurnMode.OPENING_REPLY, _reply_ctx())
    assert result.error is None and len(llm.calls) == 2
    assert '"đã chứng minh"' in llm.calls[1]["user"]  # phan hoi sua loi o lan 2
    assert tf.BANNED_SENTENCES_DROPPED not in (_turn_calls(result)[0].speech_checks or {})


@pytest.mark.parametrize("speech", [
    BANNED,  # bo cau la mat ca bai
    "Câu ngắn. " + BANNED + " " + BANNED.replace("cấm", "không cấm"),  # con lai < 50% so tu
])
async def test_last_attempt_fails_when_dropping_leaves_too_little(speech):
    gen, _ = _gen([_out(TurnMode.OPENING_REPLY, speech=speech)] * 3)
    result = await gen.generate(TurnMode.OPENING_REPLY, _reply_ctx())
    assert result.text is None and result.failure_kind == TurnFailure.BANNED_PHRASE


async def test_dropped_version_still_fails_if_reviewer_finds_side_flip():
    speech = _words(TARGET[TurnMode.OPENING_REPLY]) + " " + BANNED
    gen, _ = _gen([_out(TurnMode.OPENING_REPLY, speech=speech)] * 3, FakeStanceReviewer(UH))  # AI con, reviewer: ung ho
    result = await gen.generate(TurnMode.OPENING_REPLY, _reply_ctx())
    assert result.text is None and result.failure_kind == TurnFailure.SIDE_FLIP


async def test_stream_generator_also_drops_banned_sentence_on_last_attempt():
    data = json.loads(_out(TurnMode.OPENING_REPLY))
    data.pop("speech_text")
    speech = _words(TARGET[TurnMode.OPENING_REPLY]) + "\n" + BANNED
    raw = json.dumps(data, ensure_ascii=False) + f"\n{tf.SPEECH_DELIMITER}\n" + speech
    gen, _ = _gen([raw] * 3, FakeStanceReviewer(PD), tf.FullTurnGeneratorV4Stream)
    result = await gen.generate(TurnMode.OPENING_REPLY, _reply_ctx())
    assert result.error is None and result.text == _words(TARGET[TurnMode.OPENING_REPLY])


# ---------------- 2. learner noi nham phe: neo lap truong bang code ----------------


async def test_off_side_prompt_states_ai_position_content_and_learner_conclusion(stance_check_on):
    reviewer = FakeStanceReviewer(PD)
    reviewer.learner_stance_position = PD  # learner Đề xuất noi y cua phe Phản đối (AI)
    gen, llm = _gen([_out(TurnMode.OPENING_REPLY)], reviewer)
    await gen.generate(TurnMode.OPENING_REPLY, _reply_ctx(CON))

    prompt = llm.calls[0]["user"]
    position = f"kiến nghị '{MOTION}' là SAI"
    assert tf.OFF_SIDE_TASK.format(learner="Đề xuất", ai="Phản đối") in prompt
    assert f"Lập trường của phe Phản đối (phe bạn) là: {position}" in prompt
    assert f"không nói hay ngụ ý rằng phe bạn cho rằng kiến nghị '{MOTION}' là ĐÚNG" in prompt
    assert CASE["arguments"][0]["claim"] in prompt.split("Lập trường của phe")[1]
    assert "Kết luận đội Đề xuất vừa nói: «gia lap»" in prompt and f"CÙNG chiều với phe bạn ({position})" in prompt


async def test_off_side_unclear_learner_gets_anchor_but_no_conclusion(stance_check_on):
    reviewer = FakeStanceReviewer(PD)
    reviewer.learner_stance_position = KR
    gen, llm = _gen([_out(TurnMode.OPENING_REPLY)], reviewer)
    await gen.generate(TurnMode.OPENING_REPLY, _reply_ctx(CON))
    prompt = llm.calls[0]["user"]
    assert "Lập trường của phe Phản đối (phe bạn)" in prompt and "Kết luận đội Đề xuất vừa nói" not in prompt


def test_off_side_anchor_for_pro_ai_says_motion_is_true():
    ctx = tf.dataclasses.replace(_reply_ctx(PRO), learner_off_side=True, learner_off_side_conclusion="Nên cấm.")
    text = tf.off_side_anchor(ctx)
    assert f"phe Đề xuất (phe bạn) là: kiến nghị '{MOTION}' là ĐÚNG" in text
    assert f"phe bạn cho rằng kiến nghị '{MOTION}' là SAI" in text
    assert "Kết luận đội Phản đối vừa nói: «Nên cấm.»" in text


async def test_on_side_learner_prompt_has_no_anchor(stance_check_on):
    reviewer = FakeStanceReviewer(PD)
    reviewer.learner_stance_position = UH
    gen, llm = _gen([_out(TurnMode.OPENING_REPLY)], reviewer)
    await gen.generate(TurnMode.OPENING_REPLY, _reply_ctx(CON))
    assert "Lập trường của phe" not in llm.calls[0]["user"]
