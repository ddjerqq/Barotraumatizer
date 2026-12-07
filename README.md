# Barotraumatizer

AI & RAG bot for easy Barotrauma wiki access


## 1. Retrieve (Module 01)

the retriever will need to take articles, and embed them, the articles which have old or outdated embeddings.
constantly keep looking, for articles which have outdated embeddings, and need re-embedding.

## 2. Chunk (Module 02)

Best strategy for a Wiki: Use Structure-Aware (Markdown Header) Chunking combined with Context Prepending.
Split on ## and ### headings instead of arbitrary character counts, keep tables/infoboxes whole inside a single chunk,
and prepend the hierarchy to every chunk before embedding (e.g., Page: Husk Infection | Section: Treatment\n...).
If a section is huge, split it with a ~10–15% overlap, or use Parent-Child chunking
(embed small 200-token child chunks for search accuracy, then pass the full parent section to the LLM).

## 3. Embeddings & Storage (Modules 03 & 05)

Once chunked, pass each chunk's text (with its prepended page/section title) through an embedding model `bge-m3`.
Store the `metadata` in indexed columns or `JSONB` so you can filter by category (e.g., `Submarines` vs. `Creatures`) later.

## 4. Query Enhancement, Multi-Query & Hybrid Search (Modules 06, 07 & 08)

Chapters 6, 7, and 8 are designed to stack together and for a game wiki, **Module 08 (Hybrid Search)** is arguably your highest-impact upgrade.

* **Module 06 — Query Enhancement:** Rewriting or expanding the user's question with a fast, cheap LLM fixes conversational phrasing (*"how to survive the big worm"* becomes *"Endworm combat strategy submarine tactics"*). Keep the original query too so a bad rewrite doesn't break an already-good search.

* **Module 07 — Multi-Query Retrieval:** Instead of running one search, have the LLM generate **3–4 different search angles** of the user's question
* (e.g., one focused on mechanics, one on items, one on counterplay).
* In C#, fire all 4 database searches concurrently with `Task.WhenAll`, then merge and deduplicate the results.
* Chunks that show up across multiple query angles naturally deserve to rank higher.

* **Module 08 — Hybrid Search (Dense Vector + Sparse BM25/Keyword):**
* *The core insight:* Vector embeddings understand *meaning* (*"breathing underwater"* -> *"Diving Suit"*),
* but they are surprisingly bad at **exact names, acronyms, item codes, and numbers** (like *"PUCS"*, *"R-29"*, or *"1500 marks"*).
* Keyword search (BM25 / Postgres `tsvector` + `ts_rank_cd`) nails exact matches.
* *How to combine them:* Run your vector search and your Postgres full-text search in parallel, then fuse the two ranked lists using **Reciprocal Rank Fusion (RRF)**:

$$\text{RRF Score} = \sum \frac{1}{k + \text{rank}}$$

(usually with $k = 60$). RRF doesn't require normalizing incompatible cosine similarity and BM25 scores—it just rewards items that rank well in either or both lists.


## 5. Reranking & Filtering (Module 09)

Vector and hybrid search use fast bi-encoders to pull the top 20–40 candidate chunks, which is cheap but rough.
A **Cross-Encoder Reranker** reads the user's query and each candidate chunk *together* to score true relevance,
trimming 30 noisy candidates down to the sharpest **top 5** before final generation.

In C#, you can call a hosted rerank API (like Cohere Rerank), run a lightweight local ONNX cross-encoder (`bge-reranker-base`),
or for a hobby project, use a fast mini-LLM to score/sort the top 15 chunks.
Pair this with **metadata filtering** (e.g., `WHERE category = 'Medical'`) whenever the user's intent is clear.

## 6. GraphRAG, Multimodal & Text-to-SQL (Modules 10, 11 & 12)

* **Module 10 — GraphRAG (Skip it):** Your assessment is spot-on. GraphRAG shines on massive, unstructured corpora (thousands of emails, legal discovery, research papers) where you need global multi-hop reasoning across implicit relationships. For a structured game wiki, the heavy LLM indexing cost and graph maintenance aren't worth the tiny marginal gain.

* **Module 11 — Multimodal RAG (Keep it simple):** If you add PDFs with submarine wiring diagrams or medical flowcharts, don't build a complex multimodal embedding pipeline. During ingestion, send any extracted images/charts to a vision-capable LLM and ask it to generate a detailed **text description + transcribed labels**, then chunk and embed that text alongside the rest of your docs. You get searchable diagrams using the exact same C# pipeline.

* **Module 12 — Structured RAG & Text-to-SQL (Worth building!):** Even with metadata stored alongside your chunks, vector search **cannot do math, sorting, or global filtering**
* (e.g., *"Which Tier 2 submarine has the highest cargo capacity under 15,000 marks?"*).
* Your idea to use **Text-to-SQL on a strictly `READONLY` connection** is great here:
* Parse wiki infoboxes into clean relational tables (`submarines`, `weapons`, `items`).
* Connect using a dedicated Postgres role that has **only `SELECT` privileges** (`REVOKE INSERT, UPDATE, DELETE`), a short `statement_timeout`, and an enforced `LIMIT`.
* Give your C# app a simple **query router** (a fast LLM call that picks `Vector/Hybrid Search` for *"how/why"* lore and mechanics questions, or `Text-to-SQL` for *"compare/list/highest/cheapest"* stat questions).


## Recommended C# Build Order

1. **V1 (Foundation):** MediaWiki/AngleSharp ingestion -> Markdown header chunking + context prepending -> `pgvector` embeddings -> basic `top_k = 5` retrieval + LLM answer. Build your 25-question test set right here.
2. **V2 (Quality Leap):** Add Postgres `tsvector` full-text search + **RRF Hybrid Search**, then add **Query Rewriting / Multi-Query** (`Task.WhenAll`) and watch your Recall@5 jump.
3. **V3 (Polish & Practice):** Add a **Reranker** on top of the top 25 hybrid results, **Vision captioning** for any PDFs/diagrams, and the **Read-Only Text-to-SQL** route for submarine/item stat queries.

