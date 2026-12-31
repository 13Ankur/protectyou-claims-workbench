import { HttpClient, HttpHeaders, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable } from 'rxjs';
import {
  ClaimDetailDto,
  ClaimFilters,
  ClaimListResponse,
  CreateClaimRequest,
  DocumentCategory,
  DocumentDto,
  OutboxItemDto,
  ReferenceDataResponse,
  RepairerMessageDto,
  UpdateAssignmentRequest,
  UpdateReserveRequest,
  UpdateStatusRequest,
} from '../models/claims.models';

@Injectable({ providedIn: 'root' })
export class ClaimsApiService {
  private readonly http = inject(HttpClient);
  private readonly baseUrl = '/api';

  getReferenceData(): Observable<ReferenceDataResponse> {
    return this.http.get<ReferenceDataResponse>(`${this.baseUrl}/reference`);
  }

  listClaims(filters: ClaimFilters): Observable<ClaimListResponse> {
    let params = new HttpParams()
      .set('sortBy', filters.sortBy)
      .set('sortDir', filters.sortDir)
      .set('pageSize', '100');

    if (filters.market) params = params.set('market', filters.market);
    if (filters.lineOfBusiness) params = params.set('lineOfBusiness', filters.lineOfBusiness);
    if (filters.status) params = params.set('status', filters.status);
    if (filters.priority) params = params.set('priority', filters.priority);
    if (filters.adjuster) params = params.set('adjuster', filters.adjuster);
    if (filters.slaState) params = params.set('slaState', filters.slaState);
    if (filters.highExposureOnly) params = params.set('highExposureOnly', 'true');
    if (filters.search.trim()) params = params.set('search', filters.search.trim());

    return this.http.get<ClaimListResponse>(`${this.baseUrl}/claims`, { params });
  }

  getClaim(claimId: string): Observable<ClaimDetailDto> {
    return this.http.get<ClaimDetailDto>(`${this.baseUrl}/claims/${claimId}`);
  }

  createClaim(payload: CreateClaimRequest): Observable<ClaimDetailDto> {
    return this.http.post<ClaimDetailDto>(`${this.baseUrl}/claims`, payload);
  }

  updateStatus(
    claimId: string,
    payload: UpdateStatusRequest,
    ifMatchVersion: number
  ): Observable<ClaimDetailDto> {
    const headers = new HttpHeaders({ 'If-Match': `"v${ifMatchVersion}"` });
    return this.http.patch<ClaimDetailDto>(`${this.baseUrl}/claims/${claimId}/status`, payload, {
      headers,
    });
  }

  updateReserves(
    claimId: string,
    payload: UpdateReserveRequest,
    ifMatchVersion: number
  ): Observable<ClaimDetailDto> {
    const headers = new HttpHeaders({ 'If-Match': `"v${ifMatchVersion}"` });
    return this.http.patch<ClaimDetailDto>(`${this.baseUrl}/claims/${claimId}/reserves`, payload, {
      headers,
    });
  }

  updateAssignment(
    claimId: string,
    payload: UpdateAssignmentRequest,
    ifMatchVersion: number
  ): Observable<ClaimDetailDto> {
    const headers = new HttpHeaders({ 'If-Match': `"v${ifMatchVersion}"` });
    return this.http.patch<ClaimDetailDto>(
      `${this.baseUrl}/claims/${claimId}/assignment`,
      payload,
      { headers }
    );
  }

  uploadDocument(
    claimId: string,
    file: File,
    category: DocumentCategory,
    uploadedBy: string
  ): Observable<DocumentDto> {
    const form = new FormData();
    form.append('file', file, file.name);
    form.append('category', category);
    form.append('uploadedBy', uploadedBy);
    return this.http.post<DocumentDto>(`${this.baseUrl}/claims/${claimId}/documents`, form);
  }

  sendRepairerMessage(
    claimId: string,
    body: string,
    sender: string,
    simulateFailure: boolean
  ): Observable<RepairerMessageDto> {
    return this.http.post<RepairerMessageDto>(`${this.baseUrl}/claims/${claimId}/messages`, {
      body,
      sender,
      simulateFailure,
    });
  }

  retryRepairerMessage(
    claimId: string,
    messageId: string,
    actor: string
  ): Observable<RepairerMessageDto> {
    const params = new HttpParams().set('actor', actor);
    return this.http.post<RepairerMessageDto>(
      `${this.baseUrl}/claims/${claimId}/messages/${messageId}/retry`,
      {},
      { params }
    );
  }

  simulateInboundReply(
    claimId: string,
    body: string,
    sender?: string
  ): Observable<RepairerMessageDto> {
    return this.http.post<RepairerMessageDto>(
      `${this.baseUrl}/claims/${claimId}/messages/inbound`,
      { body, sender }
    );
  }

  listOutbox(): Observable<OutboxItemDto[]> {
    return this.http.get<OutboxItemDto[]>(`${this.baseUrl}/outbox`, {
      params: new HttpParams().set('limit', '50'),
    });
  }
}
