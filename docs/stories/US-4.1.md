---
id: US-4.1
epic: 4
status: READY_FOR_ARCH
entities: [TailoredResume]
---

# US-4.1 - Grounded Resume Tailoring & Fact-Verification Diff Check

As a job seeker, I want to the AI to tailor my summary and bullet emphasis for a specific JD without inventing skills or metrics, so that my resume is both high-converting and 100% defensible.

## Acceptance Criteria

- [ ] AC1: LLM receives only MasterExperienceBank + JD + `excluded_skills[]`; outputs structured tailored JSON
- [ ] AC2: Post-processor Fact-Verification Diff Check rejects/flags any excluded skill, altered employer dates, or newly invented numbers

## Spec / Verification

- [ ] Adversarial prompt tests: even when a JD demands an excluded skill (e.g. Oracle SQL), output never inserts it

## Edge cases & NFRs

_To be completed by the Spec & Product Agent (see docs/review/spec-review.md for known gaps)._

## Inputs / Outputs

_To be completed with OpenAPI schema references._
