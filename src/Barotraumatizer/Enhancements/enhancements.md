# Query Enhancements

Query Rewriting
There are 4 main techniques:

## Query Rewriting:
Original: "Why are we losing deals?"
Rewritten queries (Claude generates multiple):
1. "What competitive threats are affecting sales win rates?"
2. "What product gaps are causing customer churn or lost opportunities?"
3. "What pricing pressure exists from competitors?"
4. "What customer experience issues impact deal closure?"
Each rewritten query is embedded and searched separately.
Results are merged and deduplicated.

This works because the LLM understands the intent behind the vague question and generates queries that
use vocabulary closer to what appears in business documents.
Cost: One LLM call per user query (generating 3-5 rewritten queries) Latency: Adds 500-1500ms for
the rewrite step Quality improvement: Typically 15-30% better retrieval on vague queries

## HyDE Hypothetical Document Embeddings:
HyDE is a clever trick: instead of embedding the question, generate a hypothetical answer, then embed
that and search for real documents similar to the hypothetical answer.

Step 1: User asks "Why are we losing deals?"

Step 2: Claude generates a HYPOTHETICAL answer (may be wrong):
"The company is losing deals due to several factors: increased
competitive pressure from Nexus Corp which offers a similar product
at lower price points, gaps in API integration capabilities that
enterprise customers require, and extended onboarding timelines
that increase customer time-to-value compared to alternatives."

Step 3: Embed this hypothetical answer (not the original question)

Step 4: Search vector DB for chunks SIMILAR to this answer

Why it works:
- The hypothetical answer uses the same LANGUAGE as real documents
- Document-to-document similarity > question-to-document similarity
- Even if the hypothetical answer is factually wrong, it contains
  the right VOCABULARY and STRUCTURE to match real answers

Without HyDE:
Query embedding sim Document embedding sim = 0.55 (weak)
With HyDE:
Hypothetical doc embedding sim Document embedding sim = 0.78 (strong!)
The hypothetical document is CLOSER in embedding space to real documents
than the original question is, because documents sound like documents,
not like questions.

## Query Expansion

Instead of rewriting the query, expand it by adding related terms, synonyms, and context. The original
query is preserved and augmented.

Original: "Why are we losing deals?"

Expanded: "Why are we losing deals?
Related: competitive threats, win rate decline,
deal closure rate, customer churn, pricing pressure,
feature gaps, product limitations, sales pipeline,
lost opportunities, competitive landscape"

The expanded query has a richer embedding that captures more
related concepts, increasing the chance of matching relevant chunks.

Query expansion is lighter-weight than full rewriting and can be done with simple keyword extraction or
a quick LLM call.

Cost: One short LLM call or keyword lookup Latency: Adds 200-500ms Quality improvement: 5-15%
on most queries

## Step-Back Prompting
For complex or specific queries, first ask a more general question to establish context, then use that
context to answer the specific question.

Original: "Will Gamma's September 15 launch be delayed?"
Step-back question: "What is the current status and timeline
for Product Gamma, and what risks affect its launch schedule?"
This broader question retrieves:
- Gamma's current beta status (47 design partners)
- The September 15 launch date
- The risk register entry about potential delays
- The mitigation plan (weekly readiness reviews)
  All of this context together answers the original specific question
  far better than any single chunk could.


# Choosing the right technique
Query Type Best Technique Why
Factual exact None needed "What is Alpha's revenue?"
("what is X?") already matches well

Factual vague Query Rewriting "How's Alpha doing?" needs
("how's X?") more precise search terms

Analytical HyDE "Why are deals declining?"
("why/how") answer language != question

Exploratory Query Expansion "Tell me about risks"
("tell me about") needs broader net

Specific complex Step-Back "Will the Sept 15 launch
("will X happen?") slip?" needs context first

Multi-hop Rewriting + "Compare Alpha and Beta
("compare X and Y") multiple queries performance" needs 2 searche