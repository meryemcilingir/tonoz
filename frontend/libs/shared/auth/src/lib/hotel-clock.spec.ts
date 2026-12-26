import { HotelClock } from './hotel-clock';

describe('HotelClock', () => {
  afterEach(() => vi.useRealTimers());

  it('is_the_browser_clock_until_the_api_sends_the_hotels_time', () => {
    vi.useFakeTimers({ now: Date.parse('2026-12-26T10:00:00Z') });
    const clock = new HotelClock();

    clock.observe(null, null);

    expect(clock.now()).toBe(Date.parse('2026-12-26T10:00:00Z'));
  });

  it('runs_at_the_hotels_speed_between_responses_and_stands_still_when_paused', () => {
    vi.useFakeTimers({ now: Date.parse('2026-12-26T10:00:00Z') });
    const clock = new HotelClock();

    clock.observe('2026-12-26T14:00:00Z', '60');
    vi.advanceTimersByTime(1_000);
    expect(clock.now()).toBe(Date.parse('2026-12-26T14:01:00Z'));

    clock.observe('2026-12-26T15:00:00Z', '0');
    vi.advanceTimersByTime(5_000);
    expect(clock.now()).toBe(Date.parse('2026-12-26T15:00:00Z'));
  });
});
