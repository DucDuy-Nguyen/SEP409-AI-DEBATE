"""Truy cap kho fact tren Postgres + pgvector (psycopg 3). Search chi lay fact status='approved'."""
import hashlib
import re
from typing import Optional, Sequence
from urllib.parse import urlparse
from uuid import UUID

import numpy as np
import psycopg
from pgvector.psycopg import register_vector

from app.config import get_settings
from app.rag.keyword_query import build_or_tsquery
from app.rag.schemas import FactCard, RetrievedFact

_SCHEMA_UPGRADED = False


def _normalize_fact_text(text: str) -> str:
    return re.sub(r"\s+", " ", (text or "").strip().lower())


def _md5_fact_text(text: str) -> str:
    return hashlib.md5(_normalize_fact_text(text).encode("utf-8")).hexdigest()

_VECTOR_SEARCH_SQL = """
    SELECT f.id, f.content, f.citation, 1 - (f.embedding <=> %(embedding)s) AS score, s.url
    FROM fact_card f
    LEFT JOIN knowledge_source s ON s.id = f.source_id
    WHERE f.topic = %(topic)s AND f.status = 'approved' AND f.embedding IS NOT NULL
    ORDER BY f.embedding <=> %(embedding)s
    LIMIT %(k)s
"""

_VECTOR_SEARCH_ALL_TOPICS_SQL = """
    SELECT f.id, f.content, f.citation, 1 - (f.embedding <=> %(embedding)s) AS score, s.url
    FROM fact_card f
    LEFT JOIN knowledge_source s ON s.id = f.source_id
    WHERE f.status = 'approved' AND f.embedding IS NOT NULL
    ORDER BY f.embedding <=> %(embedding)s
    LIMIT %(k)s
"""

_PUBLIC_FACT_COLUMNS = "f.id, f.topic, f.content, f.citation, f.published_date, s.url, s.title"

_URL_IN_TEXT = re.compile(r"https?://\S+")


def _public_fact(row) -> dict:
    """A fact as shown in the evidence bank: the publisher and the link to the original article."""
    fact_id, topic, content, citation, published_date, source_url, source_title, score = row
    url = source_url or None
    if not url and citation:
        found = _URL_IN_TEXT.search(citation)
        url = found.group(0).rstrip(").,;") if found else None
    publisher = None
    if citation:
        # Dataset citations look like "VnExpress - https://vnexpress.net/..."
        head = _URL_IN_TEXT.sub("", citation).strip().rstrip("-–:|").strip()
        publisher = head or None
    if not publisher and source_title:
        publisher = source_title
    if not publisher and url:
        publisher = urlparse(url).netloc.removeprefix("www.") or None
    return {
        "id": str(fact_id),
        "topic": topic,
        "content": content,
        "citation": citation,
        "publisher": publisher,
        "url": url,
        "published_date": published_date.isoformat() if published_date else None,
        "score": round(float(score), 4) if score is not None else None,
    }


_KEYWORD_SEARCH_SQL = """
    SELECT f.id, f.content, f.citation, ts_rank_cd(f.content_tsv, query) AS score, s.url
    FROM fact_card f
    LEFT JOIN knowledge_source s ON s.id = f.source_id, to_tsquery('simple', %(tsquery)s) AS query
    WHERE f.topic = %(topic)s AND f.status = 'approved' AND f.content_tsv @@ query
    ORDER BY score DESC, f.id
    LIMIT %(k)s
"""


