# JobPilot

Spec: `docs/JobPilot-ARD.pdf`. Epics: `docs/epics/`. Stories: `docs/stories/US-*.md`. Spec review: `docs/review/spec-review.md`.

## Workflow (spec-driven)
Spec -> Architect -> human gate -> Backend/Frontend/AI -> QA -> Security -> DevOps. Subagents live in `.claude/agents/`.
Never weaken a test to make it pass. Tick a story's acceptance criteria only with evidence.

## Layout
- `src/api` .NET 8 ASP.NET Core modular monolith (`JobPilot.Api`)
- `tests/JobPilot.Api.Tests` xUnit tests
- `src/api/Connectors` ATS connectors, resilience; `src/api/Ingestion` dedup + runner (in-memory stores)
- `src/workers`, `src/ai`, `src/web`, `src/extension`: planned
- `src/api/Persistence` EF Core/Npgsql stores + migrations (see docs/architecture/postgres.md); `docker-compose.yml` for local Postgres

## Commands
- Build: `dotnet build JobPilot.sln`
- Test: `dotnet test JobPilot.sln`

## Rules
- Never log PII or secrets. Sensitive fields encrypted at rest (AES-256-GCM).
- Skills are VERIFIED or EXCLUDED; excluded skills must never reach generated output.
