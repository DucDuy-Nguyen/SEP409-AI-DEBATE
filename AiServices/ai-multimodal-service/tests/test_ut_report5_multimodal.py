"""
Unit test cho Report 5 (template Report5_Unit_Test) - AI Multimodal Service.

Moi test case co ma UTCIDxx khop voi sheet tuong ung trong file Excel.
Ket qua mong doi (expected) duoc viet tu dac ta trong docstring / code comment (tu dem tieng Viet theo ranh gioi tu,
WPM 110-170 la chuan, cach tinh fluency, preset Deepgram, chi cho phep giong Azure da cau hinh, che API key),
KHONG lay tu output cua code.

Chay:  python -m pytest tests/test_ut_report5_multimodal.py -v
"""
import pytest

from app.config import Settings
from app.services.analyzer import compute_voice_metrics_from_text, count_filler_words
from app.services.azure_tts import resolve_voice
from app.services.deepgram_live import resolve_stream_options, sanitize_error_text

RAISES = "raises"
RETURNS = "returns"
S = Settings()
HM, NM = "vi-VN-HoaiMyNeural", "vi-VN-NamMinhNeural"


# ---------------------------------------------------------------- helpers
def _words(n, extra=""):
    """n tu khac nhau (khong co tu dem, khong lap), them `extra` o dau neu co."""
    base = [f"w{i}" for i in range(n - len(extra.split()))]
    return " ".join(extra.split() + base)


def _vm(text, duration):
    m = compute_voice_metrics_from_text(text, duration)
    return m.wpm, m.pace_score, m.fluency_score


def _opt(**kw):
    return resolve_stream_options(S, **kw)


class _Err(Exception):
    pass


