"""
Prompt builder cho Coaching (Argument-level va Round-level): goi y SAU KHI da cham.

Muc dich: learner da biet minh yeu o dau (tu ket qua /evaluate hoac
/evaluate/round), can biet LAM THE NAO de sua — (1) phuong phap cai thien cho
cac tieu chi yeu, (2) huong phat trien chinh y learner da neu. Ca 2 cap dung
chung 1 system prompt (_build_coaching_system_prompt), chi khac doi tuong
(1 luot noi / ca 1 round) va phan bai goc trong user prompt.

Nguyen tac thiet ke:
- Danh sach tieu chi can goi y do CODE chon (app/services/coaching.py), LLM chi
  giai thich — cung tinh than muc 3.8 trong docs/AI_DEVELOPMENT_LOG.md.
- KHONG viet lai bai thay learner (giu nguyen tac "khong bai mau chuan" —
  DEBO/Themis, xem docstring evaluator_prompt.py).
- KHONG bia so lieu/nguon cu the — chi mo ta LOAI dan chung nen tim (muc 2.5
  "khong fact-check" + lich su hallucination muc 3.4).
- Tai su dung ArgumentContext (SOLO/INTERACTIVE) de mo ta tieu chi dung ngu
  canh: bai khong co doi phuong thi khong goi y "phan bien doi phuong".
"""
from app.prompts.evaluator_prompt import (
    ArgumentContext,
    _rubric_as_text,
    _rubric_for_context,
    build_user_prompt,
    infer_argument_context,
)
from app.prompts.output_language import OUTPUT_LANGUAGE_RULES
from app.prompts.round_prompt import build_round_user_prompt, infer_round_context
from app.schemas import ArgumentCoachingRequest, CriterionScore, RoundCoachingRequest

_ARGUMENT_SUBJECT = "lap luan cua chinh ho"
_ROUND_SUBJECT = (
    "TOAN BO 1 round (giai doan) tranh bien cua chinh ho, xet tren tat ca cac luot "
    "noi cua learner trong round"
)

# Round CO luot doi phuong -> them yeu cau goi y cach phan hoi doi phuong tot
# hon. Round SOLO -> KHONG nhac gi den doi phuong (tranh AI bia ra 1 doi thu
# khong ton tai — xem docs/AI_DEVELOPMENT_LOG.md muc 3.4).
_ROUND_INTERACTION_TASK_BY_CONTEXT: dict[ArgumentContext, str] = {
    ArgumentContext.INTERACTIVE: (
        "   - Round nay CO luot cua doi phuong: trong \"application\", neu phu hop, chi ra "
        "learner nen phan hoi luot nao cua doi phuong tot hon va bang cach nao.\n"
    ),
    ArgumentContext.SOLO: "",
}


