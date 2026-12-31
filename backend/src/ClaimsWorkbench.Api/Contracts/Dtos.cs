using ClaimsWorkbench.Domain;

namespace ClaimsWorkbench.Api.Contracts;

public sealed record ReferenceDataResponse(
    IReadOnlyList<MarketInfo> Markets,
    IReadOnlyList<string> ClaimStatuses,
    IReadOnlyList<string> LinesOfBusiness,
    IReadOnlyList<string> Priorities,
    IReadOnlyList<string> DocumentCategories,
    IReadOnlyList<string> Adjusters,
    IReadOnlyList<RepairerDto> Repairers,
    IReadOnlyList<PolicyDto> Policies,
    IReadOnlyList<ClaimantDto> Claimants
);

public sealed record PolicyDto(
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

public sealed record ClaimantDto(
    string Id,
    string FullName,
    string Email,
    string Phone,
    string PreferredLanguage,
    string City
);

public sealed record RepairerDto(
    string Id,
    string Name,
    string Market,
    string Specialty,
    string ContactEmail,
    string SlaTier,
    string Phone
);

public sealed record ClaimListItemDto(
    string Id,
    string ClaimNumber,
    string PolicyNumber,
    string ClaimantName,
    string? RepairerName,
    string Market,
    LineOfBusiness LineOfBusiness,
    string Currency,
    ClaimStatus Status,
    ClaimPriority Priority,
    string AssignedAdjuster,
    string IncidentSummary,
    DateOnly IncidentDate,
    DateOnly SlaDueDate,
    string SlaState,
    int DaysUntilSla,
    long GrossReserveMinor,
    long NetOutstandingExposureMinor,
    long NetOutstandingExposureUsdMinor,
    decimal LimitUtilizationPercent,
    bool IsHighExposure,
    bool ExceedsPolicyLimit,
    int DocumentCount,
    int PendingScanCount,
    int FailedMessageCount,
    int RowVersion,
    DateTime UpdatedAtUtc
);

public sealed record ClaimListResponse(
    IReadOnlyList<ClaimListItemDto> Items,
    int TotalCount,
    int Page,
    int PageSize,
    CaseloadSummaryDto Summary
);

public sealed record MarketExposureSummaryDto(
    string Market,
    string Currency,
    int OpenClaimCount,
    long NetExposureUsdMinor
);

public sealed record CaseloadSummaryDto(
    int TotalClaims,
    int OpenClaims,
    int SlaBreachedCount,
    int SlaAtRiskCount,
    int HighExposureCount,
    int EscalatedCount,
    int PendingScanDocumentCount,
    int FailedMessageCount,
    long TotalNetExposureUsdMinor,
    IReadOnlyList<MarketExposureSummaryDto> ByMarket
);

public sealed record ClaimEventDto(
    string Id,
    string EventType,
    string Actor,
    string Summary,
    string? MetadataJson,
    DateTime CreatedAtUtc
);

public sealed record DocumentDto(
    string Id,
    string ClaimId,
    string FileName,
    string ContentType,
    long SizeBytes,
    DocumentCategory Category,
    string Sha256Checksum,
    DocumentScanStatus ScanStatus,
    string UploadedBy,
    DateTime UploadedAtUtc,
    DateTime? ScannedAtUtc,
    string? ScanNote,
    string DownloadUrl
);

public sealed record RepairerMessageDto(
    string Id,
    string ClaimId,
    string RepairerId,
    string RepairerName,
    MessageDirection Direction,
    string Sender,
    string Body,
    MessageDeliveryStatus DeliveryStatus,
    int AttemptCount,
    string? LastError,
    DateTime CreatedAtUtc,
    DateTime? SentAtUtc
);

public sealed record OutboxItemDto(
    string Id,
    string MessageType,
    string AggregateId,
    string? ClaimId,
    string? ClaimNumber,
    string? RepairerName,
    string? MessagePreview,
    OutboxStatus Status,
    int AttemptCount,
    int MaxAttempts,
    DateTime NextAttemptAtUtc,
    string? LastError,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc
);

public sealed record ClaimDetailDto(
    string Id,
    string ClaimNumber,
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
    string SlaState,
    int DaysUntilSla,
    int RowVersion,
    DateTime CreatedAtUtc,
    DateTime UpdatedAtUtc,
    PolicyDto Policy,
    ClaimantDto Claimant,
    RepairerDto? Repairer,
    ExposureBreakdown Exposure,
    IReadOnlyList<ClaimStatus> AllowedNextStatuses,
    IReadOnlyList<DocumentDto> Documents,
    IReadOnlyList<RepairerMessageDto> Messages,
    IReadOnlyList<ClaimEventDto> Events
);

public sealed record CreateClaimRequest(
    string PolicyId,
    string ClaimantId,
    string? RepairerId,
    ClaimPriority Priority,
    string AssignedAdjuster,
    string IncidentSummary,
    string IncidentLocation,
    DateOnly IncidentDate,
    long GrossReserveMinor,
    string? Actor = null
);

public sealed record UpdateStatusRequest(
    ClaimStatus NewStatus,
    string? Reason,
    int? ExpectedVersion = null,
    string? Actor = null
);

public sealed record UpdateReserveRequest(
    long GrossReserveMinor,
    long PaidToDateMinor,
    long SubrogationRecoveryMinor,
    bool AllowLimitOverride = false,
    string? Note = null,
    int? ExpectedVersion = null,
    string? Actor = null
);

public sealed record UpdateAssignmentRequest(
    string? AssignedAdjuster,
    string? RepairerId,
    ClaimPriority? Priority,
    bool ClearRepairer = false,
    int? ExpectedVersion = null,
    string? Actor = null
);

public sealed record CreateRepairerMessageRequest(
    string Body,
    string? Sender = null,
    bool SimulateFailure = false
);

public sealed record SimulateInboundMessageRequest(
    string Body,
    string? Sender = null
);

public sealed record ClaimQueryParams(
    string? Market = null,
    LineOfBusiness? LineOfBusiness = null,
    ClaimStatus? Status = null,
    ClaimPriority? Priority = null,
    string? Adjuster = null,
    string? SlaState = null,
    bool HighExposureOnly = false,
    string? Search = null,
    string? SortBy = "sla",
    string? SortDir = "asc",
    int Page = 1,
    int PageSize = 50
);
