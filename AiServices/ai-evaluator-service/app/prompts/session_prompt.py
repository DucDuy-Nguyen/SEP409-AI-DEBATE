"""
Prompt builder cho Session-level report.

Diem tong (overall_score) va diem tung giai doan (stage_breakdown) duoc tinh
TOAN HOC trong session_evaluator.py (trung binh cac round_score da co san),
KHONG goi LLM cham lai — vi cac round da duoc cham roi, cham lai se ton chi
phi va co the ra ket qua khac (thieu nhat quan). LLM CHI duoc dung de tong
hop phan nhan xet dinh tinh (progress_trend, overall_strengths/weaknesses/
suggestions) tu cac ket qua round da co, giup bao cao doc de hieu hon la
liet ke rieng le tung round.
"""
from app.prompts.evaluator_prompt import RUBRIC
from app.prompts.output_language import OUTPUT_LANGUAGE_RULES, SUMMARY_TONE_RULES
from app.schemas import SessionEvaluationRequest

SIDE_LABEL = {
    "pro": "Ung ho (Pro)",
    "con": "Phan doi (Con)",
}

STAGE_LABEL = {
    "opening": "Mo dau",
    "rebuttal": "Phan bien",
    "closing": "Ket luan",
}


SESSION_SYSTEM_PROMPT = """Ban la mot huan luyen vien tranh bien, tong hop bao cao cuoi \
phien cho 1 learner dua tren ket qua cham diem TUNG ROUND da co san (khong can cham lai \
diem so, chi tong hop nhan xet).

TOAN BO PHAN NHAN XET PHAI viet bang TIENG VIET.

[NHIEM VU]
Doc ket qua cham diem cua tat ca cac round (da kem diem so, diem manh/yeu, goi y cua \
tung round), roi tong hop thanh 1 bao cao TONG QUAN cho ca phien:
1. Nhan xet XU HUONG tien bo hay giam sut qua cac giai doan (vi du: hoc vien bat dau \
yeu o Opening nhung cai thien ro ret o Rebuttal).
2. Rut ra 2-4 DIEM MANH chung, xuyen suot nhieu round (khong lap lai y tung round rieng le).
3. Rut ra 2-4 DIEM YEU chung, xuyen suot nhieu round.
4. Dua ra 2-4 GOI Y cu the, uu tien nhung gi anh huong lon nhat den ket qua, de learner \
tap trung cai thien cho phien luyen tap tiep theo.
5. "criteria_summary": voi TUNG tieu chi trong muc [DIEM VA NHAN XET TUNG TIEU CHI] (dung thu tu, du ca 5), viet 1-2 \
cau tom tat ca phien, KHOP voi DIEM TRUNG BINH da cho san (KHONG tu cham lai, KHONG neu con so diem moi). Dua tren \
nhan xet tung vong cua tieu chi do.

[KHONG MAU THUAN - BAT BUOC]
- "overall_strengths", "overall_weaknesses" va "criteria_summary" KHONG duoc mau thuan voi nhau va voi nhan xet tung \
tieu chi. Vi du: tieu chi co diem trung binh duoi 2.5 thi KHONG dua vao diem manh neu khong kem han che; diem yeu \
noi "thieu X trong ca ba vong" thi KHONG viet o cho khac rang ban da lam tot X.

""" + SUMMARY_TONE_RULES + "\n\n" + OUTPUT_LANGUAGE_RULES + """

[OUTPUT - CHI tra ve JSON hop le, khong them text nao khac ngoai JSON]
{
  "progress_trend": "<nhan xet xu huong qua cac giai doan, tieng Viet>",
  "overall_strengths": ["<diem manh chung 1>", "..."],
  "overall_weaknesses": ["<diem yeu chung 1>", "..."],
  "overall_suggestions": ["<goi y cu the cho phien sau>", "..."],
  "criteria_summary": [
    {"name": "Logic", "note": "<1-2 cau tieng Viet>"},
    {"name": "Evidence", "note": "<...>"},
    {"name": "Relevance", "note": "<...>"},
    {"name": "Structure", "note": "<...>"},
    {"name": "Persuasiveness", "note": "<...>"}
  ]
}
"criteria_summary" PHAI du MOI tieu chi co trong muc [DIEM VA NHAN XET TUNG TIEU CHI], dung ten tieng Anh o field "name"."""


