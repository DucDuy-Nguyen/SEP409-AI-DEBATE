"""
Cac model du lieu (Pydantic) cho request/response cua AI Evaluator.

Thiet ke output dang JSON co cau truc (khong dung tag [[ ]] nhu ban prompt
demo truoc) vi JSON de parse chac chan hon trong code that, giam rui ro
regex parse sai khi LLM tra loi khong dung dinh dang tuyet doi.
"""
from enum import Enum
from typing import Literal, Optional

from pydantic import BaseModel, Field, field_validator, model_validator

# Phien ban cong thuc diem tong, de lich su va trung binh Session khong tron hai thang diem
# (docs/AI_DEVELOPMENT_LOG.md muc 3.14). Ban ghi cu khong co truong nay -> mac dinh la LEGACY.
SCORING_VERSION_LEGACY = "v1_5x20"  # 5 tieu chi x 20%: (tong 5 tieu chi / 25) * 10
SCORING_VERSION_CURRENT = "v2_4x25"  # Logic/Evidence/Relevance/Structure x 25%, Persuasiveness 0%

# Preset trong so do learner chon cho phien AI practice (app/services/scoring.py WEIGHT_PRESETS).
# "balanced" = trong so mac dinh cua RUBRIC.
WeightPreset = Literal["balanced", "logic", "evidence", "persuasion"]
WEIGHT_PRESET_DEFAULT = "balanced"

# Chu de kho fact cho kiem chung so lieu (RAG Evidence). "society" chua co fact approved nao -> status "no_fact_base".
EvidenceTopic = Literal["education", "technology", "society", "environment"]


class DebateSide(str, Enum):
    PRO = "pro"
    CON = "con"


class DebateStage(str, Enum):
    OPENING = "opening"
    REBUTTAL = "rebuttal"
    CLOSING = "closing"


class DeliveryAnalytics(BaseModel):
    """
    Chi so phong thai khuon mat (DeepFace) & giong noi (Faster-Whisper) cua luot phat bieu.
    Tuy chon (Optional): khi co mat, AI Evaluator se ket hop nhan xet phong thai vao
    strengths/weaknesses/suggestions va Coaching ma khong lam thay doi cong thuc diem
    hoc thuat v2_4x25 (Logic, Evidence, Relevance, Structure).
    """

    dominant_emotion: str = Field(default="neutral", description="Cam xuc khuon mat chu dao (neutral, happy, surprise, sad, angry, fear, disgust)")
    eye_contact_rate: Optional[float] = Field(default=None, ge=0, le=100, description="Ti le % khung hinh giu eye contact voi camera")
    composure_score: Optional[float] = Field(default=None, ge=0, le=100, description="Chi so diem tinh khuon mat (Neutral + Happy %)")
    confidence_score: Optional[float] = Field(default=None, ge=0, le=100, description="Chi so tu tin tong hop (%)")
    wpm: Optional[float] = Field(default=None, ge=0, description="Toc do noi (tu/phut)")
    pace_evaluation: Optional[str] = Field(default=None, description="Danh gia toc do noi (vi du: Chuan tranh bien 110-170 WPM)")
    pace_score: Optional[float] = Field(default=None, ge=0, le=100, description="Diem toc do noi (/100)")
    filler_count: Optional[int] = Field(default=None, ge=0, description="So lan lap tu dem ngap ngung (ờ, ừm, kiểu...)")
    fluency_score: Optional[float] = Field(default=None, ge=0, le=100, description="Diem do troi chay (/100)")
    overall_demeanor_score: Optional[float] = Field(default=None, ge=0, le=100, description="Diem phong thai tong the (/100)")
    emotion_breakdown: dict[str, float] = Field(default_factory=dict, description="Phan bo % hoac so khung hinh cua 7 cam xuc")


def _motion_not_blank(v: str) -> str:
    """[EVA-13] motion khong duoc rong / toan khoang trang (giong argument_text) -> 422."""
    if not v.strip():
        raise ValueError("motion khong duoc de trong")
    return v


MOTION_DESCRIPTION = "Chu de tranh bien (motion); khong duoc rong hoac chi gom khoang trang, vi du: 'THBT social media does more harm than good'"