class FactStore:
    """Dung voi `with FactStore() as store:`; thoat binh thuong thi commit, co loi thi rollback."""

    def __init__(self, database_url: Optional[str] = None, connect_timeout: int = 5):
        self.database_url = database_url or get_settings().rag_database_url
        self.connect_timeout = connect_timeout
        self._conn: Optional[psycopg.Connection] = None

    def __enter__(self) -> "FactStore":
        global _SCHEMA_UPGRADED
        self._conn = psycopg.connect(self.database_url, connect_timeout=self.connect_timeout)
        register_vector(self._conn)
        if not _SCHEMA_UPGRADED:
            try:
                with self._conn.transaction():
                    self._conn.execute(
                        "ALTER TABLE knowledge_source ADD COLUMN IF NOT EXISTS created_by_user_id INTEGER"
                    )
                    self._conn.execute(
                        "ALTER TABLE fact_card ADD COLUMN IF NOT EXISTS reviewed_by_user_id INTEGER"
                    )
                    self._conn.execute(
                        "CREATE INDEX IF NOT EXISTS idx_fact_card_reviewed_by ON fact_card (reviewed_by_user_id)"
                    )
                    self._conn.execute(
                        """
                        CREATE INDEX IF NOT EXISTS idx_fact_card_topic_md5
                        ON fact_card (topic, md5(lower(regexp_replace(btrim(content), '\\s+', ' ', 'g'))))
                        """
                    )
                self._conn.commit()
                _SCHEMA_UPGRADED = True
            except Exception:
                # Non-fatal if DB user lacks DDL privileges or running on a read-only mock
                pass
        return self

    def __exit__(self, exc_type, exc, tb) -> None:
        self._conn.__exit__(exc_type, exc, tb)

    def commit(self) -> None:
        self._conn.commit()

    def delete_source_by_dataset_ref(self, dataset_ref: str) -> int:
        """Xoa source cu (fact_card xoa theo ON DELETE CASCADE) de ingest chay lai khong bi trung."""
        return self._conn.execute("DELETE FROM knowledge_source WHERE dataset_ref = %s", (dataset_ref,)).rowcount

    def dataset_refs_with_prefix(self, prefix: str) -> set[str]:
        rows = self._conn.execute(
            "SELECT dataset_ref FROM knowledge_source WHERE starts_with(dataset_ref, %s)", (prefix,)
        ).fetchall()
        return {row[0] for row in rows}

    def count_approved(self, topic: str) -> int:
        """So fact approved cua topic: 0 thi khong co kho du kien de kiem chung (status no_fact_base)."""
        row = self._conn.execute(
            "SELECT count(*) FROM fact_card WHERE topic = %s AND status = 'approved'", (topic,)
        ).fetchone()
        return int(row[0])

    def count_facts_by_topic(self) -> dict[str, int]:
        rows = self._conn.execute("SELECT topic, count(*) FROM fact_card GROUP BY topic ORDER BY topic").fetchall()
        return {row[0]: row[1] for row in rows}

    def insert_source(
        self,
        topic: str,
        source_type: str,
        title: Optional[str] = None,
        url: Optional[str] = None,
        dataset_ref: Optional[str] = None,
        created_by_user_id: Optional[int] = None,
    ) -> UUID:
        row = self._conn.execute(
            """
            INSERT INTO knowledge_source (topic, source_type, title, url, dataset_ref, created_by_user_id)
            VALUES (%s, %s, %s, %s, %s, %s) RETURNING id
            """,
            (topic, source_type, title, url, dataset_ref, created_by_user_id),
        ).fetchone()
        return row[0]

    def filter_duplicate_facts(
        self,
        topic: str,
        facts: Sequence[FactCard],
        semantic_threshold: float = 0.92,
    ) -> tuple[list[FactCard], int]:
        """
        Chong trung lap 2 tang truoc khi luu vao RAG:
        1. Trung chinh xac (normalized MD5) trong cung batch & trong DB (1 batch query).
        2. Trung ngu nghia (cosine similarity >= 0.92) trong cung batch (numpy) & voi DB (pgvector HNSW).
        """
        if not facts:
            return [], 0

        # Layer 1a: Exact dedupe within incoming batch
        batch_unique: list[FactCard] = []
        seen_hashes: set[str] = set()
        skipped = 0
        for card in facts:
            h = _md5_fact_text(card.content)
            if h in seen_hashes:
                skipped += 1
                continue
            seen_hashes.add(h)
            batch_unique.append(card)

        if not batch_unique:
            return [], skipped

        # Layer 1b: Exact dedupe against existing DB rows in 1 batch query
        hashes = [_md5_fact_text(c.content) for c in batch_unique]
        existing_rows = self._conn.execute(
            """
            SELECT DISTINCT md5(lower(regexp_replace(btrim(content), '\\s+', ' ', 'g')))
            FROM fact_card
            WHERE topic = %s
              AND status != 'rejected'
              AND md5(lower(regexp_replace(btrim(content), '\\s+', ' ', 'g'))) = ANY(%s)
            """,
            (topic, hashes),
        ).fetchall()
        existing_hashes = {r[0] for r in existing_rows}

        after_exact: list[FactCard] = []
        for card, h in zip(batch_unique, hashes):
            if h in existing_hashes:
                skipped += 1
                continue
            after_exact.append(card)

        if not after_exact:
            return [], skipped

        # Layer 2: Semantic dedupe (in-batch numpy cosine + DB pgvector HNSW top-1)
        kept: list[FactCard] = []
        kept_unit_vecs: list[np.ndarray] = []

        for card in after_exact:
            if card.embedding is None:
                kept.append(card)
                continue

            vec = np.asarray(card.embedding, dtype=np.float32)
            norm = float(np.linalg.norm(vec))
            if norm <= 1e-8:
                kept.append(card)
                continue
            unit_vec = vec / norm

            # 2a: Compare against already-kept cards in this same batch
            is_batch_dup = any(float(np.dot(unit_vec, kv)) >= semantic_threshold for kv in kept_unit_vecs)
            if is_batch_dup:
                skipped += 1
                continue

            # 2b: Compare against closest existing vector in DB via HNSW index
            row = self._conn.execute(
                """
                SELECT 1 - (embedding <=> %s) AS sim
                FROM fact_card
                WHERE topic = %s AND status != 'rejected' AND embedding IS NOT NULL
                ORDER BY embedding <=> %s
                LIMIT 1
                """,
                (vec, topic, vec),
            ).fetchone()
            if row is not None and row[0] is not None and float(row[0]) >= semantic_threshold:
                skipped += 1
                continue

            kept.append(card)
            kept_unit_vecs.append(unit_vec)

        return kept, skipped

    def insert_facts(
        self,
        source_id: UUID,
        facts: Sequence[FactCard],
        reviewed_by_user_id: Optional[int] = None,
    ) -> None:
        with self._conn.cursor() as cur:
            cur.executemany(
                """
                INSERT INTO fact_card (source_id, topic, content, citation, published_date, status, embedding, reviewed_by_user_id)
                VALUES (%s, %s, %s, %s, %s, %s, %s, %s)
                """,
                [
                    (
                        source_id,
                        fact.topic,
                        fact.content,
                        fact.citation,
                        fact.published_date,
                        fact.status,
                        np.array(fact.embedding) if fact.embedding is not None else None,
                        reviewed_by_user_id if fact.status in ("approved", "rejected") else None,
                    )
                    for fact in facts
                ],
            )

    def vector_search(self, embedding: Sequence[float], topic: Optional[str], k: int) -> list[RetrievedFact]:
        params = {"embedding": np.array(embedding), "topic": topic, "k": k}
        sql = _VECTOR_SEARCH_SQL if topic else _VECTOR_SEARCH_ALL_TOPICS_SQL
        # HNSW loc topic SAU khi quet index, nen neu khong quet lap (can pgvector >= 0.8) mot topic nho
        # co the tra ve it hon k dong. Dang trong transaction ngam thi day chi la savepoint: SET LOCAL
        # con hieu luc toi het transaction ngoai, khong anh huong keyword_search.
        with self._conn.transaction():
            self._conn.execute("SET LOCAL hnsw.iterative_scan = strict_order")
            rows = self._conn.execute(sql, params).fetchall()
        return [
            RetrievedFact(
                fact_id=row[0],
                content=row[1],
                citation=row[2],
                url=row[4] if len(row) > 4 else None,
                score=float(row[3]),
                vector_rank=rank,
            )
            for rank, row in enumerate(rows, start=1)
        ]

    def keyword_search(self, query: str, topic: str, k: int) -> list[RetrievedFact]:
        tsquery = build_or_tsquery(query)
        if tsquery is None:
            return []
        rows = self._conn.execute(_KEYWORD_SEARCH_SQL, {"tsquery": tsquery, "topic": topic, "k": k}).fetchall()
        return [
            RetrievedFact(
                fact_id=row[0],
                content=row[1],
                citation=row[2],
                url=row[4] if len(row) > 4 else None,
                score=float(row[3]),
                keyword_rank=rank,
            )
            for rank, row in enumerate(rows, start=1)
        ]

    # ---- Evidence bank (read-only, approved facts only, shown to every learner) ----

    def approved_counts_by_topic(self) -> dict[str, int]:
        rows = self._conn.execute(
            "SELECT topic, count(*) FROM fact_card WHERE status = 'approved' GROUP BY topic"
        ).fetchall()
        return {r[0]: int(r[1]) for r in rows}

    def list_public_facts(
        self, topic: Optional[str], query: Optional[str], limit: int, offset: int
    ) -> tuple[list[dict], int]:
        clauses = ["f.status = 'approved'"]
        params: list = []
        if topic:
            clauses.append("f.topic = %s")
            params.append(topic)
        if query and query.strip():
            # % and _ typed by the learner are literal characters, not wildcards
            clauses.append(r"(f.content ILIKE %s ESCAPE '\' OR COALESCE(f.citation, '') ILIKE %s ESCAPE '\')")
            escaped = query.strip().replace("\\", "\\\\").replace("%", r"\%").replace("_", r"\_")
            like = f"%{escaped}%"
            params.extend([like, like])
        where_sql = "WHERE " + " AND ".join(clauses)
        total_row = self._conn.execute(f"SELECT count(*) FROM fact_card f {where_sql}", params).fetchone()
        rows = self._conn.execute(
            f"""
            SELECT {_PUBLIC_FACT_COLUMNS}, NULL::float AS score
            FROM fact_card f LEFT JOIN knowledge_source s ON s.id = f.source_id
            {where_sql}
            ORDER BY f.created_at DESC, f.id
            LIMIT %s OFFSET %s
            """,
            [*params, limit, offset],
        ).fetchall()
        return [_public_fact(r) for r in rows], int(total_row[0]) if total_row else 0

    def semantic_public_facts(
        self, embedding: Sequence[float], topic: Optional[str], limit: int, offset: int
    ) -> list[dict]:
        topic_sql = "AND f.topic = %(topic)s" if topic else ""
        params = {"embedding": np.array(embedding), "topic": topic, "limit": limit, "offset": offset}
        with self._conn.transaction():
            self._conn.execute("SET LOCAL hnsw.iterative_scan = strict_order")
            rows = self._conn.execute(
                f"""
                SELECT {_PUBLIC_FACT_COLUMNS}, 1 - (f.embedding <=> %(embedding)s) AS score
                FROM fact_card f LEFT JOIN knowledge_source s ON s.id = f.source_id
                WHERE f.status = 'approved' AND f.embedding IS NOT NULL {topic_sql}
                ORDER BY f.embedding <=> %(embedding)s
                LIMIT %(limit)s OFFSET %(offset)s
                """,
                params,
            ).fetchall()
        return [_public_fact(r) for r in rows]

    def get_public_fact(self, fact_id: UUID) -> Optional[dict]:
        row = self._conn.execute(
            f"""
            SELECT {_PUBLIC_FACT_COLUMNS}, NULL::float AS score
            FROM fact_card f LEFT JOIN knowledge_source s ON s.id = f.source_id
            WHERE f.id = %s AND f.status = 'approved'
            """,
            (fact_id,),
        ).fetchone()
        return _public_fact(row) if row else None

    def dataset_refs_for_facts(self, fact_ids: Sequence[UUID]) -> dict[UUID, Optional[str]]:
        """Fact thuoc source nao, de script danh gia biet fact co dung article khong."""
        rows = self._conn.execute(
            """
            SELECT f.id, s.dataset_ref FROM fact_card f
            JOIN knowledge_source s ON s.id = f.source_id
            WHERE f.id = ANY(%s)
            """,
            (list(fact_ids),),
        ).fetchall()
        return {row[0]: row[1] for row in rows}

    def list_sources(
        self,
        topic: Optional[str] = None,
        limit: int = 20,
        offset: int = 0,
    ) -> tuple[list[dict], int]:
        where_sql = "WHERE s.topic = %s" if topic else ""
        params: list = [topic] if topic else []

        total_row = self._conn.execute(
            f"SELECT count(*) FROM knowledge_source s {where_sql}",
            params,
        ).fetchone()
        total = int(total_row[0]) if total_row else 0

        rows = self._conn.execute(
            f"""
            SELECT
                s.id,
                s.topic,
                s.source_type,
                s.title,
                s.url,
                s.dataset_ref,
                s.created_at,
                count(f.id) AS total_facts,
                count(f.id) FILTER (WHERE f.status = 'approved') AS approved_facts,
                count(f.id) FILTER (WHERE f.status = 'pending') AS pending_facts,
                count(f.id) FILTER (WHERE f.status = 'rejected') AS rejected_facts,
                s.created_by_user_id
            FROM knowledge_source s
            LEFT JOIN fact_card f ON f.source_id = s.id
            {where_sql}
            GROUP BY s.id
            ORDER BY s.created_at DESC
            LIMIT %s OFFSET %s
            """,
            [*params, limit, offset],
        ).fetchall()

        items = [
            {
                "id": str(r[0]),
                "topic": r[1],
                "source_type": r[2],
                "title": r[3],
                "url": r[4],
                "dataset_ref": r[5],
                "created_at": r[6].isoformat() if r[6] else None,
                "total_facts": int(r[7]),
                "approved_facts": int(r[8]),
                "pending_facts": int(r[9]),
                "rejected_facts": int(r[10]),
                "created_by_user_id": int(r[11]) if r[11] is not None else None,
            }
            for r in rows
        ]
        return items, total

    def delete_source(self, source_id: UUID) -> bool:
        row = self._conn.execute(
            "DELETE FROM knowledge_source WHERE id = %s RETURNING id",
            (source_id,),
        ).fetchone()
        return row is not None

    def list_facts(
        self,
        topic: Optional[str] = None,
        status: Optional[str] = None,
        source_id: Optional[UUID] = None,
        query: Optional[str] = None,
        created_by_user_id: Optional[int] = None,
        reviewed_by_user_id: Optional[int] = None,
        limit: int = 20,
        offset: int = 0,
    ) -> tuple[list[dict], int]:
        clauses: list[str] = []
        params: list = []
        if topic:
            clauses.append("f.topic = %s")
            params.append(topic)
        if status:
            clauses.append("f.status = %s")
            params.append(status)
        if source_id:
            clauses.append("f.source_id = %s")
            params.append(source_id)
        if created_by_user_id is not None:
            clauses.append("s.created_by_user_id = %s")
            params.append(created_by_user_id)
        if reviewed_by_user_id is not None:
            clauses.append("f.reviewed_by_user_id = %s")
            params.append(reviewed_by_user_id)
        if query and query.strip():
            clauses.append("(f.content ILIKE %s OR COALESCE(f.citation, '') ILIKE %s)")
            like = f"%{query.strip()}%"
            params.extend([like, like])

        where_sql = ("WHERE " + " AND ".join(clauses)) if clauses else ""

        total_row = self._conn.execute(
            f"""
            SELECT count(*)
            FROM fact_card f
            LEFT JOIN knowledge_source s ON s.id = f.source_id
            {where_sql}
            """,
            params,
        ).fetchone()
        total = int(total_row[0]) if total_row else 0

        rows = self._conn.execute(
            f"""
            SELECT
                f.id,
                f.source_id,
                f.topic,
                f.content,
                f.citation,
                f.published_date,
                f.status,
                (f.embedding IS NOT NULL) AS has_embedding,
                f.created_at,
                s.title AS source_title,
                s.created_by_user_id,
                f.reviewed_by_user_id
            FROM fact_card f
            LEFT JOIN knowledge_source s ON s.id = f.source_id
            {where_sql}
            ORDER BY f.created_at DESC, f.id
            LIMIT %s OFFSET %s
            """,
            [*params, limit, offset],
        ).fetchall()

        items = [
            {
                "id": str(r[0]),
                "source_id": str(r[1]) if r[1] else None,
                "topic": r[2],
                "content": r[3],
                "citation": r[4],
                "published_date": r[5].isoformat() if r[5] else None,
                "status": r[6],
                "has_embedding": bool(r[7]),
                "created_at": r[8].isoformat() if r[8] else None,
                "source_title": r[9],
                "created_by_user_id": int(r[10]) if r[10] is not None else None,
                "reviewed_by_user_id": int(r[11]) if r[11] is not None else None,
            }
            for r in rows
        ]
        return items, total

    def get_fact(self, fact_id: UUID) -> Optional[dict]:
        row = self._conn.execute(
            """
            SELECT f.id, f.source_id, f.topic, f.content, f.citation, f.published_date, f.status,
                   (f.embedding IS NOT NULL), f.created_at, s.created_by_user_id, f.reviewed_by_user_id
            FROM fact_card f
            LEFT JOIN knowledge_source s ON s.id = f.source_id
            WHERE f.id = %s
            """,
            (fact_id,),
        ).fetchone()
        if not row:
            return None
        return {
            "id": str(row[0]),
            "source_id": str(row[1]) if row[1] else None,
            "topic": row[2],
            "content": row[3],
            "citation": row[4],
            "published_date": row[5].isoformat() if row[5] else None,
            "status": row[6],
            "has_embedding": bool(row[7]),
            "created_at": row[8].isoformat() if row[8] else None,
            "created_by_user_id": int(row[9]) if row[9] is not None else None,
            "reviewed_by_user_id": int(row[10]) if row[10] is not None else None,
        }

    def get_fact_owner(self, fact_id: UUID) -> tuple[bool, Optional[int]]:
        row = self._conn.execute(
            """
            SELECT s.created_by_user_id
            FROM fact_card f
            LEFT JOIN knowledge_source s ON s.id = f.source_id
            WHERE f.id = %s
            """,
            (fact_id,),
        ).fetchone()
        if not row:
            return False, None
        return True, (int(row[0]) if row[0] is not None else None)

    def are_all_facts_owned_by(self, fact_ids: Sequence[UUID], actor_user_id: int) -> bool:
        if not fact_ids:
            return True
        row = self._conn.execute(
            """
            SELECT count(*)
            FROM fact_card f
            LEFT JOIN knowledge_source s ON s.id = f.source_id
            WHERE f.id = ANY(%s)
              AND (s.created_by_user_id IS NULL OR s.created_by_user_id != %s)
            """,
            (list(fact_ids), actor_user_id),
        ).fetchone()
        return int(row[0]) == 0 if row else True

    def update_fact(
        self,
        fact_id: UUID,
        *,
        content: Optional[str] = None,
        citation: Optional[str] = None,
        published_date=None,
        embedding: Optional[Sequence[float]] = None,
    ) -> Optional[dict]:
        sets: list[str] = []
        params: list = []
        if content is not None:
            sets.append("content = %s")
            params.append(content)
        if citation is not None:
            sets.append("citation = %s")
            params.append(citation)
        if published_date is not None:
            sets.append("published_date = %s")
            params.append(published_date)
        if embedding is not None:
            sets.append("embedding = %s")
            params.append(np.array(embedding))
        if not sets:
            return self.get_fact(fact_id)

        params.append(fact_id)
        row = self._conn.execute(
            f"""
            UPDATE fact_card
            SET {', '.join(sets)}
            WHERE id = %s
            RETURNING id
            """,
            params,
        ).fetchone()
        return self.get_fact(fact_id) if row else None

    def update_fact_status(
        self,
        fact_id: UUID,
        status: str,
        reviewed_by_user_id: Optional[int] = None,
    ) -> Optional[dict]:
        if status in ("approved", "rejected") and reviewed_by_user_id is not None:
            row = self._conn.execute(
                "UPDATE fact_card SET status = %s, reviewed_by_user_id = %s WHERE id = %s RETURNING id",
                (status, reviewed_by_user_id, fact_id),
            ).fetchone()
        else:
            row = self._conn.execute(
                "UPDATE fact_card SET status = %s WHERE id = %s RETURNING id",
                (status, fact_id),
            ).fetchone()
        return self.get_fact(fact_id) if row else None

    def batch_update_fact_status(
        self,
        fact_ids: Sequence[UUID],
        status: str,
        reviewed_by_user_id: Optional[int] = None,
    ) -> int:
        if not fact_ids:
            return 0
        if status in ("approved", "rejected") and reviewed_by_user_id is not None:
            return self._conn.execute(
                "UPDATE fact_card SET status = %s, reviewed_by_user_id = %s WHERE id = ANY(%s)",
                (status, reviewed_by_user_id, list(fact_ids)),
            ).rowcount
        return self._conn.execute(
            "UPDATE fact_card SET status = %s WHERE id = ANY(%s)",
            (status, list(fact_ids)),
        ).rowcount

    def delete_fact(self, fact_id: UUID) -> bool:
        row = self._conn.execute(
            "DELETE FROM fact_card WHERE id = %s RETURNING id",
            (fact_id,),
        ).fetchone()
        return row is not None

    def get_stats(self) -> dict:
        rows = self._conn.execute(
            """
            SELECT topic, status, count(*)
            FROM fact_card
            GROUP BY topic, status
            ORDER BY topic, status
            """
        ).fetchall()
        by_topic: dict[str, dict[str, int]] = {}
        totals = {"approved": 0, "pending": 0, "rejected": 0, "total": 0}
        for topic, status, cnt in rows:
            c = int(cnt)
            bucket = by_topic.setdefault(topic, {"approved": 0, "pending": 0, "rejected": 0, "total": 0})
            if status in bucket:
                bucket[status] += c
            bucket["total"] += c
            if status in totals:
                totals[status] += c
            totals["total"] += c
        source_row = self._conn.execute("SELECT count(*) FROM knowledge_source").fetchone()
        return {
            "total_sources": int(source_row[0]) if source_row else 0,
            "totals": totals,
            "by_topic": by_topic,
        }
