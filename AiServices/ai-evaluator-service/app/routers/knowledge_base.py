"""WF-05 Knowledge Base & Evidence Management API for Organizer/Admin."""

from __future__ import annotations

import logging
import os
from datetime import date
from typing import Literal, Optional
from uuid import UUID

from fastapi import APIRouter, File, Form, HTTPException, Query, UploadFile
from fastapi.responses import Response
from pydantic import BaseModel, Field

from app.rag.chunker import chunk_text
from app.rag.file_parser import (
    ALLOWED_EXTENSIONS,
    MAX_UPLOAD_BYTES,
    build_excel_template,
    parse_docx_text,
    parse_tabular_file,
    parse_txt_text,
)
from app.rag.schemas import FactCard
from app.schemas import EvidenceTopic

logger = logging.getLogger(__name__)

router = APIRouter(prefix="/rag/knowledge-base", tags=["knowledge-base"])

FactStatus = Literal["pending", "approved", "rejected"]
SourceType = Literal["manual", "document", "url", "dataset"]


class CreateKnowledgeSourceRequest(BaseModel):
    topic: EvidenceTopic
    source_type: SourceType = "manual"
    title: Optional[str] = Field(default=None, max_length=300)
    url: Optional[str] = Field(default=None, max_length=1000)
    citation: Optional[str] = Field(default=None, max_length=500)
    published_date: Optional[date] = None
    raw_text: Optional[str] = None
    facts: list[str] = Field(default_factory=list)
    auto_approve: bool = False
    chunk_sentences: int = Field(default=3, ge=1, le=10)
    chunk_overlap: int = Field(default=1, ge=0, le=5)
    created_by_user_id: Optional[int] = None


class UpdateFactRequest(BaseModel):
    content: Optional[str] = Field(default=None, min_length=1)
    citation: Optional[str] = Field(default=None, max_length=500)
    published_date: Optional[date] = None
    actor_user_id: Optional[int] = None


class UpdateFactStatusRequest(BaseModel):
    status: FactStatus
    reviewer_user_id: Optional[int] = None


class BatchUpdateFactStatusRequest(BaseModel):
    fact_ids: list[UUID] = Field(..., min_length=1, max_length=200)
    status: FactStatus
    reviewer_user_id: Optional[int] = None


def _get_store():
    from app.rag.store import FactStore

    return FactStore()


def _encode_texts(texts: list[str]) -> list[list[float]]:
    from app.rag.embedder import get_default_embedder

    return get_default_embedder().encode(texts)


def _handle_pg_error(exc: Exception) -> None:
    if type(exc).__module__.startswith("psycopg"):
        logger.error("Postgres RAG store unavailable: %s", exc)
        raise HTTPException(
            status_code=503,
            detail="Kho fact RAG chua san sang (kiem tra Postgres va RAG_DATABASE_URL).",
        ) from exc
    raise exc


@router.get("/stats")
def get_knowledge_base_stats() -> dict:
    try:
        with _get_store() as store:
            return store.get_stats()
    except HTTPException:
        raise
    except Exception as exc:
        _handle_pg_error(exc)


@router.get("/sources")
def list_knowledge_sources(
    topic: Optional[EvidenceTopic] = Query(default=None),
    page: int = Query(default=1, ge=1),
    page_size: int = Query(default=20, ge=1, le=100),
) -> dict:
    try:
        offset = (page - 1) * page_size
        with _get_store() as store:
            items, total = store.list_sources(topic=topic, limit=page_size, offset=offset)
            return {"items": items, "total": total, "page": page, "page_size": page_size}
    except HTTPException:
        raise
    except Exception as exc:
        _handle_pg_error(exc)


