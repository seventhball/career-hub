---
id: US-1.1
epic: 1
status: READY_FOR_ARCH
entities: [UserProfile]
---

# US-1.1 - Base Resume Ingestion & Master Experience Bank Editor

As a job seeker, I want to upload my existing DOCX/PDF resume and edit a structured Master Experience Bank (with explicit Verified vs. Excluded skills), so that the AI never fabricates experience or includes tools I cannot defend in interviews.

## Acceptance Criteria

- [ ] AC1: Uploading DOCX/PDF parses roles, dates, bullets, education and skills into `master_experience_json` within 10s
- [ ] AC2: User can tag any skill as VERIFIED or EXCLUDED
- [ ] AC3: Changes persist to PostgreSQL with schema validation

## Spec / Verification

- [ ] Unit tests: parser extracts 100% of companies/dates without shifting bullets across employers
- [ ] API rejects invalid date ranges and empty required fields

## Edge cases & NFRs

_To be completed by the Spec & Product Agent (see docs/review/spec-review.md for known gaps)._

## Inputs / Outputs

_To be completed with OpenAPI schema references._

## Implementation status (2026-12-21)
Implemented in `src/api` (parser, validator, `/api/resume/upload`, `/api/master-experience`), tests in `tests/JobPilot.Api.Tests/Epic1Tests.cs` (passing).
- NOT done: PostgreSQL persistence (in-memory store behind `IProfileStore`), 10s parse timing not benchmarked, parser only validated on synthetic text/DOCX (no real-resume golden corpus; no PDF test fixture yet).
- Parsed skills import as `Unreviewed`; only the user can mark VERIFIED/EXCLUDED.

- Persistence (2026-12-21): PostgreSQL stores + migration written (docs/architecture/postgres.md); integration tests exist but have NOT been run against a real database yet.
