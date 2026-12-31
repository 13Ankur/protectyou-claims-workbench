import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, tap, throwError, timeout, TimeoutError } from 'rxjs';
import { ApiError } from '../models/claims.models';
import { ResilienceConfigService } from '../services/resilience-config.service';

function makeCorrelationId(): string {
  return `ui-${Math.random().toString(16).slice(2, 10)}`;
}

export const apiInterceptor: HttpInterceptorFn = (req, next) => {
  const resilience = inject(ResilienceConfigService);
  const correlationId = req.headers.get('X-Correlation-Id') ?? makeCorrelationId();

  let headers = req.headers.set('X-Correlation-Id', correlationId);

  if (req.url.startsWith('/api') && !req.url.includes('/api/health')) {
    const delayMs = resilience.simulatedDelayMs();
    if (delayMs > 0) {
      headers = headers.set('X-Simulate-Delay-Ms', String(delayMs));
    }
    const failCode = resilience.simulatedFailureCode();
    if (failCode !== null) {
      headers = headers.set('X-Simulate-Failure', String(failCode));
    }
  }

  return next(req.clone({ headers })).pipe(
    timeout(12000),
    tap(() => {
      resilience.lastCorrelationId.set(correlationId);
    }),
    catchError((err: unknown) => {
      resilience.lastCorrelationId.set(correlationId);

      if (err instanceof TimeoutError) {
        const apiError: ApiError = {
          status: 504,
          title: 'Request timed out',
          detail: 'The server did not respond within 12 seconds. Check connectivity or retry.',
          errorCode: 'CLIENT_TIMEOUT',
          correlationId,
        };
        return throwError(() => apiError);
      }

      if (err instanceof HttpErrorResponse) {
        const body = err.error && typeof err.error === 'object' ? err.error : {};
        const apiError: ApiError = {
          status: err.status || 0,
          title: body.title || (err.status === 0 ? 'API unreachable' : err.statusText || 'Request failed'),
          detail:
            body.detail ||
            (err.status === 0
              ? 'Could not reach the Claims Workbench API at localhost:5080. Ensure the backend is running.'
              : err.message),
          errorCode: body.errorCode || (err.status === 0 ? 'NETWORK_ERROR' : `HTTP_${err.status}`),
          correlationId: body.correlationId || err.headers?.get('X-Correlation-Id') || correlationId,
          expectedVersion: body.expectedVersion,
          actualVersion: body.actualVersion,
          latestClaim: body.latestClaim,
        };
        return throwError(() => apiError);
      }

      const fallback: ApiError = {
        status: 0,
        title: 'Unexpected error',
        detail: err instanceof Error ? err.message : 'An unexpected client error occurred.',
        errorCode: 'UNKNOWN_ERROR',
        correlationId,
      };
      return throwError(() => fallback);
    })
  );
};
