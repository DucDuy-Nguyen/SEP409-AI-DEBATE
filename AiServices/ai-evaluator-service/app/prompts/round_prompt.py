"""
Prompt builder cho Round-level evaluation.

Khac voi Argument-level (cham 1 luot noi don le), Round-level cham TOAN BO 1
giai doan (vi du: het phan Rebuttal), gom nhieu luot noi qua lai giua learner
va doi phuong. Diem khong phai trung binh don gian cua tung luot — LLM duoc
yeu cau danh gia THEM tinh nhat quan xuyen suot round (co giu vung lap truong,
co phan ung tot voi phan bien cua doi phuong qua tung luot khong).

Dung lai dung 5 tieu chi + thang diem 5 bac + cong thuc quy doi thang 10 nhu
app/prompts/evaluator_prompt.py, de dam bao nhat quan giua 2 cap do cham diem.

GHI CHU (2026-09, DA SUA): Argument-level (evaluator_prompt.py) suy ra
ArgumentContext (SOLO/INTERACTIVE) tu req.opponent_argument_text de doi mo ta
Relevance khi khong co doi phuong. Round-level TRUOC DAY dung cung RUBRIC goc
(tuong duong INTERACTIVE) cho MOI round, ke ca round hoan toan khong co luot
OPPONENT nao trong turns — day chinh la nguyen nhan gay 2 case hallucination
da ghi trong docs/AI_DEVELOPMENT_LOG.md muc 3.4 (S01, S03: ca 2 deu la round
Closing chi co 1 luot noi cua learner, AI bi "thieu ngu canh" nen bia noi dung
khi cham Relevance theo mo ta yeu cau "phan bien doi phuong" khong ton tai).

DA AP DUNG lai co che ArgumentContext cho Round-level: infer_round_context()
ben duoi suy ra INTERACTIVE neu turns co it nhat 1 luot TurnSpeaker.OPPONENT,
nguoc lai SOLO. Tai su dung TRUC TIEP ArgumentContext va _rubric_for_context()
tu evaluator_prompt.py (khong copy-paste lai dict override hay logic chon
rubric) — build_round_evaluation_prompt() gio dung dung rubric (mo ta
Relevance) tuong ung voi context suy ra tu turns.

round_score (2026-09): Cung ap dung lai nguyen tac da chot cho overall_score
o Argument-level — round_score LUON tinh bang cong thuc, KHONG con hoi AI tu
dua ra 1 gia tri rieng (buoc 4 ben duoi va [OUTPUT] JSON da bo yeu cau nay).
Ly do: AI tung tra round_score=14.0 (vuot thang 0-10) gay ValidationError —
cung ban chat voi van de o Argument-level. Xem day du trong
docs/AI_DEVELOPMENT_LOG.md muc 3.8.

Fix A (2026-11, docs/AI_DEVELOPMENT_LOG.md muc 3.16): prompt neu phe doi phuong + thu tu noi, luot doi phuong noi sau
learner khong duoc tinh la "khong phan hoi".

reference_turns (2026-11, muc 3.17): tuy chon, cac luot cua round truoc de doi chieu. Khong truyen thi system prompt va
user prompt y het nhu truoc (tuong thich nguoc); khoi luat _REFERENCE_RULES chi co khi co reference_turns.
"""
from app.prompts.evaluator_prompt import ArgumentContext, GRADING_TIERS, _rubric_as_text, _rubric_for_context
from app.prompts.output_language import OUTPUT_LANGUAGE_RULES, ROUND_TONE_RULES
from app.schemas import DebateSide, RoundEvaluationRequest, TurnSpeaker

STAGE_LABEL = {
    "opening": "Mo dau",
    "rebuttal": "Phan bien",
    "closing": "Ket luan",
}

SIDE_LABEL = {
    "pro": "Ung ho (Pro)",
    "con": "Phan doi (Con)",
}


