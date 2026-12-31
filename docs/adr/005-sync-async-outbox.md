# ADR-005: Synchronous vs Asynchronous Boundaries & Outbox Pattern

- **Status:** Accepted
- **Date:** 2026-12-31

## Context
Not every operation in a claims workbench should block the adjuster's HTTP request. External integrations (repairer email/SMS/EDI webhooks, virus scanning, OCR extraction) have unpredictable latency and failure modes.

## Decision
| Operation | Mode | Rationale |
|---|---|---|
| Load caseload / KPIs / claim detail | **Synchronous** | Adjuster needs immediate authoritative read |
| Status transition & reserve update | **Synchronous** | Business invariants, policy limits, and concurrency conflicts must fail fast |
| Record document metadata & persist upload | **Synchronous** | Confirm receipt and SHA-256 integrity immediately |
| Virus scan & verification of document | **Asynchronous** | External scanner/OCR is slow; claim shows `PendingScan` → `Scanning` → `Verified` |
| Queue outbound repairer message | **Synchronous** | Written to DB + `OutboxMessages` in one ACID transaction so message is never lost |
| Deliver message to partner repairer | **Asynchronous** | Background worker polls `OutboxMessages`, retries with exponential backoff, marks `Sent` or `Failed` (dead-letter after max attempts) |
| Audit event (`ClaimEvent`) creation | **Synchronous** | Must be atomically consistent with the triggering state change |

## Consequences
- Adjusters never wait on slow third-party repairer systems.
- Failed partner deliveries remain visible with retry counts and a manual **Retry Dispatch** action in the UI.
- In production, the `BackgroundService` poller would be replaced by a dedicated worker service backed by RabbitMQ/Kafka/Azure Service Bus reading from the same transactional outbox.
