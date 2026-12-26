import { DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, Injector, resource, signal } from '@angular/core';
import { Api, listRooms, RoomQrCodeResponse, RoomResponse, rotateRoomQrCode } from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import {
  EmptyStateComponent,
  IconComponent,
  LoadErrorComponent,
  MAT_DIALOG_DATA,
  MatButton,
  MatDialog,
  MatDialogActions,
  MatDialogClose,
  MatDialogContent,
  MatDialogTitle,
  MatProgressBar,
} from '@hos/shared/ui';

/** The room whose card is made, and the hotel's name for the card. */
interface RoomCardData {
  readonly room: RoomResponse;
  readonly hotel: string;
}

/**
 * A new room QR card (ADR-0022, task 3.12): the room's static code is rotated — the card in the room stops working —
 * and the new card is shown once, ready to print. The code itself is never shown as text.
 */
@Component({
  selector: 'hos-room-card-dialog',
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
    <h2 mat-dialog-title>{{ 'settings.rooms.cardTitle' | transloco: { number: data.room.number } }}</h2>
    <mat-dialog-content class="flex flex-col items-center gap-3">
      @if (card(); as qr) {
        <div
          class="flex flex-col items-center gap-2 rounded-hos-md border border-hos-border p-4"
          data-testid="room-card"
        >
          <p class="m-0 text-hos-sm font-semibold">{{ data.hotel }}</p>
          <p class="data-text m-0 text-hos-2xl font-semibold">{{ qr.number }}</p>
          <img
            class="block size-56 rounded-hos-md bg-white p-2"
            [src]="image()"
            [alt]="'settings.rooms.qrAlt' | transloco: { number: qr.number }"
          />
          <p class="m-0 max-w-64 text-center text-hos-xs">{{ 'settings.rooms.cardText' | transloco }}</p>
        </div>
        <p class="m-0 self-stretch text-hos-xs text-hos-text-secondary">{{ 'settings.rooms.cardHint' | transloco }}</p>
      } @else if (confirming()) {
        <p class="m-0 self-stretch text-hos-sm">{{ 'settings.rooms.rotateWarning' | transloco }}</p>
      } @else if (error()) {
        <p class="critical-status m-0 flex items-start gap-2 self-stretch px-3 py-2 text-hos-sm" role="alert">
          <hos-icon name="error" size="sm" variant="critical" />{{ 'settings.rooms.failed' | transloco }}
        </p>
      } @else {
        <div
          class="size-56 animate-pulse rounded-hos-md bg-hos-skeleton motion-reduce:animate-none"
          role="status"
          [attr.aria-label]="'common.loading' | transloco"
        ></div>
      }
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      @if (confirming()) {
        <button mat-button type="button" mat-dialog-close>{{ 'common.cancel' | transloco }}</button>
        <button mat-flat-button type="button" (click)="rotate()">
          {{ 'settings.rooms.rotateConfirm' | transloco }}
        </button>
      } @else {
        @if (card()) {
          <button mat-button type="button" (click)="print()">
            <hos-icon matButtonIcon name="print" size="sm" />{{ 'settings.rooms.print' | transloco }}
          </button>
        }
        <button mat-flat-button type="button" mat-dialog-close>{{ 'settings.rooms.close' | transloco }}</button>
      }
    </mat-dialog-actions>
  `,
})
export class RoomCardDialog {
  protected readonly data = inject<RoomCardData>(MAT_DIALOG_DATA);
  private readonly api = inject(Api);
  private readonly document = inject(DOCUMENT);
  private readonly transloco = inject(TranslocoService);
  protected readonly confirming = signal(true);
  protected readonly card = signal<RoomQrCodeResponse | null>(null);
  protected readonly error = signal(false);
  /** The server's SVG as an image: never inserted into the DOM as markup. */
  protected readonly image = computed(() => {
    const svg = this.card()?.qrSvg;
    return svg ? `data:image/svg+xml;charset=utf-8,${encodeURIComponent(svg)}` : '';
  });

  protected async rotate(): Promise<void> {
    this.confirming.set(false);
    try {
      this.card.set(await this.api.invoke(rotateRoomQrCode, { id: this.data.room.id }));
    } catch {
      this.error.set(true);
    }
  }

  /** Prints the card alone, in a window of its own (texts escaped; the QR as an image). */
  protected print(): void {
    const card = this.card();
    const view = this.document.defaultView?.open('', '_blank', 'width=480,height=640');
    if (!card || !view) {
      return;
    }

    const escape = (text: string) => text.replace(/[&<>"']/g, (character) => `&#${character.charCodeAt(0)};`);
    view.document.title = escape(this.transloco.translate('settings.rooms.cardTitle', { number: card.number }));
    view.document.body.innerHTML = `
      <div style="font-family: sans-serif; text-align: center; padding: 24px; border: 1px solid #999; width: 320px; margin: 24px auto;">
        <p style="margin: 0; font-size: 14px; font-weight: 600;">${escape(this.data.hotel)}</p>
        <p style="margin: 8px 0; font-size: 40px; font-weight: 700;">${escape(card.number)}</p>
        <img alt="" style="width: 240px; height: 240px;" src="${this.image()}" />
        <p style="margin: 8px 0 0; font-size: 13px;">${escape(this.transloco.translate('settings.rooms.cardText'))}</p>
      </div>`;
    view.focus();
    view.print();
  }
}

