"""
Hau kiem LOI VAN cua ket qua cham / coaching (2026-12). KHONG dung den diem so.

1. Tu cam (learner, claim, reason, example, rebuttal, why-because-so; ten tieu chi Evidence, Relevance, Structure,
   Persuasiveness viet trong loi van): sinh lai cac doan van co tu cam DUNG 1 lan; neu
   van con thi thay bang tu tieng Viet tuong ung.
2. Giong nhan xet cua criteria_summary (Session) theo diem trung binh do code tinh: duoi 2.5 cau dau phai neu ly do bi
   tru diem va khong khen suong; 2.5-3.4 phai co diem con thieu; tu 3.5 phai co diem co the lam tot hon. Sai thi sinh
   lai dung 1 lan; van sai thi giu nguyen (chi log).

Lan sinh lai la 1 lan goi LLM rieng, chi viet lai cac doan van can sua, ghi vao eval_audit.jsonl voi nhan rieng
(vd "round_rewrite"). Moi loi o day deu khong lam hong ket qua cham.
"""
import json
import logging
import re
from typing import Any, Iterator, TypeVar

from pydantic import BaseModel

from app.services.audit_log import record_llm_attempt
from app.services.json_utils import extract_json
from app.services.llm_client import LLMClient

logger = logging.getLogger(__name__)

__all__ = ["BANNED_TERMS", "banned_terms", "guard_texts", "replace_banned", "tone_issue"]

T = TypeVar("T", bound=BaseModel)

_SEP = r"[\s\-‐‑‒–—/]{0,3}"
# (pattern, tu thay the). Thu tu quan trong: cum dai truoc.
BANNED_TERMS: list[tuple[re.Pattern, str]] = [
    (re.compile(rf"(?<!\w)why{_SEP}because{_SEP}so(?!\w)", re.IGNORECASE), "Vì sao – Bởi vì – Cho nên"),
    (re.compile(r"(?<!\w)learners?(?!\w)", re.IGNORECASE), "bạn"),
    (re.compile(r"(?<!\w)claims?(?!\w)", re.IGNORECASE), "luận điểm"),
    (re.compile(r"(?<!\w)(?:reasoning|reasons?)(?!\w)", re.IGNORECASE), "lý do"),
    (re.compile(r"(?<!\w)examples?(?!\w)", re.IGNORECASE), "ví dụ"),
    (re.compile(r"(?<!\w)rebuttals?(?!\w)", re.IGNORECASE), "phản biện"),
    # Ten tieu chi tieng Anh trong loi van (field "name" khong bi dung). "Logic" la tu muon thong dung nen khong cam.
    (re.compile(r"(?<!\w)evidences?(?!\w)", re.IGNORECASE), "dẫn chứng"),
    (re.compile(r"(?<!\w)relevance(?!\w)", re.IGNORECASE), "tính liên quan"),
    (re.compile(r"(?<!\w)structure(?!\w)", re.IGNORECASE), "cấu trúc"),
    (re.compile(r"(?<!\w)persuasiveness(?!\w)", re.IGNORECASE), "tính thuyết phục"),
]

# Cac field la loi van hien cho learner. KHONG dung: name, diem, evidence_checks (trich nguyen van bai + fact),
# suggested_evidence (nguon that), raw_model_output.
TEXT_KEYS = frozenset({
    "reasoning", "overall_reasoning", "consistency_note", "strengths", "weaknesses", "suggestions",
    "progress_trend", "overall_strengths", "overall_weaknesses", "overall_suggestions", "note",
    "diagnosis", "methods", "application", "where_to_fix", "drill", "checklist",
    "core_claim", "directions", "evidence_to_look_for",
})
SKIP_KEYS = frozenset({"evidence_checks", "suggested_evidence", "raw_model_output", "delivery_analytics"})

