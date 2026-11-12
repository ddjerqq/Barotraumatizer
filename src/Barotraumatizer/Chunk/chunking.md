There are 4 main chunking strategies

1. Fixed-size chunking: Split every N characters/tokens regardless of content. Simple, fast, predictable.
   But splits mid-sentence, mid-paragraph, mid-thought.

2. Sentence-based chunking: Use NLP sentence boundaries. Respects linguistic units. Available in
   LlamaIndex's SentenceSplitter.

3. Recursive chunking: Try paragraph boundaries first, then sentences, then words. LangChain's
   RecursiveCharacterTextSplitter does this.

4. Semantic chunking: Split when the topic changes. Uses embeddings to detect meaning shifts between
   sentences. Most expensive, most intelligent.

Advanced chunking strategies:

1. Parent-child chunking (small-to-big retrieval)
   The problem it solves: Small chunks retrieve precisely but lose context. Large chunks have context but
   match imprecisely. Parent-child gives you both.

   How it works:
   • Index small "child" chunks (128-256 chars) for precise retrieval
   • Store large "parent" chunks (1,024-2,048 chars) separately
   • At query time: retrieve child chunks → fetch their parent chunks → send parents to LLM

2. Sentence window retrieval
   The problem it solves: A single sentence often lacks enough context to answer a question. But you want
   to index at sentence granularity for precision.
   How it works: Index individual sentences, but at retrieval time, return the sentence PLUS a window of N
   sentences before and after

3. Metadata-enriched chunking
   The problem it solves: Chunks lose their document structure after splitting. A chunk that says "Revenue
   was $12.4M" doesn't tell you which product, which quarter, or which document it came from.
   How it works: Before indexing, enrich each chunk with metadata that gives it context — source
   document, section, product name, date, author. Use this metadata for filtering AND inject it into the
   chunk text itself.

4. Semantic chunking
   The problem it solves: Fixed and recursive chunking split on characters or tokens — they don't know if
   they're splitting mid-thought. Semantic chunking splits where the meaning actually changes.
   How it works: Embed consecutive sentences, measure the similarity between adjacent sentence pairs.
   Split where similarity drops sharply — that's where a topic change occurred.