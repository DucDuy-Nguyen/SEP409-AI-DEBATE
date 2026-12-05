import base64
import logging
import os

import httpx
from fastapi import APIRouter, HTTPException, WebSocket
from fastapi.responses import StreamingResponse
from pydantic import BaseModel, Field

from app.config import get_settings
from app.schemas import (
    EmotionSample,
    FrameAnalysisRequest,
    FrameAnalysisResult,
    IntegratedDebateEvaluationRequest,
    IntegratedDebateEvaluationResult,
    MultimodalTurnRequest,
    MultimodalTurnResult,
)
from app.services.analyzer import (
    analyze_multimodal_turn,
    analyze_single_frame,
    count_faces_in_frame,
    decode_base64_image,
)
from app.services import azure_tts
from app.services.deepgram_live import get_realtime_stt_preset, proxy_deepgram_live

logger = logging.getLogger(__name__)

router = APIRouter(prefix="/multimodal", tags=["multimodal"])


@router.post("/analyze-frame", response_model=FrameAnalysisResult)
def analyze_frame_endpoint(req: FrameAnalysisRequest) -> FrameAnalysisResult:
    """
    Nhan 1 frame anh webcam (base64) -> chay DeepFace (YuNet) nhan dien khuon mat & 7 cam xuc.
    """
    try:
        frame = decode_base64_image(req.image_base64)
    except Exception as exc:
        raise HTTPException(status_code=400, detail=f"Anh base64 khong hop le: {exc}")

    return analyze_single_frame(
        frame=frame,
        timestamp=req.timestamp,
        detector_backend=req.detector_backend,
    )


@router.post("/count-faces", response_model=FrameAnalysisResult)
def count_faces_endpoint(req: FrameAnalysisRequest) -> FrameAnalysisResult:
    """
    Lightweight YuNet-only face counting for single-person camera integrity monitoring
    without running DeepFace emotion classification.
    """
    try:
        frame = decode_base64_image(req.image_base64)
    except Exception as exc:
        raise HTTPException(status_code=400, detail=f"Anh base64 khong hop le: {exc}")

    return count_faces_in_frame(
        frame=frame,
        timestamp=req.timestamp,
        detector_backend=req.detector_backend,
    )


@router.post("/analyze-turn", response_model=MultimodalTurnResult)
def analyze_turn_endpoint(req: MultimodalTurnRequest) -> MultimodalTurnResult:
    """
    Phan tich toan dien 1 luot phat bieu tranh bien:
    - Giong noi (Faster-Whisper STT tieng Viet, WPM, Pace Score, Tu dem / Fluency Score)
    - Khuon mat (DeepFace Emotion Distribution, Composure Score, Eye Contact Rate)
    - Diem phong thai tong the (Overall Demeanor Score) + Bieu do PNG bao cao
    """
    try:
        return analyze_multimodal_turn(req)
    except Exception as exc:
        logger.exception("Loi khi phan tich luot noi multimodal: %s", exc)
        raise HTTPException(status_code=500, detail=f"Loi phan tich multimodal: {exc}")


