import { ChangeDetectionStrategy, Component, inject, input } from '@angular/core';
import { TimelineEntryResponse } from '@hos/shared/api-client';
import { LanguageService, TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import { IconComponent, LiveHighlightDirective, type IconName } from '@hos/shared/ui';
import { formatDate, formatTime, isoDateIn } from '@hos/shared/util';
import { entryIcon, isCritical, summaryKey, summaryParams } from './timeline-summary';

/**
 * Timeline entries, newest first: time in the property's time zone, an icon per event, the translated summary. With
 * `groupByDay`, a date heading separates the days. Entries that arrived live are highlighted once; what an automation
 * caused is marked as such (task 5.4a).
 */
@Component({
  selector: 'hos-timeline-list',
  imports: [TranslocoPipe, IconComponent, LiveHighlightDirective],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block' },
  template: `
    <ol class="m-0 list-none p-0" [attr.aria-label]="label()">
      @for (entry of entries(); track entry.sequence; let index = $index) {
        @if (groupByDay() && dayChanged(index)) {
          <li
            class="sticky top-0 z-(--z-sticky) bg-hos-surface pt-3 pb-1 text-hos-xs font-medium tracking-wider text-hos-text-muted uppercase"
          >
            {{ day(entry) }}
          </li>
        }
        <li
          class="flex items-start gap-3 rounded-hos-sm px-1 py-1.5 text-hos-sm"
          [attr.data-type]="entry.type"
          [hosLiveHighlight]="fresh().includes(entry.sequence) ? 1 : 0"
          [hosLiveHighlightOnCreate]="true"
        >
          <time
            class="data-text shrink-0 rounded-hos-sm border border-hos-border bg-hos-surface-subtle px-1.5 text-hos-xs leading-5 text-hos-text-secondary"
            [attr.datetime]="entry.occurredAt"
            >{{ time(entry) }}</time
          >
          <hos-icon
            [name]="icon(entry)"
            size="sm"
            [variant]="critical(entry) ? 'critical' : 'status'"
            class="mt-0.5"
            [class]="critical(entry) ? 'text-hos-danger' : 'text-hos-text-secondary'"
          />
          <span class="min-w-0 flex-1">{{ key(entry) | transloco: params(entry) }}</span>
          @if (entry.actorType === 'Automation' && entry.module !== 'automation') {
            <span
              class="inline-flex shrink-0 items-center gap-1 rounded-hos-sm border border-hos-border px-1.5 text-hos-xs leading-5 text-hos-text-secondary"
            >
              <hos-icon name="bolt" size="sm" />{{ 'opsTimeline.byAutomation' | transloco }}
            </span>
          }
        </li>
      }
    </ol>
  `,
})
export class TimelineListComponent {
  readonly entries = input.required<readonly TimelineEntryResponse[]>();
  /** The property's time zone (times and day headings); `null` = the browser's. */
  readonly timeZone = input<string | null>(null);
  readonly groupByDay = input(false);
  readonly fresh = input<readonly number[]>([]);
  readonly label = input<string | null>(null);

  private readonly languages = inject(LanguageService);
  private readonly transloco = inject(TranslocoService);

  protected time(entry: TimelineEntryResponse): string {
    return formatTime(entry.occurredAt, this.languages.current(), this.timeZone());
  }

  protected day(entry: TimelineEntryResponse): string {
    return formatDate(isoDateIn(entry.occurredAt, this.timeZone()), this.languages.current(), { weekday: true });
  }

  protected dayChanged(index: number): boolean {
    const entries = this.entries();
    const current = entries[index];
    const previous = entries[index - 1];
    return (
      !!current &&
      (!previous || isoDateIn(previous.occurredAt, this.timeZone()) !== isoDateIn(current.occurredAt, this.timeZone()))
    );
  }

  protected key(entry: TimelineEntryResponse): string {
    return summaryKey(entry);
  }

  protected params(entry: TimelineEntryResponse): Record<string, string> {
    return summaryParams(entry, this.languages.current(), (key) => this.transloco.translate(key));
  }

  protected icon(entry: TimelineEntryResponse): IconName {
    return entryIcon(entry);
  }

  protected critical(entry: TimelineEntryResponse): boolean {
    return isCritical(entry);
  }
}
