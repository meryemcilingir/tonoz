import { ChangeDetectionStrategy, Component, inject, OnInit, signal } from '@angular/core';
import { Router } from '@angular/router';
import { GuestSession, RoomVerification } from '@hos/guest/data-access';
import { TranslocoPipe } from '@hos/shared/i18n';
import { takeFragmentValue } from './fragment';
import { GuestMessage } from './message-card';

/** No guest access on this device: how to get one. */
@Component({
  selector: 'hos-guest-welcome',
  imports: [TranslocoPipe, GuestMessage],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<hos-guest-message [heading]="'welcome.title' | transloco" [body]="'welcome.body' | transloco" />`,
})
export class WelcomePage {}

/** The stay has ended (check-out) or reception ended the access. */
@Component({
  selector: 'hos-guest-ended',
  imports: [TranslocoPipe, GuestMessage],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<hos-guest-message [heading]="'ended.title' | transloco" [body]="'ended.body' | transloco" />`,
})
export class EndedPage {}

/** G2 path a: `/enter#t=<token>` from the check-in QR → the guest's home. */
@Component({
  selector: 'hos-guest-enter',
  imports: [TranslocoPipe, GuestMessage],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (failed()) {
      <hos-guest-message [heading]="'enter.failedTitle' | transloco" [body]="'enter.failed' | transloco" />
    } @else {
      <p class="m-0 text-hos-base text-hos-text-secondary" role="status">{{ 'enter.opening' | transloco }}</p>
    }
  `,
})
export class EnterPage implements OnInit {
  private readonly session = inject(GuestSession);
  private readonly router = inject(Router);
  protected readonly failed = signal(false);

  async ngOnInit(): Promise<void> {
    const token = takeFragmentValue('t');
    try {
      if (token && (await this.session.enterWithToken(token))) {
        await this.router.navigateByUrl('/', { replaceUrl: true });
        return;
      }
      await this.router.navigateByUrl(token ? '/ended' : '/welcome', { replaceUrl: true });
    } catch {
      this.failed.set(true);
    }
  }
}

/** G2 path b: `/room#c=<code>` from the room's static QR → the booker's last name → the guest's home. */
@Component({
  selector: 'hos-guest-room',
  imports: [TranslocoPipe, GuestMessage],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @switch (step()) {
      @case ('loading') {
        <p class="m-0 text-hos-base text-hos-text-secondary" role="status">{{ 'enter.opening' | transloco }}</p>
      }
      @case ('no-stay') {
        <hos-guest-message [heading]="'room.noStayTitle' | transloco" [body]="'room.noStay' | transloco" />
      }
      @case ('unknown') {
        <hos-guest-message [heading]="'room.unknownTitle' | transloco" [body]="'room.unknown' | transloco" />
      }
      @case ('failed') {
        <hos-guest-message [heading]="'enter.failedTitle' | transloco" [body]="'enter.failed' | transloco" />
      }
      @default {
        <section
          class="flex flex-col gap-4 rounded-hos-lg border border-hos-border bg-hos-surface p-6"
          aria-labelledby="room-title"
        >
          <h1 class="m-0 font-hos-brand text-hos-2xl font-semibold" id="room-title">{{ 'room.title' | transloco }}</h1>
          <p class="m-0 text-hos-base text-hos-text-secondary">{{ 'room.intro' | transloco }}</p>
          <form class="flex flex-col gap-3" (submit)="submit($event)" novalidate>
            <label class="flex flex-col gap-1 text-hos-sm font-medium" for="last-name">{{
              'room.lastName' | transloco
            }}</label>
            <input
              id="last-name"
              class="min-h-hos-touch rounded-hos-md border border-hos-border-control bg-hos-surface px-3 text-hos-base text-hos-text-primary"
              name="lastName"
              maxlength="100"
              [value]="lastName()"
              (input)="typed($event)"
              autocomplete="family-name"
              autocapitalize="words"
              [attr.aria-invalid]="message() ? 'true' : null"
              [attr.aria-describedby]="message() ? 'room-message' : null"
              required
            />
            @if (message(); as key) {
              <p class="critical-status m-0 px-3 py-2 text-hos-sm" id="room-message" role="alert">
                {{ key | transloco: { minutes: minutes() } }}
              </p>
            }
            <button
              type="submit"
              class="min-h-hos-touch rounded-hos-md bg-hos-tenant-accent px-4 text-hos-base font-semibold text-hos-tenant-on-accent disabled:opacity-60"
              [disabled]="busy()"
            >
              {{ 'room.submit' | transloco }}
            </button>
          </form>
        </section>
      }
    }
  `,
})
export class RoomPage implements OnInit {
  private readonly session = inject(GuestSession);
  private readonly router = inject(Router);
  protected readonly lastName = signal('');
  protected readonly step = signal<'loading' | 'verify' | 'no-stay' | 'unknown' | 'failed'>('loading');
  protected readonly message = signal<string | null>(null);
  protected readonly minutes = signal(15);
  protected readonly busy = signal(false);
  /** Kept in memory only: the fragment is gone from the address bar. */
  private code: string | null = null;

  async ngOnInit(): Promise<void> {
    this.code = takeFragmentValue('c');
    if (!this.code) {
      this.step.set('unknown');
      return;
    }
    try {
      const status = await this.session.roomEntry(this.code);
      this.step.set(status === null ? 'unknown' : status === 'no-stay' ? 'no-stay' : 'verify');
    } catch {
      this.step.set('failed');
    }
  }

  protected typed(event: Event): void {
    this.lastName.set((event.target as HTMLInputElement).value);
  }

  protected async submit(event: Event): Promise<void> {
    event.preventDefault();
    const lastName = this.lastName().trim();
    if (!lastName || !this.code) {
      this.message.set('room.required');
      return;
    }

    this.busy.set(true);
    this.message.set(null);
    const result: RoomVerification = await this.session.verifyRoom(this.code, lastName);
    this.busy.set(false);
    switch (result.kind) {
      case 'verified':
        await this.router.navigateByUrl('/', { replaceUrl: true });
        return;
      case 'mismatch':
        this.message.set('room.mismatch');
        return;
      case 'throttled':
        this.minutes.set(Math.max(1, Math.ceil(result.retryAfterSeconds / 60)));
        this.message.set('room.throttled');
        return;
      case 'no-stay':
        this.step.set('no-stay');
        return;
      case 'unknown-room':
        this.step.set('unknown');
        return;
      default:
        this.message.set('room.error');
    }
  }
}
