from __future__ import annotations

from datetime import date
from uuid import uuid4

from fastapi import FastAPI
from fastapi.testclient import TestClient

from app.rag.store import _public_fact
from app.routers import evidence_bank


class _FakeStore:
    def __init__(self, facts):
        self.facts = facts
        self.semantic_calls = []

    def __enter__(self):
        return self

    def __exit__(self, exc_type, exc, tb):
        return False

    def approved_counts_by_topic(self):
        counts = {}
        for f in self.facts:
            counts[f["topic"]] = counts.get(f["topic"], 0) + 1
        return counts

    def list_public_facts(self, topic, query, limit, offset):
        items = [f for f in self.facts if (topic is None or f["topic"] == topic) and (not query or query in f["content"])]
        return items[offset: offset + limit], len(items)

    def semantic_public_facts(self, embedding, topic, limit, offset):
        self.semantic_calls.append((embedding, topic, limit, offset))
        items = [f for f in self.facts if topic is None or f["topic"] == topic]
        return items[offset: offset + limit]

    def get_public_fact(self, fact_id):
        return next((f for f in self.facts if f["id"] == str(fact_id)), None)


def _fact(topic, content):
    return {"id": str(uuid4()), "topic": topic, "content": content, "citation": None, "publisher": "VnExpress",
            "url": "https://vnexpress.net/a.html", "published_date": None, "score": None}


def _client(monkeypatch, facts):
    store = _FakeStore(facts)
    monkeypatch.setattr(evidence_bank, "_get_store", lambda: store)
    monkeypatch.setattr(evidence_bank, "_encode_query", lambda text: [0.1, 0.2])
    app = FastAPI()
    app.include_router(evidence_bank.router)
    return TestClient(app), store


def test_topics_counts_approved_facts_per_topic_including_environment(monkeypatch):
    client, _ = _client(monkeypatch, [_fact("education", "a"), _fact("environment", "b"), _fact("environment", "c")])

    res = client.get("/rag/evidence-bank/topics")

    assert res.status_code == 200
    assert res.json()["items"] == [{"topic": "education", "count": 1}, {"topic": "environment", "count": 2}]


def test_keyword_search_filters_by_topic_and_pages(monkeypatch):
    facts = [_fact("technology", f"AI fact {i}") for i in range(3)] + [_fact("education", "AI in school")]
    client, _ = _client(monkeypatch, facts)

    res = client.get("/rag/evidence-bank/facts", params={"topic": "technology", "q": "AI", "page_size": 2})

    body = res.json()
    assert res.status_code == 200
    assert (body["total"], len(body["items"]), body["has_more"], body["mode"]) == (3, 2, True, "keyword")


def test_semantic_search_needs_a_query_and_reports_whether_more_exist(monkeypatch):
    client, store = _client(monkeypatch, [_fact("environment", f"f{i}") for i in range(5)])

    assert client.get("/rag/evidence-bank/facts", params={"mode": "semantic"}).status_code == 400

    res = client.get("/rag/evidence-bank/facts", params={"mode": "semantic", "q": "rác thải nhựa", "topic": "environment", "page_size": 2})
    body = res.json()
    assert (len(body["items"]), body["has_more"], body["total"]) == (2, True, None)
    assert store.semantic_calls[-1] == ([0.1, 0.2], "environment", 3, 0)


def test_semantic_search_stops_at_the_depth_limit(monkeypatch):
    client, store = _client(monkeypatch, [_fact("education", "x")])

    res = client.get("/rag/evidence-bank/facts", params={"mode": "semantic", "q": "x", "page": 11, "page_size": 20})

    assert res.json()["items"] == [] and res.json()["has_more"] is False
    assert store.semantic_calls == []


def test_fact_store_down_is_503(monkeypatch):
    class PgError(Exception):
        pass

    PgError.__module__ = "psycopg.errors"

    def broken_store():
        raise PgError("connection refused")

    client, _ = _client(monkeypatch, [])
    monkeypatch.setattr(evidence_bank, "_get_store", broken_store)

    assert client.get("/rag/evidence-bank/topics").status_code == 503
    assert client.get("/rag/evidence-bank/facts", params={"q": "x"}).status_code == 503


def test_embedding_failure_is_503_not_500(monkeypatch):
    client, _ = _client(monkeypatch, [_fact("education", "a")])

    def broken(text):
        raise RuntimeError("model not loaded")

    monkeypatch.setattr(evidence_bank, "_encode_query", broken)

    res = client.get("/rag/evidence-bank/facts", params={"mode": "semantic", "q": "x"})
    assert res.status_code == 503


def test_keyword_search_treats_percent_and_underscore_as_plain_characters():
    from app.rag.store import FactStore

    class _Conn:
        def __init__(self):
            self.calls = []

        def execute(self, sql, params=None):
            self.calls.append((sql, params))
            return self

        def fetchone(self):
            return (0,)

        def fetchall(self):
            return []

    store = FactStore.__new__(FactStore)
    store._conn = _Conn()

    store.list_public_facts(None, "50%_x", 20, 0)

    sql, params = store._conn.calls[0]
    assert "ESCAPE '\\'" in sql
    assert params == ["%50\\%\\_x%", "%50\\%\\_x%"]


def test_file_upload_accepts_the_environment_topic():
    from app.rag.file_parser import VALID_TOPICS

    assert "environment" in VALID_TOPICS


def test_get_fact_returns_404_for_unknown_or_unapproved(monkeypatch):
    known = _fact("education", "a")
    client, _ = _client(monkeypatch, [known])

    assert client.get(f"/rag/evidence-bank/facts/{known['id']}").json()["id"] == known["id"]
    assert client.get(f"/rag/evidence-bank/facts/{uuid4()}").status_code == 404


def test_public_fact_takes_publisher_and_link_from_the_dataset_citation():
    row = (uuid4(), "education", "content", "VnExpress - https://vnexpress.net/bai-viet-123.html", date(2024, 3, 1),
           None, None, None)

    fact = _public_fact(row)

    assert fact["publisher"] == "VnExpress"
    assert fact["url"] == "https://vnexpress.net/bai-viet-123.html"
    assert fact["published_date"] == "2024-03-01"


def test_public_fact_falls_back_to_the_site_name_when_there_is_no_citation():
    row = (uuid4(), "technology", "content", None, None, "https://www.thanhnien.vn/x.htm", None, 0.87654)

    fact = _public_fact(row)

    assert (fact["publisher"], fact["url"], fact["score"]) == ("thanhnien.vn", "https://www.thanhnien.vn/x.htm", 0.8765)
