"""
Do kho DE (Easy): dung 2 luan diem o luot mo dau, bai ngan co tran cung (250 / 200 / 150 tu) va ket thuc bang cau tron
ven, chi phan bac dieu doi phuong thuc su noi, khong tan cong dinh nghia / bang chung / mau thuan an.
TRUNG BINH / KHO giu nguyen (khong tran, khong them quy tac).
"""
import dataclasses

import pytest

from app.core.config import Settings
from app.opponent import match_format as mf
from app.opponent import turn_full as tf
from app.opponent.match_format import RoundType, TurnMode
from app.opponent.turn_generators import FULL_V7_STREAM, TurnFailure
from tests.conftest import FakeLLMClient
from tests.test_turn_v7 import EASY, HARD, LEVELS, MEDIUM, SETTINGS, _case, _out7
from tests.test_turn_v7_stream import _stream7

ROUND = {TurnMode.OPENING_FIRST: RoundType.OPENING, TurnMode.OPENING_REPLY: RoundType.OPENING,
         TurnMode.REBUTTAL: RoundType.REBUTTAL, TurnMode.CLOSING: RoundType.CLOSING}
EASY_RULES = (tf.EASY_OPENING_ARGS_RULE, tf.EASY_FAIR_REBUTTAL_RULE, tf.EASY_DEPTH_RULE)


def _level_ctx(mode: TurnMode, level):
    """Context nhu turn_service dung: do dai muc tieu + tran theo do kho."""
    rt = ROUND[mode]
    return dataclasses.replace(
        _case(mode, level), target_words=mf.target_words(rt, SETTINGS, level), max_words=mf.max_words(rt, SETTINGS, level),
    )


async def _run(responses, mode, level=EASY, stream=False):
    fake = FakeLLMClient(list(responses))
    cls = tf.FullTurnGeneratorV7Stream if stream else tf.FullTurnGeneratorV7
    gen = cls(fake, SETTINGS, None)  # phe AI khac nhau theo mode: khong review (da co test reviewer rieng)
    return await gen.generate(mode, _level_ctx(mode, level)), fake


def _turn_calls(result):
    return [c for c in result.calls if c.purpose.value == "turn"]


# ---------------- do dai theo do kho ----------------


def test_easy_targets_and_caps_keep_the_accepted_range_under_the_cap():
    s = Settings(_env_file=None)
    caps = {RoundType.OPENING: 250, RoundType.REBUTTAL: 200, RoundType.CLOSING: 150}
    for rt, cap in caps.items():
        assert mf.max_words(rt, s, EASY) == cap
        lo, hi = tf.word_range(mf.target_words(rt, s, EASY))
        assert min(hi, cap) <= cap and lo < cap


@pytest.mark.parametrize("level", [MEDIUM, HARD, None])
def test_medium_hard_keep_their_length_and_have_no_cap(level):
    s = Settings(_env_file=None)
    assert [mf.target_words(rt, s, level) for rt in (RoundType.OPENING, RoundType.REBUTTAL, RoundType.CLOSING)] == [
        400, 320, 260]
    assert all(mf.max_words(rt, s, level) is None for rt in RoundType)


# ---------------- prompt ----------------


@pytest.mark.parametrize("mode", list(TurnMode))
def test_easy_prompt_states_the_cap_and_a_complete_last_sentence(mode):
    ctx = _level_ctx(mode, EASY)
    _, user = tf.build_full_prompt(mode, ctx, version="turn_full_v7")
    lo, hi = tf.word_range(ctx.target_words)
    assert (f"- Độ dài speech_text: từ {lo} đến {min(hi, ctx.max_words)} từ, TUYỆT ĐỐI không quá {ctx.max_words} từ; "
            "kết thúc bằng một câu trọn vẹn.") in user


@pytest.mark.parametrize("mode", [TurnMode.OPENING_FIRST, TurnMode.OPENING_REPLY])
def test_easy_opening_presents_exactly_the_two_case_arguments(mode):
    _, user = tf.build_full_prompt(mode, _level_ctx(mode, EASY), version="turn_full_v7")
    assert tf.EASY_OPENING_ARGS_RULE in user


@pytest.mark.parametrize("mode", [TurnMode.OPENING_REPLY, TurnMode.REBUTTAL, TurnMode.CLOSING])
def test_easy_replies_only_answer_what_the_opponent_said(mode):
    _, user = tf.build_full_prompt(mode, _level_ctx(mode, EASY), version="turn_full_v7")
    assert ("Chỉ phản bác những gì đối phương thực sự nói. Không gán cho đối phương lập trường mà họ không đưa ra."
            in user)
    assert "không tấn công định nghĩa, bằng chứng hay mâu thuẫn ẩn" in user


def test_easy_opening_first_has_no_rebuttal_rule():
    _, user = tf.build_full_prompt(TurnMode.OPENING_FIRST, _level_ctx(TurnMode.OPENING_FIRST, EASY), version="turn_full_v7")
    assert tf.EASY_FAIR_REBUTTAL_RULE not in user


@pytest.mark.parametrize("level", [MEDIUM, HARD])
@pytest.mark.parametrize("mode", list(TurnMode))
def test_medium_hard_prompts_are_unchanged(mode, level):
    ctx = _level_ctx(mode, level)
    _, user = tf.build_full_prompt(mode, ctx, version="turn_full_v7")
    _, before = tf.build_full_prompt(mode, _case(mode, level), version="turn_full_v7")
    assert user == before
    assert not any(rule in user for rule in EASY_RULES) and "TUYỆT ĐỐI không quá" not in user


