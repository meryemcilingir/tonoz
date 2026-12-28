import { ChangeDetectionStrategy, Component, computed, DestroyRef, inject, resource, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, listInHouseStays, ServiceRequestResponse } from '@hos/shared/api-client';
import { AuthStore, HotelClock } from '@hos/shared/auth';
import { LanguageService, TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import {
  EmptyStateComponent,
  IconComponent,
  LoadErrorComponent,
  MatButton,
  MatFormField,
  MatInput,
  MatLabel,
  MatOption,
  MatProgressBar,
  MatSelect,
  MatSnackBar,
  AutomationOriginComponent,
} from '@hos/shared/ui';
import { formatTime, problemCode } from '@hos/shared/util';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import { GuestRequestsStore, isActive, RequestAction, REQUESTS_CREATE } from './guest-requests.store';
import { RequestTextComponent } from './request-text.component';

const STAFF_CATEGORIES = ['Towels', 'Amenities', 'Cleaning', 'MaintenanceIssue', 'Other'] as const;
const PRIORITIES = ['Normal', 'High', 'Urgent'] as const;

/** The SLA clock ticks on screen; the server decides breaches and escalations (S1–S3). */
const TICK_MS = 30_000;

/**
 * Guest requests (task 3.3, apps-pages-and-flows.md: "Guest requests queue (all departments, SLA countdowns)"): new
 * and escalated requests appear live; front-desk requests are worked here, housekeeping and maintenance requests follow
 * their task or work order and close with it. Staff may enter a request for an in-house guest (a phone call).
 */
@Component({
  selector: 'hos-guest-requests-page',
  imports: [
    AutomationOriginComponent,
    FormsModule,
    TranslocoPipe,
    IconComponent,
    EmptyStateComponent,
    LoadErrorComponent,
    MatButton,
    MatFormField,
    MatInput,
    MatLabel,
    MatOption,
    MatProgressBar,
    MatSelect,
    RequestTextComponent,
  ],
  providers: [GuestRequestsStore],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-5xl flex-col gap-4 p-4 md:p-6">
      <header class="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h1 class="m-0 text-hos-2xl font-semibold">{{ 'guestRequests.title' | transloco }}</h1>
          <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'guestRequests.subtitle' | transloco }}</p>
        </div>
        @if (canCreate()) {
          <button mat-flat-button type="button" (click)="composing.set(!composing())" data-testid="new-request">
            <hos-icon name="add" size="sm" />{{ 'guestRequests.new' | transloco }}
          </button>
        }
      </header>

      @if (composing()) {
        <form
          class="flex flex-col gap-3 rounded-hos-md border border-hos-border bg-hos-surface p-4"
          (ngSubmit)="create()"
          [attr.aria-label]="'guestRequests.new' | transloco"
        >
          <div class="grid gap-3 md:grid-cols-3">
            <mat-form-field>
              <mat-label>{{ 'guestRequests.form.room' | transloco }}</mat-label>
              <mat-select name="room" [(ngModel)]="room" required>
                @for (stay of stays.value() ?? []; track stay.id) {
                  <mat-option [value]="stay.roomId">{{ stay.roomNumber }}</mat-option>
                }
              </mat-select>
            </mat-form-field>
            <mat-form-field>
              <mat-label>{{ 'guestRequests.form.category' | transloco }}</mat-label>
              <mat-select name="category" [(ngModel)]="category" required>
                @for (option of categories; track option) {
                  <mat-option [value]="option">{{ 'guestRequests.category.' + option | transloco }}</mat-option>
                }
              </mat-select>
            </mat-form-field>
            <mat-form-field>
              <mat-label>{{ 'guestRequests.form.priority' | transloco }}</mat-label>
              <mat-select name="priority" [(ngModel)]="priority">
                @for (option of priorities; track option) {
                  <mat-option [value]="option">{{ 'guestRequests.priority.' + option | transloco }}</mat-option>
                }
              </mat-select>
            </mat-form-field>
          </div>
          <mat-form-field>
            <mat-label>{{ 'guestRequests.form.description' | transloco }}</mat-label>
            <textarea matInput name="description" rows="2" maxlength="500" [(ngModel)]="description"></textarea>
          </mat-form-field>
          <div class="flex gap-2">
            <button mat-flat-button type="submit" [disabled]="!room() || !category() || saving()">
              {{ 'guestRequests.form.submit' | transloco }}
            </button>
            <button mat-button type="button" (click)="composing.set(false)">{{ 'common.cancel' | transloco }}</button>
          </div>
        </form>
      }

      @switch (store.status()) {
        @case ('loading') {
          <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
        }
        @case ('error') {
          <hos-load-error [message]="'guestRequests.loadFailed' | transloco" (retry)="store.load()" />
        }
        @default {
          @for (group of groups(); track group.key) {
            <section class="flex flex-col gap-2" [attr.aria-labelledby]="'requests-' + group.key">
              <h2 [id]="'requests-' + group.key" class="m-0 flex items-center gap-2 text-hos-md font-semibold">
                {{ group.title | transloco }}
                <span class="data-text text-hos-sm font-normal text-hos-text-secondary">{{ group.items.length }}</span>
              </h2>
              @if (group.items.length === 0) {
                <p class="m-0 text-hos-sm text-hos-text-secondary">{{ group.empty | transloco }}</p>
              }
              <ul class="m-0 flex list-none flex-col gap-2 p-0">
                @for (request of group.items; track request.id) {
                  <li
                    class="flex flex-col gap-2 rounded-hos-md border border-hos-border bg-hos-surface p-3 md:flex-row md:items-center"
                    [class.border-s-4]="request.escalationLevel > 0"
                    [class.border-s-hos-danger]="request.escalationLevel > 0"
                    [attr.data-request]="request.id"
                  >
                    <div class="flex min-w-0 flex-1 flex-col gap-1">
                      <div class="flex flex-wrap items-center gap-2">
                        <span class="data-text text-hos-lg font-semibold">{{ where(request) }}</span>
                        <span class="font-medium">{{ 'guestRequests.category.' + request.category | transloco }}</span>
                        <span class="text-hos-xs text-hos-text-secondary">
                          {{ 'guestRequests.department.' + request.department | transloco }} ·
                          {{ 'guestRequests.channel.' + request.channel | transloco }}
                        </span>
                        @if (request.automation; as origin) {
                          <hos-automation-origin [origin]="origin" [canOpen]="canOpenAutomations()" />
                        }
                        @if (request.priority !== 'Normal') {
                          <span class="warning-status px-2 py-0.5 text-hos-xs">
                            {{ 'guestRequests.priority.' + request.priority | transloco }}
                          </span>
                        }
                        @if (request.escalationLevel > 0) {
                          <span
                            class="status-inline rounded-hos-sm bg-hos-danger-bg px-2 py-0.5 text-hos-xs text-hos-danger"
                            data-testid="request-escalated"
                          >
                            <hos-icon name="priority_high" size="sm" variant="status" />{{
                              'guestRequests.escalated' | transloco: { level: request.escalationLevel }
                            }}
                          </span>
                        }
                      </div>
                      @if (request.description) {
                        <hos-request-text [request]="request" />
                      }
                      <p class="m-0 text-hos-xs text-hos-text-secondary">
                        {{ 'guestRequests.status.' + request.status | transloco }} · {{ clock(request) }}
                      </p>
                    </div>
                    <div class="flex flex-wrap gap-2">
                      @for (action of actions(request); track action) {
                        @if (action === 'complete') {
                          <button
                            mat-flat-button
                            type="button"
                            [disabled]="store.busyId() === request.id"
                            (click)="act(action, request)"
                            [attr.data-action]="action"
                          >
                            {{ 'guestRequests.actions.' + action | transloco }}
                          </button>
                        } @else {
                          <button
                            mat-button
                            type="button"
                            [disabled]="store.busyId() === request.id"
                            (click)="act(action, request)"
                            [attr.data-action]="action"
                          >
                            {{ 'guestRequests.actions.' + action | transloco }}
                          </button>
                        }
                      }
                    </div>
                  </li>
                }
              </ul>
            </section>
          }
          @if (store.requests().length === 0) {
            <hos-empty-state icon="room_service" [title]="'guestRequests.empty' | transloco" />
          }
        }
      }
    </div>
  `,
})
export class GuestRequestsPage {
  protected readonly store = inject(GuestRequestsStore);
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  /** Task 5.5: a manager opens the automation run behind a request. */
  protected readonly canOpenAutomations = computed(() => this.auth.permissionSet().has('automations.manage'));
  private readonly businessDay = inject(BusinessDayStore);
  private readonly language = inject(LanguageService);
  private readonly transloco = inject(TranslocoService);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly categories = STAFF_CATEGORIES;
  protected readonly priorities = PRIORITIES;
  protected readonly composing = signal(false);
  protected readonly saving = signal(false);
  protected readonly room = signal<string | null>(null);
  protected readonly category = signal<string | null>(null);
  protected readonly priority = signal<string>('Normal');
  protected readonly description = signal('');
  private readonly hotelClock = inject(HotelClock);
  private readonly now = signal(this.hotelClock.now());
  private key: string | null = null;

  /** In-house rooms for a new request (FrontDesk's list needs `reservations.view`). */
  protected readonly canCreate = computed(
    () => this.auth.permissionSet().has(REQUESTS_CREATE) && this.auth.permissionSet().has('reservations.view'),
  );
  protected readonly stays = resource({
    params: () => (this.composing() ? true : undefined),
    loader: () => this.api.invoke(listInHouseStays),
  });

  protected readonly groups = computed(() => [
    { key: 'active', title: 'guestRequests.active', empty: 'guestRequests.noneActive', items: this.store.active() },
    {
      key: 'finished',
      title: 'guestRequests.finished',
      empty: 'guestRequests.noneFinished',
      items: this.store.finished(),
    },
  ]);

  constructor() {
    const timer = setInterval(() => this.now.set(this.hotelClock.now()), TICK_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  /** Room number; an early check-in shows the arrival's room(s) once assigned. */
  protected where(request: ServiceRequestResponse): string {
    return (
      request.roomNumber ?? (request.arrivalRoomNumbers.join(', ') || this.transloco.translate('guestRequests.arrival'))
    );
  }

  /** Due in / overdue by, in minutes — or when it was finished. */
  protected clock(request: ServiceRequestResponse): string {
    if (!isActive(request)) {
      const at = request.completedAt ?? request.createdAt;
      return this.transloco.translate('guestRequests.finishedAt', { time: this.time(at) });
    }

    const minutes = Math.round((Date.parse(request.dueAt) - this.now()) / 60_000);
    return minutes >= 0
      ? this.transloco.translate('guestRequests.dueIn', { minutes, time: this.time(request.dueAt) })
      : this.transloco.translate('guestRequests.overdue', { minutes: -minutes });
  }

  protected actions(request: ServiceRequestResponse): RequestAction[] {
    switch (request.status) {
      case 'Open':
      case 'Routed':
        return request.department === 'FrontOffice' ? ['start', 'complete', 'cancel'] : ['complete', 'cancel'];
      case 'InProgress':
        return ['complete', 'cancel'];
      case 'Completed':
        return ['reopen'];
      default:
        return [];
    }
  }

  protected async act(action: RequestAction, request: ServiceRequestResponse): Promise<void> {
    try {
      await this.store.act(action, request.id);
    } catch (error) {
      this.snackBar.open(this.transloco.translate(errorKey(error)), undefined, { duration: 5000 });
    }
  }

  protected async create(): Promise<void> {
    const room = this.room();
    const category = this.category();
    if (!room || !category || this.saving()) {
      return;
    }

    this.saving.set(true);
    this.key ??= crypto.randomUUID();
    try {
      await this.store.create(
        {
          category,
          roomId: room,
          description: this.description().trim() || null,
          priority: this.priority(),
          reservationId: null,
          requestedTime: null,
        },
        this.key,
      );
      this.key = null;
      this.composing.set(false);
      this.room.set(null);
      this.category.set(null);
      this.description.set('');
      this.priority.set('Normal');
      this.snackBar.open(this.transloco.translate('guestRequests.created'), undefined, { duration: 3000 });
    } catch (error) {
      this.key = null;
      this.snackBar.open(this.transloco.translate(errorKey(error)), undefined, { duration: 5000 });
    } finally {
      this.saving.set(false);
    }
  }

  private time(instant: string): string {
    return formatTime(instant, this.language.current(), this.businessDay.timeZoneId());
  }
}

const KNOWN_ERRORS = new Set([
  'guest-services.no_stay_in_room',
  'guest-services.invalid_request_transition',
  'guest-services.request_changed',
  'guest-services.request_not_found',
  'request.validation_failed',
]);

function errorKey(error: unknown): string {
  const code = problemCode(error);
  return code && KNOWN_ERRORS.has(code) ? `guestRequests.errors.${code}` : 'guestRequests.errors.general';
}
