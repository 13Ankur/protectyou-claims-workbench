# ProtectYou Insurance — Claims Workbench Architecture

## 1. Overview & Context
ProtectYou Insurance processes **motor** and **property** claims across **six markets** (`UK`, `US`, `DE`, `FR`, `SG`, `AU`). The Claims Workbench replaces fragmented legacy screens, spreadsheets, and email threads with a single operational UI backed by a contract-first REST API.

Because a separate team will implement the production backend, the architecture prioritizes:
- A clean, explicit **OpenAPI 3.0 contract** (`docs/openapi.json` and live `/swagger`).
- Strict separation between pure domain rules (`ClaimsWorkbench.Domain`), HTTP/persistence/background processing (`ClaimsWorkbench.Api`), and the typed Angular frontend (`frontend/`).
- Honest handling of operational realities: concurrency conflicts (`409 Conflict`), partial writes (ACID transactions + transactional outbox), slow downstream repairers (async dispatch + retries), and multi-currency liability exposure.

## 2. System Architecture

```mermaid
flowchart LR
    Adjuster["Claims Adjuster (Browser)"] --> SPA["Angular SPA (Standalone + Signals)"]
    SPA -->|"REST + JSON + ETag/If-Match"| API["ClaimsWorkbench.Api (ASP.NET Core 11)"]
    API --> Domain["ClaimsWorkbench.Domain (State Machine + Exposure Rules)"]
    API --> SQLite[("SQLite (WAL Mode, FK Enforced)")]
    API --> Disk["Local Document Store (SHA-256 Verified)"]
    Worker["BackgroundService Workers"] --> SQLite
    Worker -->|"Simulated Partner API / SMTP"| Repairer["Partner Repairer Systems"]
    Worker -->|"Simulated AV / OCR Scan"| Disk
```

## 3. Core Domain Model (ER Diagram)

```mermaid
erDiagram
    POLICY ||--o{ CLAIM : "covers"
    CLAIMANT ||--o{ CLAIM : "files"
    REPAIRER ||--o{ CLAIM : "assigned to"
    CLAIM ||--o{ CLAIM_EVENT : "records audit trail"
    CLAIM ||--o{ DOCUMENT : "attaches evidence"
    CLAIM ||--o{ REPAIRER_MESSAGE : "exchanges messages"
    REPAIRER_MESSAGE ||--o| OUTBOX_MESSAGE : "enqueues dispatch"

    POLICY {
        string id PK
        string policyNumber UK
        string market "UK|US|DE|FR|SG|AU"
        string lineOfBusiness "Motor|Property"
        string currency "GBP|USD|EUR|SGD|AUD"
        long coverageLimitMinor
        long deductibleMinor
        string status "Active|Expired|Cancelled"
        date effectiveFrom
        date effectiveTo
    }

    CLAIMANT {
        string id PK
        string fullName
        string email
        string phone
        string preferredLanguage
    }

    REPAIRER {
        string id PK
        string name
        string market
        string specialty "Motor|Property|Both"
        string contactEmail
        string slaTier "Preferred|Standard"
    }

    CLAIM {
        string id PK
        string claimNumber UK
        string policyId FK
        string claimantId FK
        string repairerId FK "nullable"
        string lineOfBusiness "Motor|Property"
        string market
        string currency
        string status
        string priority "Low|Medium|High|Critical"
        string assignedAdjuster
        string incidentSummary
        date incidentDate
        date slaDueDate
        long grossReserveMinor
        long paidToDateMinor
        long subrogationRecoveryMinor
        long deductibleMinor
        int rowVersion "optimistic concurrency"
    }

    CLAIM_EVENT {
        string id PK
        string claimId FK
        string eventType
        string actor
        string summary
        string metadataJson
        datetime createdAtUtc
    }

    DOCUMENT {
        string id PK
        string claimId FK
        string fileName
        string contentType
        long sizeBytes
        string category
        string sha256Checksum
        string scanStatus "PendingScan|Scanning|Verified|Quarantined"
        string storageKey
        string uploadedBy
        datetime uploadedAtUtc
    }

    REPAIRER_MESSAGE {
        string id PK
        string claimId FK
        string repairerId FK
        string direction "Outbound|Inbound"
        string sender
        string body
        string deliveryStatus "Queued|Sending|Sent|Failed"
        int attemptCount
        string lastError
        datetime createdAtUtc
        datetime sentAtUtc
    }

    OUTBOX_MESSAGE {
        string id PK
        string messageType
        string aggregateId
        string payloadJson
        string status "Pending|Processing|Completed|DeadLetter"
        int attemptCount
        int maxAttempts
        datetime nextAttemptAtUtc
        string lastError
    }
```

