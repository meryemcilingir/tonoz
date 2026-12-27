import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, input, resource } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  Api,
  findFolioByStay,
  FolioEntryResponse,
  FolioResponse,
  getReservation,
  getStay,
} from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { TranslocoPipe } from '@hos/shared/i18n';
import { RealtimeConnection } from '@hos/shared/realtime';
import { EmptyStateComponent, IconComponent, LoadErrorComponent, MatButton } from '@hos/shared/ui';
import { isNotFound } from '@hos/shared/util';
import { FrontDeskStore, guestName, nightlyRate } from '@hos/staff/data-access-front-desk';
import { BusinessDayStore, folioSummary } from '@hos/staff/data-access-operations';
import { FrontDeskActions } from '../shared/front-desk-actions';
import { FrontDeskFormat } from '../shared/front-desk-format';
import { FrontDeskPermissions } from '../shared/permissions';

/** Realtime hint of Billing to the property group (`BillingMessageTypes.FolioChanged`, task 3.5). */
const FOLIO_CHANGED = 'billing.folio-changed';

/**
 * Stay and folio (task 1.13): the guest, the room and the dates, tonight's rate, and the append-only folio — charges
 * (room charges come from the night audit), payments and reversals — with the stay's actions: payment, extra charge,
 * reversal, extension, room move and check-out. Every action is permission-checked here and again by the API.
 */
