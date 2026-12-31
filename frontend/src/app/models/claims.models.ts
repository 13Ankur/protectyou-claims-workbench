export type LineOfBusiness = 'Motor' | 'Property';
export type ClaimPriority = 'Low' | 'Medium' | 'High' | 'Critical';
export type ClaimStatus =
  | 'New'
  | 'UnderReview'
  | 'AwaitingDocuments'
  | 'AwaitingRepairerQuote'
  | 'Escalated'
  | 'Approved'
  | 'SettlementPending'
  | 'Settled'
  | 'Closed'
  | 'Rejected';

export type DocumentScanStatus = 'PendingScan' | 'Scanning' | 'Verified' | 'Quarantined';
export type DocumentCategory =
  | 'Photos'
  | 'RepairEstimate'
  | 'PoliceReport'
  | 'Invoice'
  | 'PolicySchedule'
  | 'Correspondence'
  | 'Other';
export type MessageDirection = 'Outbound' | 'Inbound';
export type MessageDeliveryStatus = 'Queued' | 'Sending' | 'Sent' | 'Failed';
export type OutboxStatus = 'Pending' | 'Processing' | 'Completed' | 'DeadLetter';
export type SlaState = 'Breached' | 'AtRisk' | 'OnTrack' | 'Met';

export interface MarketInfo {
  code: string;
  name: string;
  currency: string;
  fxToUsd: number;
  timeZone: string;
}

export interface PolicyDto {
  id: string;
  policyNumber: string;
  market: string;
  lineOfBusiness: LineOfBusiness;
  currency: string;
  coverageLimitMinor: number;
  deductibleMinor: number;
  status: 'Active' | 'Expired' | 'Cancelled';
  effectiveFrom: string;
  effectiveTo: string;
  insuredName: string;
  coverageTier: string;
}

export interface ClaimantDto {
  id: string;
  fullName: string;
  email: string;
  phone: string;
  preferredLanguage: string;
  city: string;
}

export interface RepairerDto {
  id: string;
  name: string;
  market: string;
  specialty: string;
  contactEmail: string;
  slaTier: string;
  phone: string;
}

export interface ReferenceDataResponse {
  markets: MarketInfo[];
  claimStatuses: ClaimStatus[];
  linesOfBusiness: LineOfBusiness[];
  priorities: ClaimPriority[];
  documentCategories: DocumentCategory[];
  adjusters: string[];
  repairers: RepairerDto[];
  policies: PolicyDto[];
  claimants: ClaimantDto[];
}

export interface ExposureBreakdown {
  currency: string;
  coverageLimitMinor: number;
  deductibleMinor: number;
  grossReserveMinor: number;
  paidToDateMinor: number;
  subrogationRecoveryMinor: number;
  grossCoveredEstimateMinor: number;
  netOutstandingExposureMinor: number;
  netOutstandingExposureUsdMinor: number;
  policyHeadroomMinor: number;
  limitUtilizationPercent: number;
  isHighExposure: boolean;
  exceedsPolicyLimit: boolean;
  requiresManagerAuthority: boolean;
}

export interface ClaimListItemDto {
  id: string;
  claimNumber: string;
  policyNumber: string;
  claimantName: string;
  repairerName: string | null;
  market: string;
  lineOfBusiness: LineOfBusiness;
  currency: string;
  status: ClaimStatus;
  priority: ClaimPriority;
  assignedAdjuster: string;
  incidentSummary: string;
  incidentDate: string;
  slaDueDate: string;
  slaState: SlaState;
  daysUntilSla: number;
  grossReserveMinor: number;
  netOutstandingExposureMinor: number;
  netOutstandingExposureUsdMinor: number;
  limitUtilizationPercent: number;
  isHighExposure: boolean;
  exceedsPolicyLimit: boolean;
  documentCount: number;
  pendingScanCount: number;
  failedMessageCount: number;
  rowVersion: number;
  updatedAtUtc: string;
}

export interface MarketExposureSummaryDto {
  market: string;
  currency: string;
  openClaimCount: number;
  netExposureUsdMinor: number;
}