def _build_coaching_system_prompt(
    rubric_text: str, subject: str, extra_task: str = "", has_verified_evidence: bool = False
) -> str:
    evidence_rule = (
        """- CO DAN CHUNG DA KIEM DUYET: Ben duoi co muc [DAN CHUNG DA KIEM DUYET] (danh so 1, 2, 3...) lay tu kho tri thuc cua he thong. \
TRUOC KHI DUNG, hay KIEM TRA NGHIEM NGAT tung muc xem no co LIEN QUAN TRUC TIEP den dung chu de cu the cua motion hay khong. \
KHONG CHON cac muc chi trung tu khoa chung (vi du: cung co chu "hoc sinh" nhung noi ve ky thi THPT hoac tinh khac khong lien quan den ChatGPT/AI). \
Tra ve danh sach so thu tu (1-based, toi da 3 so) cac muc THUC SU lien quan truc tiep trong field "relevant_fact_indices" (tra ve [] neu KHONG co muc nao lien quan truc tiep). \
CHI duoc trich dan cac muc co mat trong "relevant_fact_indices" (kem dung ten nguon). Neu "relevant_fact_indices" rong, hay mo ta LOAI dan chung nen tim thay vi ep dung dan chung lac de. \
NGOAI cac dan chung trong muc [DAN CHUNG DA KIEM DUYET], TUYET DOI KHONG bia them so lieu, ty le phan tram, ten nghien cuu, ten to chuc, nam hay nguon cu the khac."""
        if has_verified_evidence
        else """- KHONG bia so lieu, ty le phan tram, ten nghien cuu, ten to chuc, nam hay \
nguon cu the. KHONG neu ten quoc gia/thanh pho/su kien cu the nhu la vi du \
"da xay ra" (vi du KHONG viet "cac thanh pho nhu X, Y da ap dung chinh sach \
nay") — nhung khang dinh do co the sai. Chi mo ta LOAI dan chung (vi du: "so \
lieu thong ke ve ty le ... tu co quan y te", "nghien cuu so sanh truoc/sau ...", \
"case study tu cac do thi da ap dung chinh sach tuong tu"), de learner tu tim \
va kiem chung.
- Rang buoc tren ap dung CA KHI dua vi du minh hoa: KHONG viet kieu "vi du: ty \
le tang 30% ..." hay "vi du: 2 gio/ngay ...". Neu can minh hoa thi de trong \
con so (vi du "ty le ...% nguoi dung ...") hoac mo ta dinh tinh. CHI duoc nhac \
lai con so DA CO SAN trong bai cua learner."""
    )
    return f"""Bạn là huấn luyện viên tranh biện, giúp 1 người tranh biện (learner) CẢI THIỆN {subject}, dựa trên kết quả chấm điểm ĐÃ CÓ sẵn.

QUY TẮC NGÔN NGỮ BẮT BUỘC: TOÀN BỘ nội dung giá trị trả về PHẢI viết bằng TIẾNG VIỆT CÓ DẤU (Vietnamese). TUYỆT ĐỐI KHÔNG trả lời bằng tiếng Anh (kể cả khi tên tiêu chí hay tài liệu tham khảo có từ tiếng Anh). Chỉ riêng tên các field JSON và tên tiêu chí (Logic, Evidence, Relevance, Structure, Persuasiveness) giữ nguyên tiếng Anh.

[TIEU CHI DANH GIA - de hieu dung y nghia tung tieu chi]
{rubric_text}

[NHIEM VU]
1. Voi TUNG tieu chi trong danh sach [TIEU CHI CAN GOI Y] (o phan noi dung ben \
duoi) — DUNG va DU cac tieu chi do, DUNG thu tu, KHONG them tieu chi khac:
   - "diagnosis": chi ra van de cu the cua tieu chi nay trong CHINH bai nay \
(dua tren nhan xet da cham).
   - "methods": 2-3 ky thuat/phuong phap CU THE, ap dung duoc ngay de cai thien \
tieu chi nay.
   - "application": goi y cach ap dung cac phuong phap tren vao CHINH bai nay \
(chi ra nen bo sung gi, o cho nao).
{extra_task}2. "idea_development": giup learner PHAT TRIEN CHINH luan diem ho da neu:
   - "core_claim": tom tat 1 cau luan diem chinh learner da neu.
   - "directions": 2-4 huong dao sau luan diem do (vi du: giai thich co che \
vi sao dieu do xay ra, tac dong den ai va o muc do nao, so sanh voi phuong an \
nguoc lai...).
   - "evidence_to_look_for": cac LOAI dan chung nen tim (hoac dan chung da kiem duyet neu co) de ho tro luan diem.

[RANG BUOC BAT BUOC]
- KHONG viet lai bai, KHONG viet doan van mau thay learner — chi goi y huong \
de learner TU viet.
{evidence_rule}
- KHONG cham lai, KHONG ban ve diem so — diem da duoc chot o buoc cham.
- Bam sat noi dung learner THUC SU da viet, KHONG gan cho learner y ho khong noi.

{OUTPUT_LANGUAGE_RULES}

[OUTPUT - CHỈ trả về JSON hợp lệ, TOÀN BỘ giá trị viết bằng TIẾNG VIỆT CÓ DẤU, không thêm text nào khác ngoài JSON]
{{
  "focus_criteria": [
    {{"name": "<tên tiêu chí>", "diagnosis": "<chỉ rõ vấn đề bằng tiếng Việt>", "methods": ["<phương pháp 1 bằng tiếng Việt>", "<phương pháp 2 bằng tiếng Việt>"], "application": "<gợi ý áp dụng cụ thể bằng tiếng Việt>"}}
  ],
  "idea_development": {{
    "core_claim": "<tóm tắt 1 câu luận điểm chính bằng tiếng Việt>",
    "directions": ["<hướng phát triển 1 bằng tiếng Việt>", "<hướng phát triển 2 bằng tiếng Việt>"],
    "evidence_to_look_for": ["<loại dẫn chứng cần tìm bằng tiếng Việt>", "<...>"]
  }},
  "relevant_fact_indices": [1]
}}"""


