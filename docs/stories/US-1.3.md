---
id: US-1.3
epic: 1
status: READY_FOR_ARCH
entities: [UserProfile]
---

# US-1.3 - Reusable Q&A Vault

As a job seeker, I want to save standard application answers (notice period, work auth, expected CTC, LinkedIn/GitHub URLs), so that Assisted Apply can pre-populate them with one click.

## Acceptance Criteria

- [ ] AC1: Structured key-value form persisted in `qa_vault_json`
- [ ] AC2: Supports custom user-defined Q&A pairs
- [ ] AC3: Sensitive fields encrypted at rest

## Spec / Verification

- [ ] API round-trip test verifies encryption at rest and masked logging in application telemetry

## Edge cases & NFRs

_To be completed by the Spec & Product Agent (see docs/review/spec-review.md for known gaps)._

## Inputs / Outputs

_To be completed with OpenAPI schema references._

## Implementation status (2026-12-21)
Vault API implemented; every value encrypted with AES-256-GCM at rest; sensitive values masked unless `?reveal=true`. NOT done: key management (random per-process key unless `JobPilot:EncryptionKey` set), PostgreSQL persistence, verification of masked logging in telemetry (no request-body logging exists yet), UI.

- Persistence (2026-12-21): PostgreSQL stores + migration written (docs/architecture/postgres.md); integration tests exist but have NOT been run against a real database yet.
