---
id: US-4.2
epic: 4
status: READY_FOR_ARCH
entities: [TailoredResume]
---

# US-4.2 - ATS-Safe DOCX & TrueType PDF Renderer + Linter

As a job seeker, I want to download clean DOCX and PDF versions of my tailored resume, so that ATS parsers read my name, contact info and experience in the right order.

## Acceptance Criteria

- [ ] AC1: Single-column DOCX (Calibri/Arial TrueType) via python-docx; TrueType-embedded PDF via LibreOffice Headless
- [ ] AC2: ATS Linter verifies: (1) name in top 3 extracted lines, (2) zero Type 3 fonts, (3) zero em/en-dash encoding glitches, (4) strict 1- or 2-page fit

## Spec / Verification

- [ ] Automated test extracts text via pypdf/pdftotext and asserts reading order and font embedding

## Edge cases & NFRs

_To be completed by the Spec & Product Agent (see docs/review/spec-review.md for known gaps)._

## Inputs / Outputs

_To be completed with OpenAPI schema references._
