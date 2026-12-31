namespace ClaimsWorkbench.Domain;

public sealed record Policy(
    string Id,
    string PolicyNumber,
    string Market,
    LineOfBusiness LineOfBusiness,
    string Currency,
    long CoverageLimitMinor,
    long DeductibleMinor,
    PolicyStatus Status,
    DateOnly EffectiveFrom,
    DateOnly EffectiveTo,
    string InsuredName,
    string CoverageTier
);

public sealed record Claimant(
    string Id,
    string FullName,
    string Email,
    string Phone,
    string PreferredLanguage,
    string City
);

public sealed record Repairer(
    string Id,
    string Name,
    string Market,
    string Specialty,
    string ContactEmail,
    string SlaTier,
    string Phone
);

public sealed record Claim(
    string Id,
    string ClaimNumber,
    string PolicyId,
    string ClaimantId,
    string? RepairerId,
    LineOfBusiness LineOfBusiness,
    string Market,
    string Currency,
    ClaimStatus Status,
    ClaimPriority Priority,
    string AssignedAdjuster,
    string IncidentSummary,
    string IncidentLocation,
    DateOnly IncidentDate,
    DateOnly ReportedDate,
    DateOnly SlaDueDate,
    long GrossReserveMinor,
    long PaidToDateMinor,
    long SubrogationRecoveryMinor,
    long DeductibleMinor,
    int RowVersion,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc
);

public sealed record ClaimEvent(
    string Id,
    string ClaimId,
    string EventType,
    string Actor,
    string Summary,
    string? MetadataJson,
    DateTime CreatedAtUtc
);

public sealed record ClaimDocument(
    string Id,
    string ClaimId,
    string FileName,
    string ContentType,
    long SizeBytes,
    DocumentCategory Category,
    string Sha256Checksum,
    DocumentScanStatus ScanStatus,
    string StorageKey,
    string UploadedBy,
    DateTime UploadedAtUtc,
    DateTime? ScannedAtUtc,
    string? ScanNote
);

public sealed record RepairerMessage(
    string Id,
    string ClaimId,
    string RepairerId,
    MessageDirection Direction,
    string Sender,
    string Body,
    MessageDeliveryStatus DeliveryStatus,
    int AttemptCount,
    string? LastError,
    DateTime CreatedAtUtc,
    DateTime? SentAtUtc
);

public sealed record OutboxMessage(
    string Id,
    string MessageType,
    string AggregateId,
    string PayloadJson,
    OutboxStatus Status,
    int AttemptCount,
    int MaxAttempts,
    DateTime NextAttemptAtUtc,
    string? LastError,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc
);
