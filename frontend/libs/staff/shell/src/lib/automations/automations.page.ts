import { ChangeDetectionStrategy, Component, inject, resource, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  Api,
  getAutomationCatalog,
  listAutomationRules,
  RuleResponse,
  setAutomationRuleEnabled,
} from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import {
  EmptyStateComponent,
  IconComponent,
  LoadErrorComponent,
  MatButton,
  MatProgressBar,
  MatSnackBar,
} from '@hos/shared/ui';
import { readProblem } from '@hos/shared/util';
import { triggerKey } from './automation-model';

/**
 * Automations (task 5.3; `automations.manage`): the property's rules — what starts each one, on or off, whose
 * permissions it acts with — the shipped templates to start from, and the run history. Switching a rule on checks
 * again that it starts neither itself nor a loop with the others (AU8) and makes the manager its owner (AU9).
 */
@Component({
  selector: 'hos-automations-page',
  imports: [
    RouterLink,
    TranslocoPipe,
    IconComponent,
    LoadErrorComponent,
    EmptyStateComponent,
    MatButton,
    MatProgressBar,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-5xl flex-col gap-6 p-4 md:p-6">
      <header class="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h1 class="m-0 text-hos-2xl font-semibold">{{ 'automations.title' | transloco }}</h1>
          <p class="mt-1 mb-0 max-w-2xl text-hos-sm text-hos-text-secondary">
            {{ 'automations.subtitle' | transloco }}
          </p>
        </div>
        <div class="flex flex-wrap gap-2">
          <a mat-button routerLink="/automations/executions">
            <hos-icon matButtonIcon name="history" size="sm" class="me-1" />{{ 'automations.history' | transloco }}
          </a>
          <a mat-flat-button routerLink="/automations/new">
            <hos-icon matButtonIcon name="add" size="sm" class="me-1" />{{ 'automations.newRule' | transloco }}
          </a>
        </div>
      </header>

      <section class="flex flex-col gap-3" aria-labelledby="rules">
        <h2 id="rules" class="m-0 text-hos-lg font-semibold">{{ 'automations.rules' | transloco }}</h2>
        @if (rules.error() && !rules.hasValue()) {
          <hos-load-error [message]="'automations.loadFailed' | transloco" (retry)="rules.reload()" />
        } @else if (!rules.hasValue()) {
          <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
        } @else if (rules.value()!.length === 0) {
          <hos-empty-state
            icon="bolt"
            [title]="'automations.empty.title' | transloco"
            [description]="'automations.empty.description' | transloco"
          />
        } @else {
          <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="automation-rules">
            @for (rule of rules.value()!; track rule.id) {
              <li
                class="flex flex-wrap items-center gap-3 rounded-hos-md border border-hos-border bg-hos-surface px-4 py-3"
              >
                <hos-icon
                  [name]="rule.isEnabled ? 'bolt' : 'pause_circle'"
                  size="sm"
                  [class]="rule.isEnabled ? 'text-hos-success' : 'text-hos-text-muted'"
                />
                <div class="min-w-0 flex-1">
                  <a class="font-medium" [routerLink]="['/automations', rule.id]">{{ rule.name }}</a>
                  <p class="m-0 text-hos-sm text-hos-text-secondary">
                    {{ 'automations.when' | transloco: { trigger: (triggerKey(rule.trigger) | transloco) } }}
                    ·
                    {{
                      (rule.ownerName ? 'automations.actsAs' : 'automations.noOwner')
                        | transloco: { name: rule.ownerName ?? '' }
                    }}
                  </p>
                </div>
                <span class="text-hos-sm" [class.text-hos-success]="rule.isEnabled">
                  {{ (rule.isEnabled ? 'automations.on' : 'automations.off') | transloco }}
                </span>
                <button mat-button type="button" [disabled]="busy() === rule.id" (click)="toggle(rule)">
                  {{ (rule.isEnabled ? 'automations.switchOff' : 'automations.switchOn') | transloco }}
                </button>
              </li>
            }
          </ul>
        }
      </section>

      <section class="flex flex-col gap-3" aria-labelledby="templates">
        <h2 id="templates" class="m-0 text-hos-lg font-semibold">{{ 'automations.templatesTitle' | transloco }}</h2>
        <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'automations.templatesHint' | transloco }}</p>
        @if (catalog.hasValue()) {
          <ul class="m-0 grid list-none grid-cols-1 gap-3 p-0 md:grid-cols-2" data-testid="automation-templates">
            @for (template of catalog.value()!.templates; track template.key) {
              <li class="flex flex-col gap-2 rounded-hos-md border border-hos-border bg-hos-surface p-4">
                <span class="font-medium">{{ 'automations.templates.' + template.key + '.name' | transloco }}</span>
                <span class="flex-1 text-hos-sm text-hos-text-secondary">{{
                  'automations.templates.' + template.key + '.description' | transloco
                }}</span>
                <div>
                  <a mat-button [routerLink]="['/automations/new']" [queryParams]="{ template: template.key }">
                    {{ 'automations.useTemplate' | transloco }}
                  </a>
                </div>
              </li>
            }
          </ul>
        }
      </section>
    </div>
  `,
})
export class AutomationsPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);

  protected readonly triggerKey = triggerKey;
  protected readonly busy = signal<string | null>(null);

  protected readonly rules = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(listAutomationRules),
  });

  protected readonly catalog = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(getAutomationCatalog),
  });

  protected async toggle(rule: RuleResponse): Promise<void> {
    this.busy.set(rule.id);
    try {
      await this.api.invoke(setAutomationRuleEnabled, {
        id: rule.id,
        body: { isEnabled: !rule.isEnabled, rowVersion: rule.rowVersion },
      });
      this.snackBar.open(
        this.transloco.translate(rule.isEnabled ? 'automations.switchedOff' : 'automations.switchedOn'),
        undefined,
        {
          duration: 3000,
        },
      );
    } catch (error) {
      const problem = readProblem(error);
      const key =
        problem?.code === 'automation.rule_cycle'
          ? 'automations.errors.cycle'
          : problem?.code === 'automation.action_not_permitted'
            ? 'automations.errors.notPermittedSummary'
            : problem?.code === 'automation.rule_triggers_itself'
              ? 'automations.errors.triggersItself'
              : problem?.code === 'automation.rule_changed'
                ? 'automations.errors.changed'
                : 'automations.errors.failed';
      this.snackBar.open(this.transloco.translate(key), undefined, { duration: 6000 });
    } finally {
      this.busy.set(null);
      this.rules.reload();
    }
  }
}
