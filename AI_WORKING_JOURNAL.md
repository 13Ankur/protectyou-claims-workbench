# AI Working Journal — ProtectYou Insurance Claims Workbench

> Mandatory deliverable for the Chubb CECI Fullstack Developer Take-Home Assessment. This running log records how AI was directed, challenged, overridden, and verified throughout the build — including concrete errors caught, trade-offs owned, and reflections on delivery pace and quality.

**Stack:** ASP.NET Core 11 (.NET) · SQLite (WAL) · Angular 20 (Standalone, Signals, SCSS)  
**Final Verification:** `14/14` backend xUnit tests · `11/11` frontend Jasmine tests · `22/22` live E2E checks · Clean `ng build` (`0` errors, `0` warnings)

---

## Decision & Override Log

### Entry 1 — Problem Decomposition & Scope
- **What AI proposed:** A modular monolith on C#/.NET (local `.NET 11` SDK available, no JDK installed), React + Vite frontend, SQLite storage, and a contract-first OpenAPI spec.
- **Where I challenged / refined it:**
  - **Accepted** the modular monolith (distributed microservices would hurt transactional integrity and sprint pace with no immediate scaling need) and the contract-first OpenAPI spec (essential since a separate team builds the production backend).
  - **Rejected** vague decimal storage in SQLite. SQLite has no native fixed-point `DECIMAL` type, so I enforced **integer minor units (cents/pence)** (`GrossReserveMinor`, `CoverageLimitMinor`, etc.) across the schema, domain rules, and API contract.
  - **Rejected** in-memory repositories/EF InMemory. Used **real SQLite (`Microsoft.Data.Sqlite`) with `PRAGMA foreign_keys = ON` and WAL mode** so relational constraints and ACID transactions are genuinely exercised.
  - **Clarified assumptions:** The brief specified *"six markets"* without naming them. I directed modeling six illustrative markets (`UK`, `US`, `DE`, `FR`, `SG`, `AU`) with local currencies normalized to USD (including `DE` and `FR` sharing `EUR` to prove market ≠ currency) and kept them in reference data so real codes can be swapped cleanly.

### Entry 2 — Frontend Override: React → Angular 20
- **What AI proposed:** React + TypeScript + Vite for minimal boilerplate (`ADR-003` initial draft).
- **My override:** Switched the frontend to **Angular 20** (standalone components, Signals, Reactive Forms, `HttpClient` functional interceptors).
- **Reasoning:** Enterprise `.NET` insurance teams commonly standardize on Angular. Built-in dependency injection, typed Reactive Forms, and functional HTTP interceptors give consistent structure without assembling ad-hoc state/HTTP libraries. Replaced the draft ADR with [`docs/adr/003-frontend-angular.md`](docs/adr/003-frontend-angular.md) and updated [`docs/architecture.md`](docs/architecture.md).

### Entry 3 — Concurrency, Failure Modes & Async Boundaries
- **Where default AI CRUD patterns would have failed:**
  1. **Silent overwrites:** Required explicit **`RowVersion` + HTTP `ETag` / `If-Match`** optimistic concurrency returning `409 Conflict` (RFC 7807 `ProblemDetails`) with the latest server snapshot so the UI presents a non-destructive reload banner instead of overwriting another adjuster's work.
  2. **Blocking partner calls:** Refused inline email/webhook calls to partner repairers. Introduced a **Transactional Outbox** (`RepairerMessages` + `OutboxMessages` + `ClaimEvents` committed atomically, returning `202 Accepted`), drained by `OutboxDispatchWorker` with exponential backoff (max 3 retries), `DeadLetter` status, and manual **Retry Dispatch**.
  3. **Orphan uploads & unsafe files:** Added compensating `File.Delete` cleanup when DB commit fails after disk write, SHA-256 checksums, and `DocumentScanWorker` quarantining suspicious files (`403` download block).
  4. **Silent error handling:** Added `X-Correlation-Id` propagation, RFC 7807 `ProblemDetails`, `12s` client timeouts, and dev-only fault-injection headers (`X-Simulate-Delay-Ms`, `X-Simulate-Failure`) kept strictly on the backend API.

### Entry 4 — Frontend Craft & Adjuster-First UX
- **Initial AI output:** Inline component templates inside `.ts` files, plain `.css` with duplicated pill/button styles and hardcoded hex colors, plus developer/demo toggles (`simulate stale If-Match`, `simulate HTTP 503`, `eicar` hints, and a `Resilience Lab` button) placed directly inside the adjuster UI.
- **My corrections:**
  - Directed extracting **separate `.html` templates** for every component.
  - Directed migrating to **modular SCSS** (`_variables.scss`, `_mixins.scss`, `_common.scss`) using `@use` and CSS custom properties — eliminating hardcoded hex literals from component stylesheets.
  - Directed **removing all developer/demo controls** from the adjuster-facing UI while keeping the backend enforcement and dev fault-injection headers intact (testable via Swagger, two browser tabs, or HTTP clients).

