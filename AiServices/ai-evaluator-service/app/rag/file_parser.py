"""Parse uploaded Excel (.xlsx), CSV (.csv), Word (.docx), and text (.txt) files for Knowledge Base ingestion."""

from __future__ import annotations

import csv
import io
from dataclasses import dataclass, field
from datetime import date, datetime
from typing import Optional

VALID_TOPICS = frozenset({"education", "technology", "society", "environment"})
ALLOWED_EXTENSIONS = frozenset({".xlsx", ".csv", ".docx", ".txt"})
MAX_UPLOAD_BYTES = 15 * 1024 * 1024  # 15 MB

_HEADER_ALIASES = {
    "topic": "topic",
    "category": "topic",
    "danh_muc": "topic",
    "chu_de": "topic",
    "title": "title",
    "source_title": "title",
    "nguon": "title",
    "tieu_de": "title",
    "url": "url",
    "source_url": "url",
    "link": "url",
    "citation": "citation",
    "trich_dan": "citation",
    "published_date": "published_date",
    "date": "published_date",
    "ngay_cong_bo": "published_date",
    "content": "content",
    "fact": "content",
    "fact_content": "content",
    "text": "content",
    "noi_dung": "content",
    "auto_approve": "auto_approve",
    "approved": "auto_approve",
    "status": "status",
}


@dataclass
class ParsedFactRow:
    content: str
    citation: Optional[str] = None
    published_date: Optional[date] = None
    status: str = "pending"


@dataclass
class ParsedSourceGroup:
    topic: str
    title: str
    url: Optional[str]
    source_type: str = "document"
    facts: list[ParsedFactRow] = field(default_factory=list)


def _normalize_header(raw: object) -> str:
    text = str(raw or "").strip().lower().replace(" ", "_").replace("-", "_")
    return _HEADER_ALIASES.get(text, text)


def _parse_date(raw: object) -> Optional[date]:
    if raw is None or raw == "":
        return None
    if isinstance(raw, datetime):
        return raw.date()
    if isinstance(raw, date):
        return raw
    text = str(raw).strip()
    if not text:
        return None
    for fmt in ("%Y-%m-%d", "%d/%m/%Y", "%Y/%m/%d", "%m/%d/%Y"):
        try:
            return datetime.strptime(text, fmt).date()
        except ValueError:
            continue
    return None


def _parse_status(row: dict[str, object], default_auto_approve: bool) -> str:
    raw_status = str(row.get("status") or "").strip().lower()
    if raw_status in {"approved", "pending", "rejected"}:
        return raw_status
    raw_auto = row.get("auto_approve")
    if raw_auto is None or str(raw_auto).strip() == "":
        return "approved" if default_auto_approve else "pending"
    if isinstance(raw_auto, bool):
        return "approved" if raw_auto else "pending"
    return "approved" if str(raw_auto).strip().lower() in {"true", "1", "yes", "y", "approved"} else "pending"


def _iter_excel_rows(data: bytes) -> list[dict[str, object]]:
    import openpyxl

    wb = openpyxl.load_workbook(io.BytesIO(data), read_only=True, data_only=True)
    try:
        ws = wb.active
        rows_iter = ws.iter_rows(values_only=True)
        try:
            header_raw = next(rows_iter)
        except StopIteration:
            return []
        headers = [_normalize_header(h) for h in header_raw]
        result: list[dict[str, object]] = []
        for values in rows_iter:
            if not values or all(v is None or str(v).strip() == "" for v in values):
                continue
            row = {headers[i]: values[i] for i in range(min(len(headers), len(values))) if headers[i]}
            result.append(row)
        return result
    finally:
        wb.close()


def _iter_csv_rows(data: bytes) -> list[dict[str, object]]:
    text = data.decode("utf-8-sig")
    reader = csv.DictReader(io.StringIO(text))
    if not reader.fieldnames:
        return []
    result: list[dict[str, object]] = []
    for raw_row in reader:
        row = {_normalize_header(k): v for k, v in raw_row.items() if k is not None}
        if all(v is None or str(v).strip() == "" for v in row.values()):
            continue
        result.append(row)
    return result


