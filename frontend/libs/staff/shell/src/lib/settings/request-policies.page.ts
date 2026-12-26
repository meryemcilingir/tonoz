import { ChangeDetectionStrategy, Component, computed, inject, resource, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, CategoryPolicyResponse, listCategoryPolicies, setCategoryPolicy } from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import {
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
} from '@hos/shared/ui';
import { problemCode } from '@hos/shared/util';

/** Permission to change where requests go and their SLA (task 3.3, `sla.policies.manage`). */
export const SLA_POLICIES_MANAGE = 'sla.policies.manage';

const DEPARTMENTS = ['Housekeeping', 'Maintenance', 'FrontOffice'] as const;

interface Draft {
  department: string;
  targetMinutes: number;
  level2AfterMinutes: number;
}

/**
 * SLA and routing (task 3.12; S1, S6): for each request category, which department takes it, how many minutes it may
 * take and when it goes up a level. Everyone with `sla.view` reads it; `sla.policies.manage` changes it. Early check-in
 * always goes to housekeeping (the room has to be ready), so its department is shown but not offered.
 */
@Component({
  selector: 'hos-request-policies-page',
  imports: [
    FormsModule,
    TranslocoPipe,
    IconComponent,
    LoadErrorComponent,
    MatButton,
    MatFormField,
    MatLabel,
    MatInput,
    MatSelect,
    MatOption,
    MatProgressBar,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-5xl flex-col gap-6 p-4 md:p-6">
      <header>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'settings.requests.title' | transloco }}</h1>
        <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'settings.requests.subtitle' | transloco }}</p>
      </header>

      @if (policies.error() && !policies.hasValue()) {
        <hos-load-error [message]="'settings.requests.loadFailed' | transloco" (retry)="policies.reload()" />
      } @else if (!policies.hasValue()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else {
        <ul class="m-0 flex list-none flex-col gap-3 p-0" data-testid="request-policies">
          @for (policy of policies.value(); track policy.category) {
            <li
              class="flex flex-col gap-3 rounded-hos-md border border-hos-border bg-hos-surface px-4 py-3"
              [attr.data-category]="policy.category"
            >
              <div class="flex flex-wrap items-baseline gap-2">
                <h2 class="m-0 text-hos-md font-semibold">
                  {{ 'guestRequests.category.' + policy.category | transloco }}
                </h2>
                <span class="text-hos-xs text-hos-text-secondary">
                  {{
                    (policy.guestCanRequest ? 'settings.requests.guestCanRequest' : 'settings.requests.staffOnly')
                      | transloco
                  }}
                </span>
                @if (policy.customised) {
                  <span class="status-inline text-hos-xs">
                    <hos-icon name="tune" size="sm" variant="status" />{{ 'settings.requests.customised' | transloco }}
                  </span>
                }
              </div>
              @if (canEdit()) {
                <form class="flex flex-wrap items-start gap-3" (ngSubmit)="save(policy)">
                  <mat-form-field class="w-48">
                    <mat-label>{{ 'settings.requests.department' | transloco }}</mat-label>
                    <mat-select
                      [name]="'department-' + policy.category"
                      [disabled]="policy.category === 'EarlyCheckIn'"
                      [ngModel]="draft(policy).department"
                      (ngModelChange)="edit(policy, { department: $event })"
                    >
                      @for (department of departments; track department) {
                        <mat-option [value]="department">{{
                          'guestRequests.department.' + department | transloco
                        }}</mat-option>
                      }
                    </mat-select>
                  </mat-form-field>
                  <mat-form-field class="w-40">
                    <mat-label>{{ 'settings.requests.target' | transloco }}</mat-label>
                    <input
                      matInput
                      type="number"
                      min="5"
                      max="1440"
                      required
                      [name]="'target-' + policy.category"
                      [ngModel]="draft(policy).targetMinutes"
                      (ngModelChange)="edit(policy, { targetMinutes: +$event })"
                    />
                  </mat-form-field>
                  <mat-form-field class="w-48">
                    <mat-label>{{ 'settings.requests.level2' | transloco }}</mat-label>
                    <input
                      matInput
                      type="number"
                      min="5"
                      max="1440"
                      required
                      [name]="'level2-' + policy.category"
                      [ngModel]="draft(policy).level2AfterMinutes"
                      (ngModelChange)="edit(policy, { level2AfterMinutes: +$event })"
                    />
                  </mat-form-field>
                  <button mat-flat-button type="submit" class="mt-2" [disabled]="busy() || !changed(policy)">
                    {{ 'settings.requests.save' | transloco }}
                  </button>
                </form>
              } @else {
                <p class="m-0 text-hos-sm">
                  {{
                    'settings.requests.summary'
                      | transloco
                        : {
                            department: 'guestRequests.department.' + policy.department | transloco,
                            target: policy.targetMinutes,
                            level2: policy.level2AfterMinutes,
                          }
                  }}
                </p>
              }
            </li>
          }
        </ul>
      }
    </div>
  `,
})
export class RequestPoliciesPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);

  protected readonly departments = DEPARTMENTS;
  protected readonly busy = signal(false);
  private readonly drafts = signal<Readonly<Record<string, Draft>>>({});

  protected readonly policies = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(listCategoryPolicies),
  });
  protected readonly canEdit = computed(() => this.auth.permissionSet().has(SLA_POLICIES_MANAGE));

  protected draft(policy: CategoryPolicyResponse): Draft {
    return (
      this.drafts()[policy.category] ?? {
        department: policy.department,
        targetMinutes: policy.targetMinutes,
        level2AfterMinutes: policy.level2AfterMinutes,
      }
    );
  }

  protected edit(policy: CategoryPolicyResponse, change: Partial<Draft>): void {
    this.drafts.update((drafts) => ({ ...drafts, [policy.category]: { ...this.draft(policy), ...change } }));
  }

  protected changed(policy: CategoryPolicyResponse): boolean {
    const draft = this.drafts()[policy.category];
    return (
      !!draft &&
      (draft.department !== policy.department ||
        draft.targetMinutes !== policy.targetMinutes ||
        draft.level2AfterMinutes !== policy.level2AfterMinutes)
    );
  }

  protected async save(policy: CategoryPolicyResponse): Promise<void> {
    const draft = this.draft(policy);
    this.busy.set(true);
    try {
      await this.api.invoke(setCategoryPolicy, { body: { category: policy.category, ...draft } });
      this.drafts.update(({ [policy.category]: _saved, ...rest }) => rest);
      this.policies.reload();
      this.snackBar.open(this.transloco.translate('settings.requests.saved'), undefined, { duration: 3000 });
    } catch (error) {
      this.snackBar.open(
        this.transloco.translate(
          problemCode(error) === 'request.validation_failed' ? 'settings.requests.invalid' : 'settings.requests.failed',
        ),
        undefined,
        { duration: 5000 },
      );
    } finally {
      this.busy.set(false);
    }
  }
}
