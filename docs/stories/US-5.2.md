---
id: US-5.2
epic: 5
status: READY_FOR_ARCH
entities: [Application]
---

# US-5.2 - Tier 3 Assisted Apply Packet

As a job seeker, I want to an Assisted Apply drawer with the direct job link, approved resume download, Q&A Vault copy fields and AI-drafted screening answers, so that I can complete complex ATS forms in under 2 minutes.

## Acceptance Criteria

- [ ] AC1: Clicking "Apply" opens the Apply Packet: external link, DOCX/PDF download, Q&A Vault copy chips
- [ ] AC2: "Mark as Applied" creates an `Application` record with idempotency check

## Spec / Verification

- [ ] API test: "Mark as Applied" twice for same (`user_id`, `canonical_job_hash`) creates no duplicate CRM record

## Edge cases & NFRs

_To be completed by the Spec & Product Agent (see docs/review/spec-review.md for known gaps)._

## Inputs / Outputs

_To be completed with OpenAPI schema references._
