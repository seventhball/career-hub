# JobPilot spec review (ARD v1.0)

Findings ordered by severity. "Story" refers to files in `docs/stories/`.

## High

1. **LinkedIn/Naukri scraping (US-2.2) is a legal and ban risk, and it is in the MVP.** Both prohibit automated access in their terms. The ARD's own risk section says to prioritise public ATS APIs. *Recommend:* move US-2.2 to Phase 2 or make it a user-session-only extension capture. Ship Phase 1 on Greenhouse/Lever/Ashby, which have public APIs.
2. **Contradiction: "2 primary job board connectors" (Roadmap) vs. LinkedIn & Naukri (US-2.2).** Roadmap says Phase 1 has "direct ATS + 2 primary job boards"; confirm the two boards and that Indeed/Wellfound are not alternatives with friendlier access.
3. **Resume pipeline needs Python, backend is .NET.** US-4.2 specifies python-docx and LibreOffice; the recommended backend is .NET 8 *or* FastAPI. Choose one. Mixing means a second runtime for render/AI workers. *Recommend:* .NET API + Python worker for `src/ai` and rendering, communicating over the queue, and write this as an ADR.
4. **Fact-Verification Diff Check is under-specified (US-4.1).** "Newly invented numbers" and "altered dates" are testable, but paraphrased skills (e.g. "Postgres" vs "PostgreSQL", "SQL Server" vs excluded "Oracle SQL") need a normalisation and alias table, or the check will miss leakage or over-reject.
5. **Auto-apply compliance and ghost listings.** Tier 1 submits on the user's behalf. Needs explicit consent text, an audit log of what was submitted, and a kill switch. Not in any Phase 1 story but Phase 3 depends on it.

## Medium

6. **Security stories missing from Phase 1.** AES-256, token encryption, PII-safe logging are NFRs but only US-1.3 tests them. No story covers authentication/authorization (OAuth2/JWT) or per-user data isolation. *Add:* US-0.1 Auth & tenant isolation.
7. **Resume parsing accuracy (US-1.1).** "100% of companies/dates" from arbitrary DOCX/PDF is unrealistic for the deterministic unit tests. Define a golden-resume corpus (10+ layouts) and require user confirmation of parsed output before it becomes the source of truth.
8. **Score threshold inconsistencies.** 60 is used as the LLM gate (US-3.1/3.2); 90% for auto-apply and alerts. Make thresholds user-configurable constants and document the calibration method; vector cosine similarity is not directly a 0-100 fit score.
9. **Embedding dimension lock-in.** US-3.1 fixes 1536 dims. Provider-agnostic LLM router (ARD s4) conflicts with a hard-coded dimension. Store model and dimension per row, or pick one embedding model in an ADR.
10. **Freshness windows differ.** FR-1 says 2h/24h/48h; US-1.2 adds 7d; FR-2 says 1-24h. Normalise to one enum.
11. **Dedup hash and SimHash.** Including SimHash in an exact `canonical_hash` means near-identical JDs hash differently. Use exact hash for (company, title, location) and SimHash Hamming distance as a secondary match.
12. **"Mark as Applied" idempotency key** is `(user_id, canonical_job_hash)` but the hash can change when a listing is edited and merged. Key on `job_id` after merge, and keep hash aliases.

## Low / gaps

13. Data model lists `JobMatch.status` and `Application.stage` without enums; Kanban stages differ between FR-8 (7 stages incl. Discovered) and US-5.3 (no Discovered).
14. No data retention/deletion (GDPR/DPDP) story: user must be able to export and delete their profile and uploaded resumes.
15. Observability is only mentioned for DLQ/latency alerts; add structured logs, correlation ids and per-connector health.
16. Story count: the ARD has 14 stories (3+3+2+3+3), not a round MVP number; the 4-week Phase 1 is aggressive for 14 stories plus the AI evals. Consider cutting US-4.3 inline editing or US-5.1 persistence to Week 5.
17. Epics lack explicit Definition of Done and the Spec Agent's "edge cases / NFRs" section is empty in every story (placeholders were left in the generated story files).
18. Environment note: this machine has no Docker, no Python and Node 16 (Next.js needs 18.17+). Local dev as specified (Docker Compose, Python workers, Next.js) cannot run here yet.