def infer_round_context(req: RoundEvaluationRequest) -> ArgumentContext:
    """Suy ra ArgumentContext TU DU LIEU THUC TE cua round (turns co chua
    TurnSpeaker.OPPONENT hay khong) — tuong tu infer_argument_context() o
    Argument-level, nhung dua tren turns thay vi opponent_argument_text."""
    if any(t.speaker == TurnSpeaker.OPPONENT for t in req.turns):
        return ArgumentContext.INTERACTIVE
    return ArgumentContext.SOLO


# Khac voi Argument-level (noi "doi phuong" CHI xuat hien trong mo ta tieu chi
# Relevance), prompt Round-level con nhac "doi phuong"/"phan bien" o CA cau mo
# dau va buoc kiem tra tinh nhat quan — neu chi doi mo ta Relevance qua
# _rubric_for_context() se KHONG du de loai bo hoan toan yeu cau "phan ung voi
# doi phuong" khoi 1 round SOLO (van con sot lai o 2 cho nay, van co the gay
# hallucination tuong tu case S01/S03). Vi vay dinh nghia them 2 doan text
# rieng theo context o day, dung CUNG mot pattern dict-tra-cuu nhu
# _CRITERION_OVERRIDES_BY_CONTEXT ben evaluator_prompt.py.
_ROUND_INTRO_BY_CONTEXT: dict[ArgumentContext, str] = {
    ArgumentContext.INTERACTIVE: (
        "danh gia TOAN BO mot round (giai doan) tranh bien cua 1 nguoi tranh bien (learner), "
        "dua tren tat ca cac luot noi qua lai voi doi phuong trong round nay."
    ),
    ArgumentContext.SOLO: (
        "danh gia TOAN BO mot round (giai doan) tranh bien cua 1 nguoi tranh bien (learner), "
        "dua tren toan bo cac luot noi cua learner trong round nay. CHI danh gia dung noi dung "
        "duoc cung cap ben duoi, KHONG duoc gia dinh hay bia them bat ky noi dung nao khac."
    ),
}

_ROUND_CONSISTENCY_STEP_BY_CONTEXT: dict[ArgumentContext, str] = {
    ArgumentContext.INTERACTIVE: (
        "2. Danh gia TINH NHAT QUAN: learner co giu vung lap truong xuyen suot khong, co "
        "phan ung/phan bien tot voi cac luot doi phuong noi TRUOC luot cua learner khong, hay bi lung lay/doi y "
        "mot cach khong hop ly (day la loi sycophancy da duoc ghi nhan o cac he thong AI debate "
        "khac — CAN cham diem thap hon o Logic/Persuasiveness neu phat hien hien tuong nay). "
        "Xem dong [THU TU NOI]: luot doi phuong noi SAU luot cuoi cua learner trong round nay thi learner "
        "chua co co hoi tra loi, KHONG tru diem va KHONG nhan xet learner \"khong phan hoi\" luot do."
    ),
    ArgumentContext.SOLO: (
        "2. Danh gia TINH NHAT QUAN: learner co giu vung lap truong xuyen suot cac luot noi "
        "khong, co tu mau thuan voi chinh minh giua cac luot khong — chi danh gia su nhat quan "
        "NOI TAI trong chinh cac luot noi cua learner."
    ),
}


_REFERENCE_RULES = """
[NGU CANH CAC ROUND TRUOC - BAT BUOC]
- Muc [NGU CANH CAC ROUND TRUOC] trong du lieu la cac luot da noi o round truoc: CHI de doi chieu, KHONG cham, KHONG \
tinh vao diem, KHONG dua vao strengths/weaknesses.
- CHI cham cac luot LEARNER trong muc [TOAN BO CAC LUOT NOI TRONG ROUND].
- Learner duoc phep vien dan noi dung o round truoc: doi chieu voi muc NGU CANH truoc khi ket luan learner "khong co \
bang chung" hay "bop meo" doi phuong.
- Khi learner dat cau hoi hoac chat van doi phuong (vi du "doi ban khong tra loi vi sao...") thi do la learner chi ra \
DOI PHUONG chua tra loi, KHONG phai learner khong tra loi. KHONG viet nhan xet nguoc vai nhu vay.
"""