/**
 * Rooms and their QR cards (task 3.12; ADR-0022): the property's rooms with floor and type, and a new printable QR card
 * per room — the card in the room lets a guest open the guest app after confirming the booker's last name. Property
 * setup managers only (`property.setup.manage`).
 */
@Component({
  selector: 'hos-rooms-page',
  imports: [TranslocoPipe, IconComponent, EmptyStateComponent, LoadErrorComponent, MatButton, MatProgressBar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-5xl flex-col gap-6 p-4 md:p-6">
      <header>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'settings.rooms.title' | transloco }}</h1>
        <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'settings.rooms.subtitle' | transloco }}</p>
      </header>

      @if (rooms.error() && !rooms.hasValue()) {
        <hos-load-error [message]="'settings.rooms.loadFailed' | transloco" (retry)="rooms.reload()" />
      } @else if (!rooms.hasValue()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else if (sorted().length === 0) {
        <hos-empty-state icon="meeting_room" [title]="'settings.rooms.empty' | transloco" />
      } @else {
        <ul class="m-0 grid list-none grid-cols-1 gap-2 p-0 sm:grid-cols-2 lg:grid-cols-3" data-testid="rooms">
          @for (room of sorted(); track room.id) {
            <li
              class="flex items-center gap-3 rounded-hos-md border border-hos-border bg-hos-surface px-4 py-3"
              [attr.data-room]="room.number"
            >
              <span class="data-text min-w-12 text-hos-lg font-semibold">{{ room.number }}</span>
              <span class="min-w-0 flex-1 text-hos-sm">
                <span class="block">{{ room.roomTypeCode }}</span>
                <span class="block text-hos-xs text-hos-text-secondary">
                  {{ 'settings.rooms.floor' | transloco: { floor: room.floorNumber } }}
                  @if (!room.isActive) {
                    · {{ 'settings.rooms.inactive' | transloco }}
                  }
                </span>
              </span>
              @if (room.isActive) {
                <button mat-stroked-button type="button" (click)="card(room)">
                  <hos-icon matButtonIcon name="qr_code_2" size="sm" />{{ 'settings.rooms.newCard' | transloco }}
                </button>
              }
            </li>
          }
        </ul>
      }
    </div>
  `,
})
export class RoomsPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly dialog = inject(MatDialog);
  private readonly injector = inject(Injector);

  protected readonly rooms = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(listRooms),
  });
  protected readonly sorted = computed(() =>
    [...(this.rooms.value() ?? [])].sort((a, b) => a.number.localeCompare(b.number, undefined, { numeric: true })),
  );

  protected card(room: RoomResponse): void {
    this.dialog.open(RoomCardDialog, {
      data: { room, hotel: this.auth.currentProperty()?.name ?? '' } satisfies RoomCardData,
      width: '26rem',
      maxWidth: 'calc(100vw - 2rem)',
      autoFocus: 'first-tabbable',
      injector: this.injector,
    });
  }
}
