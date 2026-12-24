import { ChangeDetectionStrategy, Component, computed, inject, OnInit, signal } from '@angular/core';
import { Api, GuestAccessQrResponse, issueGuestAccess } from '@hos/shared/api-client';
import { TranslocoPipe } from '@hos/shared/i18n';
import {
  IconComponent,
  MAT_DIALOG_DATA,
  MatButton,
  MatDialogActions,
  MatDialogClose,
  MatDialogContent,
  MatDialogTitle,
} from '@hos/shared/ui';
import { problemCode } from '@hos/shared/util';
import { actionErrorKey } from '../shared/action-error';

export interface GuestAccessDialogData {
  readonly stayId: string;
  readonly guest: string;
  readonly roomNumber: string | null | undefined;
}

/**
 * The check-in QR (G2 path a, task 3.1): a new guest link for the stay, shown once as a QR code for the guest to scan
 * with their phone. Every opening is a new link; check-out ends them all. The link itself is not shown as text.
 */
@Component({
  selector: 'hos-guest-access-dialog',
  imports: [
    TranslocoPipe,
    IconComponent,
    MatButton,
    MatDialogTitle,
    MatDialogContent,
    MatDialogActions,
    MatDialogClose,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h2 mat-dialog-title>{{ 'frontDesk.guestAccess.title' | transloco }}</h2>
    <mat-dialog-content class="flex flex-col items-center gap-3">
      <p class="m-0 self-stretch text-hos-sm text-hos-text-secondary">
        {{ 'frontDesk.guestAccess.instructions' | transloco: { guest: data.guest, number: data.roomNumber } }}
      </p>
      @if (qr()) {
        <img
          class="block size-64 rounded-hos-md bg-white p-2"
          [src]="image()"
          [alt]="'frontDesk.guestAccess.qrAlt' | transloco: { guest: data.guest }"
          data-testid="guest-qr"
        />
        <p class="m-0 text-hos-xs text-hos-text-muted">{{ 'frontDesk.guestAccess.validity' | transloco }}</p>
      } @else if (error()) {
        <p class="critical-status m-0 flex items-start gap-2 self-stretch px-3 py-2 text-hos-sm" role="alert">
          <hos-icon name="error" size="sm" variant="critical" />{{ error()! | transloco }}
        </p>
      } @else {
        <div
          class="size-64 animate-pulse rounded-hos-md bg-hos-skeleton motion-reduce:animate-none"
          role="status"
          [attr.aria-label]="'common.loading' | transloco"
        ></div>
      }
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-flat-button type="button" mat-dialog-close>{{ 'frontDesk.guestAccess.close' | transloco }}</button>
    </mat-dialog-actions>
  `,
})
export class GuestAccessDialog implements OnInit {
  protected readonly data = inject<GuestAccessDialogData>(MAT_DIALOG_DATA);
  private readonly api = inject(Api);
  protected readonly qr = signal<GuestAccessQrResponse | null>(null);
  protected readonly error = signal<string | null>(null);
  /** The server's SVG as an image: never inserted into the DOM as markup. */
  protected readonly image = computed(() => {
    const svg = this.qr()?.qrSvg;
    return svg ? `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}` : '';
  });

  async ngOnInit(): Promise<void> {
    try {
      this.qr.set(await this.api.invoke(issueGuestAccess, { id: this.data.stayId }));
    } catch (error) {
      this.error.set(
        problemCode(error) === 'guest.too_many_tokens' ? 'frontDesk.guestAccess.tooMany' : actionErrorKey(error),
      );
    }
  }
}
