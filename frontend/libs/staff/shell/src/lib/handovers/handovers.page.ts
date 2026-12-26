import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import {
  Api,
  HandoverSummaryResponse,
  listHandoverOpenItems,
  listHandovers,
  OpenItemResponse,
  prepareHandover,
} from '@hos/shared/api-client';
import { AuthStore, idempotent } from '@hos/shared/auth';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';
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
} from '@hos/shared/ui';
import { formatTime } from '@hos/shared/util';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import { HandoverItemsComponent } from './handover-items.component';

export const HANDOVER_WRITE = 'handover.write';
export const SHIFTS = ['Morning', 'Evening', 'Night'] as const;

/**
 * Shift handover (task 3.9, apps-pages-and-flows.md): the outgoing shift sees what is still open — guest requests,
 * room-service orders, late charges, work orders — adds a note and hands over; the list shows recent handovers and
 * whether someone approved them.
 */
@Component({
  selector: 'hos-handovers-page',
  imports: [
    FormsModule,
    RouterLink,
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
    HandoverItemsComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'mx-auto flex w-full max-w-4xl flex-col gap-6' },
  template: `
    <header class="flex flex-wrap items-center justify-between gap-3">
      <h1 class="m-0 text-hos-2xl font-semibold">{{ 'handovers.title' | transloco }}</h1>
      @if (canWrite() && !preparing()) {
        <button mat-flat-button type="button" (click)="startPreparing()" data-testid="handover-prepare">
          <hos-icon name="swap_horiz" size="sm" />{{ 'handovers.prepare' | transloco }}
        </button>
      }
    </header>

    @if (preparing()) {
      <section
        class="flex flex-col gap-4 rounded-hos-md border border-hos-border bg-hos-surface p-4"
        aria-labelledby="prepare-heading"
      >
        <h2 id="prepare-heading" class="m-0 text-hos-lg font-semibold">{{ 'handovers.prepareTitle' | transloco }}</h2>
        <form class="flex flex-col gap-3" (ngSubmit)="submit()">
          <mat-form-field>
            <mat-label>{{ 'handovers.shiftLabel' | transloco }}</mat-label>
            <mat-select name="shift" [(ngModel)]="shift" required data-testid="handover-shift">
              @for (option of shifts; track option) {
                <mat-option [value]="option">{{ 'handovers.shift.' + option | transloco }}</mat-option>
              }
            </mat-select>
          </mat-form-field>
          <mat-form-field>
            <mat-label>{{ 'handovers.note' | transloco }}</mat-label>
            <textarea
              matInput
              name="note"
              rows="3"
              maxlength="2000"
              [(ngModel)]="note"
              data-testid="handover-note"
            ></textarea>
          </mat-form-field>
          <h3 class="m-0 text-hos-md font-semibold">{{ 'handovers.openNow' | transloco }}</h3>
          @if (open(); as items) {
            <hos-handover-items [items]="items" />
          } @else {
            <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
          }
          @if (error()) {
            <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
              <hos-icon name="error" size="sm" variant="critical" />{{ error()! | transloco }}
            </p>
          }
          <div class="flex justify-end gap-2">
            <button mat-button type="button" (click)="preparing.set(false)">{{ 'common.cancel' | transloco }}</button>
            <button mat-flat-button type="submit" [disabled]="busy()" data-testid="handover-submit">
              {{ 'handovers.handOver' | transloco }}
            </button>
          </div>
        </form>
      </section>
    }

    <section class="flex flex-col gap-2" aria-labelledby="recent-heading">
      <h2 id="recent-heading" class="m-0 text-hos-lg font-semibold">{{ 'handovers.recent' | transloco }}</h2>
      @if (failed()) {
        <hos-load-error [message]="'handovers.loadFailed' | transloco" (retry)="load()" />
      } @else if (handovers(); as list) {
        @if (list.length === 0) {
          <hos-empty-state icon="swap_horiz" [title]="'handovers.empty' | transloco" />
        } @else {
          <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="handover-list">
            @for (handover of list; track handover.id) {
              <li>
                <a
                  [routerLink]="['/handovers', handover.id]"
                  class="flex flex-wrap items-center gap-x-4 gap-y-1 rounded-hos-md border border-hos-border p-3 text-hos-sm hover:bg-hos-surface-hover"
                >
                  <span class="font-semibold">{{ 'handovers.shift.' + handover.shift | transloco }}</span>
                  <span class="data-text">{{ time(handover.preparedAt) }}</span>
                  <span class="text-hos-text-secondary">{{
                    handover.preparedByName ?? ('handovers.someone' | transloco)
                  }}</span>
                  <span class="text-hos-text-secondary">{{
                    'handovers.openCount' | transloco: { count: total(handover) }
                  }}</span>
                  @if (handover.approvedAt) {
                    <span
                      class="status-inline rounded-hos-sm bg-hos-success-bg px-2 py-0.5 text-hos-xs text-hos-success"
                    >
                      <hos-icon name="task_alt" size="xs" variant="status" />{{ 'handovers.approved' | transloco }}
                    </span>
                  } @else {
                    <span
                      class="status-inline rounded-hos-sm bg-hos-warning-bg px-2 py-0.5 text-hos-xs text-hos-warning"
                    >
                      <hos-icon name="pending" size="xs" variant="status" />{{ 'handovers.awaiting' | transloco }}
                    </span>
                  }
                </a>
              </li>
            }
          </ul>
        }
      } @else {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      }
    </section>
  `,
})
export class HandoversPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly router = inject(Router);
  private readonly languages = inject(LanguageService);
  private readonly businessDay = inject(BusinessDayStore);
  protected readonly shifts = SHIFTS;
  protected readonly handovers = signal<HandoverSummaryResponse[] | null>(null);
  protected readonly open = signal<OpenItemResponse[] | null>(null);
  protected readonly failed = signal(false);
  protected readonly preparing = signal(false);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected shift: (typeof SHIFTS)[number] = 'Morning';
  protected note = '';
  private key = crypto.randomUUID();

  constructor() {
    void this.load();
  }

  protected canWrite(): boolean {
    return this.auth.permissionSet().has(HANDOVER_WRITE);
  }

  protected total(handover: HandoverSummaryResponse): number {
    return Object.values(handover.counts).reduce((sum, count) => sum + count, 0);
  }

  protected time(instant: string): string {
    return formatTime(instant, this.languages.current(), this.businessDay.timeZoneId());
  }

  protected async load(): Promise<void> {
    this.failed.set(false);
    try {
      this.handovers.set(await this.api.invoke(listHandovers));
    } catch {
      this.failed.set(true);
    }
  }

  protected async startPreparing(): Promise<void> {
    this.preparing.set(true);
    this.error.set(null);
    this.open.set(null);
    this.key = crypto.randomUUID();
    try {
      this.open.set(await this.api.invoke(listHandoverOpenItems));
    } catch {
      this.open.set([]);
      this.error.set('handovers.errors.openItems');
    }
  }

  protected async submit(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      const created = await this.api.invoke(
        prepareHandover,
        { body: { shift: this.shift, note: this.note.trim() || null } },
        idempotent(this.key),
      );
      this.preparing.set(false);
      this.note = '';
      await this.router.navigate(['/handovers', created.id]);
    } catch {
      this.error.set('handovers.errors.general');
    } finally {
      this.busy.set(false);
    }
  }
}