@Component({
  selector: 'hos-stay-page',
  imports: [RouterLink, TranslocoPipe, IconComponent, MatButton, EmptyStateComponent, LoadErrorComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [FrontDeskActions],
  host: { class: 'flex flex-col gap-4' },
  template: `
    @if (stay.error(); as loadError) {
      @if (notFound(loadError)) {
        <hos-empty-state icon="person" [title]="'stay.notFound' | transloco">
          <a mat-flat-button routerLink="/front-desk" class="mt-2">{{ 'nav.frontDesk' | transloco }}</a>
        </hos-empty-state>
      } @else {
        <hos-load-error [message]="'stay.loadFailed' | transloco" (retry)="stay.reload()" />
      }
    } @else if (stay.hasValue()) {
      @let s = stay.value();
      <div class="flex flex-wrap items-start gap-3">
        <div class="flex-1">
          <h1 class="m-0 text-hos-xl font-semibold" data-testid="stay-guest">
            {{ guest() || ('stay.title' | transloco) }}
          </h1>
          <p class="m-0 text-hos-sm text-hos-text-secondary">
            {{ 'frontDesk.roomNumber' | transloco: { number: s.roomNumber } }} ·
            <span class="data-text">{{ format.date(s.arrival) }} – {{ format.date(s.expectedDeparture) }}</span> ·
            <span data-testid="stay-status">{{ 'stay.status.' + s.status | transloco }}</span>
          </p>
        </div>
        @if (inHouse()) {
          <div class="flex flex-wrap gap-2">
            @if (can(permissions.extend)) {
              <button mat-stroked-button type="button" (click)="extend()">
                {{ 'frontDesk.extend.action' | transloco }}
              </button>
            }
            @if (can(permissions.move)) {
              <button mat-stroked-button type="button" (click)="move()">
                <hos-icon matButtonIcon name="swap_horiz" size="sm" />{{ 'frontDesk.move.action' | transloco }}
              </button>
            }
            @if (can(permissions.checkIn)) {
              <button mat-stroked-button type="button" (click)="guestQr()">
                <hos-icon matButtonIcon name="qr_code_2" size="sm" />{{ 'frontDesk.guestAccess.action' | transloco }}
              </button>
              <button mat-button type="button" (click)="revokeGuestAccess()">
                {{ 'frontDesk.guestAccess.revoke' | transloco }}
              </button>
              <button mat-button type="button" (click)="releaseRoomLock()">
                {{ 'frontDesk.guestAccess.unlock' | transloco }}
              </button>
            }
            @if (can(permissions.checkOut)) {
              <button mat-flat-button type="button" (click)="checkOut()">
                <hos-icon matButtonIcon name="logout" size="sm" />{{ 'frontDesk.checkOut.action' | transloco }}
              </button>
            }
          </div>
        }
      </div>

      <div class="grid gap-4 lg:grid-cols-[minmax(0,1fr)_minmax(0,2fr)]">
        <section class="rounded-hos-md border border-hos-border bg-hos-surface p-4" aria-labelledby="stay-heading">
          <h2 id="stay-heading" class="m-0 mb-2 text-hos-md font-semibold">{{ 'stay.title' | transloco }}</h2>
          <dl class="m-0 grid grid-cols-[auto_1fr] gap-x-6 gap-y-2 text-hos-sm">
            <dt class="text-hos-text-muted">{{ 'frontDesk.nights' | transloco }}</dt>
            <dd class="data-text m-0">{{ format.nights(s.arrival, s.expectedDeparture) }}</dd>
            <dt class="text-hos-text-muted">{{ 'frontDesk.roomType' | transloco }}</dt>
            <dd class="data-text m-0">{{ line()?.roomTypeCode ?? '—' }}</dd>
            <dt class="text-hos-text-muted">{{ 'roomPanel.nightlyRate' | transloco }}</dt>
            <dd class="data-text m-0">{{ format.money(rate()) }}</dd>
            <dt class="text-hos-text-muted">{{ 'stay.checkedIn' | transloco }}</dt>
            <dd class="data-text m-0">{{ format.date(s.checkedInAt.slice(0, 10)) }}</dd>
            @if (reservationId(); as reservationId) {
              <dt class="text-hos-text-muted">{{ 'reservation.confirmation' | transloco }}</dt>
              <dd class="m-0">
                <a [routerLink]="['/reservations', reservationId]" class="data-text hover:underline">{{
                  reservation.value()?.confirmationNumber
                }}</a>
              </dd>
            }
          </dl>
        </section>

        <section class="rounded-hos-md border border-hos-border bg-hos-surface p-4" aria-labelledby="folio-heading">
          <div class="mb-2 flex flex-wrap items-center gap-2">
            <h2 id="folio-heading" class="m-0 flex-1 text-hos-md font-semibold">
              {{ 'frontDesk.folio.title' | transloco }}
            </h2>
            @if (folio.hasValue() && folio.value().status === 'Open') {
              @if (can(permissions.postCharge)) {
                <button mat-button type="button" (click)="charge(folio.value())">
                  {{ 'frontDesk.charge.action' | transloco }}
                </button>
              }
              @if (can(permissions.payment)) {
                <button mat-stroked-button type="button" (click)="payment(folio.value())">
                  <hos-icon matButtonIcon name="payments" size="sm" />{{ 'frontDesk.payment.action' | transloco }}
                </button>
              }
            }
          </div>
          @if (!can(permissions.folio)) {
            <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'frontDesk.folio.noAccess' | transloco }}</p>
          } @else if (folio.error()) {
            <hos-load-error [message]="'frontDesk.folio.loadFailed' | transloco" (retry)="folio.reload()" />
          } @else if (folio.hasValue()) {
            @let f = folio.value();
            @if (f.entries.length) {
              <div class="overflow-x-auto">
                <table class="w-full text-hos-sm" data-testid="folio-entries">
                  <thead>
                    <tr class="text-hos-text-muted">
                      <th scope="col" class="py-2 pe-3 text-start font-medium">
                        {{ 'frontDesk.folio.date' | transloco }}
                      </th>
                      <th scope="col" class="py-2 pe-3 text-start font-medium">
                        {{ 'frontDesk.folio.description' | transloco }}
                      </th>
                      <th scope="col" class="py-2 pe-3 text-end font-medium">
                        {{ 'frontDesk.folio.amount' | transloco }}
                      </th>
                      <th scope="col" class="py-2 text-end font-medium">
                        <span class="sr-only">{{ 'frontDesk.actions' | transloco }}</span>
                      </th>
                    </tr>
                  </thead>
                  <tbody>
                    @for (entry of f.entries; track entry.id) {
                      <tr
                        class="border-t border-hos-divider"
                        [class.text-hos-text-muted]="entry.isReversed"
                        [attr.data-entry-type]="entry.type"
                      >
                        <td class="data-text py-2 pe-3">{{ format.date(entry.businessDate) }}</td>
                        <td class="py-2 pe-3">
                          {{ entryLabel(entry) | transloco: { description: entry.description } }}
                          @if (entry.isReversed) {
                            <span class="status-inline ms-1">({{ 'frontDesk.folio.reversed' | transloco }})</span>
                          }
                        </td>
                        <td class="data-text py-2 pe-3 text-end">{{ signed(entry) }}</td>
                        <td class="py-2 text-end">
                          @if (
                            f.status === 'Open' &&
                            !entry.isReversed &&
                            entry.type !== 'Reversal' &&
                            can(permissions.reverse)
                          ) {
                            <button mat-button type="button" (click)="reverse(f, entry)">
                              <hos-icon matButtonIcon name="undo" size="sm" />{{
                                'frontDesk.reverse.action' | transloco
                              }}
                            </button>
                          }
                        </td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            } @else {
              <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'frontDesk.folio.empty' | transloco }}</p>
            }
            @let sum = summary();
            @if (sum) {
              <dl class="m-0 mt-3 ms-auto grid max-w-xs grid-cols-[1fr_auto] gap-x-6 gap-y-1 text-hos-sm">
                <dt class="text-hos-text-muted">{{ 'frontDesk.folio.charges' | transloco }}</dt>
                <dd class="data-text m-0 text-end">{{ format.money(sum.charges) }}</dd>
                <dt class="text-hos-text-muted">{{ 'frontDesk.folio.payments' | transloco }}</dt>
                <dd class="data-text m-0 text-end">{{ format.money(sum.payments) }}</dd>
                <dt class="font-medium">{{ 'frontDesk.folio.balance' | transloco }}</dt>
                <dd class="data-text m-0 text-end font-semibold" data-testid="folio-balance">
                  {{ format.money(sum.balance) }}
                </dd>
              </dl>
            }
          } @else {
            <div
              class="h-32 animate-pulse rounded-hos-sm bg-hos-skeleton motion-reduce:animate-none"
              role="status"
              [attr.aria-label]="'common.loading' | transloco"
            ></div>
          }
        </section>
      </div>
    } @else {
      <div
        class="h-72 animate-pulse rounded-hos-md bg-hos-skeleton motion-reduce:animate-none"
        role="status"
        [attr.aria-label]="'common.loading' | transloco"
      ></div>
    }
  `,
})
export class StayPage {
  readonly id = input.required<string>();

  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly frontDesk = inject(FrontDeskStore);
  private readonly businessDay = inject(BusinessDayStore);
  private readonly actions = inject(FrontDeskActions);
  protected readonly format = inject(FrontDeskFormat);
  protected readonly notFound = isNotFound;
  protected readonly permissions = FrontDeskPermissions;

  protected readonly stay = resource({
    params: () => this.id(),
    loader: ({ params }) => this.api.invoke(getStay, { id: params }),
  });
  protected readonly reservationId = computed(() => this.stay.value()?.reservationId ?? null);
  protected readonly reservation = resource({
    params: () => this.reservationId() ?? undefined,
    loader: ({ params }) => this.api.invoke(getReservation, { id: params }),
  });
  protected readonly folio = resource({
    params: () => (this.can(FrontDeskPermissions.folio) ? this.id() : undefined),
    loader: ({ params }) => this.api.invoke(findFolioByStay, { stayId: params }),
  });

  protected readonly inHouse = computed(() => this.stay.value()?.status === 'InHouse');
  protected readonly guest = computed(() => {
    const reservation = this.reservation.value();
    return reservation ? guestName(reservation.booker) : '';
  });
  protected readonly line = computed(() => {
    const reservation = this.reservation.value();
    return reservation?.lines.find((line) => line.id === this.stay.value()?.lineId) ?? reservation?.lines[0] ?? null;
  });
  protected readonly rate = computed(() => {
    const reservation = this.reservation.value();
    const stay = this.stay.value();
    if (!reservation || !stay) {
      return null;
    }
    const date = this.businessDay.date() ?? stay.arrival;
    return nightlyRate(reservation, date) ?? nightlyRate(reservation, stay.arrival);
  });
  protected readonly summary = computed(() => (this.folio.hasValue() ? folioSummary(this.folio.value()) : null));

  constructor() {
    // Task 3.5: a room-service charge or its reversal posted by Billing shows on the open stay page without a reload.
    const off = inject(RealtimeConnection).onMessage<{ stayId?: string }>(FOLIO_CHANGED, (envelope) => {
      if (envelope.data?.stayId === this.id() && this.folio.hasValue()) {
        this.folio.reload();
      }
    });
    inject(DestroyRef).onDestroy(off);
  }

  protected can(permission: string): boolean {
    return this.auth.permissionSet().has(permission);
  }

  protected entryLabel(entry: FolioEntryResponse): string {
    if (entry.type === 'Payment') {
      return `frontDesk.folio.payment.${entry.paymentMethod ?? 'Other'}`;
    }
    if (entry.type === 'Reversal') {
      return 'frontDesk.folio.reversal';
    }
    if (entry.type === 'Allowance') {
      return 'frontDesk.folio.allowance';
    }
    return entry.category === 'Room' ? 'frontDesk.folio.roomCharge' : 'frontDesk.folio.charge';
  }

  /** Payments and reversals of charges lower the balance; they are shown with a minus sign. */
  protected signed(entry: FolioEntryResponse): string {
    const text = this.format.money(entry.amount);
    return entry.type === 'Charge' ? text : `− ${text}`;
  }

  protected async payment(folio: FolioResponse): Promise<void> {
    if (await this.actions.payment(folio)) {
      this.folio.reload();
    }
  }

  protected async charge(folio: FolioResponse): Promise<void> {
    if (await this.actions.charge(folio)) {
      this.folio.reload();
    }
  }

  protected async reverse(folio: FolioResponse, entry: FolioEntryResponse): Promise<void> {
    if (await this.actions.reverse(folio, entry)) {
      this.folio.reload();
    }
  }

  protected async extend(): Promise<void> {
    const stay = this.stay.value();
    if (stay && (await this.actions.extend({ stay, roomTypeCode: this.line()?.roomTypeCode ?? null }))) {
      this.reloadAll();
    }
  }

  protected async move(): Promise<void> {
    const stay = this.stay.value();
    if (stay && (await this.actions.move({ stay, roomTypeCode: this.line()?.roomTypeCode ?? null }))) {
      this.reloadAll();
    }
  }

  protected async guestQr(): Promise<void> {
    const stay = this.stay.value();
    if (stay) {
      await this.actions.guestAccess({ stayId: stay.id, guest: this.guest(), roomNumber: stay.roomNumber });
    }
  }

  protected async revokeGuestAccess(): Promise<void> {
    const stay = this.stay.value();
    if (stay) {
      await this.actions.revokeGuestAccess(stay.id, this.guest());
    }
  }

  protected async releaseRoomLock(): Promise<void> {
    const stay = this.stay.value();
    if (stay) {
      await this.actions.releaseRoomLock(stay.id, stay.roomNumber);
    }
  }

  protected async checkOut(): Promise<void> {
    const stay = this.stay.value();
    if (
      stay &&
      (await this.actions.checkOut(
        { stayId: stay.id, guest: this.guest(), roomNumber: stay.roomNumber ?? null },
        this.frontDesk,
        this.businessDay,
      ))
    ) {
      this.reloadAll();
    }
  }

  private reloadAll(): void {
    this.stay.reload();
    this.reservation.reload();
    this.folio.reload();
    const date = this.businessDay.date();
    if (date) {
      void this.frontDesk.load(date);
    }
  }
}
