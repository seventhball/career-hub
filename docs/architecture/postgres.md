# PostgreSQL persistence

- Stack: EF Core 8 + Npgsql. `JobPilotDbContext` in `src/api/Persistence`; migration `InitialCreate` committed.
- Selection: if `ConnectionStrings:JobPilot` is set the API uses the Postgres stores; otherwise in-memory stores (unit tests).
- Apply schema: set `Database:MigrateOnStartup=true` (dev) or run `dotnet ef database update -p src/api` (needs the connection string; the design-time factory in `DesignTimeFactory.cs` is only for generating migrations).
- Dev DB: `docker compose up -d` -> `Host=127.0.0.1;Port=54329;Database=jobpilot_dev;Username=jobpilot;Password=jobpilot_dev_only` (dev-only credential; use user-secrets/env for anything else: `ConnectionStrings__JobPilot`).
- Integration tests: set `JOBPILOT_TEST_PG` to a **disposable** database; the fixture DROPS and recreates it. Without the variable the 8 tests are skipped.
- Dedup concurrency: `PostgresListingStore.Upsert` takes `pg_advisory_xact_lock(hashtext(canonical_hash))` inside a transaction, so parallel workers cannot insert duplicates. There is intentionally no unique index on `canonical_hash` (two different JDs may share it).
- Q&A vault values are stored only as AES-256-GCM ciphertext (`qa_vault.stored_value`).
- Not yet: pgvector extension/columns (Epic 3), JobMatch/Application tables, row-level user scoping beyond query filters, scheduler/queue (still in-memory), a per-user key for the vault.
