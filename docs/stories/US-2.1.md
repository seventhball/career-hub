---
id: US-2.1
epic: 2
status: READY_FOR_ARCH
entities: [JobListing]
---

# US-2.1 - Pluggable Direct ATS Connectors (Greenhouse, Lever, Ashby)

As a job seeker, I want to (system) poll public ATS board APIs on a configurable cron schedule, so that new roles are captured within 30 minutes of posting.

## Acceptance Criteria

- [ ] AC1: Shared `IJobConnector` interface implemented for Greenhouse, Lever, Ashby
- [ ] AC2: Normalizes company, title, location, raw JD HTML/text, `posted_at`
- [ ] AC3: Enforces per-source rate limits; failed jobs go to a Dead-Letter Queue

## Spec / Verification

- [ ] Mocked HTTP contract tests: pagination, HTTP 429 exponential backoff, DLQ routing after 3 failed retries

## Edge cases & NFRs

_To be completed by the Spec & Product Agent (see docs/review/spec-review.md for known gaps)._

## Inputs / Outputs

_To be completed with OpenAPI schema references._

## Implementation status (2026-12-21)
`IJobConnector` + Greenhouse/Lever/Ashby in `src/api/Connectors`, `IngestionRunner` + DLQ in `src/api/Ingestion`. Mocked-HTTP tests cover pagination (Lever), 429 exponential backoff and Retry-After, no retry on 4xx, DLQ after 3 retries (4 attempts), per-job failures dead-lettered, rate limiter spacing.
- NOT done: cron scheduler (nothing calls `RunAsync` yet), real queue/DLQ (in-memory), per-board config, never run against live endpoints (response shapes taken from public API docs from memory; verify against real boards). Rate limiter is per connector instance, not yet shared across processes (Redis).
