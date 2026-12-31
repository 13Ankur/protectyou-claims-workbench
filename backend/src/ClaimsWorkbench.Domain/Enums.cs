namespace ClaimsWorkbench.Domain;

public enum ClaimStatus
{
    New,
    UnderReview,
    AwaitingDocuments,
    AwaitingRepairerQuote,
    Escalated,
    Approved,
    SettlementPending,
    Settled,
    Closed,
    Rejected
}

public enum LineOfBusiness
{
    Motor,
    Property
}

public enum ClaimPriority
{
    Low,
    Medium,
    High,
    Critical
}

public enum DocumentScanStatus
{
    PendingScan,
    Scanning,
    Verified,
    Quarantined
}

public enum DocumentCategory
{
    Photos,
    RepairEstimate,
    PoliceReport,
    Invoice,
    PolicySchedule,
    Correspondence,
    Other
}

public enum MessageDirection
{
    Outbound,
    Inbound
}

public enum MessageDeliveryStatus
{
    Queued,
    Sending,
    Sent,
    Failed
}

public enum OutboxStatus
{
    Pending,
    Processing,
    Completed,
    DeadLetter
}

public enum PolicyStatus
{
    Active,
    Expired,
    Cancelled
}