@router.post("/sources", status_code=201)
def create_knowledge_source(req: CreateKnowledgeSourceRequest) -> dict:
    if req.chunk_overlap >= req.chunk_sentences:
        raise HTTPException(status_code=400, detail="chunk_overlap phai nho hon chunk_sentences")

    segments = [s.strip() for s in req.facts if s and s.strip()]
    if req.raw_text and req.raw_text.strip():
        segments.extend(
            chunk_text(
                req.raw_text.strip(),
                sentences_per_chunk=req.chunk_sentences,
                overlap=req.chunk_overlap,
            )
        )

    if not segments:
        raise HTTPException(status_code=400, detail="Can cung cap raw_text hoac it nhat 1 fact.")

    citation = req.citation or (f"{req.title} ({req.url})" if req.title and req.url else req.title or req.url)
    status: FactStatus = "approved" if req.auto_approve else "pending"

    try:
        embedding_generated = True
        try:
            embeddings: list[Optional[list[float]]] = _encode_texts(segments)
        except ImportError as imp_err:
            logger.warning("RAG embedder chua duoc cai dat (%s); luu fact khong co vector.", imp_err)
            embeddings = [None for _ in segments]
            embedding_generated = False

        cards = [
            FactCard(
                content=text,
                topic=req.topic,
                citation=citation,
                published_date=req.published_date,
                status=status,
                embedding=emb,
            )
            for text, emb in zip(segments, embeddings)
        ]
        with _get_store() as store:
            unique_cards, skipped_duplicates = (
                store.filter_duplicate_facts(req.topic, cards)
                if hasattr(store, "filter_duplicate_facts")
                else (cards, 0)
            )
            if not unique_cards:
                raise HTTPException(
                    status_code=409,
                    detail="Nội dung dẫn chứng này đã tồn tại trong Kho tri thức (bị trùng lặp).",
                )
            insert_kwargs = {
                "topic": req.topic,
                "source_type": req.source_type,
                "title": req.title,
                "url": req.url,
            }
            if req.created_by_user_id is not None:
                insert_kwargs["created_by_user_id"] = req.created_by_user_id
            source_id = store.insert_source(**insert_kwargs)
            if req.created_by_user_id is not None:
                store.insert_facts(source_id, unique_cards, reviewed_by_user_id=req.created_by_user_id)
            else:
                store.insert_facts(source_id, unique_cards)
            store.commit()
        return {
            "source_id": str(source_id),
            "topic": req.topic,
            "status": status,
            "created_facts": len(unique_cards),
            "skipped_duplicates": skipped_duplicates,
            "embedding_generated": embedding_generated,
        }
    except HTTPException:
        raise
    except Exception as exc:
        _handle_pg_error(exc)


@router.get("/template")
def download_excel_template() -> Response:
    content = build_excel_template()
    return Response(
        content=content,
        media_type="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        headers={"Content-Disposition": 'attachment; filename="knowledge_base_template.xlsx"'},
    )