class ArgumentEvaluationRequest(BaseModel):
    """Input: 1 luot lap luan cua learner can duoc cham diem."""

    motion: str = Field(..., min_length=1, description=MOTION_DESCRIPTION)
    side: DebateSide = Field(..., description="Learner dang dung ve phia Pro hay Con")
    stage: DebateStage = Field(default=DebateStage.REBUTTAL, description="Giai doan cua lap luan")
    argument_text: str = Field(..., min_length=1, description="Noi dung lap luan can cham")
    opponent_argument_text: Optional[str] = Field(
        default=None,
        description="Lap luan cua doi phuong ngay truoc do (neu co) — giup danh gia tinh relevance/rebuttal",
    )
    delivery_analytics: Optional[DeliveryAnalytics] = Field(
        default=None,
        description="Tuy chon: Chi so phong thai khuon mat (DeepFace) & giong noi (Whisper) cua luot noi",
    )
    topic: Optional[EvidenceTopic] = Field(
        default=None,
        description=(
            "Chu de kho fact de kiem chung so lieu (RAG Evidence, docs/AI_DEVELOPMENT_LOG.md muc 3.21). "
            "Bo trong, hoac service tat RAG_ENABLED, thi cham y nhu truoc"
        ),
    )

    @field_validator("motion")
    @classmethod
    def motion_not_blank(cls, v: str) -> str:
        return _motion_not_blank(v)

    @field_validator("argument_text")
    @classmethod
    def not_blank(cls, v: str) -> str:
        if not v.strip():
            raise ValueError("argument_text khong duoc de trong")
        return v


class CriterionScore(BaseModel):
    """
    Diem cho 1 tieu chi trong rubric (logic, evidence, relevance, structure, persuasiveness).

    Khong co field 'weight' trong response: trong so nam trong RUBRIC (app/prompts/evaluator_prompt.py).
    Tu 2026-10: Logic, Evidence, Relevance, Structure moi tieu chi 25% diem tong; Persuasiveness van
    nam trong `criteria` (co score + reasoning) nhu mot nhan dinh tong the nhung co trong so 0, KHONG
    cong vao diem tong (docs/AI_DEVELOPMENT_LOG.md muc 3.14).
    """

    name: str
    score: int = Field(..., ge=1, le=5)
    reasoning: str = Field(..., description="Giai thich TAI SAO cham diem nay — bat buoc, khong duoc de trong")


# Phien ban cach dung ket qua kiem chung trong diem Evidence (docs/AI_DEVELOPMENT_LOG.md muc 3.21, phuong an D):
# luot cham dung prompt cu (khong chen ket qua kiem chung), Evidence dieu chinh bang code theo so claim CONTRADICTED.
# v1_soft_cap (phuong an C, prompt co khoi kiem chung) da bo. v3: them nhan CONFLICTING (nguon trong kho chua thong nhat),
# khong tru diem (muc 3.21.2). v4: CONFLICTING / CONTRADICTED xet theo tung chi tiet cua claim (muc 3.21.3).
EVIDENCE_CHECK_VERSION = "v4_detail_conflict"


class EvidenceCitation(BaseModel):
    fact_id: str
    content: str = Field(..., description="Noi dung fact rut gon toi da 300 ky tu")
    citation: Optional[str] = Field(default=None, description="Nguon cua fact (vd tac gia - url)")
    url: Optional[str] = Field(default=None, description="Link bai bao / tai lieu goc tu knowledge_source")
    stance: Optional[Literal["supports", "contradicts"]] = Field(default=None, description="Fact xac nhan hay noi trai claim")


class EvidenceClaimSummary(BaseModel):
    claim: str
    label: Literal["SUPPORTED", "CONTRADICTED", "NOT_FOUND", "CONFLICTING"]
    reason: str
    citations: list[EvidenceCitation] = Field(default_factory=list)


