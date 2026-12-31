# ADR-002: Database Choice — SQLite with WAL Mode

- **Status:** Accepted
- **Date:** 2026-12-31

## Context
The assessment requires the fullstack application to run locally with no deployment pipeline or external infrastructure prerequisites, while still modeling relational insurance entities (`Policy`, `Claimant`, `Claim`, `Repairer`, `ClaimEvent`, `Document`, `RepairerMessage`, `OutboxMessage`), enforcing foreign keys, and supporting atomic transactions.

## Decision
Use **SQLite** via `Microsoft.Data.Sqlite` (raw parameterized SQL in focused repositories, WAL journal mode, foreign keys enforced via `PRAGMA foreign_keys = ON`, automatic schema creation and deterministic seed on startup).

## Alternatives Considered
- **PostgreSQL (Docker):** Best choice for production multi-instance deployments (supports `SELECT ... FOR UPDATE SKIP LOCKED` for outbox workers, richer `NUMERIC` precision, and row-level locking). Rejected for local assessment delivery because reviewers may not want to run Docker containers just to inspect the workbench.
- **In-memory dictionary / EF InMemory:** Rejected because it does not enforce real relational constraints, transactions, or persistence across restarts.

## Trade-offs & Migration Path
- Decimal monetary values are stored in integer **minor units (cents/pence)** (`GrossReserveMinor`, etc.) to prevent floating-point rounding drift in SQLite.
- Raw parameterized SQL gives explicit control over transactions, `RowVersion` optimistic concurrency (`WHERE Id = @id AND RowVersion = @expectedVersion`), and zero ORM magic overhead.
- Moving to PostgreSQL requires swapping the repository/connection layer (and optionally adding EF Core migrations), leaving `ClaimsWorkbench.Domain` and the OpenAPI contract untouched.
