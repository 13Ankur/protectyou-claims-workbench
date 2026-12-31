import { Component, EventEmitter, inject, Output } from '@angular/core';
import { ClaimsStoreService } from '../services/claims-store.service';
import { formatDateTime, humanizeOutboxStatus, humanizeOutboxType } from '../utils/format';

@Component({
  selector: 'app-outbox-drawer',
  standalone: true,
  templateUrl: './outbox-drawer.component.html',
  styleUrl: './outbox-drawer.component.scss',
})
export class OutboxDrawerComponent {
  readonly store = inject(ClaimsStoreService);
  @Output() readonly close = new EventEmitter<void>();

  readonly formatDateTime = formatDateTime;
  readonly humanizeOutboxType = humanizeOutboxType;
  readonly humanizeOutboxStatus = humanizeOutboxStatus;

  openClaim(claimId: string): void {
    void this.store.selectClaim(claimId);
    this.close.emit();
  }

  retry(claimId: string, messageId: string): void {
    void this.store.retryMessage(messageId, claimId);
  }
}