class EvidenceCheckSummary(BaseModel):
    """Ket qua kiem chung so lieu/su kien cua luot lap luan, tra kem ket qua cham (chi khi co `topic` va RAG bat)."""

    # no_fact_base: topic chua co fact approved nao trong kho (khong goi LLM tach claim / verify)
    status: Literal["checked", "no_claims", "unavailable", "no_fact_base"]
    claims: list[EvidenceClaimSummary] = Field(default_factory=list)
    counts: dict[str, int] = Field(default_factory=dict)
    evidence_score_before: Optional[int] = Field(default=None, description="Diem Evidence LLM cho (luot cham khong co RAG)")
    evidence_score_after: Optional[int] = Field(default=None, description="Diem Evidence sau khi code dieu chinh")
    rule_applied: str = Field(default="", description="Mo ta luat dieu chinh da ap")
    error: Optional[str] = Field(default=None, description="Ly do khi status = unavailable")
    version: str = EVIDENCE_CHECK_VERSION


class TurnEvidenceCheck(BaseModel):
    """Ket qua kiem chung 1 luot learner trong round (/evaluate/round)."""

    turn_index: int = Field(..., description="Vi tri cua luot trong `turns` cua request")
    excerpt: str = Field(..., description="Toi da 200 ky tu dau cua luot")
    evidence_check: EvidenceCheckSummary


class ArgumentEvaluationResult(BaseModel):
    """
    Output: ket qua cham diem day du cho 1 luot lap luan.

    overall_score: thang 0-10, LUON duoc TINH BANG CONG THUC tu cac tieu chi con:
    overall_score = 2 x Sum(trong so x diem tieu chi), chi 4 tieu chi Logic/Evidence/Relevance/
    Structure x 25% (Persuasiveness khong tinh) — gia tri TAT DINH (deterministic),
    tinh 100% trong app/services/evaluator.py, KHONG doc/dung gia tri overall_score
    (neu co) ma LLM tra ve trong JSON. Du an co thu doi sang de AI tu cham 1
    overall_score doc lap (holistic) trong 1 giai doan, nhung thi nghiem so sanh
    truc tiep 2 cach tinh tren cung du lieu (scripts/compare_overall_score_methods.py)
    cho thay 2 cach NGANG NHAU ve do khop nguoi cham that (r=0.585 vs r=0.601,
    n=22), trong khi Holistic lai KHONG ON DINH giua cac lan cham (xem case
    arg35720 trong docs/AI_DEVELOPMENT_LOG.md) — nen da DAO NGUOC lai ve cong
    thuc de uu tien tinh on dinh + minh bach + kiem chung duoc.
    """

    overall_score: float = Field(
        ..., ge=0, le=10, description="Tinh bang cong thuc tu 4 tieu chi tinh diem (Persuasiveness khong tinh), KHONG doc tu gia tri LLM tu tra ve"
    )
    overall_reasoning: str = Field(
        ...,
        description=(
            "Nhan xet TONG HOP ngan gon ve chat luong lap luan, dua tren 5 tieu chi con — "
            "bat buoc, khong duoc de trong, giu nguyen tac Chain-of-Thought di kem moi ket qua cham diem"
        ),
    )
    criteria: list[CriterionScore]
    strengths: list[str] = Field(default_factory=list)
    weaknesses: list[str] = Field(default_factory=list)
    suggestions: list[str] = Field(
        default_factory=list, description="Goi y cu the de learner cai thien luot lap luan tiep theo"
    )
    raw_model_output: Optional[str] = Field(
        default=None, description="Output tho tu LLM — luu de debug / audit, khong hien thi cho learner"
    )
    scoring_version: str = Field(
        default=SCORING_VERSION_LEGACY,
        description="Phien ban cong thuc diem tong (v1_5x20 cu, v2_4x25 moi); khong tron hai thang khi tinh Session",
    )
    delivery_analytics: Optional[DeliveryAnalytics] = Field(
        default=None,
        description="Chi so phong thai khuon mat & giong noi (neu request co gui kem)",
    )
    evidence_check: Optional[EvidenceCheckSummary] = Field(
        default=None, description="Ket qua kiem chung so lieu (RAG); None khi request khong co topic hoac RAG tat"
    )


# ============================================================================
# ROUND-LEVEL: cham diem toan bo 1 round (vi du: toan bo giai doan Rebuttal),
# gom nhieu luot noi qua lai giua learner va doi phuong (AI hoac nguoi thuc).
# ============================================================================


class TurnSpeaker(str, Enum):
    LEARNER = "learner"
    OPPONENT = "opponent"


