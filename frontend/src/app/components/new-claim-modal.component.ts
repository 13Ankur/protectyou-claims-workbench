import { Component, computed, EventEmitter, inject, Output } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ClaimPriority } from '../models/claims.models';
import { ClaimsStoreService } from '../services/claims-store.service';
import { formatMoney, majorInputToMinor } from '../utils/format';

@Component({
  selector: 'app-new-claim-modal',
  standalone: true,
  imports: [ReactiveFormsModule],
  templateUrl: './new-claim-modal.component.html',
  styleUrl: './new-claim-modal.component.scss',
})
export class NewClaimModalComponent {
  readonly store = inject(ClaimsStoreService);
  private readonly fb = inject(FormBuilder);
  @Output() readonly close = new EventEmitter<void>();

  readonly ref = this.store.reference;
  readonly formatMoney = formatMoney;

  readonly form = this.fb.nonNullable.group({
    policyId: ['', Validators.required],
    claimantId: ['', Validators.required],
    repairerId: [''],
    priority: ['High' as ClaimPriority, Validators.required],
    assignedAdjuster: [this.store.activeAdjuster(), Validators.required],
    incidentDate: [new Date().toISOString().slice(0, 10), Validators.required],
    incidentLocation: [''],
    grossReserveMajor: [15000, [Validators.required, Validators.min(0)]],
    incidentSummary: ['', [Validators.required, Validators.minLength(10)]],
  });

  readonly selectedPolicy = computed(() => {
    const id = this.form.controls.policyId.value;
    return this.ref()?.policies.find((p) => p.id === id) ?? null;
  });

  readonly filteredRepairers = computed(() => {
    const all = this.ref()?.repairers ?? [];
    const pol = this.selectedPolicy();
    if (!pol) return all;
    const matched = all.filter((r) => r.market === pol.market);
    return matched.length ? matched : all;
  });

  exceedsLimit(): boolean {
    const pol = this.selectedPolicy();
    if (!pol) return false;
    return majorInputToMinor(this.form.controls.grossReserveMajor.value) > pol.coverageLimitMinor;
  }

  async submit(): Promise<void> {
    if (this.form.invalid || this.exceedsLimit()) return;
    const val = this.form.getRawValue();
    const created = await this.store.createClaim({
      policyId: val.policyId,
      claimantId: val.claimantId,
      repairerId: val.repairerId || null,
      priority: val.priority,
      assignedAdjuster: val.assignedAdjuster,
      incidentDate: val.incidentDate,
      incidentLocation: val.incidentLocation,
      incidentSummary: val.incidentSummary,
      grossReserveMinor: majorInputToMinor(val.grossReserveMajor),
      actor: this.store.activeAdjuster(),
    });
    if (created) {
      this.close.emit();
    }
  }
}
