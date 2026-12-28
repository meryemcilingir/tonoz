import { ChangeDetectionStrategy, Component, inject, resource, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, listRecoveryCases, RecoveryCaseResponse } from '@hos/shared/api-client';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import { AuthStore } from '@hos/shared/auth';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';
import { EmptyStateComponent, IconComponent, LoadErrorComponent, MatButton, MatProgressBar } from '@hos/shared/ui';
import { formatDate, formatTime, isoDateIn } from '@hos/shared/util';
import { signalGroups } from './recovery-model';

/**
 * Guest recovery (task 4.7, S4/S5; `recovery.cases.manage`): stays whose risk passed the hotel's threshold — repeated or
 * escalated requests, SLA breaches, unhappy words — highest score first, with what raised it. Resolved cases one tab away.
 */
@Component({
  selector: 'hos-recovery-cases-page',
  imports: [
    RouterLink,
    TranslocoPipe,
    IconComponent,
    EmptyStateComponent,
    LoadErrorComponent,
    MatButton,
    MatProgressBar,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-5xl flex-col gap-6 p-4 md:p-6">
      <header class="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h1 class="m-0 text-hos-2xl font-semibold">{{ 'recovery.title' | transloco }}</h1>
          <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'recovery.subtitle' | transloco }}</p>
        </div>
        <div class="flex gap-2" role="group" [attr.aria-label]="'recovery.show' | transloco">
          <button mat-button type="button" [attr.aria-pressed]="status() === 'Open'" (click)="status.set('Open')">
            {{ 'recovery.open' | transloco }}
          </button>
          <button
            mat-button
            type="button"
            [attr.aria-pressed]="status() === 'Resolved'"
            (click)="status.set('Resolved')"
          >
            {{ 'recovery.resolved' | transloco }}
          </button>
        </div>
      </header>

      @if (cases.error() && !cases.hasValue()) {
        <hos-load-error [message]="'recovery.loadFailed' | transloco" (retry)="cases.reload()" />
      } @else if (!cases.hasValue()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else if (cases.value()!.length === 0) {
        <hos-empty-state
          icon="sentiment_satisfied"
          [title]="(status() === 'Open' ? 'recovery.emptyOpen' : 'recovery.emptyResolved') | transloco"
        />
      } @else {
        <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="recovery-cases">
          @for (item of cases.value(); track item.id) {
            <li>
              <a
                class="flex flex-wrap items-center gap-3 rounded-hos-md border border-hos-border bg-hos-surface px-4 py-3 text-inherit no-underline hover:bg-hos-surface-hover"
                [routerLink]="['/recovery', item.id]"
                [attr.data-room]="item.roomNumber"
              >
                <span class="data-text text-hos-lg font-semibold">{{ item.roomNumber ?? '–' }}</span>
                <span class="status-inline text-hos-sm font-medium" [class.text-hos-danger]="item.status === 'Open'">
                  <hos-icon name="crisis_alert" size="sm" variant="status" />
                  {{ 'recovery.score' | transloco: { score: item.score } }}
                </span>
                <span class="min-w-0 flex-1 text-hos-sm">
                  @for (group of signalGroups(item); track group.kind; let last = $last) {
                    {{ 'recovery.signals.' + group.kind | transloco }}{{ group.count > 1 ? ' ×' + group.count : ''
                    }}{{ last ? '' : ' · ' }}
                  }
                </span>
                <span class="text-hos-sm text-hos-text-secondary">{{ time(item.openedAt) }}</span>
              </a>
            </li>
          }
        </ul>
      }
    </div>
  `,
})
export class RecoveryCasesPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly language = inject(LanguageService);
  private readonly businessDay = inject(BusinessDayStore);

  protected readonly status = signal<'Open' | 'Resolved'>('Open');

  protected readonly cases = resource({
    params: () => ({ key: this.auth.contextKey(), status: this.status() }),
    loader: ({ params }) => this.api.invoke(listRecoveryCases, { status: params.status }),
  });

  protected signalGroups(item: RecoveryCaseResponse): { kind: string; count: number }[] {
    return signalGroups(item);
  }

  protected time(instant: string): string {
    return `${formatDate(isoDateIn(instant, this.businessDay.timeZoneId()), this.language.current(), { year: false })} ${formatTime(instant, this.language.current(), this.businessDay.timeZoneId())}`;
  }
}
