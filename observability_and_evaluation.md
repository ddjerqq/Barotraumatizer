# Evaluation

There are three pillars to evaluating rag systems:

RETRIEVAL QUALITY - Did we find the right chunks?

- context precision: are the retrieved chunks relevant?
- context recall: did we find ALL the relevant chunks?
- retrieval latency: how fast did we find them?

GENERATION QUALITY - Is the answer good?

- faithfulness: does the answer match what the chunks say? (no hallucinations)
- answer relevancy: does the answer address the question?
- completeness: does the answer cover all aspects of the question?

SYSTEM QUALITY - Is it fast, cheap and reliable?

- E2E latency: (p50, p95, p99)
- cost per query
- error rate
- throughput

## RAGAS - Retrieval Augmented Generation Assessment

1. faithfulness 0.0 - 1.0
   Does the answer only contain information about the retrieved contexts?

How it works:

- Break the answer into individual claims
- Check each claim against the retrieved context
- Faithfulness = claims_supported / total_claims

---

Low faithfulness means your system is hallucinating beyond the context. **This is the most dangerous failure mode in RAG.**

2. answer relevancy 0.0 - 1.0
   Does the answer address the actual question?

How it works:

- Generate N hypothetical questions from the answer
- Compute similarity between generated questions and original question
- Relevancy = average similarity

---

3. CONTEXT PRECISION (0.0 - 1.0)
   "Are the retrieved chunks actually relevant to the question?"

How it works:

- For each retrieved chunk, determine if it is relevant
- Weight by position (earlier chunks weighted more heavily)
- Precision = weighted sum of relevant chunks

---

4. CONTEXT RECALL (0.0 - 1.0)
   "Did we retrieve ALL the relevant information?"

How it works:

- Compare retrieved context to ground truth answer
- Check what percentage of ground truth claims are supported
- Recall = claims_found / total_ground_truth_claims

METRIC INTERPRETATION GUIDE:

| Metric            | Excellent | Good      | Needs Work | Failing |
|-------------------|-----------|-----------|------------|---------|
| Faithfulness      | >0.90     | 0.80-0.90 | 0.60-0.80  | < 0.60  |
| Answer Relevancy  | >0.85     | 0.75-0.85 | 0.55-0.75  | < 0.55  |
| Context Precision | >0.80     | 0.65-0.80 | 0.50-0.65  | < 0.50  |
| Context Recall    | >0.80     | 0.65-0.80 | 0.50-0.65  | < 0.50  |

## Langfuse

real-time monitoring of AI systems, spans, cost calculation, prompt-versioning (tracking their performance).
user-feedback integration

Latency chart:

| Component  | p50   | p95   | p99   |
|------------|-------|-------|-------|
| Embedding  | 38ms  | 52ms  | 78ms  |
| Retrieval  | 82ms  | 145ms | 230ms |
| Reranking  | 220ms | 450ms | 890ms |
| Generation | 1.8s  | 3.2s  | 5.1s  | 
| End-to-end | 2.1s  | 3.8s  | 6.2s  |

Red flag: p99 is 3x p50 -- investigate outliers.

Thumbs up/down from users becomes a quality signal:
Feedback Distribution:

- Thumbs up: 67%
- Thumbs down: 18%
- No feedback: 15%

Developer writes code
|
v
git push
|
v
GitHub Actions triggers
|
v

| step                  | comment                            |
|-----------------------|------------------------------------|
| DeepEval Test Suite   |                                    |
| test_faithfulness()   | "Are answers faithful to context?" |
| test_relevancy()      | "Do answers address the question?" |
| test_hallucination()  | "Does it make things up?"          |
| test_toxicity()       | "Is the output safe?"              |
| test_bias()           | "Is the output biased?"            |
| test_answer_quality() | "Overall answer quality"           |
|                       |                                    |
| Golden dataset: 50 QA | Run all tests against golden set   |
| pairs with expected   |                                    |
| answers               |                                    |
|

V
All tests pass?
|
YES --> Deploy to staging
|
NO --> Block deployment, alert engineer & Show which metrics regressed and by how much

## Building the golden dataset

A golden dataset is a set of hand-picked question-answer pairs, with verified ground-truths. It is the foundation of all evaluations.

```json
{
  "question": "What is the Q3 revenue target?",
  "ground_truth_answer": "The Q3 revenue target is $18.6M.",
  "ground_truth_contexts": [
    "Acme Corporation enters Q3... Our Q3 revenue target is $18.6M."
  ],
  "category": "factual",
  "difficulty": "easy",
  "source_page": 1,
  "created_by": "human",
  "verified_by": "product_lead",
  "created_date": "2026-12-18",
  "tags": [
    "revenue",
    "target",
    "q3"
  ]
}
```

Golden dataset rules:

1. SIZE

- Minimum: 30 QA pairs (absolute floor for any evaluation)
- Good: 50-100 QA pairs (covers main query categories)
- Excellent: 200+ QA pairs (statistical significance on subgroups)
- Rule of thumb: 10 QA pairs per major query category

2. DIVERSITY
   Cover different query types:

- Factual lookup: "What is X?" (20%)
- Comparison: "How does X compare to Y?" (15%)
- Aggregation: "List all X" (15%)
- Reasoning: "Why does X happen?" (15%)
- Multi-hop: "Given X, what is Y?" (15%)
- Negative: "Is X mentioned?" (no it is not) (10%)
- Edge case: ambiguous, unanswerable (10%)

3. CREATION PROCESS
   The creation process involves several steps to ensure the quality and relevance of the golden dataset:

   Step 1: Subject-matter expert writes 20 seed QA pairs
   Step 2: LLM generates 80 candidate QA pairs from documents
   Step 3: Human reviews and corrects LLM-generated pairs
   Step 4: Second human verifies the final set
   Step 5: Tag each pair with category, difficulty, source

4. MAINTENANCE

- Add new pairs when new failure modes are discovered
- Update answers when source documents change
- Review quarterly: are the questions still representative?
- Track which pairs are "too easy" (always pass) and replace them