def _format_verified_evidence_block(retrieved_facts: list) -> str:
    lines = []
    for idx, fact in enumerate(retrieved_facts, start=1):
        content = str(getattr(fact, "content", "") or "").strip()[:300]
        citation = str(getattr(fact, "citation", "") or "").strip()
        if citation:
            lines.append(f"{idx}. {content} (Nguon: {citation})")
        else:
            lines.append(f"{idx}. {content}")
    return "[DAN CHUNG DA KIEM DUYET - chi dung cac so lieu/nguon trong danh sach nay]\n" + "\n".join(lines)


def _build_coaching_user_prompt(
    original_text: str,
    criteria: list[CriterionScore],
    summary_label: str,
    summary: str,
    weaknesses: list[str],
    focus_names: list[str],
    retrieved_facts: list | None = None,
    priority_name: str | None = None,
) -> str:
    """original_text la phan bai goc dung lai DUNG nhu luc cham (KHONG dua
    raw_model_output vao)."""
    criteria_lines = [f"- {c.name} ({c.score}/5): {c.reasoning}" for c in criteria]
    weaknesses_text = "; ".join(weaknesses) if weaknesses else "khong co"
    parts = [
        original_text,
        "[KET QUA CHAM DA CO]\n"
        + "\n".join(criteria_lines)
        + f"\n{summary_label}: {summary}"
        + f"\nDiem yeu: {weaknesses_text}",
        "[TIEU CHI CAN GOI Y - dung va du, dung thu tu]\n" + ", ".join(focus_names),
    ]
    if priority_name:
        parts.append(_priority_block(priority_name))
    if retrieved_facts:
        parts.append(_format_verified_evidence_block(retrieved_facts))
    return "\n\n".join(parts)


def _priority_block(priority_name: str) -> str:
    """Learner chon uu tien 1 tieu chi (preset) -> tieu chi do dung dau danh sach va duoc giai thich ky hon."""
    return (
        f"[TIEU CHI UU TIEN] {priority_name}\n"
        "Learner da chon uu tien luyen tieu chi nay. RIENG tieu chi nay (dung dau danh sach):\n"
        '- "methods": 3-4 ky thuat cu the thay vi 2-3.\n'
        '- Them field "priority_detail": {"where_to_fix": "<chi ra doan/cau cu the trong bai can cai thien va dang '
        'thieu gi — KHONG viet lai thay learner>", "drill": "<1 bai tap ngan learner tu luyen truoc luot/phien sau>", '
        '"checklist": ["<3-4 cau hoi learner tu kiem tra truoc khi noi>"]}.\n'
        'Cac tieu chi khac KHONG co "priority_detail".'
    )


def build_coaching_prompt(
    req: ArgumentCoachingRequest,
    focus_names: list[str],
    retrieved_facts: list | None = None,
    priority_name: str | None = None,
) -> tuple[str, str]:
    """Argument-level. Tra ve (system_prompt, user_prompt). Mo ta tieu chi dung
    theo ArgumentContext suy ra tu req.request (co/khong opponent_argument_text)."""
    context = infer_argument_context(req.request)
    rubric_text = _rubric_as_text(_rubric_for_context(context))
    evaluation = req.evaluation
    user_prompt = _build_coaching_user_prompt(
        build_user_prompt(req.request),
        evaluation.criteria,
        "Nhan xet tong hop",
        evaluation.overall_reasoning,
        evaluation.weaknesses,
        focus_names,
        retrieved_facts=retrieved_facts,
        priority_name=priority_name,
    )
    return (
        _build_coaching_system_prompt(rubric_text, _ARGUMENT_SUBJECT, has_verified_evidence=bool(retrieved_facts)),
        user_prompt,
    )


def build_round_coaching_prompt(
    req: RoundCoachingRequest,
    focus_names: list[str],
    retrieved_facts: list | None = None,
    priority_name: str | None = None,
) -> tuple[str, str]:
    """Round-level. Context suy tu req.request.turns (co/khong luot OPPONENT) —
    tai su dung infer_round_context cua round_prompt.py."""
    context = infer_round_context(req.request)
    rubric_text = _rubric_as_text(_rubric_for_context(context))
    evaluation = req.evaluation
    user_prompt = _build_coaching_user_prompt(
        build_round_user_prompt(req.request),
        evaluation.criteria,
        "Nhan xet tinh nhat quan xuyen suot round",
        evaluation.consistency_note,
        evaluation.weaknesses,
        focus_names,
        retrieved_facts=retrieved_facts,
        priority_name=priority_name,
    )
    system_prompt = _build_coaching_system_prompt(
        rubric_text,
        _ROUND_SUBJECT,
        _ROUND_INTERACTION_TASK_BY_CONTEXT[context],
        has_verified_evidence=bool(retrieved_facts),
    )
    return system_prompt, user_prompt
