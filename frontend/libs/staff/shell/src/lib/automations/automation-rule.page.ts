import { ChangeDetectionStrategy, Component, computed, effect, inject, input, resource, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import {
  ActionView,
  Api,
  CatalogResponse,
  createAutomationRule,
  deleteAutomationRule,
  dryRunAutomationRule,
  DryRunResponse,
  getAutomationCatalog,
  getAutomationRule,
  RuleResponse,
  updateAutomationRule,
} from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { LanguageService, TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import {
  IconComponent,
  LoadErrorComponent,
  MatButton,
  MatFormField,
  MatHint,
  MatIconButton,
  MatInput,
  MatLabel,
  MatOption,
  MatProgressBar,
  MatSelect,
  MatSnackBar,
} from '@hos/shared/ui';
import { formatDate, readProblem } from '@hos/shared/util';
import {
  ActionDraft,
  actionsFor,
  comparisons,
  EMPTY_GROUP,
  emptyDraft,
  fromActionsJson,
  fromConditionsJson,
  GroupDraft,
  missing,
  RuleDraft,
  toActionsJson,
  toConditionsJson,
  triggerKey,
  triggerOf,
  valueKey,
} from './automation-model';
import { ConditionGroupComponent } from './condition-group.component';
import { DryRunReportComponent } from './dry-run-report.component';
import { BusinessDayStore } from '@hos/staff/data-access-operations';

/** What the server refused, in the hotel user's words (no codes on screen). */
interface SaveProblem {
  readonly key: string;
  readonly rules?: readonly string[];
  readonly actions?: readonly number[];
}

/**
 * The rule builder (task 5.3, ADR-0035; `automations.manage`): "when <trigger> and <conditions> then <actions>". The
 * form offers only what the catalog allows for the chosen trigger — its fields, the operators of each field's type, the
 * actions whose subject the event has, and only actions the manager may do themselves (AU6). New rules start from
 * scratch or from a template (`?template=`); saving makes the manager the rule's owner (AU9) and a new version (AU4).
 */
@Component({
  selector: 'hos-automation-rule-page',
  imports: [
    RouterLink,
    TranslocoPipe,
    IconComponent,
    LoadErrorComponent,
    MatButton,
    MatIconButton,
    MatFormField,
    MatLabel,
    MatHint,
    MatInput,
    MatSelect,
    MatOption,
    MatProgressBar,
    ConditionGroupComponent,
    DryRunReportComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-4xl flex-col gap-6 p-4 md:p-6">
      <header class="flex flex-wrap items-start justify-between gap-3">
        <div>
          <a routerLink="/automations" class="text-hos-sm text-hos-text-secondary">{{
            'automations.title' | transloco
          }}</a>
          <h1 class="m-0 text-hos-2xl font-semibold">
            {{ (id() ? 'automations.builder.editTitle' : 'automations.builder.newTitle') | transloco }}
          </h1>
          @if (rule.value(); as current) {
            <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">
              {{
                (current.ownerName ? 'automations.builder.owner' : 'automations.builder.formerOwner')
                  | transloco: { name: current.ownerName ?? '', version: current.version }
              }}
            </p>
          }
        </div>
        @if (id()) {
          <a mat-button [routerLink]="['/automations/executions']" [queryParams]="{ rule: id() }">
            <hos-icon matButtonIcon name="history" size="sm" class="me-1" />{{ 'automations.history' | transloco }}
          </a>
        }
      </header>

      @if (catalog.error() || rule.error()) {
        <hos-load-error [message]="'automations.loadFailed' | transloco" (retry)="reload()" />
      } @else if (!catalog.hasValue() || !draft()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else {
        <form class="flex flex-col gap-5" (submit)="$event.preventDefault(); save()" data-testid="automation-builder">
          <mat-form-field>
            <mat-label>{{ 'automations.builder.name' | transloco }}</mat-label>
            <input
              matInput
              name="name"
              required
              [attr.maxlength]="catalog.value()!.limits.maxNameLength"
              [value]="draft()!.name"
              (input)="edit({ name: text($event) })"
            />
          </mat-form-field>

          <section class="flex flex-col gap-2" aria-labelledby="when">
            <h2 id="when" class="m-0 text-hos-lg font-semibold">{{ 'automations.builder.when' | transloco }}</h2>
            <mat-form-field>
              <mat-label>{{ 'automations.builder.trigger' | transloco }}</mat-label>
              <mat-select [value]="draft()!.trigger" (valueChange)="setTrigger($event)" data-testid="trigger">
                @for (trigger of catalog.value()!.triggers; track trigger.eventType) {
                  <mat-option [value]="trigger.eventType">{{ triggerKey(trigger.eventType) | transloco }}</mat-option>
                }
              </mat-select>
              <mat-hint>{{ 'automations.builder.triggerHint' | transloco }}</mat-hint>
            </mat-form-field>
          </section>

          @if (draft()!.trigger) {
            <section class="flex flex-col gap-2" aria-labelledby="if">
              <h2 id="if" class="m-0 text-hos-lg font-semibold">{{ 'automations.builder.if' | transloco }}</h2>
              <hos-condition-group
                [catalog]="catalog.value()!"
                [trigger]="draft()!.trigger"
                [group]="draft()!.conditions"
                [canAdd]="conditionCount() < catalog.value()!.limits.maxComparisons"
                (changed)="setConditions($event)"
              />
              @if (usesCurrentValues()) {
                <p class="m-0 text-hos-xs text-hos-text-secondary">
                  {{ 'automations.builder.enrichmentHint' | transloco }}
                </p>
              }
            </section>

            <section class="flex flex-col gap-3" aria-labelledby="then">
              <h2 id="then" class="m-0 text-hos-lg font-semibold">{{ 'automations.builder.then' | transloco }}</h2>
              @for (action of draft()!.actions; track $index; let index = $index) {
                <div
                  class="flex flex-col gap-2 rounded-hos-md border p-3"
                  [class.border-hos-danger]="refusedActions().includes(index)"
                  [class.border-hos-border]="!refusedActions().includes(index)"
                  [attr.data-testid]="'action-' + index"
                >
                  <div class="flex items-center justify-between gap-2">
                    <span class="font-medium">{{ 'automations.actions.' + action.type + '.label' | transloco }}</span>
                    <button
                      mat-icon-button
                      type="button"
                      [attr.aria-label]="'automations.builder.removeAction' | transloco"
                      (click)="removeAction(index)"
                    >
                      <hos-icon name="delete" size="sm" />
                    </button>
                  </div>
                  @if (refusedActions().includes(index)) {
                    <p class="m-0 text-hos-sm text-hos-danger" role="alert">
                      {{ 'automations.errors.notPermitted' | transloco }}
                    </p>
                  }
                  <div class="flex flex-wrap gap-2">
                    @for (parameter of actionView(action.type)?.parameters ?? []; track parameter.name) {
                      @if (parameter.type === 'enum') {
                        <mat-form-field class="w-56" subscriptSizing="dynamic">
                          <mat-label>{{ 'automations.parameters.' + parameter.name | transloco }}</mat-label>
                          <mat-select
                            [value]="action.params[parameter.name] ?? ''"
                            (valueChange)="setParam(index, parameter.name, $event)"
                          >
                            @for (value of parameter.values ?? []; track value) {
                              <mat-option [value]="value">{{ valueKey(value) | transloco }}</mat-option>
                            }
                          </mat-select>
                        </mat-form-field>
                      } @else {
                        <mat-form-field class="min-w-64 flex-1" subscriptSizing="dynamic">
                          <mat-label
                            >{{ 'automations.parameters.' + parameter.name | transloco
                            }}{{
                              parameter.required ? '' : ' (' + ('automations.builder.optional' | transloco) + ')'
                            }}</mat-label
                          >
                          <input
                            matInput
                            [attr.maxlength]="parameter.maxLength"
                            [value]="action.params[parameter.name] ?? ''"
                            (input)="setParam(index, parameter.name, text($event))"
                          />
                        </mat-form-field>
                      }
                    }
                  </div>
                  <label class="flex items-center gap-2 text-hos-sm">
                    <input
                      type="checkbox"
                      [checked]="action.stopOnFailure"
                      (change)="setStop(index, checked($event))"
                    />
                    {{ 'automations.builder.stopOnFailure' | transloco }}
                  </label>
                </div>
              }
              @if (draft()!.actions.length < catalog.value()!.limits.maxActions) {
                <mat-form-field class="w-80" subscriptSizing="dynamic">
                  <mat-label>{{ 'automations.builder.addAction' | transloco }}</mat-label>
                  <mat-select [value]="null" (valueChange)="addAction($event)" data-testid="add-action">
                    @for (action of availableActions(); track action.type) {
                      <mat-option [value]="action.type" [disabled]="!action.permitted">
                        {{ 'automations.actions.' + action.type + '.label' | transloco }}
                        @if (!action.permitted) {
                          — {{ 'automations.builder.notYours' | transloco }}
                        }
                      </mat-option>
                    }
                  </mat-select>
                </mat-form-field>
              }
            </section>
          }

          <label class="flex items-center gap-2">
            <input type="checkbox" [checked]="draft()!.enabled" (change)="edit({ enabled: checked($event) })" />
            {{ 'automations.builder.enabled' | transloco }}
          </label>

          @if (canDryRun() && draft()!.trigger) {
            <div class="flex flex-col gap-2">
              <div>
                <button
                  mat-stroked-button
                  type="button"
                  [disabled]="testing()"
                  (click)="dryRun()"
                  data-testid="dry-run-button"
                >
                  <hos-icon matButtonIcon name="science" size="sm" class="me-1" />{{
                    (testing() ? 'automations.dryRun.running' : 'automations.dryRun.button') | transloco
                  }}
                </button>
              </div>
              @if (dryRunFailed()) {
                <p class="m-0 text-hos-sm text-hos-danger" role="alert">
                  {{ 'automations.dryRun.failed' | transloco }}
                </p>
              }
              @if (dryRunResult(); as result) {
                <hos-dry-run-report [result]="result" [timeZone]="businessDay.timeZoneId()" />
              }
            </div>
          }

          @if (problem(); as current) {
            <div class="critical-status flex flex-col gap-1 px-4 py-3 text-hos-sm" role="alert">
              <span>{{ current.key | transloco }}</span>
              @if (current.rules?.length) {
                <span>{{ 'automations.errors.cycleWith' | transloco: { rules: current.rules!.join(', ') } }}</span>
              }
            </div>
          }
          @if (blocking().length) {
            <ul class="m-0 ps-5 text-hos-sm text-hos-text-secondary">
              @for (reason of blocking(); track reason) {
                <li>{{ reason | transloco }}</li>
              }
            </ul>
          }

          <div class="flex flex-wrap gap-2">
            <button mat-flat-button type="submit" [disabled]="busy() || blocking().length > 0">
              {{ 'common.save' | transloco }}
            </button>
            @if (id()) {
              @if (confirmingDelete()) {
                <span class="self-center text-hos-sm">{{ 'automations.builder.deleteConfirm' | transloco }}</span>
                <button mat-button type="button" [disabled]="busy()" (click)="remove()">
                  {{ 'automations.builder.deleteYes' | transloco }}
                </button>
                <button mat-button type="button" (click)="confirmingDelete.set(false)">
                  {{ 'common.cancel' | transloco }}
                </button>
              } @else {
                <button mat-button type="button" [disabled]="busy()" (click)="confirmingDelete.set(true)">
                  <hos-icon matButtonIcon name="delete" size="sm" class="me-1" />{{
                    'automations.builder.delete' | transloco
                  }}
                </button>
              }
            }
          </div>
        </form>

        @if (rule.value()?.versions?.length) {
          <section class="flex flex-col gap-2" aria-labelledby="versions">
            <h2 id="versions" class="m-0 text-hos-lg font-semibold">
              {{ 'automations.builder.versions' | transloco }}
            </h2>
            <ol class="m-0 flex list-none flex-col gap-1 p-0 text-hos-sm">
              @for (version of rule.value()!.versions!; track version.version) {
                <li class="flex flex-wrap gap-2">
                  <span class="font-medium">{{
                    'automations.builder.version' | transloco: { version: version.version }
                  }}</span>
                  <span class="text-hos-text-secondary">{{ day(version.savedAt) }}</span>
                  <span class="text-hos-text-secondary">{{
                    version.savedByName ?? ('automations.builder.formerManager' | transloco)
                  }}</span>
                  <span>{{ (version.isEnabled ? 'automations.on' : 'automations.off') | transloco }}</span>
                </li>
              }
            </ol>
          </section>
        }
      }
    </div>
  `,
})
export class AutomationRulePage {
  /** Route parameter: the rule's id; absent for a new rule. */
  readonly id = input<string | undefined>(undefined);
  /** Query parameter of a new rule: the template to start from. */
  readonly template = input<string | undefined>(undefined);

  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);
  private readonly languages = inject(LanguageService);

  protected readonly triggerKey = triggerKey;
  protected readonly valueKey = valueKey;
  protected readonly busy = signal(false);
  protected readonly draft = signal<RuleDraft | null>(null);
  protected readonly problem = signal<SaveProblem | null>(null);
  protected readonly confirmingDelete = signal(false);
  protected readonly testing = signal(false);
  protected readonly dryRunResult = signal<DryRunResponse | null>(null);
  protected readonly dryRunFailed = signal(false);
  protected readonly businessDay = inject(BusinessDayStore);
  protected readonly canDryRun = computed(() => this.auth.permissionSet().has('automations.dry-run'));

  protected readonly catalog = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(getAutomationCatalog),
  });

  protected readonly rule = resource({
    params: () => ({ context: this.auth.contextKey(), id: this.id() }),
    loader: ({ params }) =>
      params.id ? this.api.invoke(getAutomationRule, { id: params.id }) : Promise.resolve(undefined),
  });

  protected readonly conditionCount = computed(() => comparisons(this.draft()?.conditions ?? EMPTY_GROUP).length);
  protected readonly availableActions = computed(() => {
    const catalog = this.catalog.value();
    const trigger = this.draft()?.trigger;
    return catalog && trigger ? actionsFor(catalog, trigger) : [];
  });
  protected readonly blocking = computed(() => {
    const catalog = this.catalog.value();
    const draft = this.draft();
    return catalog && draft ? missing(catalog, draft) : [];
  });
  protected readonly usesCurrentValues = computed(() => {
    const catalog = this.catalog.value();
    const draft = this.draft();
    if (!catalog || !draft) {
      return false;
    }
    const fields = triggerOf(catalog, draft.trigger)?.fields ?? [];
    return comparisons(draft.conditions).some(
      (item) => fields.find((field) => field.name === item.field)?.source === 'enrichment',
    );
  });
  protected readonly refusedActions = computed(() => this.problem()?.actions ?? []);

  constructor() {
    effect(() => {
      const catalog = this.catalog.value();
      if (!catalog || this.rule.isLoading()) {
        return;
      }
      const rule = this.rule.value();
      this.draft.set(rule ? fromRule(rule) : this.fromTemplate(catalog));
    });
  }

  protected reload(): void {
    this.catalog.reload();
    this.rule.reload();
  }

  protected text(event: Event): string {
    return (event.target as HTMLInputElement).value;
  }

  protected checked(event: Event): boolean {
    return (event.target as HTMLInputElement).checked;
  }

  protected day(instant: string): string {
    return formatDate(instant.slice(0, 10), this.languages.current());
  }

  protected actionView(type: string): ActionView | undefined {
    return this.catalog.value()?.actions.find((action) => action.type === type);
  }

  /** AU5: what the draft would have done on the last 30 days of the Ops Timeline — nothing is carried out. */
  protected async dryRun(): Promise<void> {
    const catalog = this.catalog.value();
    const draft = this.draft();
    if (!catalog || !draft?.trigger) {
      return;
    }
    this.testing.set(true);
    this.dryRunFailed.set(false);
    try {
      const complete =
        missing(catalog, draft).filter((reason) => reason !== 'automations.builder.missing.name').length === 0;
      this.dryRunResult.set(
        await this.api.invoke(dryRunAutomationRule, {
          body: {
            trigger: draft.trigger,
            conditions: toConditionsJson(catalog, draft.trigger, draft.conditions),
            actions: complete ? toActionsJson(draft.actions) : null,
          },
        }),
      );
    } catch {
      this.dryRunResult.set(null);
      this.dryRunFailed.set(true);
    } finally {
      this.testing.set(false);
    }
  }

  protected edit(change: Partial<RuleDraft>): void {
    this.dryRunResult.set(null);
    this.problem.set(null);
    this.draft.update((draft) => (draft ? { ...draft, ...change } : draft));
  }

  /** Another trigger has other fields and subjects: conditions start again, actions it cannot carry are dropped. */
  protected setTrigger(trigger: string): void {
    const catalog = this.catalog.value();
    const allowed = new Set(catalog ? actionsFor(catalog, trigger).map((action) => action.type) : []);
    this.edit({
      trigger,
      conditions: EMPTY_GROUP,
      actions: (this.draft()?.actions ?? []).filter((action) => allowed.has(action.type)),
    });
  }

  protected setConditions(conditions: GroupDraft): void {
    this.edit({ conditions });
  }

  protected addAction(type: string | null): void {
    if (!type) {
      return;
    }
    const view = this.actionView(type);
    const params: Record<string, string> = {};
    for (const parameter of view?.parameters ?? []) {
      if (parameter.type === 'enum' && parameter.required) {
        params[parameter.name] = parameter.values?.[0] ?? '';
      }
    }
    this.edit({ actions: [...(this.draft()?.actions ?? []), { type, params, stopOnFailure: false }] });
  }

  protected removeAction(index: number): void {
    this.edit({ actions: (this.draft()?.actions ?? []).filter((_, position) => position !== index) });
  }

  protected setParam(index: number, name: string, value: string): void {
    this.updateAction(index, (action) => ({ ...action, params: { ...action.params, [name]: value } }));
  }

  protected setStop(index: number, stopOnFailure: boolean): void {
    this.updateAction(index, (action) => ({ ...action, stopOnFailure }));
  }

  protected async save(): Promise<void> {
    const catalog = this.catalog.value();
    const draft = this.draft();
    if (!catalog || !draft || missing(catalog, draft).length > 0) {
      return;
    }
    this.busy.set(true);
    this.problem.set(null);
    const body = {
      name: draft.name.trim(),
      trigger: draft.trigger,
      conditions: toConditionsJson(catalog, draft.trigger, draft.conditions),
      actions: toActionsJson(draft.actions),
      isEnabled: draft.enabled,
      rowVersion: this.rule.value()?.rowVersion ?? null,
    };
    try {
      const id = this.id();
      const saved = id
        ? await this.api.invoke(updateAutomationRule, { id, body })
        : await this.api.invoke(createAutomationRule, { body });
      this.snackBar.open(this.transloco.translate('automations.builder.saved'), undefined, { duration: 3000 });
      if (id) {
        this.rule.reload();
      } else {
        await this.router.navigate(['/automations', saved.id]);
      }
    } catch (error) {
      this.problem.set(problemOf(error));
    } finally {
      this.busy.set(false);
    }
  }

  protected async remove(): Promise<void> {
    const id = this.id();
    if (!id) {
      return;
    }
    this.busy.set(true);
    try {
      await this.api.invoke(deleteAutomationRule, { id });
      await this.router.navigate(['/automations']);
    } catch (error) {
      this.problem.set(problemOf(error));
    } finally {
      this.busy.set(false);
    }
  }

  private updateAction(index: number, change: (action: ActionDraft) => ActionDraft): void {
    this.edit({
      actions: (this.draft()?.actions ?? []).map((action, position) => (position === index ? change(action) : action)),
    });
  }

  /** A new rule: empty, or the chosen template with its name in the user's language (switched off until saved on purpose). */
  private fromTemplate(catalog: CatalogResponse): RuleDraft {
    const template = catalog.templates.find((candidate) => candidate.key === this.template());
    if (!template) {
      return emptyDraft();
    }
    const nameKey = `automations.templates.${template.key}.name`;
    const name = this.transloco.translate(nameKey);
    return {
      name: name && name !== nameKey ? name : template.name,
      trigger: template.trigger,
      enabled: false,
      conditions: fromConditionsJson(template.conditions),
      actions: fromActionsJson(template.actions),
    };
  }
}

function fromRule(rule: RuleResponse): RuleDraft {
  return {
    name: rule.name,
    trigger: rule.trigger,
    enabled: rule.isEnabled,
    conditions: fromConditionsJson(rule.conditions),
    actions: fromActionsJson(rule.actions),
  };
}

/** The server's refusal as words for the hotel user: AU6 per action, AU8 with the other rules' names, a conflict. */
function problemOf(error: unknown): SaveProblem {
  const problem = readProblem(error);
  const errors = problem?.errors ?? {};
  switch (problem?.code) {
    case 'automation.action_not_permitted':
      return {
        key: 'automations.errors.notPermittedSummary',
        actions: Object.keys(errors)
          .map((key) => /^actions\[(\d+)\]/.exec(key)?.[1])
          .filter((index): index is string => index !== undefined)
          .map(Number),
      };
    case 'automation.rule_triggers_itself':
      return { key: 'automations.errors.triggersItself' };
    case 'automation.rule_cycle':
      return { key: 'automations.errors.cycle', rules: errors['rules'] ?? [] };
    case 'automation.rule_changed':
      return { key: 'automations.errors.changed' };
    case 'automation.invalid_rule':
      return { key: 'automations.errors.invalid' };
    case 'automation.rule_not_found':
      return { key: 'automations.errors.notFound' };
    default:
      return { key: 'automations.errors.failed' };
  }
}
