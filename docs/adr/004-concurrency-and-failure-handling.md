# ADR-004: Concurrency, Partial Writes, and Failure Handling

- **Status:** Accepted
- **Date:** 2026-12-31

## Context
Two adjusters (or an adjuster and a supervisor) can open the same claim concurrently. Moreover, updating a claim status or reserve must simultaneously write an immutable audit event and, when communicating with a repairer, queue an outbound message. Network blips and slow downstream APIs are operational realities.

## Decision
1. **Optimistic Concurrency (`RowVersion` + HTTP `ETag` / `If-Match`):** Every `Claim` carries an integer `RowVersion` incremented on each mutation and returned as `ETag: "v{n}"`. Mutating endpoints accept `If-Match` (or `expectedVersion` in JSON body). Updates execute `UPDATE Claims SET ..., RowVersion = RowVersion + 1 WHERE Id = @id AND RowVersion = @expected`. If 0 rows are affected, the API returns `409 Conflict` (RFC 7807 `ProblemDetails`) with the latest server snapshot so the UI lets the adjuster inspect and reload rather than silently overwriting work.
2. **Atomic Transactions (No Partial Writes):** Status updates, reserve changes, assignment changes, document metadata inserts, and repairer messages all wrap domain state + `ClaimEvent` + `OutboxMessage` inside a single SQLite transaction. For document uploads, if the DB commit fails, the stored file on disk is deleted in a compensating cleanup block.
3. **Structured Error Contract:** All non-2xx responses use RFC 7807 `ProblemDetails` with a stable `errorCode` and `traceId` / `correlationId` (`X-Correlation-Id` echoed on every response).
4. **Slow Responses & Transient Failures:** The frontend uses `AbortController` timeouts (10s default), non-blocking loading skeletons, and clear retry buttons. A dev-only fault-injection header (`X-Simulate-Failure` / `X-Simulate-Delay-Ms`) allows reviewers to test slow responses, `503` errors, and repairer dispatch retries live.
