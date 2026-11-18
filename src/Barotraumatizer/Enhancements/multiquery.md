# Multi-Query retrieval

Multi-query retrieval means we generate N amount of subqueries that look at the original problem from
N amount of different angles, and all fetch X amount of chunks.

Example prompt: with 0.7 temperature. 300 max tokens
```md
You are a search query generator for a RAG system.
Given the user's original question, generate exactly {n} alternative search
queries that approach the SAME information need from DIFFERENT angles.
Rules:
- Each variation must use substantially different vocabulary.
- Do NOT just paraphrase. Reframe the question from a different perspective.
- Each variation should plausibly retrieve different relevant document chunks.
- Return ONLY a JSON array of strings. No explanation.

Original question: {original_query}
```
