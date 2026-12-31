# ADR-001: Backend Architecture — Modular Monolith on ASP.NET Core (.NET 11)

- **Status:** Accepted
- **Date:** 2026-12-31

## Context
ProtectYou Insurance needs a Claims Workbench backend covering claims intake/caseload management, policy & claimant context, status workflow enforcement, liability reserve calculations, document attachments, partner repairer messaging, and audit history. The assessment states that a separate team will ultimately build the production backend, so the API contract and clean boundaries matter as much as the implementation.

## Decision
Build a **single deployable ASP.NET Core (.NET 11) modular monolith** organized into logical domain modules (`Claims`, `Documents`, `Communications`, `Exposure`, `Outbox`) with a separate `ClaimsWorkbench.Domain` library containing zero framework dependencies and a **contract-first OpenAPI 3.x specification** exported to `docs/openapi.json`.

## Alternatives Considered
- **Microservices (separate Claims, Documents, Messaging services):** Rejected for a 2–3 hour sprint. Introduces distributed transaction overhead, service discovery, and deployment complexity with no immediate scaling need.
- **Java / Spring Boot:** Viable alternative allowed by the brief, but no JDK is installed locally while .NET 11 SDK is ready out of the box.

## Consequences
- Clear internal seams make future service extraction (e.g., `Communications` or `Documents` worker) straightforward.
- Atomic SQLite transactions cover claim state + audit event + outbox enqueue in a single ACID commit.
- Separate backend team can implement directly against `docs/openapi.json` without reading frontend internals.
