import { computed, DestroyRef, inject, Injectable, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import {
  ApiError,
  CaseloadSummaryDto,
  ClaimDetailDto,
  ClaimFilters,
  ClaimListItemDto,
  CreateClaimRequest,
  DocumentCategory,
  OutboxItemDto,
  ReferenceDataResponse,
  ToastMessage,
  UpdateAssignmentRequest,
  UpdateReserveRequest,
  UpdateStatusRequest,
} from '../models/claims.models';
import { ClaimsApiService } from './claims-api.service';

export const DEFAULT_FILTERS: ClaimFilters = {
  market: '',
  lineOfBusiness: '',
  status: '',
  priority: '',
  adjuster: '',
  slaState: '',
  highExposureOnly: false,
  search: '',
  sortBy: 'sla',
  sortDir: 'asc',
};

@Injectable({ providedIn: 'root' })
export class ClaimsStoreService {
  private readonly api = inject(ClaimsApiService);
  private readonly destroyRef = inject(DestroyRef);

  readonly reference = signal<ReferenceDataResponse | null>(null);
  readonly claims = signal<ClaimListItemDto[]>([]);
  readonly totalCount = signal(0);
  readonly summary = signal<CaseloadSummaryDto | null>(null);
  readonly selectedClaim = signal<ClaimDetailDto | null>(null);
  readonly outboxItems = signal<OutboxItemDto[]>([]);

  readonly filters = signal<ClaimFilters>({ ...DEFAULT_FILTERS });
  readonly activeAdjuster = signal<string>('Priya Nair');

  readonly loadingList = signal(false);
  readonly loadingDetail = signal(false);
  readonly saving = signal(false);
  readonly listError = signal<ApiError | null>(null);
  readonly detailError = signal<ApiError | null>(null);
  readonly conflictError = signal<ApiError | null>(null);
  readonly toasts = signal<ToastMessage[]>([]);

  readonly hasPendingAsyncWork = computed(() => {
    const detail = this.selectedClaim();
    const list = this.claims();
    const detailPending = detail
      ? detail.documents.some((d) => d.scanStatus === 'PendingScan' || d.scanStatus === 'Scanning') ||
        detail.messages.some((m) => m.deliveryStatus === 'Queued' || m.deliveryStatus === 'Sending')
      : false;
    const listPending = list.some((c) => c.pendingScanCount > 0);
    const outboxPending = this.outboxItems().some(
      (o) => o.status === 'Pending' || o.status === 'Processing'
    );
    return detailPending || listPending || outboxPending;
  });

  readonly outboxAlertCount = computed(() => {
    const deadLetters = this.outboxItems().filter((o) => o.status === 'DeadLetter').length;
    const pending = this.outboxItems().filter((o) => o.status === 'Pending' || o.status === 'Processing').length;
    return deadLetters > 0 ? deadLetters : pending;
  });

  private pollTimer: ReturnType<typeof setInterval> | null = null;
  private nextToastId = 1;

  constructor() {
    // Poll silently only when async jobs (document scans or outbox messages) are in flight
    this.pollTimer = setInterval(() => {
      if (this.hasPendingAsyncWork()) {
        void this.silentRefreshAsyncState();
      }
    }, 2200);

    this.destroyRef.onDestroy(() => {
      if (this.pollTimer !== null) {
        clearInterval(this.pollTimer);
      }
    });
  }

  async initialize(): Promise<void> {
    try {
      const ref = await firstValueFrom(this.api.getReferenceData());
      this.reference.set(ref);
      if (ref.adjusters.length > 0 && !ref.adjusters.includes(this.activeAdjuster())) {
        this.activeAdjuster.set(ref.adjusters[0]);
      }
    } catch (err) {
      this.listError.set(err as ApiError);
      return;
    }

    await Promise.all([this.loadClaims(true), this.loadOutbox()]);
  }

  async loadClaims(autoSelectFirst = false): Promise<void> {
    this.loadingList.set(true);
    this.listError.set(null);
    try {
      const res = await firstValueFrom(this.api.listClaims(this.filters()));
      this.claims.set(res.items);
      this.totalCount.set(res.totalCount);
      this.summary.set(res.summary);

      const currentId = this.selectedClaim()?.id;
      if (autoSelectFirst && !currentId && res.items.length > 0) {
        await this.selectClaim(res.items[0].id);
      } else if (currentId && !res.items.some((i) => i.id === currentId) && autoSelectFirst) {
        await this.selectClaim(res.items[0]?.id ?? '');
      }
    } catch (err) {
      const apiErr = err as ApiError;
      this.listError.set(apiErr);
      this.pushToast('error', apiErr.title, apiErr.detail, apiErr.correlationId);
    } finally {
      this.loadingList.set(false);
    }
  }

  async selectClaim(claimId: string): Promise<void> {
    if (!claimId) {
      this.selectedClaim.set(null);
      return;
    }
    this.loadingDetail.set(true);
    this.detailError.set(null);
    this.conflictError.set(null);
    try {
      const detail = await firstValueFrom(this.api.getClaim(claimId));
      this.selectedClaim.set(detail);
    } catch (err) {
      const apiErr = err as ApiError;
      this.detailError.set(apiErr);
      this.pushToast('error', apiErr.title, apiErr.detail, apiErr.correlationId);
    } finally {
      this.loadingDetail.set(false);
    }
  }

  async loadOutbox(): Promise<void> {
    try {
      const items = await firstValueFrom(this.api.listOutbox());
      this.outboxItems.set(items);
    } catch {
      // Non-blocking background metadata read
    }
  }

  updateFilters(patch: Partial<ClaimFilters>): void {
    this.filters.update((current) => ({ ...current, ...patch }));
    void this.loadClaims(false);
  }

  resetFilters(): void {
    this.filters.set({ ...DEFAULT_FILTERS });
    void this.loadClaims(false);
  }

  async createClaim(req: CreateClaimRequest): Promise<ClaimDetailDto | null> {
    this.saving.set(true);
    try {
      const created = await firstValueFrom(this.api.createClaim(req));
      this.selectedClaim.set(created);
      this.pushToast('success', 'Claim registered', `${created.claimNumber} created in ${created.market}.`);
      await this.loadClaims(false);
      return created;
    } catch (err) {
      this.handleMutationError(err as ApiError);
      return null;
    } finally {
      this.saving.set(false);
    }
  }

  async updateStatus(req: UpdateStatusRequest, versionOverride?: number): Promise<boolean> {
    const claim = this.selectedClaim();
    if (!claim) return false;
    this.saving.set(true);
    this.conflictError.set(null);
    try {
      const version = versionOverride ?? claim.rowVersion;
      const updated = await firstValueFrom(
        this.api.updateStatus(claim.id, { ...req, expectedVersion: version }, version)
      );
      this.selectedClaim.set(updated);
      this.pushToast('success', 'Status updated', `${updated.claimNumber} moved to ${updated.status}.`);
      await this.loadClaims(false);
      return true;
    } catch (err) {
      this.handleMutationError(err as ApiError);
      return false;
    } finally {
      this.saving.set(false);
    }
  }

  async updateReserves(req: UpdateReserveRequest): Promise<boolean> {
    const claim = this.selectedClaim();
    if (!claim) return false;
    this.saving.set(true);
    this.conflictError.set(null);
    try {
      const updated = await firstValueFrom(
        this.api.updateReserves(claim.id, { ...req, expectedVersion: claim.rowVersion }, claim.rowVersion)
      );
      this.selectedClaim.set(updated);
      this.pushToast('success', 'Reserves updated', `Version updated to v${updated.rowVersion}.`);
      await this.loadClaims(false);
      return true;
    } catch (err) {
      this.handleMutationError(err as ApiError);
      return false;
    } finally {
      this.saving.set(false);
    }
  }

  async updateAssignment(req: UpdateAssignmentRequest): Promise<boolean> {
    const claim = this.selectedClaim();
    if (!claim) return false;
    this.saving.set(true);
    this.conflictError.set(null);
    try {
      const updated = await firstValueFrom(
        this.api.updateAssignment(claim.id, { ...req, expectedVersion: claim.rowVersion }, claim.rowVersion)
      );
      this.selectedClaim.set(updated);
      this.pushToast('success', 'Assignment saved', `${updated.claimNumber} updated (v${updated.rowVersion}).`);
      await this.loadClaims(false);
      return true;
    } catch (err) {
      this.handleMutationError(err as ApiError);
      return false;
    } finally {
      this.saving.set(false);
    }
  }

  async uploadDocument(file: File, category: DocumentCategory): Promise<boolean> {
    const claim = this.selectedClaim();
    if (!claim) return false;
    this.saving.set(true);
    try {
      const doc = await firstValueFrom(
        this.api.uploadDocument(claim.id, file, category, this.activeAdjuster())
      );
      this.pushToast(
        'info',
        'Document attached',
        `'${doc.fileName}' saved with SHA-256 checksum and queued for async scan.`
      );
      await Promise.all([this.selectClaim(claim.id), this.loadClaims(false)]);
      return true;
    } catch (err) {
      this.handleMutationError(err as ApiError);
      return false;
    } finally {
      this.saving.set(false);
    }
  }

  async sendMessage(body: string, simulateFailure: boolean): Promise<boolean> {
    const claim = this.selectedClaim();
    if (!claim) return false;
    this.saving.set(true);
    try {
      await firstValueFrom(
        this.api.sendRepairerMessage(claim.id, body, this.activeAdjuster(), simulateFailure)
      );
      this.pushToast(
        simulateFailure ? 'warning' : 'success',
        'Message queued (202 Accepted)',
        simulateFailure
          ? 'Written to outbox with simulated 503 failure to demo retries & dead-lettering.'
          : 'Dispatched via transactional outbox worker.'
      );
      await Promise.all([this.selectClaim(claim.id), this.loadOutbox(), this.loadClaims(false)]);
      return true;
    } catch (err) {
      this.handleMutationError(err as ApiError);
      return false;
    } finally {
      this.saving.set(false);
    }
  }

  async retryMessage(messageId: string, claimIdOverride?: string): Promise<void> {
    const claimId = claimIdOverride ?? this.selectedClaim()?.id;
    if (!claimId) return;
    this.saving.set(true);
    try {
      await firstValueFrom(
        this.api.retryRepairerMessage(claimId, messageId, this.activeAdjuster())
      );
      this.pushToast('info', 'Retry queued', 'Message has been re-queued for delivery.');
      const tasks: Promise<unknown>[] = [this.loadOutbox(), this.loadClaims(false)];
      if (this.selectedClaim()?.id === claimId) {
        tasks.push(this.selectClaim(claimId));
      }
      await Promise.all(tasks);
    } catch (err) {
      this.handleMutationError(err as ApiError);
    } finally {
      this.saving.set(false);
    }
  }

  async simulateInboundReply(body: string): Promise<boolean> {
    const claim = this.selectedClaim();
    if (!claim) return false;
    this.saving.set(true);
    try {
      await firstValueFrom(this.api.simulateInboundReply(claim.id, body));
      this.pushToast('success', 'Repairer reply logged', 'Inbound message added to claim timeline.');
      await Promise.all([this.selectClaim(claim.id), this.loadClaims(false)]);
      return true;
    } catch (err) {
      this.handleMutationError(err as ApiError);
      return false;
    } finally {
      this.saving.set(false);
    }
  }

  resolveConflictWithLatest(): void {
    const conflict = this.conflictError();
    if (conflict?.latestClaim) {
      this.selectedClaim.set(conflict.latestClaim);
      this.pushToast('info', 'Loaded latest version', `Claim refreshed to v${conflict.latestClaim.rowVersion}.`);
    } else if (this.selectedClaim()) {
      void this.selectClaim(this.selectedClaim()!.id);
    }
    this.conflictError.set(null);
  }

  dismissConflict(): void {
    this.conflictError.set(null);
  }

  dismissToast(id: number): void {
    this.toasts.update((list) => list.filter((t) => t.id !== id));
  }

  private handleMutationError(err: ApiError): void {
    if (err.status === 409) {
      this.conflictError.set(err);
      this.pushToast(
        'warning',
        'Concurrency conflict (409)',
        'Another user modified this claim. Review the latest snapshot before retrying.',
        err.correlationId
      );
      return;
    }
    this.pushToast('error', err.title, err.detail, err.correlationId);
  }

  private pushToast(
    kind: ToastMessage['kind'],
    title: string,
    detail?: string,
    correlationId?: string
  ): void {
    const id = this.nextToastId++;
    this.toasts.update((list) => [...list.slice(-3), { id, kind, title, detail, correlationId }]);
    setTimeout(() => this.dismissToast(id), kind === 'error' ? 7000 : 4500);
  }

  private async silentRefreshAsyncState(): Promise<void> {
    const claimId = this.selectedClaim()?.id;
    try {
      const [res, outbox] = await Promise.all([
        firstValueFrom(this.api.listClaims(this.filters())),
        firstValueFrom(this.api.listOutbox()),
      ]);
      this.claims.set(res.items);
      this.totalCount.set(res.totalCount);
      this.summary.set(res.summary);
      this.outboxItems.set(outbox);

      if (claimId) {
        const latest = await firstValueFrom(this.api.getClaim(claimId));
        this.selectedClaim.set(latest);
      }
    } catch {
      // Silent background poll — don't spam toasts
    }
  }
}