_PRAISE = re.compile(r"(?<!\w)(cao|tốt|hợp lý|rõ ràng|thuyết phục|chặt chẽ|mạch lạc|xuất sắc)(?!\w)", re.IGNORECASE)
# "Tính thuyết phục" / "sức thuyết phục" la ten tieu chi, khong phai loi khen.
_CRITERION_NAME = re.compile(r"(tính|sức|khả năng|mức độ)\s+thuyết phục", re.IGNORECASE)
_CONTRAST = re.compile(r"(?<!\w)(nhưng|tuy nhiên|chưa|thiếu|dù|mặc dù)(?!\w)", re.IGNORECASE)
_LACK = re.compile(
    r"(?<!\w)(chưa|thiếu|không|hạn chế|yếu|sai|mơ hồ|lan man|lạc|bị trừ|kém|rời rạc|nhầm|chung chung|lỏng lẻo)(?!\w)",
    re.IGNORECASE
)
_IMPROVE = re.compile(
    r"(?<!\w)(chưa|thiếu|có thể|nên|cần|hơn nữa|nhưng|tuy nhiên|hạn chế|cải thiện|bổ sung|dù|mặc dù|lỏng lẻo)(?!\w)",
    re.IGNORECASE
)
# Khong phai tu cam (khong tu sinh lai vi chung), nhung doan da phai viet lai thi nhac doi luon. Khong nhac "Con":
# trung voi tu tieng Viet "Con" (vd "Con người") dau cau.
_ENGLISH_LABELS = re.compile(r"(?<!\w)(Logic|Pro)(?!\w)")
_FIRST_SENTENCE = re.compile(r"^.*?(?:[.!?…](?=\s|$)|$)", re.DOTALL)

REWRITE_SYSTEM_PROMPT = """Bạn là biên tập viên lời nhận xét tranh biện. Viết lại TỪNG đoạn văn được giao theo đúng yêu cầu \
đi kèm, GIỮ NGUYÊN ý và nhận định, KHÔNG thêm hay bớt ý, KHÔNG nêu con số điểm mới.
- Viết hoàn toàn bằng tiếng Việt có dấu. Gọi người học là "bạn". Gọi hai phe là "phe Ủng hộ" và "phe Phản đối".
- Thuật ngữ: claim - reasoning - example/impact -> "luận điểm – lý do – ví dụ/tác động"; rebuttal -> "phản biện"; \
why-because-so -> "Vì sao – Bởi vì – Cho nên". Gọi tiêu chí bằng tên tiếng Việt (Lập luận, Dẫn chứng, Tính liên quan, \
Cấu trúc, Tính thuyết phục).
- CẤM các từ: learner, claim, reason, reasoning, example, rebuttal, why-because-so, evidence, relevance, structure, \
persuasiveness (viết hoa hay thường đều cấm).

CHỈ trả về JSON: {"items": [{"id": "<id được giao>", "text": "<đoạn đã viết lại>"}]}"""


def banned_terms(text: str) -> list[str]:
    """Cac tu cam co trong text (theo thu tu xuat hien trong BANNED_TERMS, khong trung)."""
    found = []
    for pattern, _ in BANNED_TERMS:
        found += [m.group(0) for m in pattern.finditer(text) if m.group(0) not in found]
    return found


def replace_banned(text: str) -> str:
    def repl(replacement: str):
        def inner(m: re.Match) -> str:
            return replacement[0].upper() + replacement[1:] if m.group(0)[0].isupper() else replacement
        return inner

    for pattern, replacement in BANNED_TERMS:
        text = pattern.sub(repl(replacement), text)
    return text


def tone_issue(note: str, score: float) -> str | None:
    """Ly do loi van criteria_summary khong khop diem trung binh /5, hoac None neu khop."""
    plain = _CRITERION_NAME.sub("", note)
    if score < 2.5:
        first = _FIRST_SENTENCE.match(plain.strip()).group(0)
        if not _LACK.search(first):
            return f"điểm trung bình {score}/5 (dưới 2.5): câu đầu phải nêu lý do bị trừ điểm"
        if _PRAISE.search(plain) and not _CONTRAST.search(plain):
            return f"điểm trung bình {score}/5 (dưới 2.5): không được khen suông"
        return None
    if score < 3.5:
        if not _LACK.search(plain):
            return f"điểm trung bình {score}/5 (2.5-3.4): phải nêu 1 điểm đạt và 1 điểm còn thiếu cụ thể"
        return None
    if not _IMPROVE.search(plain):
        return f"điểm trung bình {score}/5 (từ 3.5): được khen nhưng phải nêu 1 điểm có thể làm tốt hơn"
    return None