class ArgumentTurn(BaseModel):
    """1 luot noi trong round — khong quan tam doi phuong la AI hay nguoi thuc,
    chi can la 1 doan text, dung chung logic cho ca Practice (vs AI) va
    Competition (vs learner khac)."""

    speaker: TurnSpeaker
    text: str = Field(..., min_length=1)
    delivery_analytics: Optional[DeliveryAnalytics] = Field(
        default=None,
        description="Tuy chon: Chi so phong thai (DeepFace + Whisper) cua luot noi nay",
    )


class ReferenceTurn(BaseModel):
    """1 luot cua round TRUOC, chi de doi chieu, KHONG cham (docs/AI_DEVELOPMENT_LOG.md muc 3.17)."""

    round: int = Field(..., ge=1, description="So thu tu round: opening = 1, rebuttal = 2, closing = 3")
    order: int = Field(..., ge=1, description="Thu tu noi trong ca tran, khong trung nhau")
    speaker: TurnSpeaker
    side: DebateSide
    text: str = Field(..., min_length=1)

    @field_validator("text")
    @classmethod
    def not_blank(cls, v: str) -> str:
        if not v.strip():
            raise ValueError("text khong duoc de trong")
        return v


_ROUND_NUMBER_OF_STAGE = {DebateStage.OPENING: 1, DebateStage.REBUTTAL: 2, DebateStage.CLOSING: 3}


class RoundEvaluationRequest(BaseModel):
    """Input: toan bo cac luot noi trong 1 round (1 giai doan) cua 1 learner."""

    motion: str = Field(..., min_length=1, description=MOTION_DESCRIPTION)
    side: DebateSide = Field(..., description="Phia cua learner dang duoc cham (khong phai doi phuong)")
    stage: DebateStage
    turns: list[ArgumentTurn] = Field(..., min_length=1, description="Cac luot noi theo dung thu tu thoi gian")
    reference_turns: list[ReferenceTurn] = Field(
        default_factory=list, description="Tuy chon: cac luot cua cac round truoc, chi la ngu canh, KHONG cham"
    )
    topic: Optional[EvidenceTopic] = Field(
        default=None,
        description="Chu de kho fact de kiem chung so lieu tung luot learner (RAG). Bo trong hoac RAG tat thi cham y nhu cu",
    )
    check_evidence: bool = Field(
        default=True, description="false: khong kiem chung round nay (vd phe AI trong AI practice)"
    )
    weight_preset: WeightPreset = Field(
        default=WEIGHT_PRESET_DEFAULT,
        description="Preset trong so tinh round_score; chi doi phep cong diem, LLM van cham 5 tieu chi y nhu cu",
    )

    @field_validator("motion")
    @classmethod
    def motion_not_blank(cls, v: str) -> str:
        return _motion_not_blank(v)

    @field_validator("turns")
    @classmethod
    def must_have_learner_turn(cls, v: list[ArgumentTurn]) -> list[ArgumentTurn]:
        if not any(t.speaker == TurnSpeaker.LEARNER for t in v):
            raise ValueError("Round phai co it nhat 1 luot noi cua learner de cham diem")
        return v

    @model_validator(mode="after")
    def reference_turns_must_be_consistent(self) -> "RoundEvaluationRequest":
        # Chan payload sai ngay tu dau: gan nham phe o day se lam LLM gan loi doi phuong cho learner (muc 3.16).
        current_round = _ROUND_NUMBER_OF_STAGE[self.stage]
        opponent_side = DebateSide.CON if self.side == DebateSide.PRO else DebateSide.PRO
        orders = [t.order for t in self.reference_turns]
        if len(set(orders)) != len(orders):
            raise ValueError("reference_turns: 'order' bi trung")
        for t in self.reference_turns:
            if t.round >= current_round:
                raise ValueError(f"reference_turns: round {t.round} khong nam truoc round hien tai ({current_round})")
            expected_side = self.side if t.speaker == TurnSpeaker.LEARNER else opponent_side
            if t.side != expected_side:
                raise ValueError(f"reference_turns: luot order={t.order} cua {t.speaker.value} phai la phe {expected_side.value}")
        return self