def parse_tabular_file(
    data: bytes,
    filename: str,
    default_topic: Optional[str] = None,
    default_title: Optional[str] = None,
    default_url: Optional[str] = None,
    default_citation: Optional[str] = None,
    default_published_date: Optional[date] = None,
    default_auto_approve: bool = False,
) -> tuple[list[ParsedSourceGroup], list[str]]:
    """Parse .xlsx or .csv into grouped sources + warning list for skipped rows."""
    lower = filename.lower()
    if lower.endswith(".xlsx"):
        rows = _iter_excel_rows(data)
    elif lower.endswith(".csv"):
        rows = _iter_csv_rows(data)
    else:
        raise ValueError("Chi ho tro file .xlsx hoac .csv cho dang bang.")

    if not rows:
        raise ValueError("File khong co du lieu nao (hoac thieu dong tieu de).")

    groups: dict[tuple[str, str, Optional[str]], ParsedSourceGroup] = {}
    warnings: list[str] = []
    fallback_title = (default_title or "").strip() or filename

    for idx, row in enumerate(rows, start=2):
        content = str(row.get("content") or "").strip()
        if not content:
            warnings.append(f"Dong {idx}: bo qua vi thieu cot content.")
            continue

        raw_topic = str(row.get("topic") or default_topic or "").strip().lower()
        if raw_topic not in VALID_TOPICS:
            warnings.append(
                f"Dong {idx}: bo qua vi topic '{raw_topic}' khong hop le (chon: education, technology, society, environment)."
            )
            continue

        title = str(row.get("title") or "").strip() or fallback_title
        url = str(row.get("url") or "").strip() or (default_url.strip() if default_url else None)
        citation = str(row.get("citation") or "").strip() or (
            default_citation.strip() if default_citation else None
        )
        if not citation:
            citation = f"{title} ({url})" if title and url else title or url

        pub_date = _parse_date(row.get("published_date")) or default_published_date
        status = _parse_status(row, default_auto_approve)

        key = (raw_topic, title, url)
        group = groups.get(key)
        if group is None:
            group = ParsedSourceGroup(topic=raw_topic, title=title[:300], url=url[:1000] if url else None)
            groups[key] = group

        group.facts.append(
            ParsedFactRow(
                content=content,
                citation=citation[:500] if citation else None,
                published_date=pub_date,
                status=status,
            )
        )

    if not groups:
        detail = "Khong co dong hop le nao de nap."
        if warnings:
            detail += " " + "; ".join(warnings[:3])
        raise ValueError(detail)

    return list(groups.values()), warnings


def parse_docx_text(data: bytes) -> str:
    """Extract clean text from paragraphs and tables in a .docx document."""
    from docx import Document

    doc = Document(io.BytesIO(data))
    parts: list[str] = []
    for p in doc.paragraphs:
        text = p.text.strip()
        if text:
            parts.append(text)
    for table in doc.tables:
        for row in table.rows:
            cells = [c.text.strip() for c in row.cells if c.text and c.text.strip()]
            if cells:
                parts.append(" | ".join(cells))
    return "\n".join(parts).strip()


def parse_txt_text(data: bytes) -> str:
    return data.decode("utf-8-sig").strip()


def build_excel_template() -> bytes:
    """Generate a ready-to-use .xlsx template with example rows for all 3 RAG topics."""
    import openpyxl
    from openpyxl.styles import Alignment, Font, PatternFill

    wb = openpyxl.Workbook()
    ws = wb.active
    ws.title = "KnowledgeBase"

    headers = ["topic", "title", "url", "citation", "published_date", "content", "auto_approve"]
    ws.append(headers)

    header_fill = PatternFill(start_color="008A64", end_color="008A64", fill_type="solid")
    header_font = Font(bold=True, color="FFFFFF")
    for col_idx in range(1, len(headers) + 1):
        cell = ws.cell(row=1, column=col_idx)
        cell.fill = header_fill
        cell.font = header_font
        cell.alignment = Alignment(horizontal="center", vertical="center")

    samples = [
        [
            "education",
            "UNESCO GEM Report 2024",
            "https://www.unesco.org/gem-report/en",
            "UNESCO Global Education Monitoring Report 2024",
            "2024-10-31",
            "Theo báo cáo UNESCO GEM 2024, chỉ khoảng 10% trường học và đại học trên toàn cầu có hướng dẫn chính thức về việc sử dụng AI tạo sinh trong giảng dạy.",
            "true",
        ],
        [
            "society",
            "Pew Research Center Teens & Social Media 2024",
            "https://www.pewresearch.org/internet/",
            "Pew Research Center (2024)",
            "2024-12-12",
            "Khảo sát của Pew Research Center năm 2024 cho thấy 46% thanh thiếu niên Mỹ từ 13 đến 17 tuổi cho biết họ trực tuyến gần như liên tục trên mạng xã hội.",
            "true",
        ],
        [
            "technology",
            "EU AI Act Official Regulation 2024",
            "https://artificialintelligenceact.eu/",
            "European Parliament - EU AI Act (2024)",
            "2024-08-01",
            "Đạo luật AI của Liên minh châu Âu (EU AI Act) có hiệu lực từ ngày 01/08/2024, áp dụng mức phạt tối đa lên tới 35 triệu EUR hoặc 7% doanh thu toàn cầu đối với các hành vi bị cấm.",
            "true",
        ],
    ]
    for row in samples:
        ws.append(row)

    widths = [14, 34, 38, 34, 16, 75, 14]
    for col_idx, width in enumerate(widths, start=1):
        col_letter = openpyxl.utils.get_column_letter(col_idx)
        ws.column_dimensions[col_letter].width = width

    buf = io.BytesIO()
    wb.save(buf)
    return buf.getvalue()

