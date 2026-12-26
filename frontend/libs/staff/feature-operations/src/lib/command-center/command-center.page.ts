import { NgTemplateOutlet } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { AuthStore } from '@hos/shared/auth';
import { TranslocoPipe } from '@hos/shared/i18n';
import { EmptyStateComponent, IconComponent, MatButton } from '@hos/shared/ui';
import { HotelClock, isoDateIn } from '@hos/shared/util';
import { FrontDeskStore } from '@hos/staff/data-access-front-desk';
import {
  BOARD_PERMISSION,
  BusinessDayStore,
  RoomBoardStore,
  TIMELINE_PERMISSION,
  TimelineStore,
} from '@hos/staff/data-access-operations';
import { AttentionListComponent } from '../shared/attention-list.component';
import { HousekeepingSummaryComponent } from '../shared/housekeeping-summary.component';
import { KpiStripComponent } from '../shared/kpi-strip.component';
import { RoomPanelComponent } from '../shared/room-panel.component';
import { RackLegendComponent } from '../shared/rack-legend.component';
import { RoomRackComponent } from '../shared/room-rack.component';
import { TimelineListComponent } from '../shared/timeline-list.component';

/** How many timeline entries the overview shows; the Ops Timeline page has the rest. */
const TIMELINE_PREVIEW = 8;

/**
 * Command Center (design: docs/design/05-command-center-light.png, layout reference): today's figures, the whole room
 * rack, what needs attention, the selected room, housekeeping and the latest timeline entries — all live. Each part
 * needs its permission (board: `hk.board.view`, timeline: `timeline.view`); the rack keeps its 72 px cells, so the
 * attention list sits beside it only on very wide screens and joins the lower row otherwise.
 */