class RoundEvaluationResult(BaseModel):
    """
    Output: cham diem toan bo 1 round, khong phai trung binh don gian cua tung luot —
    LLM danh gia TINH NHAT QUAN xuyen suot round (giu vung lap truong, phan ung tot
    voi phan bien cua doi phuong qua cac luot, khong chi cham rieng le tung cau).

    round_score: thang 0-10, LUON duoc TINH BANG CONG THUC tu cac tieu chi con:
    round_score = 2 x Sum(trong so x diem tieu chi), chi 4 tieu chi Logic/Evidence/Relevance/
    Structure x 25% (Persuasiveness khong tinh) — gia tri TAT DINH (deterministic),
    KHONG doc/dung gia tri "round_score" (neu co) ma LLM tra ve trong JSON. Ap
    dung dung nguyen tac da chot cho ArgumentEvaluationResult.overall_score (xem
    docs/AI_DEVELOPMENT_LOG.md muc 3.8) sau khi AI tung tra round_score=14.0
    (vuot thang 0-10) gay ValidationError phai retry.
    """

    stage: DebateStage
    round_score: float = Field(
        ..., ge=0, le=10, description="Tinh bang cong thuc tu 4 tieu chi tinh diem (Persuasiveness khong tinh), KHONG doc tu gia tri LLM tu tra ve"
    )
    criteria: list[CriterionScore]
    consistency_note: str = Field(
        ..., description="Nhan xet ve tinh nhat quan cua learner xuyen suot round (co giu vung lap truong khong)"
    )
    strengths: list[str] = Field(default_factory=list)
    weaknesses: list[str] = Field(default_factory=list)
    suggestions: list[str] = Field(default_factory=list)
    raw_model_output: Optional[str] = None
    scoring_version: str = Field(
        default=SCORING_VERSION_LEGACY,
        description="Phien ban cong thuc diem tong (v1_5x20 cu, v2_4x25 moi); Session tra 422 neu cac round khac phien ban",
    )
    evidence_checks: list[TurnEvidenceCheck] = Field(
        default_factory=list, description="Kiem chung tung luot learner; rong khi khong co topic / RAG tat / check_evidence=false"
    )
    evidence_score_before: Optional[int] = Field(default=None, description="Evidence LLM cho truoc khi code dieu chinh")
    evidence_score_after: Optional[int] = Field(default=None, description="Evidence sau khi code dieu chinh")
    evidence_rule_applied: str = Field(default="", description="Mo ta luat dieu chinh da ap (rong neu khong co claim nao duoc kiem)")
    weight_preset: WeightPreset = Field(
        default=WEIGHT_PRESET_DEFAULT, description="Preset trong so da dung de tinh round_score"
    )


# ============================================================================
# SESSION-LEVEL: tong hop diem tu nhieu Round (Opening + Rebuttal + Closing)
# thanh 1 bao cao tong ket cho ca phien tranh bien (feedback report).
# ============================================================================


class SessionEvaluationRequest(BaseModel):
    """
    Input: danh sach ket qua Round DA CHAM XONG (tu RoundEvaluationResult o tren)
    cho 1 learner trong 1 phien tranh bien. Diem tong duoc tinh TOAN HOC (trung
    binh cac round_score, khong goi LLM cham lai lan nua) — LLM chi duoc dung
    de tong hop phan nhan xet dinh tinh (progress, strengths, weaknesses chung),
    tranh ton chi phi cham lai va dam bao diem tong minh bach, kiem chung duoc.
    """

    motion: str = Field(..., min_length=1, description=MOTION_DESCRIPTION)
    side: DebateSide
    rounds: list[RoundEvaluationResult] = Field(
        ...,
        min_length=1,
        description=(
            "Ket qua cac round da cham. TAT CA round phai co CUNG scoring_version (v2_4x25 hien hanh, v1_5x20 cu); "
            "neu khac nhau tra 422 vi diem tong Session la trung binh round_score, khong the tron hai thang diem"
        ),
    )
    skipped_stages: list[DebateStage] = Field(
        default_factory=list, description="Cac giai doan learner khong phat bieu; moi giai doan tinh 0 diem trong overall_score"
    )

    @field_validator("motion")
    @classmethod
    def motion_not_blank(cls, v: str) -> str:
        return _motion_not_blank(v)

    @model_validator(mode="after")
    def rounds_must_share_scoring_version(self):
        """[EVA-34] Khong ghim theo round dau: round khac scoring_version -> 422 voi message ro rang."""
        versions = {r.scoring_version for r in self.rounds}
        if len(versions) > 1:
            by_round = ", ".join(f"rounds[{i}]={r.scoring_version}" for i, r in enumerate(self.rounds))
            raise ValueError(
                f"Cac round co scoring_version khac nhau ({by_round}): diem tong Session la trung binh round_score "
                "nen khong the tron hai thang diem. Hay chi gui cac round cung scoring_version "
                "(cham lai cac round cu bang phien ban hien hanh)."
            )
        presets = {r.weight_preset for r in self.rounds}
        if len(presets) > 1:
            by_round = ", ".join(f"rounds[{i}]={r.weight_preset}" for i, r in enumerate(self.rounds))
            raise ValueError(
                f"Cac round co weight_preset khac nhau ({by_round}): diem tong Session la trung binh round_score "
                "nen moi round phai tinh cung mot bo trong so."
            )
        return self

    @model_validator(mode="after")
    def skipped_stages_must_be_consistent(self) -> "SessionEvaluationRequest":
        if len(set(self.skipped_stages)) != len(self.skipped_stages):
            raise ValueError("skipped_stages: co gia tri trung")
        overlap = set(self.skipped_stages) & {r.stage for r in self.rounds}
        if overlap:
            raise ValueError(f"skipped_stages: {sorted(s.value for s in overlap)} da co trong rounds")
        return self


