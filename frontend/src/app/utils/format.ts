import { ClaimStatus, DocumentCategory, SlaState } from '../models/claims.models';

const STATUS_LABELS: Record<ClaimStatus, string> = {
  New: 'New',
  UnderReview: 'Under Review',
  AwaitingDocuments: 'Awaiting Docs',
  AwaitingRepairerQuote: 'Awaiting Quote',
  Escalated: 'Escalated',
  Approved: 'Approved',
  SettlementPending: 'Settlement Pending',
  Settled: 'Settled',
  Closed: 'Closed',
  Rejected: 'Rejected',
};

const CATEGORY_LABELS: Record<DocumentCategory, string> = {
  Photos: 'Damage Photos',
  RepairEstimate: 'Repair Estimate',
  PoliceReport: 'Police Report',
  Invoice: 'Invoice',
  PolicySchedule: 'Policy Schedule',
  Correspondence: 'Correspondence',
  Other: 'Other',
};

const MARKET_FLAGS: Record<string, string> = {
  UK: 'GB',
  US: 'US',
  DE: 'DE',
  FR: 'FR',
  SG: 'SG',
  AU: 'AU',
};

export function humanizeStatus(status: ClaimStatus | string): string {
  return STATUS_LABELS[status as ClaimStatus] ?? status.replace(/([a-z])([A-Z])/g, '$1 $2');
}

export function humanizeCategory(cat: DocumentCategory | string): string {
  return CATEGORY_LABELS[cat as DocumentCategory] ?? cat;
}

export function formatMoney(minor: number, currency = 'USD', compact = false): string {
  const value = (minor ?? 0) / 100;
  try {
    return new Intl.NumberFormat('en-US', {
      style: 'currency',
      currency,
      notation: compact ? 'compact' : 'standard',
      minimumFractionDigits: compact ? 0 : 0,
      maximumFractionDigits: compact ? 1 : 0,
    }).format(value);
  } catch {
    return `${currency} ${value.toFixed(0)}`;
  }
}

export function formatMoneyExact(minor: number, currency = 'USD'): string {
  const value = (minor ?? 0) / 100;
  try {
    return new Intl.NumberFormat('en-US', {
      style: 'currency',
      currency,
      minimumFractionDigits: 2,
      maximumFractionDigits: 2,
    }).format(value);
  } catch {
    return `${currency} ${value.toFixed(2)}`;
  }
}

export function minorToMajorInput(minor: number): number {
  return Math.round(minor) / 100;
}

export function majorInputToMinor(major: number | string | null | undefined): number {
  const parsed = Number(major ?? 0);
  if (!Number.isFinite(parsed)) return 0;
  return Math.round(parsed * 100);
}

export function formatDate(iso: string | null | undefined): string {
  if (!iso) return '—';
  const d = new Date(iso.length === 10 ? `${iso}T00:00:00Z` : iso);
  if (Number.isNaN(d.getTime())) return iso;
  return new Intl.DateTimeFormat('en-GB', {
    day: '2-digit',
    month: 'short',
    year: 'numeric',
    timeZone: iso.length === 10 ? 'UTC' : undefined,
  }).format(d);
}

export function formatDateTime(iso: string | null | undefined): string {
  if (!iso) return '—';
  const d = new Date(iso);
  if (Number.isNaN(d.getTime())) return iso;
  return new Intl.DateTimeFormat('en-GB', {
    day: '2-digit',
    month: 'short',
    hour: '2-digit',
    minute: '2-digit',
    second: '2-digit',
  }).format(d);
}

export function formatBytes(bytes: number): string {
  if (bytes < 1024) return `${bytes} B`;
  if (bytes < 1024 * 1024) return `${(bytes / 1024).toFixed(1)} KB`;
  return `${(bytes / (1024 * 1024)).toFixed(2)} MB`;
}

export function formatSlaCountdown(slaState: SlaState, daysUntilSla: number): string {
  if (slaState === 'Met') return 'Met';
  if (daysUntilSla < 0) return `${Math.abs(daysUntilSla)}d overdue`;
  if (daysUntilSla === 0) return 'Due today';
  return `${daysUntilSla}d left`;
}

export function marketCodeBadge(code: string): string {
  return MARKET_FLAGS[code] ?? code;
}

export function statusRequiresReason(from: ClaimStatus, to: ClaimStatus): boolean {
  if (to === 'Rejected' || to === 'Escalated') return true;
  if ((from === 'Closed' || from === 'Rejected') && to === 'UnderReview') return true;
  if (from === 'Approved' && to === 'Closed') return true;
  if (from === 'Escalated') return true;
  return false;
}