def test_easy_stream_prompt_keeps_the_cap_line():
    _, user = tf.build_stream_prompt(TurnMode.CLOSING, _level_ctx(TurnMode.CLOSING, EASY), None, FULL_V7_STREAM)
    assert "- Độ dài bài nói (speech_text): từ" in user and "TUYỆT ĐỐI không quá 150 từ" in user


# ---------------- kiem tra bang code ----------------


@pytest.mark.parametrize("stream", [False, True], ids=["json", "stream"])
async def test_over_the_cap_is_retried_with_feedback(stream):
    make = _stream7 if stream else _out7
    result, fake = await _run([make(TurnMode.REBUTTAL, n_words=260), make(TurnMode.REBUTTAL, n_words=170)],
                              TurnMode.REBUTTAL, stream=stream)
    calls = _turn_calls(result)
    assert result.text is not None and mf.word_count(result.text) == 170
    assert [c.failure_kind for c in calls] == [TurnFailure.EASY_LIMIT, None]
    assert calls[0].speech_checks[TurnFailure.EASY_LIMIT]["word_count"] == 260
    assert "vượt giới hạn 200 từ của độ khó DỄ" in fake.calls[1]["user"]


async def test_a_third_argument_in_the_opening_is_retried():
    third = "Thứ nhất, lập luận một. Thứ hai, lập luận hai. Thứ ba, lập luận ba."
    result, fake = await _run([_out7(TurnMode.OPENING_FIRST, speech=third), _out7(TurnMode.OPENING_FIRST, n_words=210)],
                              TurnMode.OPENING_FIRST)
    assert [c.failure_kind for c in _turn_calls(result)] == [TurnFailure.EASY_LIMIT, None]
    assert "trình bày hơn 2 luận điểm" in fake.calls[1]["user"]


async def test_a_speech_cut_mid_sentence_is_retried():
    result, _ = await _run([_out7(TurnMode.CLOSING, speech="Mình tổng kết lại. Phe mình thắng vì"),
                            _out7(TurnMode.CLOSING, n_words=125)], TurnMode.CLOSING)
    assert [c.failure_kind for c in _turn_calls(result)] == [TurnFailure.EASY_LIMIT, None]


async def test_still_over_the_cap_on_the_last_attempt_is_cut_back_to_a_complete_sentence():
    sentence = " ".join(["lập"] * 19) + " luận."  # 20 tu / cau
    long = " ".join([sentence] * 10)  # 200 tu > tran 150 cua ket luan
    result, _ = await _run([_out7(TurnMode.CLOSING, speech=long)] * SETTINGS.turn_max_attempts, TurnMode.CLOSING)
    assert result.text == " ".join([sentence] * 7)  # 140 tu, cau cuoi tron ven
    assert mf.word_count(result.text) <= 150 and result.text.endswith(".")
    calls = _turn_calls(result)
    assert len(calls) == SETTINGS.turn_max_attempts and calls[0].success
    assert calls[0].speech_checks[TurnFailure.EASY_LIMIT]["trimmed_word_count"] == 140


async def test_last_attempt_prefers_a_clean_trim_over_one_that_keeps_a_third_argument():
    third = "Thứ nhất, lập luận một. Thứ hai, lập luận hai. Thứ ba, lập luận ba."
    sentence = " ".join(["lập"] * 19) + " luận."
    long = " ".join([sentence] * 15)  # 300 tu > tran 250, khong co luan diem thu 3
    responses = [_out7(TurnMode.OPENING_FIRST, speech=third)]
    responses += [_out7(TurnMode.OPENING_FIRST, speech=long)] * (SETTINGS.turn_max_attempts - 1)
    result, _ = await _run(responses, TurnMode.OPENING_FIRST)
    assert "Thứ ba" not in result.text and mf.word_count(result.text) <= 250


@pytest.mark.parametrize("level", [MEDIUM, HARD])
async def test_medium_hard_are_not_capped(level):
    result, _ = await _run([_out7(TurnMode.CLOSING, n_words=300)], TurnMode.CLOSING, level=level)
    assert mf.word_count(result.text) == 300 and [c.failure_kind for c in _turn_calls(result)] == [None]


@pytest.mark.parametrize("text,ok", [
    ("Bên thứ ba cũng có lợi. Mình kết thúc.", True),  # "thứ ba" giua cau khong phai luan diem
    ("Ý một.\n\nThứ ba, ý thêm.", False),
    ("Ý một. Luận điểm thứ tư là thêm.", False),
    ("Ý một. thứ ba, ý thêm.", False),  # khong phan biet hoa thuong
    ("Ý một, còn luận điểm thứ ba là thêm.", False),  # "luan diem thu ba" giua cau van la luan diem
    ('Mình kết bằng "một câu."', True),
])
def test_easy_issue_detection(text, ok):
    assert (tf.easy_issues(text, TurnMode.OPENING_FIRST, 250) == []) is ok


def test_trim_keeps_line_breaks_and_whole_sentences():
    text = "Câu một ngắn.\n\nCâu hai cũng ngắn. Câu ba dài hơn một chút nữa"
    assert tf.trim_to_max_words(text, 7) == "Câu một ngắn.\n\nCâu hai cũng ngắn."
    assert tf.trim_to_max_words("một hai ba bốn năm", 3) == "một hai ba."


def test_levels_constant_covers_all():
    assert set(LEVELS) == {EASY, MEDIUM, HARD}