def _build_delivery_feedback_items(multimodal_res: MultimodalTurnResult) -> tuple[list[str], list[str], list[str]]:
    """Tao nhan xet cu the ve Phong thai (DeepFace) & Giong noi (Whisper) de bo sung vao ket qua."""
    strengths: list[str] = []
    weaknesses: list[str] = []
    suggestions: list[str] = []

    f = multimodal_res.facial
    v = multimodal_res.voice

    # Chi nhan xet khuon mat khi thuc su co du lieu frame tu Camera (total_frames_analyzed > 0)
    if f.total_frames_analyzed > 0:
        if f.composure_score >= 75:
            strengths.append(
                f"[Phong thái - DeepFace] Biểu cảm khuôn mặt rất điềm tĩnh và tự tin (Composure đạt {f.composure_score:.1f}%, cảm xúc chủ đạo: {f.dominant_emotion})."
            )
        else:
            weaknesses.append(
                f"[Phong thái - DeepFace] Biểu cảm khuôn mặt còn căng thẳng hoặc dao động (Composure: {f.composure_score:.1f}%, cảm xúc chủ đạo: {f.dominant_emotion})."
            )
            suggestions.append(
                "[Phong thái] Giữ nét mặt bình tĩnh (neutral/happy) và hạn chế biểu cảm căng thẳng khi phản biện."
            )

        if f.eye_contact_rate >= 80:
            strengths.append(f"[Tương tác mắt] Duy trì Eye Contact tốt với ống kính ({f.eye_contact_rate:.1f}%).")
        else:
            weaknesses.append(f"[Tương tác mắt] Tỉ lệ nhìn thẳng vào camera còn thấp ({f.eye_contact_rate:.1f}%).")
            suggestions.append("[Tương tác mắt] Hãy nhìn thẳng vào camera khi nhấn mạnh các luận điểm chính.")

    # Chi nhan xet giong noi khi co thoi luong ghi am thuc te (duration_seconds > 0)
    if v.duration_seconds > 0 and v.word_count > 0:
        if 110 <= v.wpm <= 170:
            strengths.append(f"[Giọng nói - Whisper] Tốc độ nói đạt chuẩn tranh biện ({v.wpm:.1f} WPM — {v.pace_evaluation}).")
        elif v.wpm > 170:
            weaknesses.append(f"[Giọng nói - Whisper] Tốc độ nói hơi nhanh ({v.wpm:.1f} WPM), dễ làm giảm độ rõ của luận cứ.")
            suggestions.append("[Giọng nói] Hạ nhịp độ nói về khoảng 120–160 WPM và ngắt nghỉ rõ sau mỗi luận điểm.")
        else:
            weaknesses.append(f"[Giọng nói - Whisper] Tốc độ nói còn chậm/ngập ngừng ({v.wpm:.1f} WPM — {v.pace_evaluation}).")
            suggestions.append("[Giọng nói] Tăng nhịp độ trình bày lên mức 110–160 WPM để tăng sức thuyết phục.")

        if v.fluency_score >= 85 and v.filler_count == 0:
            strengths.append(f"[Độ trôi chảy] Phát biểu mạch lạc, nhịp ổn định (Fluency: {v.fluency_score:.0f}/100).")
        elif v.filler_count > 0:
            filler_detail = ", ".join(f"'{k}' ({cnt} lần)" for k, cnt in v.filler_words_found.items())
            weaknesses.append(f"[Độ trôi chảy] Xuất hiện {v.filler_count} từ đệm ngập ngừng ({filler_detail}) — Fluency: {v.fluency_score:.0f}/100.")
            suggestions.append("[Độ trôi chảy] Thay vì phát âm từ đệm ('ờ', 'ừm', 'kiểu'), hãy dừng nghỉ 0.5 giây để lấy hơi.")
        elif v.fluency_score < 75:
            weaknesses.append(f"[Độ trôi chảy] Nhịp trình bày còn ngắt quãng hoặc chưa liền mạch (Fluency: {v.fluency_score:.0f}/100).")
            suggestions.append("[Độ trôi chảy] Luyện nói liền mạch theo từng ý chính, tránh ngắt quãng dài giữa câu.")

    return strengths, weaknesses, suggestions


@router.post("/evaluate-speech", response_model=IntegratedDebateEvaluationResult)
def evaluate_speech_endpoint(req: IntegratedDebateEvaluationRequest) -> IntegratedDebateEvaluationResult:
    """
    Pipeline tich hop:
    1. Phan tich Multimodal (DeepFace + Faster-Whisper) de trich xuat Transcript + Delivery Analytics
       (Hoac giu nguyen existing_multimodal_result neu da phan tich xong o buoc /analyze-turn)
    2. Goi sang AI Evaluator Service (/evaluate) de cham diem noi dung lap luan (Logic, Evidence,
       Relevance, Structure, Persuasiveness) ket hop nhan xet phong thai.
    3. KHONG dung fallback gia lap: neu AI Evaluator loi thi tra ve evaluation_error ro rang.
    """
    if req.existing_multimodal_result is not None:
        multimodal_res = req.existing_multimodal_result
    else:
        multimodal_res = analyze_multimodal_turn(req.turn_data)

    arg_text = ""
    if req.turn_data.transcript_override and req.turn_data.transcript_override.strip():
        arg_text = req.turn_data.transcript_override.strip()
    elif multimodal_res.voice.transcript_text.strip():
        arg_text = multimodal_res.voice.transcript_text.strip()

    if not arg_text:
        return IntegratedDebateEvaluationResult(
            multimodal=multimodal_res,
            argument_text_used="",
            content_evaluation=None,
            evaluation_error="Không phát hiện được văn bản giọng nói để chấm điểm nội dung lập luận.",
        )

    settings = get_settings()
    eval_payload = {
        "motion": req.motion,
        "side": req.side,
        "stage": req.stage,
        "argument_text": arg_text,
        "opponent_argument_text": req.opponent_argument_text,
        "delivery_analytics": multimodal_res.delivery_analytics.model_dump(),
    }

    content_eval = None
    eval_error = None
    base_url = settings.evaluator_service_url.rstrip("/")

    try:
        with httpx.Client(timeout=45.0) as client:
            resp = client.post(f"{base_url}/evaluate", json=eval_payload)
            if resp.status_code == 200:
                content_eval = resp.json()
            else:
                try:
                    err_detail = resp.json().get("detail", resp.text)
                except Exception:
                    err_detail = resp.text
                eval_error = f"AI Evaluator ({base_url}) trả về lỗi HTTP {resp.status_code}: {err_detail}"
    except Exception as exc:
        eval_error = f"Không kết nối được tới AI Evaluator ({base_url}): {exc}"

    if content_eval is not None:
        d_str, d_weak, d_sug = _build_delivery_feedback_items(multimodal_res)
        content_eval["strengths"] = list(content_eval.get("strengths") or []) + d_str
        content_eval["weaknesses"] = list(content_eval.get("weaknesses") or []) + d_weak
        content_eval["suggestions"] = list(content_eval.get("suggestions") or []) + d_sug
        content_eval["delivery_analytics"] = multimodal_res.delivery_analytics.model_dump()

    return IntegratedDebateEvaluationResult(
        multimodal=multimodal_res,
        argument_text_used=arg_text,
        content_evaluation=content_eval,
        evaluation_error=eval_error,
    )


