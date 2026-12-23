---
id: US-2.3
epic: 2
status: READY_FOR_ARCH
entities: [JobListing]
---

# US-2.3 - Canonical Deduplication & Repost Detection

As a job seeker, I want to cross-posted duplicates merged into one listing (preferring the direct ATS link), so that my feed stays clean and I never apply twice.

## Acceptance Criteria

- [ ] AC1: Computes `canonical_hash` from normalized company, title, location and JD SimHash
- [ ] AC2: If hash exists: merge source metadata; upgrade `source_url` if new source is a direct ATS
- [ ] AC3: Flag listings reposted >30 days as `STALE_REPOST`

## Spec / Verification

- [ ] Unit tests: identical JDs across LinkedIn and Greenhouse collapse to 1 row with Greenhouse as primary URL

## Edge cases & NFRs

_To be completed by the Spec & Product Agent (see docs/review/spec-review.md for known gaps)._

## Inputs / Outputs

_To be completed with OpenAPI schema references._

## Implementation status (2026-12-21)
`Canonical`, `SimHash`, `InMemoryListingStore` implemented and tested: cross-source merge, direct-ATS URL upgrade (order independent), idempotent re-ingest, STALE_REPOST (>30 days between earliest and latest posted date).
- Deviation from story text: `canonical_hash` covers company+title+location only; the JD SimHash is a separate fuzzy check (Hamming distance <= 3) per spec-review #11. Distance threshold is untuned (no real-JD corpus).
- NOT done: PostgreSQL unique index, concurrency beyond an in-process lock.

- Persistence (2026-12-21): PostgreSQL stores + migration written (docs/architecture/postgres.md); integration tests exist but have NOT been run against a real database yet.