def _build_round_system_prompt(context: ArgumentContext, has_reference_turns: bool = False) -> str:
    """Dung dung rubric (mo ta Relevance) VA dung doan intro/buoc kiem tra tinh
    nhat quan tuong ung voi ArgumentContext da suy ra tu turns cua round — xem
    infer_round_context(), _rubric_for_context() (tai su dung tu
    evaluator_prompt.py), va 2 dict o tren."""
    rubric_text = _rubric_as_text(_rubric_for_context(context))
    intro_text = _ROUND_INTRO_BY_CONTEXT[context]
    consistency_step_text = _ROUND_CONSISTENCY_STEP_BY_CONTEXT[context]
    reference_rules = _REFERENCE_RULES if has_reference_turns else ""

    return f"""Ban la giam khao tranh bien cong tam, {intro_text}

TOAN BO PHAN GIAI THICH, NHAN XET, GOI Y trong ket qua tra ve PHAI viet bang TIENG VIET. \
Chi rieng ten cac field JSON va ten 5 tieu chi (Logic, Evidence, Relevance, Structure, \
Persuasiveness) giu nguyen tieng Anh.

[TIEU CHI - Logic, Evidence, Relevance, Structure moi tieu chi chiem 25% diem tong; Persuasiveness la nhan dinh tong the, van phai cham nhung KHONG tinh vao diem tong]
{rubric_text}

[HE THONG CHAM DIEM 5 BAC - ap dung cho MOI tieu chi, xet tren TOAN BO round]
{GRADING_TIERS}

[QUY TRINH BAT BUOC]
1. Doc toan bo cac luot noi cua learner trong round theo dung thu tu thoi gian.
{consistency_step_text}
3. Voi TUNG tieu chi, xet tren toan bo round (khong chi 1 luot rieng le), chi ro luot noi \
nao the hien tot / chua tot.
4. Sau khi phan tich xong CA 5 tieu chi, viet "consistency_note": nhan xet TONG HOP ve tinh \
nhat quan cua learner xuyen suot round, dua tren nhung gi vua phan tich o buoc 2 va 3 — day \
la phan Chain-of-Thought bat buoc. KHONG can va KHONG nen tu dua ra 1 round_score rieng — \
diem tong (round_score) se duoc HE THONG TU DONG TINH tu diem 4 tieu chi Logic, Evidence, Relevance, Structure ban vua cham o tren (Persuasiveness van duoc cham nhung KHONG tinh vao diem tong), \
khong can ban tinh hay chot.

[LUU Y CHONG THIEN VI]
- KHONG dung do dai luot noi lam tieu chi ngam.
- KHONG so sanh voi "bai mau chuan" co dinh — tranh bien la kich ban MO.
- Danh gia CA ROUND, khong chi luot noi cuoi cung.
{reference_rules}
{OUTPUT_LANGUAGE_RULES}

{ROUND_TONE_RULES}

[OUTPUT - CHI tra ve JSON hop le, khong them text nao khac ngoai JSON]
{{
  "criteria": [
    {{"name": "Logic", "score": <1-5>, "reasoning": "<giai thich, xet tren ca round, tieng Viet>"}},
    {{"name": "Evidence", "score": <1-5>, "reasoning": "<giai thich, tieng Viet>"}},
    {{"name": "Relevance", "score": <1-5>, "reasoning": "<giai thich, tieng Viet>"}},
    {{"name": "Structure", "score": <1-5>, "reasoning": "<giai thich, tieng Viet>"}},
    {{"name": "Persuasiveness", "score": <1-5>, "reasoning": "<giai thich, tieng Viet>"}}
  ],
  "consistency_note": "<BAT BUOC, nhan xet TONG HOP ve tinh nhat quan xuyen suot round, tieng \
Viet — KHONG phai giai thich cho 1 con so round_score rieng, vi diem tong duoc he thong tu tinh>",
  "strengths": ["<diem manh, tieng Viet>", "..."],
  "weaknesses": ["<diem yeu, chi ro luot noi nao, tieng Viet>", "..."],
  "suggestions": ["<goi y cho round/luot sau, tieng Viet>", "..."]
}}"""


