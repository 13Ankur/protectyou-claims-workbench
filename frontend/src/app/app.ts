import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ClaimDetailComponent } from './components/claim-detail.component';
import { NewClaimModalComponent } from './components/new-claim-modal.component';
import { OutboxDrawerComponent } from './components/outbox-drawer.component';
import { ClaimsStoreService } from './services/claims-store.service';
import { formatMoney, formatSlaCountdown, humanizeStatus } from './utils/format';

@Component({
  selector: 'app-root',
  standalone: true,
  imports: [FormsModule, ClaimDetailComponent, NewClaimModalComponent, OutboxDrawerComponent],
  templateUrl: './app.html',
  styleUrl: './app.scss',
})
export class App implements OnInit {
  readonly store = inject(ClaimsStoreService);

  readonly showNewClaimModal = signal(false);
  readonly showOutboxDrawer = signal(false);

  readonly formatMoney = formatMoney;
  readonly formatSlaCountdown = formatSlaCountdown;
  readonly humanizeStatus = humanizeStatus;

  readonly markets = computed(() => this.store.reference()?.markets ?? []);
  readonly myQueueOnly = computed(
    () => this.store.filters().adjuster === this.store.activeAdjuster()
  );

  readonly hasActiveFilters = computed(() => {
    const f = this.store.filters();
    return !!(
      f.market ||
      f.lineOfBusiness ||
      f.status ||
      f.priority ||
      f.adjuster ||
      f.slaState ||
      f.highExposureOnly ||
      f.search.trim()
    );
  });

  readonly maxMarketExposure = computed(() => {
    const markets = this.store.summary()?.byMarket ?? [];
    return Math.max(1, ...markets.map((m) => m.netExposureUsdMinor));
  });

  ngOnInit(): void {
    void this.store.initialize();
  }

  onSearchInput(value: string): void {
    this.store.updateFilters({ search: value });
  }

  toggleMarket(code: string): void {
    const current = this.store.filters().market;
    this.store.updateFilters({ market: current === code ? '' : code });
  }

  toggleMyQueue(): void {
    this.store.updateFilters({
      adjuster: this.myQueueOnly() ? '' : this.store.activeAdjuster(),
    });
  }

  onAdjusterChange(adj: string): void {
    const wasMyQueue = this.myQueueOnly();
    this.store.activeAdjuster.set(adj);
    if (wasMyQueue) {
      this.store.updateFilters({ adjuster: adj });
    }
  }

  filterSlaAttention(): void {
    const current = this.store.filters().slaState;
    this.store.updateFilters({ slaState: current === 'Breached' ? '' : 'Breached' });
  }

  filterHighExposure(): void {
    this.store.updateFilters({ highExposureOnly: !this.store.filters().highExposureOnly });
  }

  sortBy(column: 'sla' | 'exposure' | 'priority' | 'updated' | 'number' | 'status'): void {
    const f = this.store.filters();
    const sortDir = f.sortBy === column && f.sortDir === 'asc' ? 'desc' : 'asc';
    this.store.updateFilters({ sortBy: column, sortDir });
  }

  openOutbox(): void {
    void this.store.loadOutbox();
    this.showOutboxDrawer.set(true);
  }

  retryCaseload(): void {
    void this.store.initialize();
  }
}
