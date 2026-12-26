import { HttpClient } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, computed, inject, OnInit, signal } from '@angular/core';
import { TranslocoPipe } from '@hos/shared/i18n';
import { IconComponent, MatButton } from '@hos/shared/ui';
import { firstValueFrom } from 'rxjs';
import { DemoStore } from '../demo.store';

/** `POST /api/demo/sandboxes/{id}/guest-access` (task 3.12). */
interface DemoGuestAccess {
  readonly url: string;
  readonly qrSvg: string;
  readonly expiresAt: string;
  readonly roomNumber: string;
}

/**
 * The demo's guest (task 3.12): the check-in QR of a guest staying in the visitor's hotel — scan it with a phone or open
 * the guest app in a new tab. The guest app lives on its own address and forbids being framed (its CSP), so it is never
 * shown inside the demo shell; requests, orders and Do not disturb made there appear in the staff panels live.
 */
@Component({
  selector: 'hos-demo-guest',
  imports: [TranslocoPipe, IconComponent, MatButton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'flex min-h-0 flex-1 justify-center overflow-auto p-4' },
  template: `
    <section
      class="flex w-full max-w-md flex-col items-center gap-3 self-start rounded-hos-md border border-hos-border bg-hos-surface p-4"
      aria-labelledby="demo-guest-title"
      data-testid="demo-guest"
    >
      <h2 id="demo-guest-title" class="m-0 text-hos-lg font-semibold">{{ 'demo.guest.title' | transloco }}</h2>
      <p class="m-0 text-center text-hos-sm text-hos-text-secondary">{{ 'demo.guest.text' | transloco }}</p>
      @if (access(); as guest) {
        <p class="m-0 text-hos-sm">{{ 'demo.guest.room' | transloco: { number: guest.roomNumber } }}</p>
        <img
          class="block size-56 rounded-hos-md bg-white p-2"
          [src]="image()"
          [alt]="'demo.guest.qrAlt' | transloco: { number: guest.roomNumber }"
        />
        <a mat-flat-button [href]="guest.url" target="_blank" rel="noopener noreferrer" data-testid="demo-guest-open">
          <hos-icon matButtonIcon name="open_in_new" size="sm" />{{ 'demo.guest.open' | transloco }}
        </a>
        <p class="m-0 text-center text-hos-xs text-hos-text-muted">{{ 'demo.guest.validity' | transloco }}</p>
        <button mat-button type="button" [disabled]="busy()" (click)="issue()">
          {{ 'demo.guest.newCode' | transloco }}
        </button>
      } @else if (failed()) {
        <p class="critical-status m-0 flex items-start gap-2 self-stretch px-3 py-2 text-hos-sm" role="alert">
          <hos-icon name="error" size="sm" variant="critical" />{{ 'demo.guest.failed' | transloco }}
        </p>
        <button mat-button type="button" [disabled]="busy()" (click)="issue()">
          {{ 'demo.guest.retry' | transloco }}
        </button>
      } @else {
        <div
          class="size-56 animate-pulse rounded-hos-md bg-hos-skeleton motion-reduce:animate-none"
          role="status"
          [attr.aria-label]="'common.loading' | transloco"
        ></div>
      }
    </section>
  `,
})
export class DemoGuestComponent implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly demo = inject(DemoStore);
  protected readonly access = signal<DemoGuestAccess | null>(null);
  protected readonly failed = signal(false);
  protected readonly busy = signal(false);
  /** The server's SVG as an image: never inserted into the DOM as markup. */
  protected readonly image = computed(() => {
    const svg = this.access()?.qrSvg;
    return svg ? `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}` : '';
  });

  ngOnInit(): Promise<void> {
    return this.issue();
  }

  /** A new code for the same guest; the previous one stops working (one check-in QR per stay, ADR-0022). */
  protected async issue(): Promise<void> {
    const sandbox = this.demo.sandbox();
    if (!sandbox) {
      return;
    }

    this.busy.set(true);
    this.failed.set(false);
    try {
      this.access.set(
        await firstValueFrom(
          this.http.post<DemoGuestAccess>(
            `/api/demo/sandboxes/${sandbox.id}/guest-access`,
            {},
            { headers: { 'X-Demo-Token': sandbox.token } },
          ),
        ),
      );
    } catch {
      this.access.set(null);
      this.failed.set(true);
    } finally {
      this.busy.set(false);
    }
  }
}
