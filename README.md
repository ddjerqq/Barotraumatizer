# Barotraumatizer

An AI & RAG Discord bot for fast, accurate **Barotrauma** wiki access—built with **.NET 11 (C#)**, **PostgreSQL (`pgvector`)**, **Ollama** (`qwen3:14b` + `bge-m3`), and **`Discord.Net`**.

Barotraumatizer's architecture and retrieval techniques are modeled directly on the curriculum from **[theragbook.com](https://theragbook.com)**, adapting each module specifically for structured game-wiki data.

---

## Architecture & `theragbook.com` Theory

### 1. Retrieve & Parse (Module 01)

- **Continuous Sync:** `RetrievePipeline` (`Barotraumatizer.Retrieve`) tracks article versions and `UpdatedAt` timestamps in PostgreSQL, detecting new or outdated wiki entries that need re-parsing and
  re-embedding.
- **LLM-Assisted Normalization:** `SemanticMediaWikiParser` (`Barotraumatizer.Parsing`) uses `qwen3:14b` (`think: false`, `Temperature: 0.0`) to convert raw MediaWiki markup, infoboxes, and connection panels
  into clean, self-contained GitHub-Flavored Markdown—stripping navigation templates and HTML comments while preserving every stat, pin, and prose section verbatim.
- **Preservation Scoring:** Includes `ScoreAsync` (0–10) to validate that cleaned Markdown preserves all facts from the raw wikitext.

### 2. Structure-Aware Chunking (Module 02)

- **Markdown Header Chunking:** Instead of arbitrary character/token splits, articles are split on `##` and `###` headings so tables, infoboxes, and mechanics stay intact inside single chunks.
- **Context Prepending & Parent-Child Retrieval:** Hierarchy metadata (e.g., `ArticleSlug`, section context) is preserved on each child chunk (`ArticleChunks`). Small child chunks are embedded for
  high-precision search, while parent articles (`Articles`) can be fetched to supply full surrounding context to the LLM.

### 3. Embeddings & Storage (Modules 03 & 05)

- **Dense Embeddings:** Chunks and queries are embedded via `TextEmbedder` using **`bge-m3`**.
- **PostgreSQL + `pgvector` (`Barotraumatizer.Store`):** Stored via EF Core and `Npgsql` (`EnableDynamicJson()`), combining:
    - `Articles` (`wiki` table): Raw/parsed content, `Version`, `Url`, and `JSONB` `Metadata` for filtering.
    - `ArticleChunks`: Child chunk text, `pgvector` `Embedding` column, and Postgres full-text search support.

### 4. Dynamic Query Routing & Enhancement (Modules 06 & 07)

Inside `BarotraumaRagAgent` (`Barotraumatizer.Generate`), `AnalyzeStrategy` classifies every incoming question and routes it to the best enhancement strategy before retrieval:

| Strategy      | When Used                                                        | What It Does                                                                                                                                                                           |
|---------------|------------------------------------------------------------------|----------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------|
| `none`        | Exact factual lookups (*"What is a PUCS?"*)                      | Searches with the original query as-is.                                                                                                                                                |
| `multi_query` | Comparisons, multi-part, or wiring/crafting how-tos              | Generates 3 distinct sub-queries covering each entity or step.                                                                                                                         |
| `hyde`        | Analytical *why/how* questions (*"Why do reactors catch fire?"*) | **Hypothetical Document Embeddings:** generates a short wiki-style paragraph answering the question so embedding similarity matches declarative wiki prose instead of question syntax. |
| `expansion`   | Broad exploratory requests (*"Tell me about diving suits"*)      | Generates 3–4 keyword-rich variations covering synonyms and variants.                                                                                                                  |
| `step_back`   | Complex scenario/progression questions                           | Generates higher-level biome/tier context queries alongside the specific entity query.                                                                                                 |

The original query is **always** retained alongside the enhanced queries so a bad rewrite never breaks an already-good search.

### 5. Hybrid Search & Reciprocal Rank Fusion (Module 08)

Vector embeddings capture *semantic meaning* (*"breathing underwater"* $\rightarrow$ *Diving Suit*), but struggle with **exact item names, acronyms, and numbers** (*"PUCS"*, *"R-29"*, *"1500 marks"*). Postgres
full-text search nails those exact matches.

`BarotraumaRagAgent.RetrieveChunks` combines both:

1. **`RetrieveChunksVector`**: Runs `pgvector` `CosineDistance` searches for every query in `searchInputs`.
2. **`RetrieveChunksKeyword`**: Runs PostgreSQL `ToTsVector` / `WebSearchToTsQuery` (`OR`-joined terms) with a rank boost when query terms match `ArticleSlug`.
3. **Reciprocal Rank Fusion (RRF)**: Fuses all vector and keyword ranked lists without needing to normalize incompatible cosine and BM25/ts_rank scores:

$$\text{RRF Score} = \sum \frac{1}{k + \text{rank}} \quad (k = 60)$$

### 6. Hybrid Reranking & Filtering (Module 09)

Bi-encoder retrieval pulls the top ~25 candidate chunks cheaply, then `BarotraumaRagAgent.RerankChunks` refines them down to the sharpest **top 8** (`maxPerArticle = 2`, `minScore = 5`):

- **`RerankLLM` (80% weight):** `qwen3:14b` scores each `(query, chunk)` pair from `0` to `10`.
- **`RerankKeyword` (20% weight):** Scores exact term matches against `ArticleSlug` and chunk text.

If no chunks pass the relevance gate, the agent refuses to guess rather than hallucinating.

### 7. GraphRAG, Multimodal & Text-to-SQL (Modules 10, 11 & 12)

- **Module 10 — GraphRAG (Skipped):** Designed for massive unstructured corpora needing global multi-hop reasoning; unnecessary overhead for a structured game wiki.
- **Module 11 — Multimodal RAG (Planned / Optional):** Rather than a separate multimodal embedding pipeline, diagrams/flowcharts can be captioned into text descriptions + transcribed labels at ingestion time
  and indexed through the same pipeline.
- **Module 12 — Structured RAG / Text-to-SQL (Planned / Optional):** Vector search cannot perform math, sorting, or global filtering (e.g., *"Which Tier 2 submarine has the highest cargo capacity under 15,000
  marks?"*). Parsing infoboxes into relational tables queried via a strictly `READONLY` Postgres role (`SELECT`-only, `statement_timeout`, enforced `LIMIT`) complements hybrid RAG for stat-heavy queries.

---

## Project Structure

```text
src/Barotraumatizer/
├── Retrieve/
│   └── RetrievePipeline.cs          # Wiki fetching & re-embedding orchestration
├── Parsing/
│   └── SemanticMediaWikiParser.cs   # MediaWiki -> Markdown parser & preservation scorer
├── Store/
│   ├── AppDbContext.cs              # EF Core DbContext (Articles, ArticleChunks)
│   └── WikiEntry.cs                 # Wiki article entity & Npgsql JSONB mapping
├── Generate/
│   └── BarotraumaRagAgent.cs        # Analyze -> Enhance -> Hybrid Retrieve -> Rerank -> Generate
└── Discord/
    └── DiscordWikiBotService.cs     # Hosted Discord.Net BackgroundService (!wiki)

```

---

## Prerequisites

* [.NET 11 SDK](https://dotnet.microsoft.com/)
* [PostgreSQL](https://www.postgresql.org/) with [`pgvector`](https://github.com/pgvector/pgvector) enabled
* [Ollama](https://ollama.com/) running locally (`http://localhost:11434`) with `qwen3:14b` and `bge-m3`:

```bash
ollama pull qwen3:14b
ollama pull bge-m3

```

* A Discord Bot token with **Message Content Intent** enabled in the Discord Developer Portal

## Configuration

Add your PostgreSQL connection string and Discord bot token to `.env`

```txt
CF__CLEARANCE=
SCRAPER__USER_AGENT=

PG__CONNECTION_STRING=
OLLAMA__URL=http://localhost:11434

DISCORD__TOKEN=
```

> **Note:** Configure `OllamaApiClient`'s `HttpClient.Timeout` to 5–10 minutes so `SemanticMediaWikiParser` does not hit .NET's default 100-second timeout on large wiki articles.

## Running & Testing

```bash
# Build
dotnet build

# Run the Discord bot hosted service
dotnet run --project src/Barotraumatizer

# Run NUnit validation & retrieval tests
dotnet test

```

## Discord Usage

In any channel the bot can read:

```text
!wiki Compare the Dugong and the Humpback submarines.
!wiki How does husk infection progress?
!wiki What is a PUCS?

```

The bot replies immediately with `Thinking...` and edits the message with the cited answer once the RAG pipeline completes.