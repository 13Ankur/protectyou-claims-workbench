import { Component, computed, effect, inject, signal } from '@angular/core';
import { FormBuilder, FormsModule, ReactiveFormsModule, Validators } from '@angular/forms';
import {
  ClaimPriority,
  ClaimStatus,
  DocumentCategory,
} from '../models/claims.models';
import { ClaimsStoreService } from '../services/claims-store.service';
import {
  formatBytes,
  formatDate,
  formatDateTime,
  formatEventMetadata,
  formatMoney,
  formatMoneyExact,
  formatSlaCountdown,
  humanizeCategory,
  humanizeEventType,
  humanizeStatus,
  majorInputToMinor,
  minorToMajorInput,
  statusRequiresReason,
} from '../utils/format';

type DetailTab = 'overview' | 'exposure' | 'documents' | 'messages' | 'audit';

@Component({
  selector: 'app-claim-detail',
  standalone: true,
  imports: [ReactiveFormsModule, FormsModule],
  templateUrl: './claim-detail.component.html',
  styleUrl: './claim-detail.component.scss',
})
export class ClaimDetailComponent {
  readonly store = inject(ClaimsStoreService);
  private readonly fb = inject(FormBuilder);

  readonly activeTab = signal<DetailTab>('overview');
  readonly ref = this.store.reference;
  readonly pendingFile = signal<File | null>(null);

  uploadCategory: DocumentCategory = 'RepairEstimate';
  messageBody = '';

  readonly Math = Math;
  readonly formatMoney = formatMoney;
  readonly formatMoneyExact = formatMoneyExact;
  readonly formatDate = formatDate;
  readonly formatDateTime = formatDateTime;
  readonly formatBytes = formatBytes;
  readonly formatEventMetadata = formatEventMetadata;
  readonly formatSlaCountdown = formatSlaCountdown;
  readonly humanizeStatus = humanizeStatus;
  readonly humanizeCategory = humanizeCategory;
  readonly humanizeEventType = humanizeEventType;

  readonly statusForm = this.fb.nonNullable.group({
    newStatus: ['UnderReview' as ClaimStatus, Validators.required],
    reason: [''],
  });

  readonly assignForm = this.fb.nonNullable.group({
    assignedAdjuster: [''],
    priority: ['Medium' as ClaimPriority],
    repairerId: [''],
  });

  readonly reserveForm = this.fb.nonNullable.group({
    grossMajor: [0, [Validators.required, Validators.min(0)]],
    paidMajor: [0, [Validators.required, Validators.min(0)]],
    recoveryMajor: [0, [Validators.required, Validators.min(0)]],
    allowLimitOverride: [false],
    note: [''],
  });

  readonly hasFailedMessage = computed(
    () => this.store.selectedClaim()?.messages.some((m) => m.deliveryStatus === 'Failed') ?? false
  );

  constructor() {
    effect(() => {
      const claim = this.store.selectedClaim();
      if (!claim) return;

      const firstAllowed = claim.allowedNextStatuses[0] ?? claim.status;
      this.statusForm.patchValue(
        { newStatus: firstAllowed, reason: '' },
        { emitEvent: false }
      );
      this.assignForm.patchValue(
        {
          assignedAdjuster: claim.assignedAdjuster,
          priority: claim.priority,
          repairerId: claim.repairer?.id ?? '',
        },
        { emitEvent: false }
      );
      this.reserveForm.patchValue(
        {
          grossMajor: minorToMajorInput(claim.exposure.grossReserveMinor),
          paidMajor: minorToMajorInput(claim.exposure.paidToDateMinor),
          recoveryMajor: minorToMajorInput(claim.exposure.subrogationRecoveryMinor),
          allowLimitOverride: claim.exposure.exceedsPolicyLimit,
          note: '',
        },
        { emitEvent: false }
      );
    });
  }

  selectedTransitionNeedsReason(): boolean {
    const claim = this.store.selectedClaim();
    if (!claim) return false;
    return statusRequiresReason(claim.status, this.statusForm.controls.newStatus.value);
  }

  previewNetMinor(): number {
    const gross = majorInputToMinor(this.reserveForm.controls.grossMajor.value);
    const paid = majorInputToMinor(this.reserveForm.controls.paidMajor.value);
    const rec = majorInputToMinor(this.reserveForm.controls.recoveryMajor.value);
    return Math.max(0, gross - paid - rec);
  }

  previewExceedsLimit(): boolean {
    const claim = this.store.selectedClaim();
    if (!claim) return false;
    return majorInputToMinor(this.reserveForm.controls.grossMajor.value) > claim.policy.coverageLimitMinor;
  }

  retryLoad(): void {
    const id = this.store.selectedClaim()?.id;
    if (id) void this.store.selectClaim(id);
  }

  async submitStatus(): Promise<void> {
    const claim = this.store.selectedClaim();
    if (!claim) return;
    const val = this.statusForm.getRawValue();
    const ok = await this.store.updateStatus({
      newStatus: val.newStatus,
      reason: val.reason || undefined,
      actor: this.store.activeAdjuster(),
    });
    if (ok) {
      this.statusForm.controls.reason.setValue('');
    }
  }

  async submitAssignment(): Promise<void> {
    const val = this.assignForm.getRawValue();
    await this.store.updateAssignment({
      assignedAdjuster: val.assignedAdjuster,
      priority: val.priority,
      repairerId: val.repairerId || null,
      clearRepairer: !val.repairerId,
      actor: this.store.activeAdjuster(),
    });
  }

  async submitReserves(): Promise<void> {
    if (this.reserveForm.invalid) return;
    const val = this.reserveForm.getRawValue();
    await this.store.updateReserves({
      grossReserveMinor: majorInputToMinor(val.grossMajor),
      paidToDateMinor: majorInputToMinor(val.paidMajor),
      subrogationRecoveryMinor: majorInputToMinor(val.recoveryMajor),
      allowLimitOverride: val.allowLimitOverride,
      note: val.note || undefined,
      actor: this.store.activeAdjuster(),
    });
  }

  onFileSelected(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.pendingFile.set(input.files?.[0] ?? null);
  }

  async submitUpload(fileInput: HTMLInputElement): Promise<void> {
    const file = this.pendingFile();
    if (!file) return;
    const ok = await this.store.uploadDocument(file, this.uploadCategory);
    if (ok) {
      this.pendingFile.set(null);
      fileInput.value = '';
    }
  }

  async sendOutbound(): Promise<void> {
    if (!this.messageBody.trim()) return;
    const ok = await this.store.sendMessage(this.messageBody.trim(), false);
    if (ok) {
      this.messageBody = '';
    }
  }

  async simulateReply(): Promise<void> {
    if (!this.messageBody.trim()) return;
    const ok = await this.store.simulateInboundReply(this.messageBody.trim());
    if (ok) {
      this.messageBody = '';
    }
  }
}