class CriterionSummary(BaseModel):
    """Tom tat 1 tieu chi ca phien: diem trung binh /5 do code tinh (giong FE), loi van do LLM viet khop voi diem."""

    name: str
    score: float = Field(..., ge=0, le=5, description="Trung binh diem tieu chi tren cac vong co noi, lam tron 1 so le")
    note: str


class SessionEvaluationResult(BaseModel):
    """Output: bao cao tong ket ca phien tranh bien."""

    overall_score: float = Field(
        ..., ge=0, le=10, description="Trung binh cac round_score, moi giai doan trong skipped_stages tinh 0 diem; tinh toan hoc"
    )
    stage_breakdown: dict[str, float] = Field(
        ..., description="Diem tung giai doan da cham, vi du {'opening': 7.2, 'rebuttal': 6.8}; KHONG co giai doan bi bo trong"
    )
    skipped_stages: list[DebateStage] = Field(
        default_factory=list, description="Cac giai doan bi bo trong da tinh 0 diem, de doc lai diem sau nay biet vi sao thap"
    )
    progress_trend: str = Field(..., description="Nhan xet xu huong tien bo/giam sut qua cac giai doan")
    overall_strengths: list[str] = Field(default_factory=list)
    overall_weaknesses: list[str] = Field(default_factory=list)
    overall_suggestions: list[str] = Field(default_factory=list)
    criteria_summary: list[CriterionSummary] = Field(
        default_factory=list,
        description="Tom tat tung tieu chi ca phien (thu tu RUBRIC); rong khi LLM tra sai -> FE hien nhan xet tung vong",
    )
    raw_model_output: Optional[str] = None
    scoring_version: str = Field(
        default=SCORING_VERSION_LEGACY, description="Phien ban cong thuc diem tong, chung cho tat ca round dau vao (Session tu choi round khac phien ban bang 422)"
    )


# ============================================================================
# COACHING (Argument-level + Round-level): goi y SAU KHI da cham — phuong phap
# cai thien theo tieu chi yeu + huong phat trien chinh y cua learner. KHONG
# cham lai, KHONG viet lai bai thay learner.
# ============================================================================

# Khong import RUBRIC tu app.prompts de tranh import vong (evaluator_prompt.py
# import schemas.py) — 5 = so tieu chi trong RUBRIC.
_RUBRIC_CRITERIA_COUNT = 5


def _check_all_criteria(criteria: list[CriterionScore], source_endpoint: str) -> None:
    if len(criteria) != _RUBRIC_CRITERIA_COUNT:
        raise ValueError(
            f"evaluation.criteria phai co du {_RUBRIC_CRITERIA_COUNT} tieu chi "
            f"(nhan duoc {len(criteria)}) — hay truyen nguyen ket qua tu {source_endpoint}"
        )