def _collect(obj: Any, path: tuple = ()) -> Iterator[tuple[tuple, str]]:
    if isinstance(obj, dict):
        for key, value in obj.items():
            if key in SKIP_KEYS:
                continue
            if key in TEXT_KEYS:
                if isinstance(value, str):
                    yield path + (key,), value
                elif isinstance(value, list):
                    # Schema: moi list o TEXT_KEYS la list[str]
                    yield from ((path + (key, i), s) for i, s in enumerate(value) if isinstance(s, str))
                else:
                    yield from _collect(value, path + (key,))
            else:
                yield from _collect(value, path + (key,))
    elif isinstance(obj, list):
        for i, value in enumerate(obj):
            yield from _collect(value, path + (i,))


def _set(obj: Any, path: tuple, value: str) -> None:
    for key in path[:-1]:
        obj = obj[key]
    obj[path[-1]] = value


def _rewrite(client: LLMClient, items: dict[str, tuple[str, str]], label: str) -> dict[str, str]:
    """1 lan goi LLM viet lai cac doan {id: (text, yeu cau)}. Loi bat ky -> {} (khong lam hong ket qua cham)."""
    payload = [{"id": i, "text": text, "yeu_cau": ask} for i, (text, ask) in items.items()]
    user_prompt = json.dumps({"items": payload}, ensure_ascii=False)
    raw, error = None, None
    try:
        raw = client.generate(REWRITE_SYSTEM_PROMPT, user_prompt)
        parsed = extract_json(raw)
        out = {
            str(it.get("id")): it["text"].strip()
            for it in parsed.get("items", [])
            if isinstance(it, dict) and str(it.get("id")) in items and isinstance(it.get("text"), str) and it["text"].strip()
        }
        return out
    except Exception as e:  # noqa: BLE001 — hau kiem khong bao gio lam hong lan cham
        error = e
        logger.warning("Viet lai loi van (%s) that bai: %s", label, e)
        return {}
    finally:
        record_llm_attempt(label, 1, REWRITE_SYSTEM_PROMPT, user_prompt, raw, error)


def guard_texts(result: T, client: LLMClient, label: str, tone_scores: dict[tuple, float] | None = None) -> T:
    """
    Hau kiem moi loi van trong `result` (xem TEXT_KEYS). `tone_scores`: {duong dan field: diem trung binh /5} cho cac
    doan phai khop giong theo diem (criteria_summary). Khong co gi can sua thi tra lai dung `result`, khong goi LLM.
    Loi bat ky trong hau kiem -> tra lai `result` nguyen ven (khong bao gio lam hong lan cham).
    """
    try:
        return _guard(result, client, label, tone_scores or {})
    except Exception as e:  # noqa: BLE001
        logger.warning("Hau kiem loi van (%s) bi bo qua: %s", label, e)
        return result


def _guard(result: T, client: LLMClient, label: str, tone_scores: dict[tuple, float]) -> T:
    data = result.model_dump()
    texts = dict(_collect(data))

    def problems(path: tuple, text: str) -> list[str]:
        issues = []
        banned = banned_terms(text)
        if banned:
            issues.append("bỏ các từ cấm: " + ", ".join(banned))
        if path in tone_scores:
            issue = tone_issue(text, tone_scores[path])
            if issue:
                issues.append(issue)
        return issues

    todo = {path: issues for path, text in texts.items() if (issues := problems(path, text))}
    if not todo:
        return result

    for path, issues in todo.items():
        labels = sorted(set(_ENGLISH_LABELS.findall(texts[path])))
        if labels:
            issues.append("đổi sang tiếng Việt: " + ", ".join(labels) + " (Logic -> Lập luận; Pro -> phe Ủng hộ)")
    ids = {str(n): path for n, path in enumerate(todo)}
    rewritten = _rewrite(client, {i: (texts[p], "; ".join(todo[p])) for i, p in ids.items()}, label)
    for i, path in ids.items():
        text = rewritten.get(i, texts[path])
        if banned_terms(text):
            text = replace_banned(text)
        if path in tone_scores and tone_issue(text, tone_scores[path]):
            logger.warning("%s: loi van %s van chua khop diem sau khi viet lai", label, path)
        _set(data, path, text)
    return type(result).model_validate(data)
