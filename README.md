# ProtectYou Insurance — Claims Workbench

Fullstack Claims Workbench built for the **Chubb Engineering Center of Innovation (CECI)** take-home assessment.

---

## How to Run Locally

### Prerequisites
- **.NET 11 SDK** (`dotnet --version` → `11.0.x`)
- **Node.js `20.19+` / `22.12+` / `24.x`** and `npm`

### 1. Start the Backend API (`http://localhost:5080`)
```bash
cd backend/src/ClaimsWorkbench.Api
dotnet run
```
On first startup, SQLite schema creation and seed data run automatically (`14` claims across six illustrative markets, sample evidence files in `uploads/`, valid lifecycle history, and one failed repairer delivery for queue inspection/retry).

- **Swagger UI:** `http://localhost:5080/swagger`
- **Health Check:** `http://localhost:5080/api/health`
- **OpenAPI Contract:** [`docs/openapi.json`](docs/openapi.json)

### 2. Start the Frontend (`http://localhost:4200`)
In a second terminal:
```bash
cd frontend
npm install
npm start
```
The Angular dev server proxies `/api/*` to `http://localhost:5080` via [`frontend/proxy.conf.json`](frontend/proxy.conf.json).

### 3. Run Automated Tests
```bash
# Backend (xUnit — 14 tests)
dotnet test backend/tests/ClaimsWorkbench.Tests/ClaimsWorkbench.Tests.csproj

# Frontend (Jasmine / ChromeHeadless — 11 tests)
cd frontend
npm test -- --watch=false --browsers=ChromeHeadless

# Frontend production build
cd frontend
npm run build
```

---

## Key Design Decisions

Full architecture diagrams live in [`docs/architecture.md`](docs/architecture.md) and formal trade-off records live in [`docs/adr/`](docs/adr/). Mandatory AI collaboration log: [`AI_WORKING_JOURNAL.md`](AI_WORKING_JOURNAL.md).

- **Modular monolith on ASP.NET Core 11 ([ADR-001](docs/adr/001-backend-modular-monolith.md)):** Pure business rules sit in `ClaimsWorkbench.Domain` (zero framework dependencies). Single deployable service keeps ACID transactions simple across claim, audit event, and outbox writes while leaving clean seams for future extraction.
- **Contract-first OpenAPI 3.0 ([`docs/openapi.json`](docs/openapi.json)):** Because the production backend is owned by a separate team, the REST contract and DTOs are explicit and exported so frontend and backend can evolve independently.
- **SQLite with WAL mode & minor-unit money ([ADR-002](docs/adr/002-database-sqlite.md)):** Zero-infrastructure local setup with real relational foreign keys, WAL concurrency, and ACID transactions. Monetary values use integer minor units (cents/pence) to avoid floating-point rounding drift. Six illustrative markets (`UK`, `US`, `DE`, `FR`, `SG`, `AU`) model multi-currency USD normalization since the brief did not name specific countries.
- **Angular 20 standalone + Signals + SCSS ([ADR-003](docs/adr/003-frontend-angular.md)):** Selected to align with enterprise `.NET + Angular` team conventions, providing built-in DI, Reactive Forms, and functional `HttpClient` interceptors without NgRx boilerplate. Smart polling runs only while async document scans or repairer deliveries are in flight.
- **Optimistic concurrency & failure handling ([ADR-004](docs/adr/004-concurrency-and-failure-handling.md)):** `RowVersion` + HTTP `ETag`/`If-Match` prevents silent overwrites (`409 Conflict` with latest snapshot). Errors follow RFC 7807 `ProblemDetails` with `X-Correlation-Id`. File uploads use SHA-256 checksums and compensating delete on DB rollback.
- **Sync vs async with Transactional Outbox ([ADR-005](docs/adr/005-sync-async-outbox.md)):** Caseload reads, state transitions, reserve checks, document receipt, and outbox enqueue are synchronous ACID operations. Outbound partner repairer dispatch (exponential backoff, max 3 attempts, dead-letter + manual retry) and document malware scanning (`PendingScan` → `Verified`/`Quarantined`, `403` download block) run asynchronously in `BackgroundService` workers.
- **Production-style adjuster UI:** Developer/demo toggles are kept out of the adjuster interface. Audit history and the Repairer Message Queue display human-readable labels, formatted currency chips, claim numbers, and direct recovery actions rather than raw JSON or internal IDs.

---

## Known Gaps and What I Would Tackle Next

Prioritized in execution order for production readiness:

1. **Authentication & Authorization (OIDC + RBAC):** Integrate Entra ID / Okta with market-scoped access control and server-enforced reserve authority limits (e.g., supervisor sign-off above `$75k` USD).
2. **PostgreSQL + EF Core Migrations:** Migrate off SQLite for multi-replica deployments and use `FOR UPDATE SKIP LOCKED` for horizontally scaled outbox workers.
3. **Object Storage & Real AV/OCR Pipeline:** Replace local `uploads/` with S3 / Azure Blob Storage (pre-signed URLs) and real ClamAV/Defender scanning plus OCR extraction.
4. **Real-Time Updates (SignalR / WebSockets):** Replace smart 2.2s polling with server-pushed updates for scan status, delivery status, and concurrent edit notifications.
5. **Automated Contract & E2E Testing:** Generate TypeScript types from `docs/openapi.json` in CI (`openapi-typescript`), add Pact contract tests between teams, and add Playwright E2E coverage.
6. **Live FX Feeds & Observability:** Integrate daily treasury FX rates (persisting rate snapshots per reserve change for audit compliance) and export OpenTelemetry traces, metrics, and structured logs.
7. **Server-Side Pagination & Search Indexing:** Add cursor pagination, full-text search indexes, and virtual scrolling for large caseloads (10k+ claims).
