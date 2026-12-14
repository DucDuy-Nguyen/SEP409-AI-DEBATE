"""
turn_full_v7_stream: prompt / validator v7 (3 cap do doi thu) + output van ban thuan va STREAM bai noi. Day la ban endpoint
POST .../turns/stream dung mac dinh (TURN_STREAM_GENERATOR_VERSION).
"""
import json

from sqlalchemy import select

from app.core.config import Settings
from app.opponent import turn_full as tf
from app.opponent.match_format import TurnMode
from app.opponent.models import OpponentTurn
from app.opponent.schemas import SKIPPED_SPEECH_TEXT
from app.opponent.turn_generators import FULL_V7_STREAM, FULL_V7_STREAM_NOBURDEN, TurnFailure
from tests.conftest import FakeLLMClient, FakeStanceReviewer
from tests.test_turn_full import _ctx, _sp
from tests.test_turn_stream import _events, _stream
from tests.test_turn_v7 import (
    ANTICIPATED_TITLE, CON, COMMON_LINE, EASY, EXPLICIT, HARD, IMPLICIT, LABEL, LEVELS, MEDIUM, POINTS_RULE,
    SETTINGS, TARGET_BLOCK, _case, _out7,
)
from tests.test_turns_api import _learner, _ready_session, _session_id


def _stream7(mode=TurnMode.REBUTTAL, **over) -> str:
    """Output dinh dang stream cua v7: JSON 4 truong (premises, target_premise, points_addressed, ai_points) -> dong
    phan cach -> bai noi."""
    data = json.loads(_out7(mode, **over))
    text = data.pop("speech_text")
    return f"{json.dumps(data, ensure_ascii=False)}\n{tf.SPEECH_DELIMITER}\n{text}"


async def _generate(responses, ctx, mode=TurnMode.REBUTTAL):
    fake = FakeLLMClient(list(responses))
    gen = tf.FullTurnGeneratorV7Stream(fake, SETTINGS, FakeStanceReviewer("phan_doi_kien_nghi"))
    events: list[dict] = []
    gen.on_event = events.append
    return await gen.generate(mode, ctx), events, fake


# ---------------- prompt ----------------


def test_stream_is_the_default_of_the_stream_endpoint():
    assert Settings(_env_file=None).turn_stream_generator_version == "turn_full_v7_stream"


def test_stream_prompt_is_the_v7_prompt_with_the_speech_after_a_delimiter_line():
    for level in LEVELS:
        ctx = _case(TurnMode.REBUTTAL, level)
        system, user = tf.build_stream_prompt(TurnMode.REBUTTAL, ctx, None, FULL_V7_STREAM)
        v7_system, v7_user = tf.build_full_prompt(TurnMode.REBUTTAL, ctx, None, "turn_full_v7")

        assert system == v7_system
        assert COMMON_LINE.format(LABEL[level]) in user and TARGET_BLOCK[level] in user
        assert "1. Một JSON object gồm đúng 4 trường theo thứ tự:" in user
        assert f"2. Một dòng chỉ gồm {tf.SPEECH_DELIMITER}" in user and POINTS_RULE in user
        assert "Chỉ trả về JSON hợp lệ." not in user and "- speech_text: bài nói hoàn chỉnh" not in user
        # Phan con lai giu nguyen prompt v7 (case, rang buoc, khoi do kho)
        assert v7_user.split("Trả về JSON")[0] == user.split("Trả lời ĐÚNG 3 phần")[0]


def test_the_three_levels_give_three_different_tasks_and_only_hard_gets_the_anticipated_rebuttals():
    users = {level: tf.build_stream_prompt(TurnMode.REBUTTAL, _case(TurnMode.REBUTTAL, level), None, FULL_V7_STREAM)[1]
             for level in LEVELS}

    assert len(set(users.values())) == 3
    assert ANTICIPATED_TITLE in users[HARD]
    assert ANTICIPATED_TITLE not in users[EASY] and ANTICIPATED_TITLE not in users[MEDIUM]