class ArgumentCoachingRequest(BaseModel):
    """
    Input: bai goc + ket qua /evaluate DA CO, truyen lai nguyen ven (giong cach
    /evaluate/session nhan lai ket qua Round) — khong cham lai, chi 1 lan goi LLM
    va nhat quan voi diem learner da thay.
    """

    request: ArgumentEvaluationRequest
    evaluation: ArgumentEvaluationResult
    weight_preset: WeightPreset = Field(
        default=WEIGHT_PRESET_DEFAULT,
        description="Preset trong so cua phien AI practice; khac balanced thi coaching noi ky hon ve tieu chi uu tien",
    )

    @field_validator("evaluation")
    @classmethod
    def must_have_all_criteria(cls, v: ArgumentEvaluationResult) -> ArgumentEvaluationResult:
        _check_all_criteria(v.criteria, "/evaluate")
        return v


class RoundCoachingRequest(BaseModel):
    """Input: round goc + ket qua /evaluate/round DA CO, truyen lai nguyen ven."""

    request: RoundEvaluationRequest
    evaluation: RoundEvaluationResult

    @field_validator("evaluation")
    @classmethod
    def must_have_all_criteria(cls, v: RoundEvaluationResult) -> RoundEvaluationResult:
        _check_all_criteria(v.criteria, "/evaluate/round")
        return v

    @model_validator(mode="after")
    def stage_must_match(self) -> "RoundCoachingRequest":
        # Chan ghep nham ket qua cua round khac (vi du request opening + evaluation rebuttal).
        if self.request.stage != self.evaluation.stage:
            raise ValueError(
                f"request.stage ({self.request.stage.value}) khac evaluation.stage "
                f"({self.evaluation.stage.value}) — evaluation phai la ket qua cham cua chinh round nay"
            )
        return self


class PriorityDetail(BaseModel):
    """Phan noi them cho tieu chi learner chon uu tien (preset khac balanced)."""

    where_to_fix: str = Field(..., min_length=1, description="Cho cu the trong bai can cai thien va dang thieu gi")
    drill: str = Field(..., min_length=1, description="1 bai tap ngan learner tu luyen truoc luot / phien sau")
    checklist: list[str] = Field(..., min_length=2, description="Cau hoi tu kiem tra truoc khi noi")


class CriterionCoaching(BaseModel):
    """Goi y cai thien cho 1 tieu chi yeu."""

    name: str
    current_score: int = Field(
        ..., ge=1, le=5, description="Lay tu ket qua cham da co, KHONG doc tu gia tri LLM tu tra ve"
    )
    diagnosis: str = Field(..., description="Van de cu the cua tieu chi nay trong chinh bai nay")
    methods: list[str] = Field(..., min_length=1, description="2-3 ky thuat cu the de cai thien")
    application: str = Field(
        ..., description="Cach ap dung vao chinh bai nay — goi y huong, KHONG viet lai bai thay learner"
    )
    priority_detail: Optional[PriorityDetail] = Field(
        default=None, description="Chi co o tieu chi uu tien (luon dung dau focus_criteria)"
    )


class IdeaDevelopment(BaseModel):
    """Goi y phat trien chinh luan diem learner da neu."""

    core_claim: str = Field(..., description="Tom tat luan diem chinh learner da neu")
    directions: list[str] = Field(..., min_length=1, description="2-4 huong dao sau luan diem")
    evidence_to_look_for: list[str] = Field(
        default_factory=list,
        description="LOAI dan chung nen tim — mo ta loai, KHONG phai so lieu/nguon cu the (tranh bia)",
    )


class CoachingResult(BaseModel):
    """Output: goi y sau khi cham — dung chung cho ca cap Argument va Round."""

    focus_criteria: list[CriterionCoaching]
    idea_development: IdeaDevelopment
    priority_criterion: Optional[str] = Field(
        default=None, description="Tieu chi learner uu tien (theo weight_preset); null khi balanced"
    )
    suggested_evidence: list[EvidenceCitation] = Field(
        default_factory=list,
        description="Dan chung that (da approved) truy xuat tu kho fact_card khi RAG_ENABLED=true va co topic",
    )
    raw_model_output: Optional[str] = Field(
        default=None, description="Output tho tu LLM — luu de debug / audit, khong hien thi cho learner"
    )