@router.post("/sources/upload", status_code=201)
async def upload_knowledge_source(
    file: UploadFile = File(...),
    topic: Optional[EvidenceTopic] = Form(default=None),
    title: Optional[str] = Form(default=None),
    url: Optional[str] = Form(default=None),
    citation: Optional[str] = Form(default=None),
    published_date: Optional[date] = Form(default=None),
    auto_approve: bool = Form(default=False),
    chunk_sentences: int = Form(default=3, ge=1, le=10),
    chunk_overlap: int = Form(default=1, ge=0, le=5),
    created_by_user_id: Optional[int] = Form(default=None),
) -> dict:
    filename = (file.filename or "").strip()
    ext = os.path.splitext(filename.lower())[1]
    if ext not in ALLOWED_EXTENSIONS:
        raise HTTPException(
            status_code=400,
            detail="Dinh dang file khong ho tro. Chi chap nhan .xlsx, .csv, .docx, .txt.",
        )

    if chunk_overlap >= chunk_sentences:
        raise HTTPException(status_code=400, detail="chunk_overlap phai nho hon chunk_sentences")

    data = await file.read()
    if not data:
        raise HTTPException(status_code=400, detail="File rong, khong co noi dung de nap.")
    if len(data) > MAX_UPLOAD_BYTES:
        raise HTTPException(status_code=413, detail="File vuot qua gioi han 15 MB.")

    warnings: list[str] = []
    groups = []

    try:
        if ext in {".xlsx", ".csv"}:
            groups, warnings = parse_tabular_file(
                data=data,
                filename=filename,
                default_topic=topic,
                default_title=title,
                default_url=url,
                default_citation=citation,
                default_published_date=published_date,
                default_auto_approve=auto_approve,
            )
        else:
            if not topic:
                raise HTTPException(
                    status_code=400,
                    detail="Vui long chon danh muc (topic: education, technology, society hoac environment) khi tai file Word/Text.",
                )
            raw_text = parse_docx_text(data) if ext == ".docx" else parse_txt_text(data)
            if not raw_text:
                raise HTTPException(status_code=400, detail="Khong trich xuat duoc van ban nao tu file.")
            segments = chunk_text(raw_text, sentences_per_chunk=chunk_sentences, overlap=chunk_overlap)
            if not segments:
                raise HTTPException(status_code=400, detail="Khong tach duoc doan fact nao tu file.")
            doc_title = (title or "").strip() or os.path.splitext(filename)[0]
            doc_url = (url or "").strip() or None
            doc_citation = (citation or "").strip() or (
                f"{doc_title} ({doc_url})" if doc_title and doc_url else doc_title or doc_url
            )
            doc_status: FactStatus = "approved" if auto_approve else "pending"
            from app.rag.file_parser import ParsedFactRow, ParsedSourceGroup

            groups = [
                ParsedSourceGroup(
                    topic=topic,
                    title=doc_title[:300],
                    url=doc_url[:1000] if doc_url else None,
                    source_type="document",
                    facts=[
                        ParsedFactRow(
                            content=seg,
                            citation=doc_citation[:500] if doc_citation else None,
                            published_date=published_date,
                            status=doc_status,
                        )
                        for seg in segments
                    ],
                )
            ]
    except HTTPException:
        raise
    except ValueError as exc:
        raise HTTPException(status_code=400, detail=str(exc)) from exc
    except Exception as exc:
        logger.warning("Failed to parse uploaded knowledge base file %s: %s", filename, exc)
        raise HTTPException(status_code=400, detail=f"Khong the doc file '{filename}': {exc}") from exc

    all_contents = [row.content for grp in groups for row in grp.facts]
    embedding_generated = True
    try:
        all_embeddings: list[Optional[list[float]]] = _encode_texts(all_contents)
    except ImportError as imp_err:
        logger.warning("RAG embedder chua duoc cai dat (%s); luu fact khong co vector.", imp_err)
        all_embeddings = [None for _ in all_contents]
        embedding_generated = False

    created_sources: list[dict] = []
    total_created_facts = 0
    total_skipped_duplicates = 0
    emb_cursor = 0
    try:
        with _get_store() as store:
            for grp in groups:
                count = len(grp.facts)
                grp_embs = all_embeddings[emb_cursor : emb_cursor + count]
                emb_cursor += count
                cards = [
                    FactCard(
                        content=row.content,
                        topic=grp.topic,
                        citation=row.citation,
                        published_date=row.published_date,
                        status=row.status,
                        embedding=emb,
                    )
                    for row, emb in zip(grp.facts, grp_embs)
                ]
                unique_cards, skipped_dups = (
                    store.filter_duplicate_facts(grp.topic, cards)
                    if hasattr(store, "filter_duplicate_facts")
                    else (cards, 0)
                )
                total_skipped_duplicates += skipped_dups
                if not unique_cards:
                    continue
                insert_kwargs = {
                    "topic": grp.topic,
                    "source_type": grp.source_type,
                    "title": grp.title,
                    "url": grp.url,
                }
                if created_by_user_id is not None:
                    insert_kwargs["created_by_user_id"] = created_by_user_id
                source_id = store.insert_source(**insert_kwargs)
                if created_by_user_id is not None:
                    store.insert_facts(source_id, unique_cards, reviewed_by_user_id=created_by_user_id)
                else:
                    store.insert_facts(source_id, unique_cards)
                total_created_facts += len(unique_cards)
                created_sources.append(
                    {
                        "source_id": str(source_id),
                        "topic": grp.topic,
                        "title": grp.title,
                        "created_facts": len(unique_cards),
                        "skipped_duplicates": skipped_dups,
                    }
                )
            if total_created_facts == 0 and total_skipped_duplicates > 0:
                raise HTTPException(
                    status_code=409,
                    detail="Tất cả dẫn chứng trong file đều đã tồn tại trong Kho tri thức (bị trùng lặp).",
                )
            store.commit()

        return {
            "filename": filename,
            "file_type": ext.lstrip("."),
            "created_sources": len(created_sources),
            "created_facts": total_created_facts,
            "skipped_duplicates": total_skipped_duplicates,
            "skipped_rows": len(warnings),
            "warnings": warnings[:20],
            "embedding_generated": embedding_generated,
            "sources": created_sources,
        }
    except HTTPException:
        raise
    except Exception as exc:
        _handle_pg_error(exc)