def test_a_skipped_learner_turn_keeps_the_skip_task_and_attacks_no_premise():
    ctx = _ctx(CON, 4, [_sp(3, CON, SKIPPED_SPEECH_TEXT)], difficulty=HARD)
    _, user = tf.build_stream_prompt(TurnMode.REBUTTAL, ctx, None, FULL_V7_STREAM)

    assert tf.SKIPPED_TASK.format(learner="Đề xuất") in user
    assert TARGET_BLOCK[HARD] not in user
    assert "- target_premise: null (lượt này không chọn tiền đề để tấn công)." in user
    assert "- points_addressed: để mảng rỗng" in user


def test_v7_constraints_keep_the_hold_stance_rule():
    _, user = tf.build_stream_prompt(TurnMode.REBUTTAL, _case(TurnMode.REBUTTAL, MEDIUM), None, FULL_V7_STREAM)
    assert tf.HOLD_STANCE_RULE.format(learner="Đề xuất", ai="Phản đối") in user.split("Ràng buộc bắt buộc:")[1]


# ---------------- bo sinh ----------------


async def test_streams_the_speech_and_stores_points_addressed():
    result, events, fake = await _generate([_stream7()], _case(TurnMode.REBUTTAL, HARD))

    assert result.failure_kind is None and result.generator_version == FULL_V7_STREAM
    deltas = "".join(e["text"] for e in events if e["type"] == "delta")
    assert deltas and deltas == result.text
    assert result.target_premise == EXPLICIT[0] and result.points_addressed == [EXPLICIT[0]]
    assert [c for c in fake.calls if c.get("stream")]


async def test_without_burden_the_label_is_noburden():
    ctx = _case(TurnMode.REBUTTAL, MEDIUM, burden=None)
    result, _, _ = await _generate([_stream7()], ctx)
    assert result.text and result.generator_version == FULL_V7_STREAM_NOBURDEN


async def test_easy_target_on_an_implicit_premise_is_retried_with_feedback():
    ctx = _case(TurnMode.REBUTTAL, EASY)
    result, events, fake = await _generate([_stream7(target=IMPLICIT[0]), _stream7()], ctx)

    attempts = [e for e in events if e["type"] == "attempt"]
    assert [e["attempt"] for e in attempts] == [1, 2]
    assert attempts[1]["previous_failure"] == TurnFailure.TARGET_LEVEL_MISMATCH
    assert result.text and result.target_premise == EXPLICIT[0]


async def test_hard_may_target_an_implicit_premise():
    result, events, _ = await _generate([_stream7(target=IMPLICIT[0])], _case(TurnMode.REBUTTAL, HARD))
    assert result.failure_kind is None and result.target_premise == IMPLICIT[0]
    assert [e["attempt"] for e in events if e["type"] == "attempt"] == [1]


# ---------------- API ----------------


async def test_stream_endpoint_uses_v7_by_default(client, db_session, fake_llm, fake_reviewer):
    ext = await _ready_session(client, fake_llm, fake_reviewer, "con")
    fake_llm.responses = [_stream7(TurnMode.OPENING_REPLY, target=EXPLICIT[0], points=[EXPLICIT[0]])]

    events = _events((await _stream(client, ext, 2, [_learner(1)])).text)

    assert events[-1]["type"] == "done", events[-1]
    call = [c for c in fake_llm.calls if c.get("stream")][0]
    assert COMMON_LINE.format(LABEL[MEDIUM]) in call["user"] and tf.SPEECH_DELIMITER in call["user"]
    sid = await _session_id(db_session, ext)
    turn = await db_session.scalar(select(OpponentTurn).where(OpponentTurn.session_id == sid))
    # session khong co burden (FE khong gui) -> nhan _noburden
    assert turn.generator_version == FULL_V7_STREAM_NOBURDEN and turn.points_addressed == [EXPLICIT[0]]
