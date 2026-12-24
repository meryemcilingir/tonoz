import { formatHotelTime, formatStayDate } from './guest-format';

describe('guest formats', () => {
  it('a stay date is the calendar date in the guest language, never shifted by the device time zone', () => {
    expect(formatStayDate('2026-12-24', 'en')).toContain('24');
    expect(formatStayDate('2026-12-24', 'de')).toContain('Dezember');
    expect(formatStayDate('2026-12-24', 'tr')).toContain('Aralık');
  });

  it('a hotel time follows the language clock convention', () => {
    expect(formatHotelTime('11:00:00', 'de')).toBe('11:00');
    expect(formatHotelTime('15:30:00', 'en')).toMatch(/3:30/);
  });
});