@Component({
  selector: 'hos-command-center-page',
  imports: [
    NgTemplateOutlet,
    RouterLink,
    TranslocoPipe,
    MatButton,
    IconComponent,
    EmptyStateComponent,
    KpiStripComponent,
    RoomRackComponent,
    RackLegendComponent,
    AttentionListComponent,
    RoomPanelComponent,
    HousekeepingSummaryComponent,
    TimelineListComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'flex flex-col gap-4' },
  template: `
    <h1 class="m-0 text-hos-xl font-semibold">{{ 'commandCenter.title' | transloco }}</h1>

    @if (!hasProperty()) {
      <hos-empty-state
        icon="apartment"
        [title]="'commandCenter.noProperty.title' | transloco"
        [description]="'commandCenter.noProperty.description' | transloco"
      >
        <a mat-flat-button routerLink="/select-property" class="mt-2">{{
          'commandCenter.noProperty.action' | transloco
        }}</a>
      </hos-empty-state>
    } @else if (canBoard()) {
      @switch (board.status()) {
        @case ('error') {
          <div class="critical-status flex items-center gap-3 px-4 py-3 text-hos-sm" role="alert">
            <hos-icon name="error" size="sm" variant="critical" />
            <span class="flex-1">{{ 'commandCenter.loadFailed' | transloco }}</span>
            <button mat-button type="button" (click)="board.load()">{{ 'common.retry' | transloco }}</button>
          </div>
        }
        @case ('ready') {
          <hos-kpi-strip [kpis]="board.kpis()" [arrivals]="arrivals()" />

          <div class="grid gap-4 min-[1680px]:grid-cols-[minmax(0,1fr)_320px]">
            <section class="rounded-hos-md border border-hos-border bg-hos-surface p-4" aria-labelledby="rack-heading">
              <div class="mb-3 flex flex-wrap items-center gap-x-4 gap-y-1">
                <h2 id="rack-heading" class="m-0 text-hos-md font-semibold">
                  {{ 'commandCenter.rack.title' | transloco: { count: board.kpis().total } }}
                </h2>
                <hos-rack-legend class="hidden xl:block" />
                @if (canBoardPage()) {
                  <a
                    routerLink="/room-board"
                    class="ms-auto text-hos-sm font-medium text-hos-text-secondary hover:text-hos-text-primary"
                  >
                    {{ 'commandCenter.rack.open' | transloco }}
                  </a>
                }
              </div>
              <hos-room-rack
                [floors]="board.floors()"
                [selectedId]="selectedId()"
                [pulses]="board.pulses()"
                (selectRoom)="select($event)"
              />
            </section>
            <section
              class="rounded-hos-md border border-hos-border bg-hos-surface p-4 max-[1679px]:hidden"
              aria-labelledby="attention-heading-wide"
            >
              <h2 id="attention-heading-wide" class="m-0 mb-1 flex items-center gap-2 text-hos-md font-semibold">
                <hos-icon name="warning" size="sm" />{{ 'commandCenter.attention.title' | transloco }}
              </h2>
              <hos-attention-list [items]="board.attention()" (selectRoom)="select($event)" />
            </section>
          </div>

          <div class="grid gap-4 md:grid-cols-2 min-[1680px]:grid-cols-3">
            <section
              class="rounded-hos-md border border-hos-border bg-hos-surface p-4 min-[1680px]:hidden"
              aria-labelledby="attention-heading"
            >
              <h2 id="attention-heading" class="m-0 mb-1 flex items-center gap-2 text-hos-md font-semibold">
                <hos-icon name="warning" size="sm" />{{ 'commandCenter.attention.title' | transloco }}
              </h2>
              <hos-attention-list [items]="board.attention()" (selectRoom)="select($event)" />
            </section>

            <section
              class="rounded-hos-md border border-hos-border bg-hos-surface p-4"
              aria-label="{{ 'roomPanel.label' | transloco }}"
              data-testid="selected-room"
            >
              <hos-room-panel [room]="selectedRoom()" />
            </section>

            <section class="rounded-hos-md border border-hos-border bg-hos-surface p-4" aria-labelledby="hk-heading">
              <h2 id="hk-heading" class="m-0 mb-1 flex items-center gap-2 text-hos-md font-semibold">
                <hos-icon name="cleaning_services" size="sm" />{{ 'commandCenter.housekeeping.title' | transloco }}
              </h2>
              <hos-housekeeping-summary [counts]="board.housekeeping()" />
            </section>

            @if (canTimeline()) {
              <section
                class="rounded-hos-md border border-hos-border bg-hos-surface p-4"
                aria-labelledby="timeline-heading"
              >
                <div class="mb-1 flex items-center gap-2">
                  <h2 id="timeline-heading" class="m-0 flex flex-1 items-center gap-2 text-hos-md font-semibold">
                    <hos-icon name="timeline" size="sm" />{{ 'commandCenter.timeline.title' | transloco }}
                  </h2>
                  <a
                    routerLink="/ops-timeline"
                    class="text-hos-sm font-medium text-hos-text-secondary hover:text-hos-text-primary"
                  >
                    {{ 'commandCenter.timeline.open' | transloco }}
                  </a>
                </div>
                <ng-container *ngTemplateOutlet="timelinePreview" />
              </section>
            }
          </div>
        }
        @default {
          <div class="flex flex-col gap-4" role="status" [attr.aria-label]="'common.loading' | transloco">
            <div class="h-24 animate-pulse rounded-hos-md bg-hos-skeleton motion-reduce:animate-none"></div>
            <div class="h-72 animate-pulse rounded-hos-md bg-hos-skeleton motion-reduce:animate-none"></div>
          </div>
        }
      }
    } @else if (canTimeline()) {
      <section class="rounded-hos-md border border-hos-border bg-hos-surface p-4" aria-labelledby="timeline-heading">
        <div class="mb-1 flex items-center gap-2">
          <h2 id="timeline-heading" class="m-0 flex-1 text-hos-md font-semibold">
            {{ 'commandCenter.timeline.title' | transloco }}
          </h2>
          <a
            routerLink="/ops-timeline"
            class="text-hos-sm font-medium text-hos-text-secondary hover:text-hos-text-primary"
          >
            {{ 'commandCenter.timeline.open' | transloco }}
          </a>
        </div>
        <ng-container *ngTemplateOutlet="timelinePreview" />
      </section>
    } @else {
      <hos-empty-state
        icon="space_dashboard"
        [title]="'commandCenter.noAccess.title' | transloco"
        [description]="'commandCenter.noAccess.description' | transloco"
      />
    }

    <ng-template #timelinePreview>
      @if (timeline.status() === 'error') {
        <p class="m-0 py-3 text-hos-sm text-hos-danger" role="alert">{{ 'opsTimeline.loadFailed' | transloco }}</p>
      } @else if (todayEntries().length) {
        <hos-timeline-list
          [entries]="todayEntries()"
          [timeZone]="businessDay.timeZoneId()"
          [fresh]="timeline.fresh()"
          [label]="'commandCenter.timeline.title' | transloco"
        />
      } @else if (timeline.status() === 'ready') {
        <p class="m-0 py-3 text-hos-sm text-hos-text-secondary">{{ 'commandCenter.timeline.empty' | transloco }}</p>
      }
    </ng-template>
  `,
})
export class CommandCenterPage {
  protected readonly board = inject(RoomBoardStore);
  protected readonly timeline = inject(TimelineStore);
  protected readonly businessDay = inject(BusinessDayStore);
  private readonly frontDesk = inject(FrontDeskStore);
  private readonly auth = inject(AuthStore);
  private readonly clock = inject(HotelClock);

  /** Expected arrivals counted from the reservations (also those without a room), once the front desk list is loaded. */
  protected readonly arrivals = computed(() =>
    this.frontDesk.status() === 'ready'
      ? { total: this.frontDesk.arrivals().length, unassigned: this.frontDesk.unassignedArrivals() }
      : null,
  );

  protected readonly hasProperty = computed(() => this.auth.currentProperty() !== null);
  protected readonly canBoard = computed(() => this.auth.permissionSet().has(BOARD_PERMISSION));
  protected readonly canBoardPage = this.canBoard;
  protected readonly canTimeline = computed(() => this.auth.permissionSet().has(TIMELINE_PERMISSION));

  protected readonly selectedId = signal<string | null>(null);
  protected readonly selectedRoom = computed(() => {
    const id = this.selectedId();
    return id ? (this.board.rooms()[id] ?? null) : null;
  });

  /** Today's latest entries (calendar day in the property's time zone). */
  protected readonly todayEntries = computed(() => {
    const zone = this.businessDay.timeZoneId();
    const today = isoDateIn(this.clock.now(), zone);
    return this.timeline
      .entries()
      .filter((entry) => isoDateIn(entry.occurredAt, zone) === today)
      .slice(0, TIMELINE_PREVIEW);
  });

  protected select(roomId: string): void {
    this.selectedId.set(this.selectedId() === roomId ? null : roomId);
  }
}
