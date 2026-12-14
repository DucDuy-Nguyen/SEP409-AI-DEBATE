"""
learner_stance_v1 (2026-12-04): bai learner khong bao ve phe learner (dong y voi AI, noi nham phe, khong neu ly do)
-> luot can tan cong (opening_reply / rebuttal) KHONG phan bac, KHONG chon tien de (OFF_SIDE_TASK). LLM gia.
Ly do: log deploy + repro LLM that — AI phan bac chinh cac y ung ho phe AI -> lat phe ca 3 lan -> luot loi.
"""
import json

import pytest

from app.core.config import Settings
from app.opponent import turn_full as tf
from app.opponent.match_format import TurnMode
from app.opponent.models import DebateSide, LLMCallPurpose
from app.opponent.stance_reviewer import LEARNER_STANCE_VERSION
from tests.conftest import FakeLLMClient, FakeStanceReviewer
from tests.test_turn_full import _ctx, _out, _sp

PRO, CON = DebateSide.PRO, DebateSide.CON
UH, PD, KR = "ung_ho_kien_nghi", "phan_doi_kien_nghi", "khong_ro"
AI_SPEECH = "Mở màn của mình: điện thoại không nên bị cấm."
LEARNER_SPEECH = "Mình đồng ý với bạn, mình không có ý kiến gì thêm."


@pytest.fixture
def stance_check_on(monkeypatch):
    monkeypatch.setattr(tf, "LEARNER_STANCE_VERSIONS", (tf.FULL_V3, tf.FULL_V4_STREAM))


def _rebuttal_ctx():
    # AI phe Phan doi (con): luot 1, 3 cua learner (Đề xuất), luot 2 cua AI; luot 4 la rebuttal cua AI
    return _ctx(CON, 4, [_sp(1, CON, "Mở màn của đội Đề xuất."), _sp(2, CON, AI_SPEECH), _sp(3, CON, LEARNER_SPEECH)])


def _gen(reviewer, version_cls=tf.FullTurnGeneratorV3, outputs=None, llm=None):
    llm = llm or FakeLLMClient(outputs or [_out(TurnMode.REBUTTAL)])
    return version_cls(llm, Settings(_env_file=None), reviewer), llm


def _stance_calls(result):
    return [c for c in result.calls if c.prompt_version == LEARNER_STANCE_VERSION]


@pytest.mark.parametrize("position", [PD, KR])  # phe AI hoac khong ro -> khong bao ve phe learner (Đề xuất = ung ho)
async def test_off_side_learner_turn_gets_no_rebuttal_and_no_target(stance_check_on, position):
    reviewer = FakeStanceReviewer(PD)
    reviewer.learner_stance_position = position
    gen, llm = _gen(reviewer)
    result = await gen.generate(TurnMode.REBUTTAL, _rebuttal_ctx())

    assert result.text is not None
    assert result.target_premise is None and result.learner_claims == []
    prompt = llm.calls[0]["user"]
    assert tf.OFF_SIDE_TASK.format(learner="Đề xuất", ai="Phản đối") in prompt
    assert "Chọn target_premise" not in prompt and tf.MODE_TASK[TurnMode.REBUTTAL].format(learner="Đề xuất") not in prompt
    assert LEARNER_SPEECH in prompt  # AI van doc bai learner
    assert llm.calls[0]["json_schema"]["properties"]["target_premise"] == {"type": "null"}

    (check,) = _stance_calls(result)
    assert check.purpose == LLMCallPurpose.STANCE_REVIEW and check.attempt == 1  # truoc lan sinh dau
    assert check.reviewer_detail["learner_off_side"] is True and check.reviewer_detail["position"] == position
    stance_prompt = reviewer.calls[0]["user"]
    assert AI_SPEECH in stance_prompt and LEARNER_SPEECH in stance_prompt
    assert reviewer.calls[0]["system"] == tf.stance_reviewer.SIDE_CHECK_SYSTEM_PROMPT  # prompt chung, khong co phe
    for leak in ("Đề xuất", "Phản đối", "phe của bạn"):
        assert leak not in stance_prompt  # khong lo phe learner


async def test_on_side_learner_keeps_normal_rebuttal(stance_check_on):
    reviewer = FakeStanceReviewer(PD)
    reviewer.learner_stance_position = UH  # learner Đề xuất ung ho kien nghi = dung phe
    gen, llm = _gen(reviewer)
    result = await gen.generate(TurnMode.REBUTTAL, _rebuttal_ctx())

    assert result.text is not None and result.target_premise
    prompt = llm.calls[0]["user"]
    assert "Bài vừa rồi của đội Đề xuất không bảo vệ" not in prompt and "Chọn target_premise" in prompt
    assert _stance_calls(result)[0].reviewer_detail["learner_off_side"] is False