export interface CaseloadSummaryDto {
  totalClaims: number;
  openClaims: number;
  slaBreachedCount: number;
  slaAtRiskCount: number;
  highExposureCount: number;
  escalatedCount: number;
  pendingScanDocumentCount: number;
  failedMessageCount: number;
  totalNetExposureUsdMinor: number;
  byMarket: MarketExposureSummaryDto[];
}

export interface ClaimListResponse {
  items: ClaimListItemDto[];
  totalCount: number;
  page: number;
  pageSize: number;
  summary: CaseloadSummaryDto;
}

export interface ClaimEventDto {
  id: string;
  eventType: string;
  actor: string;
  summary: string;
  metadataJson: string | null;
  createdAtUtc: string;
}

export interface DocumentDto {
  id: string;
  claimId: string;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  category: DocumentCategory;
  sha256Checksum: string;
  scanStatus: DocumentScanStatus;
  uploadedBy: string;
  uploadedAtUtc: string;
  scannedAtUtc: string | null;
  scanNote: string | null;
  downloadUrl: string;
}

export interface RepairerMessageDto {
  id: string;
  claimId: string;
  repairerId: string;
  repairerName: string;
  direction: MessageDirection;
  sender: string;
  body: string;
  deliveryStatus: MessageDeliveryStatus;
  attemptCount: number;
  lastError: string | null;
  createdAtUtc: string;
  sentAtUtc: string | null;
}

export interface OutboxItemDto {
  id: string;
  messageType: string;
  aggregateId: string;
  claimId: string | null;
  claimNumber: string | null;
  repairerName: string | null;
  messagePreview: string | null;
  status: OutboxStatus;
  attemptCount: number;
  maxAttempts: number;
  nextAttemptAtUtc: string;
  lastError: string | null;
  createdAtUtc: string;
  updatedAtUtc: string;
}

export interface ClaimDetailDto {
  id: string;
  claimNumber: string;
  lineOfBusiness: LineOfBusiness;
  market: string;
  currency: string;
  status: ClaimStatus;
  priority: ClaimPriority;
  assignedAdjuster: string;
  incidentSummary: string;
  incidentLocation: string;
  incidentDate: string;
  reportedDate: string;
  slaDueDate: string;
  slaState: SlaState;
  daysUntilSla: number;
  rowVersion: number;
  createdAtUtc: string;
  updatedAtUtc: string;
  policy: PolicyDto;
  claimant: ClaimantDto;
  repairer: RepairerDto | null;
  exposure: ExposureBreakdown;
  allowedNextStatuses: ClaimStatus[];
  documents: DocumentDto[];
  messages: RepairerMessageDto[];
  events: ClaimEventDto[];
}

export interface ClaimFilters {
  market: string;
  lineOfBusiness: string;
  status: string;
  priority: string;
  adjuster: string;
  slaState: string;
  highExposureOnly: boolean;
  search: string;
  sortBy: 'sla' | 'exposure' | 'priority' | 'updated' | 'number' | 'status';
  sortDir: 'asc' | 'desc';
}

export interface CreateClaimRequest {
  policyId: string;
  claimantId: string;
  repairerId: string | null;
  priority: ClaimPriority;
  assignedAdjuster: string;
  incidentSummary: string;
  incidentLocation: string;
  incidentDate: string;
  grossReserveMinor: number;
  actor: string;
}

export interface UpdateStatusRequest {
  newStatus: ClaimStatus;
  reason?: string;
  expectedVersion?: number;
  actor?: string;
}

export interface UpdateReserveRequest {
  grossReserveMinor: number;
  paidToDateMinor: number;
  subrogationRecoveryMinor: number;
  allowLimitOverride: boolean;
  note?: string;
  expectedVersion?: number;
  actor?: string;
}

export interface UpdateAssignmentRequest {
  assignedAdjuster?: string;
  repairerId?: string | null;
  priority?: ClaimPriority;
  clearRepairer?: boolean;
  expectedVersion?: number;
  actor?: string;
}

export interface ApiError {
  status: number;
  title: string;
  detail: string;
  errorCode: string;
  correlationId?: string;
  expectedVersion?: number;
  actualVersion?: number;
  latestClaim?: ClaimDetailDto;
}

export interface ToastMessage {
  id: number;
  kind: 'success' | 'error' | 'warning' | 'info';
  title: string;
  detail?: string;
  correlationId?: string;
}