@router.delete("/sources/{source_id}")
def delete_knowledge_source(source_id: UUID) -> dict:
    try:
        with _get_store() as store:
            deleted = store.delete_source(source_id)
            if not deleted:
                raise HTTPException(status_code=404, detail="Khong tim thay knowledge source.")
            store.commit()
        return {"deleted": True, "source_id": str(source_id)}
    except HTTPException:
        raise
    except Exception as exc:
        _handle_pg_error(exc)


@router.get("/facts")
def list_facts(
    topic: Optional[EvidenceTopic] = Query(default=None),
    status: Optional[FactStatus] = Query(default=None),
    source_id: Optional[UUID] = Query(default=None),
    q: Optional[str] = Query(default=None),
    created_by_user_id: Optional[int] = Query(default=None),
    reviewed_by_user_id: Optional[int] = Query(default=None),
    page: int = Query(default=1, ge=1),
    page_size: int = Query(default=20, ge=1, le=100),
) -> dict:
    try:
        offset = (page - 1) * page_size
        with _get_store() as store:
            list_kwargs = {
                "topic": topic,
                "status": status,
                "source_id": source_id,
                "query": q,
                "limit": page_size,
                "offset": offset,
            }
            if created_by_user_id is not None:
                list_kwargs["created_by_user_id"] = created_by_user_id
            if reviewed_by_user_id is not None:
                list_kwargs["reviewed_by_user_id"] = reviewed_by_user_id
            items, total = store.list_facts(**list_kwargs)
            return {"items": items, "total": total, "page": page, "page_size": page_size}
    except HTTPException:
        raise
    except Exception as exc:
        _handle_pg_error(exc)


@router.patch("/facts/{fact_id}")
def update_fact(fact_id: UUID, req: UpdateFactRequest) -> dict:
    try:
        embedding = None
        if req.content is not None:
            try:
                embedding = _encode_texts([req.content])[0]
            except ImportError as imp_err:
                logger.warning("RAG embedder chua duoc cai dat (%s); cap nhat text khong co vector.", imp_err)
        with _get_store() as store:
            if req.actor_user_id is not None and hasattr(store, "get_fact_owner"):
                exists, owner_id = store.get_fact_owner(fact_id)
                if not exists:
                    raise HTTPException(status_code=404, detail="Khong tim thay fact card.")
                if owner_id != req.actor_user_id:
                    raise HTTPException(
                        status_code=403,
                        detail="Bạn chỉ có quyền chỉnh sửa dẫn chứng do chính mình tạo.",
                    )
            updated = store.update_fact(
                fact_id,
                content=req.content,
                citation=req.citation,
                published_date=req.published_date,
                embedding=embedding,
            )
            if updated is None:
                raise HTTPException(status_code=404, detail="Khong tim thay fact card.")
            store.commit()
            return updated
    except HTTPException:
        raise
    except Exception as exc:
        _handle_pg_error(exc)


@router.patch("/facts/{fact_id}/status")
def update_fact_status(fact_id: UUID, req: UpdateFactStatusRequest) -> dict:
    try:
        with _get_store() as store:
            updated = (
                store.update_fact_status(fact_id, req.status, reviewed_by_user_id=req.reviewer_user_id)
                if req.reviewer_user_id is not None
                else store.update_fact_status(fact_id, req.status)
            )
            if updated is None:
                raise HTTPException(status_code=404, detail="Khong tim thay fact card.")
            store.commit()
            return updated
    except HTTPException:
        raise
    except Exception as exc:
        _handle_pg_error(exc)


@router.post("/facts/batch-status")
def batch_update_fact_status(req: BatchUpdateFactStatusRequest) -> dict:
    try:
        with _get_store() as store:
            updated_count = (
                store.batch_update_fact_status(req.fact_ids, req.status, reviewed_by_user_id=req.reviewer_user_id)
                if req.reviewer_user_id is not None
                else store.batch_update_fact_status(req.fact_ids, req.status)
            )
            store.commit()
            return {"updated_count": updated_count, "status": req.status}
    except HTTPException:
        raise
    except Exception as exc:
        _handle_pg_error(exc)


@router.delete("/facts/{fact_id}")
def delete_fact(fact_id: UUID) -> dict:
    try:
        with _get_store() as store:
            deleted = store.delete_fact(fact_id)
            if not deleted:
                raise HTTPException(status_code=404, detail="Khong tim thay fact card.")
            store.commit()
            return {"deleted": True, "fact_id": str(fact_id)}
    except HTTPException:
        raise
    except Exception as exc:
        _handle_pg_error(exc)