# Chi them khi co giai doan bo trong, de phien binh thuong giu nguyen prompt.
_SKIPPED_STAGES_RULE = """

[GIAI DOAN BO TRONG]
Neu du lieu co muc [GIAI DOAN BO TRONG]: learner KHONG phat bieu o cac giai doan do. Phai neu viec bo trong trong \
"progress_trend" va "overall_weaknesses". KHONG duoc suy dien noi dung hay chat luong cua giai doan khong co loi noi."""


def build_session_user_prompt(req: SessionEvaluationRequest) -> str:
    side_label = SIDE_LABEL.get(req.side.value, req.side.value.upper())

    round_summaries = []
    for r in req.rounds:
        stage_label = STAGE_LABEL.get(r.stage.value, r.stage.value)
        round_summaries.append(
            f"--- Round: {stage_label} (round_score = {r.round_score}/10) ---\n"
            f"Tinh nhat quan: {r.consistency_note}\n"
            f"Diem manh: {'; '.join(r.strengths) if r.strengths else 'khong co'}\n"
            f"Diem yeu: {'; '.join(r.weaknesses) if r.weaknesses else 'khong co'}\n"
            f"Goi y: {'; '.join(r.suggestions) if r.suggestions else 'khong co'}"
        )

    parts = [
        f"[MOTION]\n{req.motion}",
        f"[PHIA CUA LEARNER] {side_label}",
        "[KET QUA TUNG ROUND]\n\n" + "\n\n".join(round_summaries),
    ]
    criteria_block = build_criteria_block(req)
    if criteria_block:
        parts.append(criteria_block)
    if req.skipped_stages:
        skipped = ", ".join(STAGE_LABEL.get(s.value, s.value) for s in req.skipped_stages)
        parts.append(f"[GIAI DOAN BO TRONG] {skipped}")
    return "\n\n".join(parts)


CRITERION_LABEL_VI = {
    "Logic": "Lập luận",
    "Evidence": "Dẫn chứng",
    "Relevance": "Tính liên quan",
    "Structure": "Cấu trúc",
    "Persuasiveness": "Tính thuyết phục",
}


def criterion_averages(req: SessionEvaluationRequest) -> dict[str, float]:
    """Diem trung binh /5 cua tung tieu chi tren cac vong co noi (lam tron 1 so le, giong FE). Tieu chi khong co
    trong round nao thi khong co mat."""
    scores: dict[str, list[int]] = {}
    for r in req.rounds:
        for c in r.criteria:
            scores.setdefault(c.name, []).append(c.score)
    return {r["name"]: round(sum(scores[r["name"]]) / len(scores[r["name"]]), 1) for r in RUBRIC if scores.get(r["name"])}


def build_criteria_block(req: SessionEvaluationRequest) -> str:
    """Diem trung binh do code tinh + diem va nhan xet tung vong cua moi tieu chi, de criteria_summary va
    strengths/weaknesses dua tren cung mot nguon (khong cham lai)."""
    averages = criterion_averages(req)
    if not averages:
        return ""
    lines = ["[DIEM VA NHAN XET TUNG TIEU CHI - diem trung binh /5 do he thong tinh, KHONG cham lai]"]
    for name, avg in averages.items():
        lines.append(f"- {name} ({CRITERION_LABEL_VI.get(name, name)}): trung binh {avg}/5")
        for r in req.rounds:
            for c in r.criteria:
                if c.name == name:
                    lines.append(f"    + {STAGE_LABEL.get(r.stage.value, r.stage.value)} {c.score}/5: {c.reasoning}")
    return "\n".join(lines)


def build_session_evaluation_prompt(req: SessionEvaluationRequest) -> tuple[str, str]:
    """Tra ve (system_prompt, user_prompt), san sang goi LLM."""
    system_prompt = SESSION_SYSTEM_PROMPT + (_SKIPPED_STAGES_RULE if req.skipped_stages else "")
    return system_prompt, build_session_user_prompt(req)
