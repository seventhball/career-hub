---
id: US-4.3
epic: 4
status: READY_FOR_ARCH
entities: [TailoredResume]
---

# US-4.3 - Side-by-Side Diff Viewer & Approval Gate

As a job seeker, I want to review highlighted changes between my base resume and the tailored version before approving, so that I keep full control over what gets sent.

## Acceptance Criteria

- [ ] AC1: Web UI renders side-by-side diff of Summary, Skills, Experience bullets
- [ ] AC2: User can inline-edit any bullet, re-run export, and click Approve Resume to lock the artifact in S3

## Spec / Verification

- [ ] E2E: approving sets `approved_at` and links immutable S3 keys to the target job

## Edge cases & NFRs

_To be completed by the Spec & Product Agent (see docs/review/spec-review.md for known gaps)._

## Inputs / Outputs

_To be completed with OpenAPI schema references._
