import { Injectable, signal } from '@angular/core';

@Injectable({ providedIn: 'root' })
export class ResilienceConfigService {
  readonly simulatedDelayMs = signal(0);
  readonly simulatedFailureCode = signal<number | null>(null);
  readonly lastCorrelationId = signal<string>('');

  readonly isActive = () => this.simulatedDelayMs() > 0 || this.simulatedFailureCode() !== null;

  reset(): void {
    this.simulatedDelayMs.set(0);
    this.simulatedFailureCode.set(null);
  }
}
