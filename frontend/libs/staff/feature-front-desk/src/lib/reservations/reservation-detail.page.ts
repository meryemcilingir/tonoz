import { ChangeDetectionStrategy, Component, computed, inject, input, resource, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  Api,
  assignRoom,
  cancelReservation,
  createServiceRequest,
  getReservation,
  ReservationLineResponse,
  RoomSuggestion,
  suggestRooms,
  unassignRoom,
} from '@hos/shared/api-client';
import { AuthStore, idempotent } from '@hos/shared/auth';
import { TranslocoPipe } from '@hos/shared/i18n';
import { EmptyStateComponent, IconComponent, LoadErrorComponent, MatButton } from '@hos/shared/ui';
import { isNotFound } from '@hos/shared/util';
import { FrontDeskStore, guestName, shortTime } from '@hos/staff/data-access-front-desk';
import { BusinessDayStore, RoomBoardStore } from '@hos/staff/data-access-operations';
import { actionErrorKey } from '../shared/action-error';
import { FrontDeskActions } from '../shared/front-desk-actions';
import { FrontDeskFormat } from '../shared/front-desk-format';
import { FrontDeskPermissions } from '../shared/permissions';

/**
 * Reservation detail (task 1.13): guest, dates, lines with nightly prices and policy, the room of each line — assign
 * from the suggestions (free rooms of the booked type, R6/R7), release it —, check-in on the arrival day and
 * cancellation. An in-house reservation links to its stay.
 */
