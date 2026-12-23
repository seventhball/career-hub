---
id: US-1.2
epic: 1
status: READY_FOR_ARCH
entities: [SearchProfile]
---

# US-1.2 - Customizable Search Profile Management

As a job seeker, I want to create multiple search profiles with title keywords, location/remote mode, salary floor, freshness window and company blocklists, so that I only see relevant, newly posted roles.

## Acceptance Criteria

- [ ] AC1: CRUD API and UI for `SearchProfile`
- [ ] AC2: Supports include/exclude title terms, freshness window (2h/24h/48h/7d), work mode enum, company blocklist/watchlist arrays
- [ ] AC3: Toggling a profile active immediately schedules its next ingestion run

## Spec / Verification

- [ ] Integration test: blocked companies and postings older than `max_age_hours` are excluded during query evaluation

## Edge cases & NFRs

_To be completed by the Spec & Product Agent (see docs/review/spec-review.md for known gaps)._

## Inputs / Outputs

_To be completed with OpenAPI schema references._

## Implementation status (2026-12-21)
CRUD API + query-evaluation rules implemented and tested. Activating a profile calls `IIngestionScheduler` (in-memory stub; real queue pending). NOT done: UI, PostgreSQL persistence, auth (X-User-Id header placeholder).

- Persistence (2026-12-21): PostgreSQL stores + migration written (docs/architecture/postgres.md); integration tests exist but have NOT been run against a real database yet.
