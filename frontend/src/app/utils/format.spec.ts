import {
  formatBytes,
  formatEventMetadata,
  formatMoney,
  formatSlaCountdown,
  humanizeEventType,
  humanizeOutboxStatus,
  humanizeOutboxType,
  humanizeStatus,
  majorInputToMinor,
  minorToMajorInput,
  statusRequiresReason,
} from './format';

describe('format utilities', () => {
  it('formats minor currency units accurately', () => {
    expect(formatMoney(1850000, 'GBP')).toBe('£18,500');
    expect(formatMoney(14200000, 'USD')).toBe('$142,000');
  });

  it('converts major/minor inputs without floating point drift', () => {
    expect(majorInputToMinor(1234.56)).toBe(123456);
    expect(minorToMajorInput(123456)).toBe(1234.56);
  });

  it('humanizes claim statuses', () => {
    expect(humanizeStatus('AwaitingRepairerQuote')).toBe('Awaiting Quote');
    expect(humanizeStatus('SettlementPending')).toBe('Settlement Pending');
  });

  it('formats SLA countdown badges properly', () => {
    expect(formatSlaCountdown('Breached', -2)).toBe('2d overdue');
    expect(formatSlaCountdown('AtRisk', 0)).toBe('Due today');
    expect(formatSlaCountdown('OnTrack', 4)).toBe('4d left');
    expect(formatSlaCountdown('Met', -5)).toBe('Met');
  });

  it('identifies transitions requiring audit reason', () => {
    expect(statusRequiresReason('UnderReview', 'Rejected')).toBeTrue();
    expect(statusRequiresReason('UnderReview', 'Escalated')).toBeTrue();
    expect(statusRequiresReason('Closed', 'UnderReview')).toBeTrue();
    expect(statusRequiresReason('New', 'UnderReview')).toBeFalse();
  });

  it('formats file sizes', () => {
    expect(formatBytes(512)).toBe('512 B');
    expect(formatBytes(2048)).toBe('2.0 KB');
  });

  it('formats audit event metadata into human-readable chips', () => {
    const createChips = formatEventMetadata(
      '{"market":"DE","currency":"EUR","initialReserveMinor":5600000}',
      'EUR'
    );
    expect(createChips).toEqual([
      { label: 'Market', value: 'DE' },
      { label: 'Currency', value: 'EUR' },
      { label: 'Initial Reserve', value: '€56,000' },
    ]);

    const statusChips = formatEventMetadata(
      '{"fromStatus":"UnderReview","toStatus":"Approved","reason":"Coverage verified"}'
    );
    expect(statusChips[0]).toEqual({ label: 'Transition', value: 'Under Review → Approved' });
    expect(statusChips[1]).toEqual({ label: 'Reason', value: 'Coverage verified' });
  });

  it('humanizes event types and message queue labels', () => {
    expect(humanizeEventType('ClaimCreated')).toBe('Claim Registered');
    expect(humanizeEventType('ReserveUpdated')).toBe('Reserves Adjusted');
    expect(humanizeOutboxType('RepairerMessageDispatch')).toBe('Repairer Message');
    expect(humanizeOutboxStatus('DeadLetter')).toBe('Delivery Failed');
    expect(humanizeOutboxStatus('Completed')).toBe('Delivered');
  });
});