def build_round_user_prompt(req: RoundEvaluationRequest) -> str:
    stage_label = STAGE_LABEL.get(req.stage.value, req.stage.value)
    side_label = SIDE_LABEL.get(req.side.value, req.side.value.upper())
    opponent_side = DebateSide.CON if req.side == DebateSide.PRO else DebateSide.PRO
    speaker_labels = {
        TurnSpeaker.LEARNER: f"LEARNER (phe {req.side.value.capitalize()})",
        TurnSpeaker.OPPONENT: f"DOI PHUONG (phe {opponent_side.value.capitalize()})",
    }

    turns_text = [f"Luot {i} - {speaker_labels[turn.speaker]}: {turn.text}" for i, turn in enumerate(req.turns, start=1)]

    parts = [f"[MOTION]\n{req.motion}", f"[PHIA CUA LEARNER] {side_label}"]
    if infer_round_context(req) == ArgumentContext.INTERACTIVE:
        order = " -> ".join("LEARNER" if turn.speaker == TurnSpeaker.LEARNER else "DOI PHUONG" for turn in req.turns)
        parts.append(f"[PHIA CUA DOI PHUONG] {SIDE_LABEL[opponent_side.value]}")
        parts.append(f"[THU TU NOI] {order}")
    parts.append(f"[GIAI DOAN / ROUND] {stage_label}")
    if req.reference_turns:
        reference_text = [
            f"Round {t.round}, thu tu {t.order} - {speaker_labels[t.speaker]}: {t.text}"
            for t in sorted(req.reference_turns, key=lambda t: t.order)
        ]
        parts.append("[NGU CANH CAC ROUND TRUOC - KHONG CHAM]\n" + "\n\n".join(reference_text))
    parts.append("[TOAN BO CAC LUOT NOI TRONG ROUND, THEO THU TU]\n" + "\n\n".join(turns_text))

    learner_delivery = [
        (i, t.delivery_analytics)
        for i, t in enumerate(req.turns, start=1)
        if t.speaker == TurnSpeaker.LEARNER and t.delivery_analytics is not None
    ]
    if learner_delivery:
        da_summary = []
        for idx, da in learner_delivery:
            assert da is not None
            items = [f"cam xuc={da.dominant_emotion}"]
            if da.composure_score is not None:
                items.append(f"diem tinh={da.composure_score:.1f}%")
            if da.wpm is not None:
                items.append(f"toc do={da.wpm:.1f} WPM")
            if da.filler_count is not None:
                items.append(f"tu dem={da.filler_count}")
            if da.overall_demeanor_score is not None:
                items.append(f"phong thai={da.overall_demeanor_score:.1f}/100")
            da_summary.append(f"- Luot {idx}: " + ", ".join(items))
        parts.append(
            "[CHI SO PHONG THAI & GIONG NOI CUA LEARNER (bo sung nhan xet phong thai vao strengths/weaknesses/suggestions, KHONG thay doi thang cham 4 tieu chi Logic/Evidence/Relevance/Structure)]\n"
            + "\n".join(da_summary)
        )

    return "\n\n".join(parts)


def build_round_evaluation_prompt(req: RoundEvaluationRequest) -> tuple[str, str]:
    """Tra ve (system_prompt, user_prompt), san sang goi LLM.

    System prompt duoc dung dong theo ArgumentContext suy ra tu turns cua req
    (xem infer_round_context) — mo ta Relevance, cau intro, va buoc kiem tra
    tinh nhat quan deu thay doi giua SOLO/INTERACTIVE (xem _rubric_for_context,
    _ROUND_INTRO_BY_CONTEXT, _ROUND_CONSISTENCY_STEP_BY_CONTEXT), phan con lai
    cua prompt giu nguyen.
    """
    context = infer_round_context(req)
    return _build_round_system_prompt(context, bool(req.reference_turns)), build_round_user_prompt(req)