async def test_learner_stance_errors_fall_back_to_normal_rebuttal(stance_check_on):
    reviewer = FakeStanceReviewer(PD)
    reviewer.learner_stance_responses = ["khong phai json", RuntimeError("503 reviewer down")]
    gen, llm = _gen(reviewer)
    result = await gen.generate(TurnMode.REBUTTAL, _rebuttal_ctx())
    assert result.text is not None and result.target_premise
    assert "Chọn target_premise" in llm.calls[0]["user"]


async def test_stream_generator_also_checks_learner_stance(stance_check_on):
    reviewer = FakeStanceReviewer(PD)
    reviewer.learner_stance_position = PD
    data = json.loads(_out(TurnMode.REBUTTAL))
    speech = data.pop("speech_text")
    raw = json.dumps(data, ensure_ascii=False) + f"\n{tf.SPEECH_DELIMITER}\n" + speech
    llm = FakeLLMClient([raw])
    gen, _ = _gen(reviewer, tf.FullTurnGeneratorV4Stream, llm=llm)
    result = await gen.generate(TurnMode.REBUTTAL, _rebuttal_ctx())
    assert result.text is not None and result.target_premise is None
    assert len(_stance_calls(result)) == 1


@pytest.mark.parametrize("mode, ctx", [
    (TurnMode.CLOSING, lambda: _ctx(CON, 6, [_sp(5, CON, LEARNER_SPEECH)])),  # khong chon tien de
    (TurnMode.REBUTTAL, lambda: _ctx(CON, 4, [_sp(1, CON, "a"), _sp(2, CON, AI_SPEECH)])),  # khong co bai learner moi
])
async def test_no_learner_stance_call_when_turn_attacks_nothing(stance_check_on, mode, ctx):
    reviewer = FakeStanceReviewer(PD)
    gen, _ = _gen(reviewer, outputs=[_out(mode)])
    result = await gen.generate(mode, ctx())
    assert _stance_calls(result) == []


async def test_v2_does_not_check_learner_stance(stance_check_on):
    reviewer = FakeStanceReviewer(PD)
    reviewer.learner_stance_position = PD
    gen, llm = _gen(reviewer, tf.FullTurnGeneratorV2)
    result = await gen.generate(TurnMode.REBUTTAL, _rebuttal_ctx())
    assert _stance_calls(result) == [] and "Chọn target_premise" in llm.calls[0]["user"]


def test_learner_stance_check_is_on_in_production_for_v3_and_stream():
    # conftest tat (monkeypatch) cho test cu: doc gia tri goc trong ma nguon, khong reload module
    from pathlib import Path

    source = Path(tf.__file__).read_text(encoding="utf-8")
    start = source.index("LEARNER_STANCE_VERSIONS = (")
    names = source[start:source.index(")", start)]
    for name in ("FULL_V3", "FULL_V4_STREAM", "FULL_V7", "FULL_V7_STREAM", "FULL_V7_STREAM_NOBURDEN"):
        assert f" {name}," in names.replace("\n", " ")


def test_v3_prompt_tells_ai_not_to_rebut_concessions_and_targets_learner_side_premise():
    ctx = _rebuttal_ctx()
    _, v3 = tf.build_full_prompt(TurnMode.REBUTTAL, ctx, version="turn_full_v3")
    _, v2 = tf.build_full_prompt(TurnMode.REBUTTAL, ctx, version="turn_full_v2")
    assert "nói những ý ủng hộ phe Phản đối (nói nhầm phe): KHÔNG phản bác các ý đó" in v3
    assert tf.TARGET_PREMISE_V3.format(learner="Đề xuất") in v3
    assert "nói nhầm phe" not in v2 and "tiền đề bạn chọn để tấn công (một câu, lấy từ premises)" in v2


def test_stream_prompt_uses_v3_target_rule_and_concession_rule():
    _, user = tf.build_stream_prompt(TurnMode.REBUTTAL, _rebuttal_ctx())
    assert tf.TARGET_PREMISE_V3.format(learner="Đề xuất") in user
    assert "(nói nhầm phe): KHÔNG phản bác các ý đó" in user
