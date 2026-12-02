"""
Evidence bank: read-only view of the APPROVED fact base for learners, so they can read the evidence and follow the
link to the original article. Registered only when RAG_ENABLED=true (app/main.py). SystemService decides who may call it.
"""
from __future__ import annotations

import logging
from typing import Literal, Optional
from uuid import UUID

from fastapi import APIRouter, HTTPException, Query

from app.schemas import EvidenceTopic

logger = logging.getLogger(__name__)

router = APIRouter(prefix="/rag/evidence-bank", tags=["evidence-bank"])

SearchMode = Literal["keyword", "semantic"]

# Semantic results are ranked by similarity, not filtered: past this depth they are no longer about the query.
SEMANTIC_MAX_RESULTS = 200


def _get_store():
    from app.rag.store import FactStore

    return FactStore()


def _encode_query(text: str) -> list[float]:
    from app.rag.embedder import get_default_embedder

    return get_default_embedder().encode([text])[0]


def _unavailable(exc: Exception) -> HTTPException:
    logger.error("Evidence bank: fact store unavailable: %s", exc)
    return HTTPException(status_code=503, detail="Kho dẫn chứng chưa sẵn sàng (kiểm tra Postgres và RAG_DATABASE_URL).")


def _is_pg_error(exc: Exception) -> bool:
    return type(exc).__module__.startswith("psycopg")


@router.get("/topics")
def list_topics() -> dict:
    try:
        with _get_store() as store:
            counts = store.approved_counts_by_topic()
    except Exception as exc:
        if _is_pg_error(exc):
            raise _unavailable(exc) from exc
        raise
    return {"items": [{"topic": t, "count": c} for t, c in sorted(counts.items())]}


@router.get("/facts")
def search_facts(
    topic: Optional[EvidenceTopic] = Query(default=None),
    q: Optional[str] = Query(default=None, max_length=500),
    mode: SearchMode = Query(default="keyword"),
    page: int = Query(default=1, ge=1),
    page_size: int = Query(default=20, ge=1, le=50),
) -> dict:
    query = (q or "").strip()
    offset = (page - 1) * page_size
    if mode == "semantic":
        if not query:
            raise HTTPException(status_code=400, detail="Tìm theo ý nghĩa cần nội dung cần tìm (q).")
        if offset >= SEMANTIC_MAX_RESULTS:
            return {"items": [], "total": None, "page": page, "page_size": page_size, "mode": mode, "has_more": False}
        limit = min(page_size, SEMANTIC_MAX_RESULTS - offset)
    try:
        with _get_store() as store:
            if mode == "semantic":
                try:
                    embedding = _encode_query(query)
                except Exception as exc:
                    # model not loaded / torch failure: the search is unavailable, not a bad request
                    logger.error("Evidence bank: embedding the query failed: %s", exc)
                    raise HTTPException(status_code=503, detail="Tìm theo ý nghĩa đang tạm thời không khả dụng.") from exc
                # one extra row tells whether a next page exists
                rows = store.semantic_public_facts(embedding, topic, limit + 1, offset)
                has_more = len(rows) > limit and offset + limit < SEMANTIC_MAX_RESULTS
                return {"items": rows[:limit], "total": None, "page": page, "page_size": page_size,
                        "mode": mode, "has_more": has_more}
            items, total = store.list_public_facts(topic, query or None, page_size, offset)
            return {"items": items, "total": total, "page": page, "page_size": page_size,
                    "mode": mode, "has_more": offset + len(items) < total}
    except HTTPException:
        raise
    except Exception as exc:
        if _is_pg_error(exc):
            raise _unavailable(exc) from exc
        raise


@router.get("/facts/{fact_id}")
def get_fact(fact_id: UUID) -> dict:
    try:
        with _get_store() as store:
            fact = store.get_public_fact(fact_id)
    except Exception as exc:
        if _is_pg_error(exc):
            raise _unavailable(exc) from exc
        raise
    if fact is None:
        raise HTTPException(status_code=404, detail="Không tìm thấy dẫn chứng (hoặc dẫn chứng chưa được duyệt).")
    return fact