@Component({
  selector: 'hos-reservation-detail-page',
  imports: [FormsModule, RouterLink, TranslocoPipe, IconComponent, MatButton, EmptyStateComponent, LoadErrorComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [FrontDeskActions],
  host: { class: 'flex flex-col gap-4' },
  template: `
    @if (reservation.error(); as loadError) {
      @if (notFound(loadError)) {
        <hos-empty-state
          icon="mobile_ticket"
          [title]="'reservation.notFound' | transloco"
          [description]="'reservation.notFoundHint' | transloco"
        >
          <a mat-flat-button routerLink="/front-desk" class="mt-2">{{ 'nav.frontDesk' | transloco }}</a>
        </hos-empty-state>
      } @else {
        <hos-load-error [message]="'reservation.loadFailed' | transloco" (retry)="reservation.reload()" />
      }
    } @else if (reservation.hasValue()) {
      @let r = reservation.value();
      <div class="flex flex-wrap items-start gap-3">
        <div class="flex-1">
          <h1 class="m-0 text-hos-xl font-semibold">{{ guest() }}</h1>
          <p class="m-0 text-hos-sm text-hos-text-secondary">
            {{ 'reservation.confirmation' | transloco }} <span class="data-text">{{ r.confirmationNumber }}</span> ·
            <span data-testid="reservation-status">{{ 'reservation.status.' + r.status | transloco }}</span>
          </p>
        </div>
        @if (stayId(); as stayId) {
          <a mat-flat-button [routerLink]="['/stays', stayId]"
            ><hos-icon matButtonIcon name="person" size="sm" />{{ 'reservation.openStay' | transloco }}</a
          >
        }
        @if (canSeeGuest()) {
          <a mat-stroked-button [routerLink]="['/guests/reservation', r.id]"
            ><hos-icon matButtonIcon name="badge" size="sm" />{{ 'reservation.guestProfile' | transloco }}</a
          >
        }
        @if (canRequestEarlyCheckIn()) {
          <button
            mat-stroked-button
            type="button"
            data-testid="early-check-in"
            (click)="earlyCheckInOpen.set(!earlyCheckInOpen())"
          >
            <hos-icon matButtonIcon name="schedule" size="sm" />{{ 'reservation.earlyCheckIn.action' | transloco }}
          </button>
        }
        @if (canCancel()) {
          <button mat-stroked-button type="button" (click)="cancel()">{{ 'reservation.cancel' | transloco }}</button>
        }
      </div>

      @if (earlyCheckInOpen()) {
        <!-- Task 3.3: housekeeping cleans the room this reservation holds first, now or once a room is assigned. -->
        <form
          class="flex flex-wrap items-end gap-3 rounded-hos-md border border-hos-border bg-hos-surface p-3"
          (ngSubmit)="requestEarlyCheckIn()"
        >
          <label class="flex flex-col gap-1 text-hos-sm">
            {{ 'reservation.earlyCheckIn.time' | transloco }}
            <input
              type="time"
              name="earlyCheckInTime"
              required
              class="min-h-(--touch-target-min) rounded-hos-sm border border-hos-border-control bg-hos-bg px-2"
              [(ngModel)]="earlyCheckInTime"
            />
          </label>
          <p class="m-0 flex-1 text-hos-xs text-hos-text-secondary">
            {{ 'reservation.earlyCheckIn.hint' | transloco }}
          </p>
          <button mat-flat-button type="submit" [disabled]="!earlyCheckInTime() || earlyCheckInBusy()">
            {{ 'reservation.earlyCheckIn.submit' | transloco }}
          </button>
        </form>
      }

      @if (error()) {
        <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
          <hos-icon name="error" size="sm" variant="critical" />{{ error()! | transloco }}
        </p>
      }

      <div class="grid gap-4 lg:grid-cols-[minmax(0,1fr)_minmax(0,2fr)]">
        <section class="rounded-hos-md border border-hos-border bg-hos-surface p-4" aria-labelledby="booking-heading">
          <h2 id="booking-heading" class="m-0 mb-2 text-hos-md font-semibold">
            {{ 'reservation.booking' | transloco }}
          </h2>
          <dl class="m-0 grid grid-cols-[auto_1fr] gap-x-6 gap-y-2 text-hos-sm">
            <dt class="text-hos-text-muted">{{ 'frontDesk.stay' | transloco }}</dt>
            <dd class="data-text m-0">{{ format.date(r.arrival) }} – {{ format.date(r.departure) }}</dd>
            <dt class="text-hos-text-muted">{{ 'frontDesk.eta' | transloco }}</dt>
            <dd class="data-text m-0" data-testid="reservation-eta">{{ eta() ?? '—' }}</dd>
            <dt class="text-hos-text-muted">{{ 'frontDesk.guestForm.source' | transloco }}</dt>
            <dd class="m-0">{{ 'frontDesk.sources.' + r.source | transloco }}</dd>
            <dt class="text-hos-text-muted">{{ 'frontDesk.guestForm.email' | transloco }}</dt>
            <dd class="m-0 break-all">{{ r.booker.email ?? '—' }}</dd>
            <dt class="text-hos-text-muted">{{ 'frontDesk.guestForm.phone' | transloco }}</dt>
            <dd class="m-0">{{ r.booker.phone ?? '—' }}</dd>
            @if (r.notes) {
              <dt class="text-hos-text-muted">{{ 'frontDesk.guestForm.notes' | transloco }}</dt>
              <dd class="m-0">{{ r.notes }}</dd>
            }
            <dt class="font-medium">{{ 'frontDesk.total' | transloco }}</dt>
            <dd class="data-text m-0 font-semibold">{{ format.money(r.total) }}</dd>
            @if (r.cancellationPenalty) {
              <dt class="text-hos-text-muted">{{ 'reservation.penalty' | transloco }}</dt>
              <dd class="data-text m-0">{{ format.money(r.cancellationPenalty) }}</dd>
            }
          </dl>
        </section>

        <div class="flex flex-col gap-4">
          @for (line of r.lines; track line.id) {
            <section
              class="rounded-hos-md border border-hos-border bg-hos-surface p-4"
              [attr.aria-label]="line.roomTypeCode"
            >
              <div class="flex flex-wrap items-center gap-2">
                <h2 class="m-0 flex-1 text-hos-md font-semibold">
                  <span class="data-text">{{ line.roomTypeCode }}</span> · {{ line.ratePlanName }}
                </h2>
                <span class="text-hos-sm text-hos-text-secondary">
                  {{ 'reservation.party' | transloco: { adults: line.adults, children: line.children } }}
                </span>
              </div>

              <div class="mt-3 flex flex-wrap items-center gap-2 text-hos-sm" data-testid="line-room">
                <hos-icon name="key" size="sm" />
                @if (roomOf(line); as segment) {
                  <span>{{ 'frontDesk.roomNumber' | transloco: { number: segment.roomNumber } }}</span>
                  @if (segment.blockedBy) {
                    <span class="critical-status status-inline px-2 py-0.5"
                      ><hos-icon name="block" size="sm" variant="critical" />{{
                        'board.operational.' + segment.blockedBy | transloco
                      }}</span
                    >
                  }
                  @if (canAssign()) {
                    <button mat-button type="button" (click)="unassign(line)">
                      {{ 'reservation.releaseRoom' | transloco }}
                    </button>
                  }
                } @else {
                  <span class="text-hos-warning">{{ 'reservation.noRoom' | transloco }}</span>
                }
                @if (canAssign()) {
                  <button mat-stroked-button type="button" (click)="loadSuggestions(line)">
                    {{ (roomOf(line) ? 'reservation.changeRoom' : 'frontDesk.assignRoom') | transloco }}
                  </button>
                }
                @if (canCheckIn() && roomOf(line)) {
                  <button mat-flat-button type="button" (click)="checkIn(line)">
                    <hos-icon matButtonIcon name="login" size="sm" />{{ 'frontDesk.checkIn.action' | transloco }}
                  </button>
                }
              </div>

              @if (suggestionsFor() === line.id) {
                <div class="mt-3" role="group" [attr.aria-label]="'reservation.suggestions' | transloco">
                  @if (suggestions().length) {
                    <p class="m-0 mb-2 text-hos-sm text-hos-text-secondary">
                      {{ 'reservation.suggestions' | transloco }}
                    </p>
                    <div class="flex flex-wrap gap-2">
                      @for (room of rankedSuggestions(); track room.roomId) {
                        <button
                          mat-stroked-button
                          type="button"
                          [attr.data-room]="room.number"
                          [attr.data-vacant]="room.vacant"
                          (click)="assign(line, room)"
                        >
                          <span class="data-text">{{ room.number }}</span>
                          @if (!room.vacant) {
                            <span class="ms-1 text-hos-xs text-hos-text-secondary"
                              >· {{ 'reservation.guestStillIn' | transloco }}</span
                            >
                          } @else if (!room.ready) {
                            <span class="ms-1 text-hos-xs text-hos-text-secondary"
                              >· {{ 'reservation.notCleanYet' | transloco }}</span
                            >
                          }
                        </button>
                      }
                    </div>
                  } @else {
                    <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'reservation.noSuggestions' | transloco }}</p>
                  }
                </div>
              }

              <details class="mt-3 text-hos-sm">
                <summary class="cursor-pointer text-hos-text-secondary">
                  {{ 'reservation.nightlyPrices' | transloco }}
                </summary>
                <ul class="m-0 mt-2 list-none p-0">
                  @for (night of line.nights; track night.date) {
                    <li class="flex justify-between border-t border-hos-divider py-1">
                      <span class="data-text">{{ format.date(night.date, { weekday: true }) }}</span>
                      <span class="data-text">{{ format.money(night.amount) }}</span>
                    </li>
                  }
                </ul>
                <p class="m-0 mt-2 text-hos-text-secondary">{{ line.cancellationPolicy.name }}</p>
              </details>
            </section>
          }
        </div>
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
export class ReservationDetailPage {
  readonly id = input.required<string>();

  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly frontDesk = inject(FrontDeskStore);
  private readonly businessDay = inject(BusinessDayStore);
  private readonly board = inject(RoomBoardStore);
  private readonly actions = inject(FrontDeskActions);
  protected readonly format = inject(FrontDeskFormat);
  protected readonly notFound = isNotFound;

  protected readonly reservation = resource({
    params: () => this.id(),
    loader: ({ params }) => this.api.invoke(getReservation, { id: params }),
  });
  protected readonly error = signal<string | null>(null);
  protected readonly suggestionsFor = signal<string | null>(null);
  protected readonly suggestions = signal<readonly RoomSuggestion[]>([]);

  /**
   * Free rooms for the stay; those the guest can enter now come first (vacant and clean), then vacant rooms still being
   * cleaned, then rooms whose guest leaves today but is still in (board).
   */
  protected readonly rankedSuggestions = computed(() => {
    const rooms = this.board.rooms();
    return this.suggestions()
      .map((room) => {
        const state = rooms[room.roomId];
        const vacant = state ? state.occupancy === 'Vacant' : true;
        const ready = state ? state.cleanliness === 'Clean' || state.cleanliness === 'Inspected' : true;
        return { ...room, vacant, ready, rank: vacant ? (ready ? 0 : 1) : 2 };
      })
      .sort((a, b) => a.rank - b.rank);
  });

  protected readonly guest = computed(() =>
    this.reservation.hasValue() ? guestName(this.reservation.value().booker) : '',
  );
  protected readonly eta = computed(() =>
    this.reservation.hasValue() ? shortTime(this.reservation.value().expectedArrivalTime) : null,
  );
  private readonly confirmed = computed(
    () => this.reservation.hasValue() && this.reservation.value().status === 'Confirmed',
  );
  protected readonly canAssign = computed(() => this.confirmed() && this.can(FrontDeskPermissions.assignRoom));
  protected readonly canCancel = computed(() => this.confirmed() && this.can(FrontDeskPermissions.cancel));
  /** Task 3.3: an early check-in request for a confirmed reservation that has not arrived yet. */
  protected readonly canRequestEarlyCheckIn = computed(() => {
    const date = this.businessDay.date();
    return (
      this.confirmed() && this.can('requests.create') && !!date && (this.reservation.value()?.arrival ?? '') >= date
    );
  });
  protected readonly earlyCheckInOpen = signal(false);
  protected readonly earlyCheckInTime = signal('');
  protected readonly earlyCheckInBusy = signal(false);
  private earlyCheckInKey: string | null = null;
  /** Task 3.7: the booker's guest profile (linked at booking). */
  protected readonly canSeeGuest = computed(() => this.can('guests.view'));
  protected readonly canCheckIn = computed(
    () =>
      this.confirmed() &&
      this.can(FrontDeskPermissions.checkIn) &&
      this.reservation.value()?.arrival === this.businessDay.date(),
  );
  protected readonly stayId = computed(
    () => this.frontDesk.stays().find((stay) => stay.reservationId === this.id())?.id ?? null,
  );

  protected roomOf(line: ReservationLineResponse) {
    return line.rooms.at(-1) ?? null;
  }

  protected async loadSuggestions(line: ReservationLineResponse): Promise<void> {
    this.error.set(null);
    try {
      this.suggestions.set(await this.api.invoke(suggestRooms, { id: this.id(), lineId: line.id }));
      this.suggestionsFor.set(line.id);
    } catch (error) {
      this.error.set(actionErrorKey(error));
    }
  }

  protected async assign(line: ReservationLineResponse, room: RoomSuggestion): Promise<void> {
    await this.change(async () => {
      const updated = await this.api.invoke(assignRoom, {
        id: this.id(),
        lineId: line.id,
        body: { roomId: room.roomId, allowTypeChange: false },
      });
      this.reservation.set(updated);
      this.suggestionsFor.set(null);
      this.actions.done('reservation.assigned', { number: room.number });
    });
  }

  protected async unassign(line: ReservationLineResponse): Promise<void> {
    await this.change(async () => {
      this.reservation.set(await this.api.invoke(unassignRoom, { id: this.id(), lineId: line.id }));
    });
  }

  protected async checkIn(line: ReservationLineResponse): Promise<void> {
    const segment = this.roomOf(line);
    const stay = await this.actions.checkIn(
      {
        reservationId: this.id(),
        lineId: line.id,
        guest: this.guest(),
        roomNumber: segment?.roomNumber ?? null,
        nights: line.nights.length,
      },
      this.frontDesk,
      this.businessDay,
    );
    if (stay) {
      this.reservation.reload();
    }
  }

  protected async cancel(): Promise<void> {
    const confirmed = await this.actions.confirm({
      title: 'reservation.cancelTitle',
      message: 'reservation.cancelMessage',
      confirm: 'reservation.cancel',
      params: { guest: this.guest() },
    });
    if (confirmed) {
      await this.change(async () => {
        this.reservation.set(await this.api.invoke(cancelReservation, { id: this.id() }));
        this.actions.done('reservation.cancelled');
      });
    }
  }

  protected async requestEarlyCheckIn(): Promise<void> {
    const time = this.earlyCheckInTime();
    if (!time || this.earlyCheckInBusy()) {
      return;
    }

    this.earlyCheckInBusy.set(true);
    this.earlyCheckInKey ??= crypto.randomUUID();
    this.error.set(null);
    try {
      await this.api.invoke(
        createServiceRequest,
        {
          body: {
            category: 'EarlyCheckIn',
            reservationId: this.id(),
            requestedTime: time.length === 5 ? `${time}:00` : time,
            roomId: null,
            description: null,
            priority: null,
          },
        },
        idempotent(this.earlyCheckInKey),
      );
      this.earlyCheckInKey = null;
      this.earlyCheckInOpen.set(false);
      this.actions.done('reservation.earlyCheckIn.requested', { time });
    } catch (error) {
      this.earlyCheckInKey = null;
      this.error.set(actionErrorKey(error));
    } finally {
      this.earlyCheckInBusy.set(false);
    }
  }

  private can(permission: string): boolean {
    return this.auth.permissionSet().has(permission);
  }

  private async change(action: () => Promise<void>): Promise<void> {
    this.error.set(null);
    try {
      await action();
      const date = this.businessDay.date();
      if (date) {
        void this.frontDesk.load(date);
      }
    } catch (error) {
      this.error.set(actionErrorKey(error));
      this.reservation.reload();
    }
  }
}
