import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@hos/shared/i18n';
import { IconComponent } from '../icon/icon.component';

/** What created a request, task or work order (task 5.5): an automation run, with its rule when known. */
export interface AutomationOriginView {
  readonly executionId: string;
  readonly ruleName?: string | null;
  readonly ruleVersion?: number | null;
}

/**
 * "Created by automation “<rule>” (v3)" (task 5.5, automation-engine.md §6): on requests, tasks and work orders a rule
 * created. Whoever may manage automations opens the run (`/automations/executions/:id`); everybody else reads the label.
 * The text keys live in the app's translations: `automationOrigin.*`.
 */
@Component({
  selector: 'hos-automation-origin',
  imports: [RouterLink, TranslocoPipe, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'inline-flex' },
  template: `
    @let current = origin();
    <span
      class="inline-flex items-center gap-1 rounded-hos-sm border border-hos-border px-1.5 text-hos-xs leading-5 text-hos-text-secondary"
      data-testid="automation-origin"
    >
      <hos-icon name="bolt" size="sm" />
      @if (canOpen()) {
        <a [routerLink]="['/automations/executions', current.executionId]">{{ key() | transloco: params() }}</a>
      } @else {
        <span>{{ key() | transloco: params() }}</span>
      }
    </span>
  `,
})
export class AutomationOriginComponent {
  readonly origin = input.required<AutomationOriginView>();
  /** The viewer may open automation runs (`automations.manage`). */
  readonly canOpen = input(false);

  protected readonly key = computed(() =>
    this.origin().ruleName ? 'automationOrigin.named' : 'automationOrigin.unnamed',
  );
  protected readonly params = computed(() => ({
    rule: this.origin().ruleName ?? '',
    version: this.origin().ruleVersion ?? '',
  }));
}