## 4. Claim Lifecycle State Machine

Transitions are strictly validated inside `ClaimsWorkbench.Domain.ClaimStateMachine`. Invalid transitions return `422 Unprocessable Entity` with the list of allowed next states.

```mermaid
stateDiagram-v2
    [*] --> New
    New --> UnderReview
    New --> Rejected : reason required
    UnderReview --> AwaitingDocuments
    UnderReview --> AwaitingRepairerQuote
    UnderReview --> Approved
    UnderReview --> Escalated : reason required
    UnderReview --> Rejected : reason required
    AwaitingDocuments --> UnderReview
    AwaitingDocuments --> Escalated : reason required
    AwaitingDocuments --> Rejected : reason required
    AwaitingRepairerQuote --> UnderReview
    AwaitingRepairerQuote --> Approved
    AwaitingRepairerQuote --> Escalated : reason required
    Escalated --> UnderReview : reason required
    Escalated --> Approved : reason required
    Escalated --> Rejected : reason required
    Approved --> SettlementPending
    Approved --> Closed : reason required
    SettlementPending --> Settled
    SettlementPending --> Escalated : reason required
    Settled --> Closed
    Closed --> UnderReview : reopen requires reason
    Rejected --> UnderReview : reopen requires reason
```

## 5. Outstanding Liability Exposure Rules

All monetary values are persisted in integer **minor units** (cents/pence) to avoid floating-point rounding bugs.

- **Deductible Applied** = `min(GrossReserve, Policy.Deductible)`
- **Gross Covered Estimate** = `max(0, GrossReserve - Deductible)`
- **Net Outstanding Liability** = `max(0, GrossReserve - PaidToDate - SubrogationRecovery)`
- **Policy Headroom** = `Policy.CoverageLimit - GrossReserve`
- **Limit Breach Flag** = `GrossReserve > Policy.CoverageLimit` (blocked unless flagged/escalated)
- **High-Exposure Flag** = `NetOutstandingUsd >= $50,000` OR `GrossReserve >= 80% of Policy.CoverageLimit`
- **Authority Escalation Warning** = reserve updates exceeding `$75,000 USD` equivalent require escalation flag / senior adjuster rationale.

Static reference FX rates (to USD) are provided via `GET /api/reference` for cross-market portfolio rollups (`USD: 1.00`, `GBP: 1.27`, `EUR: 1.09`, `SGD: 0.74`, `AUD: 0.66`). Each claim always displays both its **local currency** and **USD equivalent**.

## 6. Async Outbox & Document Scan Flow

```mermaid
sequenceDiagram
    participant UI as Workbench UI
    participant API as Claims API
    participant DB as SQLite
    participant Worker as Outbox & Scan Worker
    participant Ext as Partner Repairer

    UI->>API: POST /api/claims/{id}/messages (If-Match optional)
    API->>DB: BEGIN TX -> Insert RepairerMessage(Queued) + OutboxMessage(Pending) + ClaimEvent -> COMMIT
    API-->>UI: 202 Accepted (deliveryStatus: Queued)
    loop Every 2s
        Worker->>DB: Fetch Pending OutboxMessage
        Worker->>Ext: Dispatch message (simulated latency/faults)
        alt Success
            Worker->>DB: Mark Outbox Completed + Message Sent + ClaimEvent
        else Transient failure (attempts < 3)
            Worker->>DB: Backoff nextAttemptAtUtc + increment attemptCount
        else Exhausted
            Worker->>DB: Mark Outbox DeadLetter + Message Failed + ClaimEvent
        end
    end
```