# ---------------------------------------------------------------- cases
CASES = {
    "count_filler_words": [
        dict(id="UTCID01", type="N", inputs={"transcript": "\"ờ tôi nghĩ là ừm đúng\""},
             call=lambda: count_filler_words("ờ tôi nghĩ là ừm đúng"), kind=RETURNS, expected=(2, {"ờ": 1, "ừm": 1}),
             show="2, {ờ: 1, ừm: 1}"),
        dict(id="UTCID02", type="N", inputs={"transcript": "\"là và nhà\" (chứa chữ à trong từ)"},
             call=lambda: count_filler_words("là và nhà"), kind=RETURNS, expected=(0, {}), show="0, {}"),
        dict(id="UTCID03", type="N", inputs={"transcript": "\"Ờ ờ Ờ\" (hoa / thường)"},
             call=lambda: count_filler_words("Ờ ờ Ờ"), kind=RETURNS, expected=(3, {"ờ": 3}), show="3, {ờ: 3}"),
        dict(id="UTCID04", type="N", inputs={"transcript": "\"nói chung là tôi đồng ý\""},
             call=lambda: count_filler_words("nói chung là tôi đồng ý"), kind=RETURNS, expected=(1, {"nói chung là": 1}),
             show="1, {nói chung là: 1}"),
        dict(id="UTCID05", type="N", inputs={"transcript": "\"um uh hmm\" (từ đệm tiếng Anh)"},
             call=lambda: count_filler_words("um uh hmm"), kind=RETURNS, expected=(3, {"um": 1, "uh": 1, "hmm": 1}),
             show="3, {um: 1, uh: 1, hmm: 1}"),
        dict(id="UTCID06", type="N", inputs={"transcript": "\"Ờ, ừm... thì là\" (có dấu câu)"},
             call=lambda: count_filler_words("Ờ, ừm... thì là"), kind=RETURNS, expected=(3, {"ờ": 1, "ừm": 1, "thì là": 1}),
             show="3, {ờ: 1, ừm: 1, thì là: 1}"),
        dict(id="UTCID07", type="N", inputs={"transcript": "\"không có từ đệm nào\""},
             call=lambda: count_filler_words("không có từ đệm nào"), kind=RETURNS, expected=(0, {}), show="0, {}"),
        dict(id="UTCID08", type="N", inputs={"transcript": "\"kiểu như tôi thấy\" (1 cụm từ đệm)"},
             call=lambda: count_filler_words("kiểu như tôi thấy")[0], kind=RETURNS, expected=1, show="Tổng = 1 (\"kiểu như\" tính 1 lần)"),
        dict(id="UTCID09", type="B", inputs={"transcript": "\"à\" (1 từ)"},
             call=lambda: count_filler_words("à"), kind=RETURNS, expected=(1, {"à": 1}), show="1, {à: 1}"),
        dict(id="UTCID10", type="B", inputs={"transcript": "\"\" (rỗng)"},
             call=lambda: count_filler_words(""), kind=RETURNS, expected=(0, {}), show="0, {}"),
        dict(id="UTCID11", type="B", inputs={"transcript": "\"   \" (chỉ khoảng trắng)"},
             call=lambda: count_filler_words("   "), kind=RETURNS, expected=(0, {}), show="0, {}"),
        dict(id="UTCID12", type="A", inputs={"transcript": "None"},
             call=lambda: count_filler_words(None), kind=RETURNS, expected=(0, {}), show="0, {}"),
    ],
    "compute_voice_metrics_from_text": [
        dict(id="UTCID01", type="N", inputs={"transcript": "140 từ", "duration_seconds": "60"},
             call=lambda: _vm(_words(140), 60), kind=RETURNS, expected=(140.0, 100.0, 100.0), show="wpm 140, pace 100, fluency 100"),
        dict(id="UTCID02", type="B", inputs={"transcript": "110 từ", "duration_seconds": "60"},
             call=lambda: _vm(_words(110), 60), kind=RETURNS, expected=(110.0, 100.0, 100.0), show="wpm 110, pace 100, fluency 100"),
        dict(id="UTCID03", type="B", inputs={"transcript": "170 từ", "duration_seconds": "60"},
             call=lambda: _vm(_words(170), 60), kind=RETURNS, expected=(170.0, 100.0, 100.0), show="wpm 170, pace 100, fluency 100"),
        dict(id="UTCID04", type="B", inputs={"transcript": "171 từ", "duration_seconds": "60"},
             call=lambda: _vm(_words(171), 60), kind=RETURNS, expected=(171.0, 80.0, 100.0), show="wpm 171, pace 80, fluency 100"),
        dict(id="UTCID05", type="N", inputs={"transcript": "100 từ", "duration_seconds": "60"},
             call=lambda: _vm(_words(100), 60), kind=RETURNS, expected=(100.0, 80.0, 100.0), show="wpm 100, pace 80, fluency 100"),
        dict(id="UTCID06", type="N", inputs={"transcript": "75 từ", "duration_seconds": "60"},
             call=lambda: _vm(_words(75), 60), kind=RETURNS, expected=(75.0, 50.0, 87.0), show="wpm 75, pace 50, fluency 87 (phạt nói chậm 13)"),
        dict(id="UTCID07", type="N", inputs={"transcript": "300 từ", "duration_seconds": "60"},
             call=lambda: _vm(_words(300), 60), kind=RETURNS, expected=(300.0, 50.0, 80.0), show="wpm 300, pace 50, fluency 80 (phạt nói nhanh tối đa 20)"),
        dict(id="UTCID08", type="N", inputs={"transcript": "140 từ, có 2 từ đệm \"ờ ừm\"", "duration_seconds": "60"},
             call=lambda: _vm(_words(140, "ờ ừm"), 60), kind=RETURNS, expected=(140.0, 100.0, 76.0), show="wpm 140, pace 100, fluency 76 (−12 × 2)"),
        dict(id="UTCID09", type="N", inputs={"transcript": "140 từ, lặp 1 lần \"tôi tôi\"", "duration_seconds": "60"},
             call=lambda: _vm(_words(140, "tôi tôi"), 60), kind=RETURNS, expected=(140.0, 100.0, 92.0), show="wpm 140, pace 100, fluency 92 (−8)"),
        dict(id="UTCID10", type="B", inputs={"transcript": "10 từ (< 12 từ)", "duration_seconds": "5"},
             call=lambda: _vm(_words(10), 5), kind=RETURNS, expected=(120.0, 100.0, 75.0), show="wpm 120, pace 100, fluency 75 (trần khi < 12 từ)"),
        dict(id="UTCID11", type="B", inputs={"transcript": "\"\" (rỗng)", "duration_seconds": "60"},
             call=lambda: _vm("", 60), kind=RETURNS, expected=(0.0, 0.0, 0.0), show="wpm 0, pace 0, fluency 0"),
        dict(id="UTCID12", type="A", inputs={"transcript": "130 từ", "duration_seconds": "0 (không truyền)"},
             call=lambda: _vm(_words(130), 0), kind=RETURNS, expected=(130.0, 100.0, 100.0), show="Ước lượng 60 s: wpm 130, pace 100, fluency 100"),
        dict(id="UTCID13", type="A", inputs={"transcript": "130 từ", "duration_seconds": "-5 (âm)"},
             call=lambda: _vm(_words(130), -5), kind=RETURNS, expected=(130.0, 100.0, 100.0), show="Ước lượng 60 s: wpm 130, pace 100, fluency 100"),
    ],
    "resolve_stream_options": [
        dict(id="UTCID01", type="N", inputs={"Tham số override": "Không truyền gì"},
             call=lambda: _opt(), kind=RETURNS,
             expected={"model": "nova-2", "language": "vi", "endpointing": 300, "smart_format": False, "punctuate": True,
                       "encoding": "webm", "sample_rate": 16000, "utterance_end_ms": 1000},
             show="Preset mặc định (nova-2, vi, 300 ms, webm, 16000)"),
        dict(id="UTCID02", type="N", inputs={"Tham số override": "model = \"nova-3\""},
             call=lambda: _opt(model="nova-3")["model"], kind=RETURNS, expected="nova-3", show="model = nova-3"),
        dict(id="UTCID03", type="A", inputs={"Tham số override": "model = \"gpt-4\" (không hỗ trợ)"},
             call=lambda: _opt(model="gpt-4")["model"], kind=RETURNS, expected="nova-2", show="model = nova-2"),
        dict(id="UTCID04", type="N", inputs={"Tham số override": "mode = \"multi\""},
             call=lambda: _opt(mode="multi")["language"], kind=RETURNS, expected="multi", show="language = multi"),
        dict(id="UTCID05", type="A", inputs={"Tham số override": "mode = \"en\" (không hỗ trợ)"},
             call=lambda: _opt(mode="en")["language"], kind=RETURNS, expected="vi", show="language = vi"),
        dict(id="UTCID06", type="B", inputs={"Tham số override": "endpointing = \"10\""},
             call=lambda: _opt(endpointing="10")["endpointing"], kind=RETURNS, expected=10, show="endpointing = 10"),
        dict(id="UTCID07", type="B", inputs={"Tham số override": "endpointing = \"9\""},
             call=lambda: _opt(endpointing="9")["endpointing"], kind=RETURNS, expected=10, show="endpointing = 10"),
        dict(id="UTCID08", type="B", inputs={"Tham số override": "endpointing = \"5001\""},
             call=lambda: _opt(endpointing="5001")["endpointing"], kind=RETURNS, expected=5000, show="endpointing = 5000"),
        dict(id="UTCID09", type="A", inputs={"Tham số override": "endpointing = \"abc\""},
             call=lambda: _opt(endpointing="abc")["endpointing"], kind=RETURNS, expected=300, show="endpointing = 300"),
        dict(id="UTCID10", type="B", inputs={"Tham số override": "sample_rate = \"96000\""},
             call=lambda: _opt(sample_rate="96000")["sample_rate"], kind=RETURNS, expected=48000, show="sample_rate = 48000"),
        dict(id="UTCID11", type="N", inputs={"Tham số override": "encoding = \"linear16\""},
             call=lambda: _opt(encoding="linear16")["encoding"], kind=RETURNS, expected="linear16", show="encoding = linear16"),
        dict(id="UTCID12", type="A", inputs={"Tham số override": "encoding = \"mp3\" (không hỗ trợ)"},
             call=lambda: _opt(encoding="mp3")["encoding"], kind=RETURNS, expected="webm", show="encoding = webm"),
        dict(id="UTCID13", type="N", inputs={"Tham số override": "smart_format = \"yes\", punctuate = \"0\""},
             call=lambda: (lambda o: (o["smart_format"], o["punctuate"]))(_opt(smart_format="yes", punctuate="0")),
             kind=RETURNS, expected=(True, False), show="smart_format = True, punctuate = False"),
    ],
    "resolve_voice": [
        dict(id="UTCID01", type="N", inputs={"AZURE_TTS_VOICES": "Mặc định (6 giọng vi-VN)", "voice": "vi-VN-HoaiMyNeural"},
             call=lambda: resolve_voice(S, HM), kind=RETURNS, expected=HM),
        dict(id="UTCID02", type="N", inputs={"AZURE_TTS_VOICES": "Mặc định (6 giọng vi-VN)", "voice": "vi-VN-Grant:MAI-Voice-2.1"},
             call=lambda: resolve_voice(S, "vi-VN-Grant:MAI-Voice-2.1"), kind=RETURNS, expected="vi-VN-Grant:MAI-Voice-2.1"),
        dict(id="UTCID03", type="N", inputs={"AZURE_TTS_VOICES": "Mặc định (6 giọng vi-VN)", "voice": "None"},
             call=lambda: resolve_voice(S, None), kind=RETURNS, expected=NM),
        dict(id="UTCID04", type="B", inputs={"AZURE_TTS_VOICES": "Mặc định (6 giọng vi-VN)", "voice": "\"\" (rỗng)"},
             call=lambda: resolve_voice(S, ""), kind=RETURNS, expected=NM),
        dict(id="UTCID05", type="A", inputs={"AZURE_TTS_VOICES": "Mặc định (6 giọng vi-VN)", "voice": "en-US-JennyNeural (ngoài danh sách)"},
             call=lambda: resolve_voice(S, "en-US-JennyNeural"), kind=RETURNS, expected=NM),
        dict(id="UTCID06", type="A", inputs={"AZURE_TTS_VOICES": "Mặc định (6 giọng vi-VN)", "voice": "vi-vn-hoaimyneural (sai hoa thường)"},
             call=lambda: resolve_voice(S, "vi-vn-hoaimyneural"), kind=RETURNS, expected=NM),
        dict(id="UTCID07", type="A", inputs={"AZURE_TTS_VOICES": "Mặc định (6 giọng vi-VN)", "voice": "Chuỗi chèn SSML \"vi-VN-HoaiMyNeural\\\"><x\""},
             call=lambda: resolve_voice(S, HM + '"><x'), kind=RETURNS, expected=NM),
        dict(id="UTCID08", type="N", inputs={"AZURE_TTS_VOICES": "\" vi-VN-HoaiMyNeural , vi-VN-NamMinhNeural \" (có khoảng trắng)", "voice": "vi-VN-HoaiMyNeural"},
             call=lambda: resolve_voice(Settings(azure_tts_voices=f" {HM} , {NM} "), HM), kind=RETURNS, expected=HM),
        dict(id="UTCID09", type="B", inputs={"AZURE_TTS_VOICES": "Chỉ \"vi-VN-HoaiMyNeural\" (giọng mặc định không có trong list)", "voice": "None"},
             call=lambda: resolve_voice(Settings(azure_tts_voices=HM), None), kind=RETURNS, expected=HM),
        dict(id="UTCID10", type="B", inputs={"AZURE_TTS_VOICES": "\"\" (rỗng)", "voice": "vi-VN-HoaiMyNeural"},
             call=lambda: resolve_voice(Settings(azure_tts_voices=""), HM), kind=RETURNS, expected=NM),
    ],
    "sanitize_error_text": [
        dict(id="UTCID01", type="N", inputs={"raw": "\"auth failed key=abc123\"", "api_key": "\"abc123\""},
             call=lambda: sanitize_error_text("auth failed key=abc123", "abc123"), kind=RETURNS, expected="auth failed key=[REDACTED]"),
        dict(id="UTCID02", type="N", inputs={"raw": "\"Token abc.def-1 invalid\"", "api_key": "\"\" (không truyền)"},
             call=lambda: sanitize_error_text("Token abc.def-1 invalid"), kind=RETURNS, expected="Token [REDACTED] invalid"),
        dict(id="UTCID03", type="N", inputs={"raw": "\"token XYZ\" (chữ thường)", "api_key": "\"\" (không truyền)"},
             call=lambda: sanitize_error_text("token XYZ"), kind=RETURNS, expected="Token [REDACTED]"),
        dict(id="UTCID04", type="N", inputs={"raw": "\"abc123 / abc123\" (key xuất hiện 2 lần)", "api_key": "\"abc123\""},
             call=lambda: sanitize_error_text("abc123 / abc123", "abc123"), kind=RETURNS, expected="[REDACTED] / [REDACTED]"),
        dict(id="UTCID05", type="N", inputs={"raw": "Exception(\"bad abc123\")", "api_key": "\"abc123\""},
             call=lambda: sanitize_error_text(_Err("bad abc123"), "abc123"), kind=RETURNS, expected="bad [REDACTED]"),
        dict(id="UTCID06", type="N", inputs={"raw": "\"timeout\" (không chứa key)", "api_key": "\"abc123\""},
             call=lambda: sanitize_error_text("timeout", "abc123"), kind=RETURNS, expected="timeout"),
        dict(id="UTCID07", type="A", inputs={"raw": "\"auth failed key=abc123\"", "api_key": "\"  abc123  \" (thừa khoảng trắng)"},
             call=lambda: sanitize_error_text("auth failed key=abc123", "  abc123  "), kind=RETURNS, expected="auth failed key=[REDACTED]"),
        dict(id="UTCID08", type="B", inputs={"raw": "None", "api_key": "\"\" (không truyền)"},
             call=lambda: sanitize_error_text(None), kind=RETURNS, expected="Unknown Deepgram error"),
        dict(id="UTCID09", type="B", inputs={"raw": "\"\" (rỗng)", "api_key": "\"\" (không truyền)"},
             call=lambda: sanitize_error_text(""), kind=RETURNS, expected="Unknown Deepgram error"),
        dict(id="UTCID10", type="A", inputs={"raw": "404 (số, không phải chuỗi)", "api_key": "\"\" (không truyền)"},
             call=lambda: sanitize_error_text(404), kind=RETURNS, expected="404"),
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
