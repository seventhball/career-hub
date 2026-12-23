---
id: US-2.2
epic: 2
status: READY_FOR_ARCH
entities: [JobListing]
---

# US-2.2 - Primary Job Board Ingestion Adapter (LinkedIn & Naukri)

As a job seeker, I want to listings from LinkedIn and Naukri matching my active search profiles in my unified feed, so that I don't have to check multiple portals manually.

## Acceptance Criteria

- [ ] AC1: Fetches listings filtered by profile keywords and freshness window
- [ ] AC2: Extracts job URL, company, title, location, posted age, job poster name (if publicly visible)
- [ ] AC3: Circuit breaker trips after 5 consecutive failures

## Spec / Verification

- [ ] Contract tests: relative timestamps ("2 hours ago") normalize to UTC `posted_at`; circuit breaker state transitions

## Edge cases & NFRs

_To be completed by the Spec & Product Agent (see docs/review/spec-review.md for known gaps)._

## Inputs / Outputs

_To be completed with OpenAPI schema references._

## Implementation status (2026-12-21)
`BoardAdapterConnector` (normalization, freshness filter, poster name passthrough), `RelativeTime` parser and `CircuitBreaker` (5 failures, half-open probe) implemented and tested against a fake source.
- DELIBERATELY NOT DONE: no LinkedIn/Naukri fetcher. `IBoardListingSource` has no implementation because scraping violates both sites' terms (spec-review #1). Needs a decision: licensed feed, or extension-based capture in Phase 2.