export interface AuditDetailChip {
  label: string;
  value: string;
}

const EVENT_TYPE_LABELS: Record<string, string> = {
  ClaimCreated: 'Claim Registered',
  StatusChanged: 'Status Updated',
  Escalated: 'Claim Escalated',
  ReserveUpdated: 'Reserves Adjusted',
  AssignmentUpdated: 'Assignment Updated',
  DocumentUploaded: 'Document Attached',
  DocumentVerified: 'Document Verified',
  DocumentQuarantined: 'Document Quarantined',
  MessageQueued: 'Message Queued',
  MessageDelivered: 'Message Delivered',
  MessageDeliveryFailed: 'Delivery Failed',
  MessageRetryQueued: 'Retry Queued',
  RepairerReplied: 'Repairer Replied',
};

const OUTBOX_TYPE_LABELS: Record<string, string> = {
  RepairerMessageDispatch: 'Repairer Message',
};

const OUTBOX_STATUS_LABELS: Record<string, string> = {
  Pending: 'Queued',
  Processing: 'Sending',
  Completed: 'Delivered',
  DeadLetter: 'Delivery Failed',
};

export function humanizeEventType(eventType: string): string {
  return EVENT_TYPE_LABELS[eventType] ?? eventType.replace(/([a-z])([A-Z])/g, '$1 $2');
}

export function humanizeOutboxType(messageType: string): string {
  return OUTBOX_TYPE_LABELS[messageType] ?? messageType.replace(/([a-z])([A-Z])/g, '$1 $2');
}

export function humanizeOutboxStatus(status: string): string {
  return OUTBOX_STATUS_LABELS[status] ?? status;
}

const METADATA_LABELS: Record<string, string> = {
  market: 'Market',
  currency: 'Currency',
  policyNumber: 'Policy',
  priority: 'Priority',
  reason: 'Reason',
  adjuster: 'Adjuster',
  repairerId: 'Repairer',
  category: 'Category',
  scanStatus: 'Scan Status',
  error: 'Error',
  exceedsPolicyLimit: 'Over Limit',
  requiresManagerAuthority: 'Manager Authority',
};

export function formatEventMetadata(
  metadataJson: string | null | undefined,
  fallbackCurrency = 'USD'
): AuditDetailChip[] {
  if (!metadataJson) return [];
  let parsed: Record<string, unknown>;
  try {
    parsed = JSON.parse(metadataJson);
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) return [];
  } catch {
    return [];
  }

  const currency = typeof parsed['currency'] === 'string' ? parsed['currency'] : fallbackCurrency;
  const chips: AuditDetailChip[] = [];

  if (typeof parsed['fromStatus'] === 'string' && typeof parsed['toStatus'] === 'string') {
    chips.push({
      label: 'Transition',
      value: `${humanizeStatus(parsed['fromStatus'])} → ${humanizeStatus(parsed['toStatus'])}`,
    });
  }

  for (const [key, raw] of Object.entries(parsed)) {
    if (
      raw === null ||
      raw === undefined ||
      raw === '' ||
      key === 'fromStatus' ||
      key === 'toStatus' ||
      key === 'simulateFailure' ||
      key === 'sha256' ||
      key === 'documentId' ||
      key === 'messageId' ||
      key === 'outboxId'
    ) {
      continue;
    }

    if (key === 'initialReserveMinor' || key === 'grossReserveMinor') {
      chips.push({ label: 'Initial Reserve', value: formatMoney(Number(raw), currency) });
      continue;
    }
    if (key === 'previousGrossMinor') {
      chips.push({ label: 'Prev Gross', value: formatMoney(Number(raw), currency) });
      continue;
    }
    if (key === 'newGrossMinor') {
      chips.push({ label: 'New Gross', value: formatMoney(Number(raw), currency) });
      continue;
    }
    if (key === 'previousPaidMinor' || key === 'newPaidMinor' || key === 'previousRecoveryMinor' || key === 'newRecoveryMinor') {
      continue;
    }
    if (key === 'netOutstandingUsdMinor') {
      chips.push({ label: 'Net Exposure (USD)', value: formatMoney(Number(raw), 'USD') });
      continue;
    }
    if (key === 'sizeBytes') {
      chips.push({ label: 'File Size', value: formatBytes(Number(raw)) });
      continue;
    }
    if (typeof raw === 'boolean') {
      if (raw) {
        chips.push({ label: METADATA_LABELS[key] ?? key, value: 'Yes' });
      }
      continue;
    }

    chips.push({ label: METADATA_LABELS[key] ?? key, value: String(raw) });
  }

  return chips;
}
