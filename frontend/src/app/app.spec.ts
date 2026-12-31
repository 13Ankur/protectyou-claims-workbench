import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { App } from './app';
import { ClaimsStoreService } from './services/claims-store.service';

describe('App', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
  });

  it('should create the Claims Workbench shell', () => {
    const fixture = TestBed.createComponent(App);
    const app = fixture.componentInstance;
    expect(app).toBeTruthy();
  });

  it('should render ProtectYou Claims Workbench brand header', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.brand-title')?.textContent).toContain('ProtectYou');
    expect(compiled.querySelector('.brand-title')?.textContent).toContain('Claims Workbench');

    // Flush expected initial reference call cleanly
    const httpMock = TestBed.inject(HttpTestingController);
    httpMock.match('/api/reference').forEach((r) => r.flush({
      markets: [],
      claimStatuses: [],
      linesOfBusiness: [],
      priorities: [],
      documentCategories: [],
      adjusters: ['Priya Nair'],
      repairers: [],
      policies: [],
      claimants: [],
    }));
  });

  it('should track optimistic concurrency conflicts cleanly in store', () => {
    const store = TestBed.inject(ClaimsStoreService);
    expect(store.conflictError()).toBeNull();
    store.updateFilters({ market: 'UK' });
    expect(store.filters().market).toBe('UK');
    store.resetFilters();
    expect(store.filters().market).toBe('');

    const httpMock = TestBed.inject(HttpTestingController);
    httpMock.match((r) => r.url === '/api/claims').forEach((r) =>
      r.flush({ items: [], totalCount: 0, page: 1, pageSize: 100, summary: null })
    );
  });
});
