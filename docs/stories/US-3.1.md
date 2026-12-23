---
id: US-3.1
epic: 3
status: READY_FOR_ARCH
entities: [JobMatch]
---

# US-3.1 - Deterministic Hard Filter & Vector Embedding Pipeline

As a job seeker, I want to (system) filter out hard mismatches and compute vector similarity before calling reasoning LLMs, so that matching is fast and token costs stay low.

## Acceptance Criteria

- [ ] AC1: Hard filter discards/flags roles failing location, work mode or blocklist rules
- [ ] AC2: 1536-dim embeddings for JD and Master Experience Bank stored in pgvector
- [ ] AC3: Computes cosine similarity + lexical skill overlap score (0-100)

## Spec / Verification

- [ ] Benchmark: 100 jobs filtered and vector-scored in <5s with zero reasoning-LLM calls for scores below threshold (e.g. <60)

## Edge cases & NFRs

_To be completed by the Spec & Product Agent (see docs/review/spec-review.md for known gaps)._

## Inputs / Outputs

_To be completed with OpenAPI schema references._
