---
id: US-3.2
epic: 3
status: READY_FOR_ARCH
entities: [JobMatch]
---

# US-3.2 - Explainable Match Card & Curated Feed UI

As a job seeker, I want to view a ranked feed showing each job's Fit Score, matched strengths and missing skills, so that I can shortlist high-ROI roles in seconds.

## Acceptance Criteria

- [ ] AC1: For jobs scoring >=60 the reasoning LLM outputs strict JSON: `matched_strengths[]` (3-5), `missing_mandatory[]`, `missing_nice_to_have[]`, `recommended_resume`
- [ ] AC2: UI shows sortable feed with Shortlist / Dismiss actions

## Spec / Verification

- [ ] Schema validation test: LLM responses match JSON contract
- [ ] UI test: Dismiss permanently hides the job from the active feed

## Edge cases & NFRs

_To be completed by the Spec & Product Agent (see docs/review/spec-review.md for known gaps)._

## Inputs / Outputs

_To be completed with OpenAPI schema references._
