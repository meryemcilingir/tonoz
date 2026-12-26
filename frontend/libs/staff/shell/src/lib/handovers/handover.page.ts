import { ChangeDetectionStrategy, Component, effect, inject, input, signal, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, approveHandover, getHandover, HandoverResponse } from '@hos/shared/api-client';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';
import { EmptyStateComponent, IconComponent, LoadErrorComponent, MatButton, MatProgressBar } from '@hos/shared/ui';
import { formatTime, isNotFound, problemCode } from '@hos/shared/util';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import { HandoverItemsComponent } from './handover-items.component';

/** Codes with their own message; anything else reads as a general failure. */
const KNOWN = new Set(['notifications.handover_already_approved', 'notifications.handover_own']);

/**
 * One handover (task 3.9): the outgoing shift's note and the open items as they stood, each marked when it was finished
 * since; "Approve" for someone else who holds handover.approve (the server decides and refuses a second approval).
 */
@Component({
  selector: 'hos-handover-page',
  imports: [
    RouterLink,
    TranslocoPipe,
    IconComponent,
    MatButton,
    MatProgressBar,
    EmptyStateComponent,
    LoadErrorComponent,
    HandoverItemsComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'mx-auto flex w-full max-w-4xl flex-col gap-4' },
  template: `
    <a
      routerLink="/handovers"
      class="flex min-h-(--touch-target-min) items-center gap-1 self-start text-hos-sm text-hos-text-secondary"
    >
      <hos-icon name="arrow_back" size="sm" />{{ 'handovers.title' | transloco }}
    </a>
    @if (failed() === 'notFound') {
      <hos-empty-state icon="search_off" [title]="'handovers.notFound' | transloco" />
    } @else if (failed() === 'error') {
      <hos-load-error [message]="'handovers.loadFailed' | transloco" (retry)="retry()" />
    } @else if (handover(); as h) {
      <article class="flex flex-col gap-4 rounded-hos-md border border-hos-border bg-hos-surface p-4">
        <header class="flex flex-wrap items-start justify-between gap-3">
          <div class="flex flex-col gap-1">
            <h1 class="m-0 text-hos-2xl font-semibold">{{ 'handovers.shift.' + h.shift | transloco }}</h1>
            <p class="m-0 text-hos-sm text-hos-text-secondary">
              {{
                'handovers.preparedBy'
                  | transloco: { name: h.preparedByName ?? ('handovers.someone' | transloco), time: time(h.preparedAt) }
              }}
            </p>
          </div>
          @if (h.approvedAt) {
            <p
              class="m-0 status-inline rounded-hos-sm bg-hos-success-bg px-2 py-1 text-hos-sm text-hos-success"
              data-testid="handover-approved"
            >
              <hos-icon name="task_alt" size="sm" variant="status" />{{
                'handovers.approvedBy'
                  | transloco: { name: h.approvedByName ?? ('handovers.someone' | transloco), time: time(h.approvedAt) }
              }}
            </p>
          } @else if (h.mayApprove) {
            <button
              mat-flat-button
              type="button"
              [disabled]="busy()"
              (click)="approve()"
              data-testid="handover-approve"
            >
              <hos-icon name="task_alt" size="sm" />{{ 'handovers.approve' | transloco }}
            </button>
          } @else {
            <p class="m-0 status-inline rounded-hos-sm bg-hos-warning-bg px-2 py-1 text-hos-sm text-hos-warning">
              <hos-icon name="pending" size="sm" variant="status" />{{ 'handovers.awaiting' | transloco }}
            </p>
          }
        </header>
        @if (error()) {
          <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
            <hos-icon name="error" size="sm" variant="critical" />{{ error()! | transloco }}
          </p>
        }
        @if (h.note) {
          <section class="flex flex-col gap-1">
            <h2 class="m-0 text-hos-md font-semibold">{{ 'handovers.note' | transloco }}</h2>
            <p class="m-0 whitespace-pre-line text-hos-sm" dir="auto">{{ h.note }}</p>
          </section>
        }
        <h2 class="m-0 text-hos-md font-semibold">{{ 'handovers.openAtHandover' | transloco }}</h2>
        <hos-handover-items [items]="h.items" />
      </article>
    } @else {
      <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
    }
  `,
})
export class HandoverPage {
  /** Route parameter (component input binding). */
  readonly id = input.required<string>();
  private readonly api = inject(Api);
  private readonly languages = inject(LanguageService);
  private readonly businessDay = inject(BusinessDayStore);
  protected readonly handover = signal<HandoverResponse | null>(null);
  protected readonly failed = signal<'notFound' | 'error' | null>(null);
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => void this.load(id));
    });
  }

  protected time(instant: string): string {
    return formatTime(instant, this.languages.current(), this.businessDay.timeZoneId());
  }

  protected retry(): void {
    this.failed.set(null);
    void this.load(this.id());
  }

  protected async approve(): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await this.api.invoke(approveHandover, { id: this.id() });
    } catch (error) {
      const code = problemCode(error);
      this.error.set(code && KNOWN.has(code) ? `handovers.errors.${code}` : 'handovers.errors.general');
    } finally {
      this.busy.set(false);
      await this.load(this.id());
    }
  }

  private async load(id: string): Promise<void> {
    try {
      this.handover.set(await this.api.invoke(getHandover, { id }));
      this.failed.set(null);
    } catch (error) {
      this.handover.set(null);
      this.failed.set(isNotFound(error) ? 'notFound' : 'error');
    }
  }
}
