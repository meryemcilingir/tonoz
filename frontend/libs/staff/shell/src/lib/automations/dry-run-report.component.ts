import { ChangeDetectionStrategy, Component, computed, inject, input, signal } from '@angular/core';
import { DryRunResponse, DryRunSample, TimelineEntryResponse } from '@hos/shared/api-client';
import { LanguageService, TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import { MatButton } from '@hos/shared/ui';
import { formatDate, formatTime, isoDateIn } from '@hos/shared/util';
import { summaryKey, summaryParams } from '@hos/staff/feature-operations';

interface Bar {
  readonly date: string;
  readonly label: string;
  readonly matches: number;
  /** Height in percent of the tallest day (a day without matches keeps a 2px baseline tick). */
  readonly height: number;
}

/**
 * The dry-run report (task 5.4, AU5): how often the rule would have started in the last 30 days, a bar per day in the
 * property's time zone (one series: the title names it; each bar tells its day and count on hover and to screen
 * readers; a table view holds the same numbers), the actions it would have run and up to ten samples as the Ops Timeline
 * wrote them. Nothing in it was carried out.
 */
@Component({
  selector: 'hos-dry-run-report',
  imports: [TranslocoPipe, MatButton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block' },
  template: `
    @let report = result();
    <section
      class="flex flex-col gap-3 rounded-hos-md border border-hos-border bg-hos-surface p-4"
      aria-labelledby="dry-run-title"
      data-testid="dry-run"
    >
      <h3 id="dry-run-title" class="m-0 text-hos-base font-semibold">
        {{ 'automations.dryRun.title' | transloco: { days: report.days } }}
      </h3>
      <p class="m-0 text-hos-sm">
        {{
          'automations.dryRun.summary'
            | transloco: { matches: report.matches, considered: report.considered, actions: report.estimatedActions }
        }}
      </p>
      <p class="m-0 text-hos-xs text-hos-text-secondary">{{ 'automations.dryRun.nothingDone' | transloco }}</p>
      @if (report.usesCurrentValues) {
        <p class="m-0 text-hos-xs text-hos-text-secondary">{{ 'automations.dryRun.currentValues' | transloco }}</p>
      }
      @if (report.conditionErrors > 0) {
        <p class="m-0 text-hos-xs text-hos-warning">
          {{ 'automations.dryRun.errors' | transloco: { count: report.conditionErrors } }}
        </p>
      }
      @if (report.truncated) {
        <p class="m-0 text-hos-xs text-hos-text-secondary">
          {{ 'automations.dryRun.truncated' | transloco: { count: report.considered } }}
        </p>
      }

      @if (!table()) {
        <figure class="m-0 flex flex-col gap-1">
          <figcaption class="text-hos-xs text-hos-text-secondary">
            {{ 'automations.dryRun.perDay' | transloco }}
          </figcaption>
          <div class="flex h-28 items-end gap-[2px] border-b border-hos-border" role="list">
            @for (bar of bars(); track bar.date) {
              <div
                role="listitem"
                class="group relative flex h-full flex-1 items-end"
                [attr.aria-label]="'automations.dryRun.bar' | transloco: { day: bar.label, count: bar.matches }"
                [title]="'automations.dryRun.bar' | transloco: { day: bar.label, count: bar.matches }"
              >
                <div
                  class="w-full rounded-t-[4px]"
                  [class.bg-hos-accent]="bar.matches > 0"
                  [class.bg-hos-border]="bar.matches === 0"
                  [style.height]="bar.matches > 0 ? bar.height + '%' : '2px'"
                ></div>
              </div>
            }
          </div>
          <div class="flex justify-between text-hos-xs text-hos-text-muted">
            <span>{{ bars()[0]?.label }}</span>
            <span>{{ bars().at(-1)?.label }}</span>
          </div>
        </figure>
      } @else {
        <table class="w-full text-hos-sm">
          <thead>
            <tr>
              <th class="text-start font-medium">{{ 'automations.dryRun.day' | transloco }}</th>
              <th class="text-end font-medium">{{ 'automations.dryRun.matchesColumn' | transloco }}</th>
            </tr>
          </thead>
          <tbody>
            @for (bar of bars(); track bar.date) {
              @if (bar.matches > 0) {
                <tr>
                  <td>{{ bar.label }}</td>
                  <td class="data-text text-end">{{ bar.matches }}</td>
                </tr>
              }
            }
          </tbody>
        </table>
      }
      <div>
        <button mat-button type="button" (click)="table.set(!table())">
          {{ (table() ? 'automations.dryRun.showChart' : 'automations.dryRun.showTable') | transloco }}
        </button>
      </div>

      @if (report.samples.length) {
        <h4 class="m-0 text-hos-sm font-semibold">{{ 'automations.dryRun.samples' | transloco }}</h4>
        <ol class="m-0 flex list-none flex-col gap-1 p-0 text-hos-sm">
          @for (sample of report.samples; track sample.eventId) {
            <li class="flex gap-2">
              <time class="data-text shrink-0 text-hos-text-secondary" [attr.datetime]="sample.occurredAt">{{
                when(sample)
              }}</time>
              <span>{{ text(sample) }}</span>
            </li>
          }
        </ol>
      }
    </section>
  `,
})
export class DryRunReportComponent {
  readonly result = input.required<DryRunResponse>();
  /** The property's time zone; `null` = the browser's. */
  readonly timeZone = input<string | null>(null);

  private readonly languages = inject(LanguageService);
  private readonly transloco = inject(TranslocoService);
  protected readonly table = signal(false);

  /** One bar per day of the window, oldest first, days without matches included. */
  protected readonly bars = computed<Bar[]>(() => {
    const report = this.result();
    const counts = new Map(report.perDay.map((day) => [day.date, day.matches]));
    const max = Math.max(1, ...report.perDay.map((day) => day.matches));
    const today = isoDateIn(new Date(), this.timeZone());
    const language = this.languages.current();
    return Array.from({ length: report.days }, (_, index) => {
      const date = addDays(today, index - report.days + 1);
      const matches = counts.get(date) ?? 0;
      return {
        date,
        matches,
        label: formatDate(date, language, { year: false }),
        height: Math.max(4, (matches / max) * 100),
      };
    });
  });

  protected when(sample: DryRunSample): string {
    const language = this.languages.current();
    return `${formatDate(isoDateIn(sample.occurredAt, this.timeZone()), language, { year: false })} ${formatTime(sample.occurredAt, language, this.timeZone())}`;
  }

  /** The sample as the Ops Timeline wrote it. */
  protected text(sample: DryRunSample): string {
    const [, module = '', ...rest] = sample.summaryKey.split('.');
    const entry = {
      sequence: 0,
      eventId: sample.eventId,
      type: `${module}.${rest.join('.')}`,
      module,
      summaryKey: sample.summaryKey,
      summaryArgs: { ...sample.summaryArgs, ...(sample.roomNumber ? { room: sample.roomNumber } : {}) },
      actorType: 'System',
      occurredAt: sample.occurredAt,
    } as unknown as TimelineEntryResponse;
    return this.transloco.translate(
      summaryKey(entry),
      summaryParams(entry, this.languages.current(), (key) => this.transloco.translate(key)),
    );
  }
}

function addDays(isoDate: string, days: number): string {
  const date = new Date(`${isoDate}T00:00:00Z`);
  date.setUTCDate(date.getUTCDate() + days);
  return date.toISOString().slice(0, 10);
}
