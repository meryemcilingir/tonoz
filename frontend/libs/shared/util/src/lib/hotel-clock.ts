import { HttpInterceptorFn, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { tap } from 'rxjs';

/** The hotel's current time, sent with every API response while the demo's Hotel Day Simulator drives it (ADR-0032). */
export const HOTEL_TIME_HEADER = 'X-Hotel-Time';

/** The speed of that clock: 0 paused, 1, 10 or 60. */
export const HOTEL_CLOCK_SPEED_HEADER = 'X-Hotel-Clock-Speed';

/**
 * "Now" at the hotel (task 3.11). A real hotel runs on real time, so this is simply the browser's clock; a demo hotel
 * under simulation runs on its own virtual clock, and the API says so in two response headers. Countdowns (SLA, kitchen
 * timers, the shell's clock) read {@link now} instead of `Date.now()`, so they follow the hotel's clock at its speed.
 */
@Injectable({ providedIn: 'root' })
export class HotelClock {
  private hotelTime = 0;
  private receivedAt = 0;
  private speed = 1;
  private simulated = false;

  /** Milliseconds since the epoch at the hotel. */
  now(): number {
    const browser = Date.now();
    return this.simulated ? this.hotelTime + (browser - this.receivedAt) * this.speed : browser;
  }

  /** Takes the hotel's clock from a response; responses without the headers change nothing. */
  observe(hotelTime: string | null, speed: string | null): void {
    const instant = hotelTime ? Date.parse(hotelTime) : Number.NaN;
    if (Number.isNaN(instant)) {
      return;
    }

    const parsedSpeed = speed === null ? 1 : Number(speed);
    this.hotelTime = instant;
    this.receivedAt = Date.now();
    this.speed = Number.isFinite(parsedSpeed) && parsedSpeed >= 0 ? parsedSpeed : 1;
    this.simulated = true;
  }
}

/** Feeds {@link HotelClock} from every API response. */
export const hotelTimeInterceptor: HttpInterceptorFn = (request, next) => {
  const clock = inject(HotelClock);
  return next(request).pipe(
    tap((event) => {
      if (event instanceof HttpResponse) {
        clock.observe(event.headers.get(HOTEL_TIME_HEADER), event.headers.get(HOTEL_CLOCK_SPEED_HEADER));
      }
    }),
  );
};