@router.post("/demo-sample-audio", response_model=MultimodalTurnResult)
def run_demo_sample_audio() -> MultimodalTurnResult:
    """
    Endpoint tien ich: chay thu nghiem truc tiep tren file ghi am mau D:\\Emotion-Test\\deepface\\debate_audio.wav
    cung chuoi cam xuc mau de kiem chung Faster-Whisper + DeepFace Report ngay tren Web.
    """
    sample_wav = r"D:\Emotion-Test\deepface\debate_audio.wav"
    audio_b64 = None
    if os.path.exists(sample_wav):
        with open(sample_wav, "rb") as f:
            audio_b64 = base64.b64encode(f.read()).decode("utf-8")

    sample_timeline = [
        EmotionSample(time=0.5, dominant="neutral", scores={"neutral": 78.5, "happy": 12.0}, face_detected=True),
        EmotionSample(time=1.0, dominant="neutral", scores={"neutral": 82.0, "happy": 10.0}, face_detected=True),
        EmotionSample(time=1.5, dominant="happy", scores={"happy": 65.0, "neutral": 28.0}, face_detected=True),
        EmotionSample(time=2.0, dominant="neutral", scores={"neutral": 74.0, "surprise": 15.0}, face_detected=True),
        EmotionSample(time=2.5, dominant="surprise", scores={"surprise": 55.0, "neutral": 35.0}, face_detected=True),
        EmotionSample(time=3.0, dominant="neutral", scores={"neutral": 80.0, "happy": 14.0}, face_detected=True),
        EmotionSample(time=3.5, dominant="happy", scores={"happy": 60.0, "neutral": 32.0}, face_detected=True),
        EmotionSample(time=4.0, dominant="neutral", scores={"neutral": 85.0, "happy": 8.0}, face_detected=True),
    ]

    req = MultimodalTurnRequest(
        audio_base64=audio_b64,
        emotion_timeline=sample_timeline,
        total_frames_captured=8,
        duration_seconds=16.0,
        transcript_override=(
            "Kính thưa ban giám khảo, tôi xin trình bày luận điểm tranh biện: "
            "Mạng xã hội mặc dù mang lại khả năng kết nối nhanh chóng nhưng lại làm suy giảm "
            "nghiêm trọng thời gian tương tác trực tiếp và gây ảnh hưởng tiêu cực đến sức khỏe tinh thần của giới trẻ."
        ),
        include_report_chart=True,
    )
    return analyze_multimodal_turn(req)


@router.get("/realtime-stt/config")
def get_realtime_stt_config() -> dict:
    """
    Tra ve cau hinh mac dinh cho Realtime STT (Preset Chuan Deepgram Web):
    WebM/Opus, Raw Voice, endpointing 300ms, smart_format OFF, model nova-2, language vi.
    """
    return get_realtime_stt_preset(get_settings())


@router.websocket("/ws/transcribe")
async def realtime_stt_websocket(websocket: WebSocket) -> None:
    """
    WebSocket proxy cho Deepgram Live STT (truyen audio chunk -> nhan interim/final text realtime).
    Route qua YARP Gateway: ws://<gateway>/api/multimodal/ws/transcribe
    """
    await proxy_deepgram_live(websocket, get_settings())


class TtsRequest(BaseModel):
    text: str = Field(..., min_length=1, max_length=azure_tts.MAX_TEXT_CHARS)
    voice: str | None = None


@router.get("/tts/config")
def get_tts_config() -> dict:
    """FE: co doc bang Azure duoc khong (khong co key -> dung giong cua trinh duyet), giong mac dinh, giong cho phep."""
    settings = get_settings()
    return {
        "configured": azure_tts.is_configured(settings),
        "voice": azure_tts.resolve_voice(settings, None),
        "voices": azure_tts.voice_options(settings),
        "max_chars": azure_tts.MAX_TEXT_CHARS,
    }


@router.post("/tts")
async def text_to_speech(req: TtsRequest) -> StreamingResponse:
    """
    Doc 1 cau (toi da MAX_TEXT_CHARS ky tu) bang Azure AI Speech, tra MP3 stream. 503 chua cau hinh key; 429 Azure
    gioi han / het han muc Free; 502 loi khac -> FE chuyen sang giong cua trinh duyet.
    """
    if not req.text.strip():
        raise HTTPException(status_code=422, detail="Văn bản rỗng")
    try:
        body = await azure_tts.synthesize_stream(get_settings(), req.text, req.voice)
    except azure_tts.TtsNotConfigured:
        raise HTTPException(status_code=503, detail="Chưa cấu hình AZURE_SPEECH_KEY / AZURE_SPEECH_REGION")
    except azure_tts.TtsUpstreamError as e:
        raise HTTPException(status_code=e.status, detail=e.message)
    return StreamingResponse(body, media_type=azure_tts.MEDIA_TYPE, headers={"Cache-Control": "no-store"})