### Entry 5 — Critical Data & Presentation Bugs Caught in Review
Reviewing the live UI exposed three issues that automated compilation alone missed:
1. **Impossible seeded audit transitions:** `SeedData.cs` originally wrote a single history jump from `New` straight to `Approved` / `Settled` / `Closed` — directly contradicting `ClaimStateMachine`. Replaced with valid step-by-step lifecycle paths and added an xUnit regression test asserting **every seeded status event passes `ClaimStateMachine.ValidateTransition`**.
2. **Raw JSON leaking into the Audit Trail:** Event metadata rendered as raw JSON (`{"initialReserveMinor":5600000}`), which reads like €5.6M instead of €56,000 to an adjuster. Replaced with human-readable metadata chips (`Market: DE`, `Currency: EUR`, `Initial Reserve: €56,000`, `Transition: Under Review → Approved`) and humanized event labels.
3. **Raw DB IDs/enums in the Message Queue drawer:** Cards displayed `RepairerMessageDispatch`, `DeadLetter`, and `msg-1002-1`. Enriched `GET /api/outbox` with a SQL join returning `claimId`, `claimNumber`, `repairerName`, and `messagePreview`, and added humanized status badges (`Delivery Failed`, `Queued`, `Delivered`) with direct **Open Claim** and **Retry Dispatch** actions.

---

## Concrete Errors Caught During Build & Verification

| Issue | Where | Root Cause | Resolution |
|---|---|---|---|
| **Angular CLI 22 Node mismatch** | Initial frontend scaffold | Latest CLI (`22.3.2`) requires Node `>=24.15.0`; machine runs `v24.11.1` | Pinned scaffold to **Angular 20 LTS** — clean install and build |
| **Tuple member typo (`c.Market` vs `c.Mkt`)** | `SeedData.cs` | Tuple field named `Mkt` | Caught immediately by `TreatWarningsAsErrors=true`; fixed to `c.Mkt` |
| **MSBuild 11 diamond `ProjectReference` restore error** | `ClaimsWorkbench.Tests.csproj` | Direct refs to both `Domain` and `Api` (which already references `Domain`) failed `_GetAllRestoreProjectPathItems` | Removed redundant direct `Domain` reference; transitive ref restored cleanly |
| **NuGet `.NETStandard2.0` TFM parsing bug** | Local package helper | Matched `netstandard2.0` without leading dot, missing `SQLitePCLRaw.config.e_sqlite3` | Normalized TFM parsing and fetched full dependency closure |
| **Relative `NuGetPackageRoot` broke VSTest discovery** | `dotnet test` | Relative home path emitted `.nuget/packages/` into generated props, skipping `testhost.runtimeconfig.json` | Passed absolute `--packages` path on restore; all `14/14` xUnit tests ran |
| **API bound to port `5000` instead of `5080`** | Smoke test | Compiled DLL launched from repo root skipped `appsettings.json` | Executed with `backend/src/ClaimsWorkbench.Api` as content root (`dotnet run --project`) |
| **Escaped `\$` literals in templates** | `app.html`, `claim-detail.component.html` | Markdown-style escaping leaked `\$50k` / `\$75,000` into UI copy | Cleaned to `$50k` and `$75,000` |
| **Runtime uploads tracked by Git** | `.gitignore` | Pattern `backend/uploads/` did not match `backend/src/ClaimsWorkbench.Api/uploads/` | Added exact paths, untracked uploaded files, kept local files intact |

---

## Verification Evidence
- **Backend (`xUnit`):** `14/14 PASSED` — state machine, exposure formulas, valid seed history check, optimistic concurrency (`409`), backoff retry → `DeadLetter` → manual retry, SHA-256 + quarantine (`403`), atomic reserve audit write.
- **Frontend (`ng build`):** `0 errors, 0 warnings` (`341.49 kB` raw / `87.79 kB` est. transfer).
- **Frontend (`Jasmine` / `ChromeHeadless`):** `11/11 PASSED` — currency/minor-unit math, SLA helpers, human-readable audit metadata chips, event/outbox label formatting, shell render, store filter state.
- **Live E2E verification:** `22/22 PASSED` across all 13 OpenAPI paths (14 operations), including `422`, `409`, `403`, `503`, async document scan, async outbox dispatch, and Angular `:4200`.

---

## Reflection on AI Collaboration
- **Where AI helped most:** Rapidly scaffolding DTOs, SQLite DDL/seed data, unit tests, SCSS tokens, and ADRs freed up time to spend on architecture review, edge cases, and real adjuster UX.
- **Where human judgment was essential:**
  - Choosing **Angular** over AI's initial React default for enterprise team fit.
  - Refusing demo shortcuts inside production UI and verifying the live app critically — which caught the invalid `New → Approved` seed history, raw JSON audit metadata, raw Message Queue IDs, and `.gitignore` upload leak.
  - Keeping scope disciplined around core adjuster workflows and operational failure modes rather than adding premature microservices, Docker pipelines, or fake auth.
- **What I would improve next time:** Validate runtime/CLI versions before generating configs, and wire automated OpenAPI TypeScript codegen (`openapi-typescript`) immediately after exporting the contract so DTO drift is impossible.
