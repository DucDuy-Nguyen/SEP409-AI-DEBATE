"""Unit tests for Knowledge Base Excel (.xlsx), CSV (.csv), and Word (.docx) upload & template."""

from __future__ import annotations

import io
from uuid import uuid4

import pytest
from docx import Document
from fastapi import FastAPI
from fastapi.testclient import TestClient

from app.rag.file_parser import build_excel_template, parse_docx_text, parse_tabular_file
from app.routers import knowledge_base as kb_router


class _FakeStore:
    def __init__(self):
        self.sources = []
        self.facts = []
        self.committed = False

    def __enter__(self):
        return self

    def __exit__(self, *args):
        return False

    def insert_source(self, **kwargs):
        sid = uuid4()
        self.sources.append({"id": sid, **kwargs})
        return sid

    def insert_facts(self, source_id, cards):
        self.facts.extend((source_id, c) for c in cards)

    def commit(self):
        self.committed = True


def _make_client(monkeypatch) -> tuple[TestClient, _FakeStore]:
    store = _FakeStore()
    monkeypatch.setattr(kb_router, "_get_store", lambda: store)
    monkeypatch.setattr(kb_router, "_encode_texts", lambda texts: [[0.1, 0.2] for _ in texts])
    app = FastAPI()
    app.include_router(kb_router.router)
    return TestClient(app), store


def test_excel_template_roundtrip():
    xlsx_bytes = build_excel_template()
    groups, warnings = parse_tabular_file(xlsx_bytes, "knowledge_base_template.xlsx")
    assert warnings == []
    assert len(groups) == 3
    topics = {g.topic for g in groups}
    assert topics == {"education", "society", "technology"}
    assert all(f.status == "approved" for g in groups for f in g.facts)


def test_parse_docx_extracts_paragraphs_and_tables():
    doc = Document()
    doc.add_paragraph("Theo UNESCO 2024, 10% truong hoc co huong dan AI.")
    table = doc.add_table(rows=1, cols=2)
    table.cell(0, 0).text = "Nam 2024"
    table.cell(0, 1).text = "Ty le 46%"
    buf = io.BytesIO()
    doc.save(buf)

    text = parse_docx_text(buf.getvalue())
    assert "UNESCO 2024" in text
    assert "Nam 2024 | Ty le 46%" in text


def test_upload_excel_endpoint_creates_grouped_sources(monkeypatch):
    client, store = _make_client(monkeypatch)
    xlsx_bytes = build_excel_template()
    resp = client.post(
        "/rag/knowledge-base/sources/upload",
        files={
            "file": (
                "facts.xlsx",
                xlsx_bytes,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            )
        },
    )
    assert resp.status_code == 201
    body = resp.json()
    assert body["created_sources"] == 3
    assert body["created_facts"] == 3
    assert body["skipped_rows"] == 0
    assert body["embedding_generated"] is True
    assert store.committed is True
    assert len(store.facts) == 3


def test_upload_docx_requires_topic_and_chunks_text(monkeypatch):
    client, store = _make_client(monkeypatch)
    doc = Document()
    doc.add_paragraph("Cau mot ve giao duc 2024. Cau hai co so lieu 45%. Cau ba ket luan ro rang. Cau bon bo sung them.")
    buf = io.BytesIO()
    doc.save(buf)
    docx_bytes = buf.getvalue()

    missing_topic = client.post(
        "/rag/knowledge-base/sources/upload",
        files={
            "file": (
                "report.docx",
                docx_bytes,
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            )
        },
    )
    assert missing_topic.status_code == 400

    ok_resp = client.post(
        "/rag/knowledge-base/sources/upload",
        files={
            "file": (
                "report.docx",
                docx_bytes,
                "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            )
        },
        data={"topic": "education", "title": "Bao cao Giao duc", "auto_approve": "true"},
    )
    assert ok_resp.status_code == 201
    body = ok_resp.json()
    assert body["created_sources"] == 1
    assert body["created_facts"] == 2
    assert store.committed is True


def test_download_template_endpoint(monkeypatch):
    client, _ = _make_client(monkeypatch)
    resp = client.get("/rag/knowledge-base/template")
    assert resp.status_code == 200
    assert "spreadsheetml" in resp.headers["content-type"]
    assert len(resp.content) > 1000

