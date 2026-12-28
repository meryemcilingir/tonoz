import { ChangeDetectionStrategy, Component, inject, input, resource, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import {
  Api,
  approveRecoveryCredit,
  getRecoveryCase,
  grantRecoveryCredit,
  recordRecoveryAction,
  RecoveryActionResponse,
  rejectRecoveryCredit,
  resolveRecoveryCase,
} from '@hos/shared/api-client';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import { AuthStore } from '@hos/shared/auth';
import { LanguageService, TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import {
  IconComponent,
  LoadErrorComponent,
  MatButton,
  MatFormField,
  MatHint,
  MatInput,
  MatLabel,
  MatProgressBar,
  MatSnackBar,
} from '@hos/shared/ui';
import { formatDate, formatMoney, formatTime, problemCode, isoDateIn } from '@hos/shared/util';
import { signalGroups } from './recovery-model';

/**
 * One recovery case (task 4.7, S4/S5; F-8): what raised the stay's risk, what was done — notes, gestures, folio credits —
 * and its resolution. A credit is a money operation (`recovery.compensate`); above the hotel's correction limit it waits
 * for the general manager (`recovery.compensation.approve`), who approves or rejects it here.
 */
@Component({
  selector: 'hos-recovery-case-page',
  imports: [
    FormsModule,
    RouterLink,
    TranslocoPipe,
    IconComponent,
    LoadErrorComponent,
    MatButton,
    MatFormField,
    MatHint,
    MatInput,
    MatLabel,
    MatProgressBar,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-4xl flex-col gap-6 p-4 md:p-6">
      <a class="text-hos-sm" routerLink="/recovery">{{ 'recovery.back' | transloco }}</a>
      @if (item.error() && !item.hasValue()) {
        <hos-load-error [message]="'recovery.loadFailed' | transloco" (retry)="item.reload()" />
      } @else if (!item.hasValue()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else {
        @let c = item.value()!;
        <header
          class="flex flex-wrap items-end justify-between gap-3"
          data-testid="recovery-case"
          [attr.data-status]="c.status"
        >
          <div>
            <h1 class="m-0 text-hos-2xl font-semibold">
              {{ 'recovery.caseTitle' | transloco: { room: c.roomNumber ?? '–' } }}
            </h1>
            <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">
              {{ 'recovery.openedAt' | transloco: { time: time(c.openedAt) } }}
            </p>
          </div>
          <span class="status-inline font-semibold" [class.text-hos-danger]="c.status === 'Open'">
            <hos-icon [name]="c.status === 'Open' ? 'crisis_alert' : 'task_alt'" size="sm" variant="status" />
            {{ 'recovery.status.' + c.status | transloco }} · {{ 'recovery.score' | transloco: { score: c.score } }}
          </span>
        </header>

        <section class="flex flex-col gap-2">
          <h2 class="m-0 text-hos-lg font-semibold">{{ 'recovery.why' | transloco }}</h2>
          <ul class="m-0 flex list-none flex-col gap-1 p-0" data-testid="recovery-signals">
            @for (signal of c.signals; track $index) {
              <li class="flex flex-wrap gap-2 text-hos-sm">
                <span class="font-medium">{{ 'recovery.signals.' + signal.kind | transloco }}</span>
                <span>{{ 'guestRequests.category.' + signal.requestCategory | transloco }}</span>
                <span class="text-hos-text-secondary">{{ time(signal.occurredAt) }} · +{{ signal.weight }}</span>
              </li>
            }
          </ul>
          <p class="m-0 text-hos-sm text-hos-text-secondary">
            @for (group of groups(); track group.kind; let last = $last) {
              {{ 'recovery.signals.' + group.kind | transloco }}{{ group.count > 1 ? ' ×' + group.count : ''
              }}{{ last ? '' : ' · ' }}
            }
          </p>
        </section>

        <section class="flex flex-col gap-2">
          <h2 class="m-0 text-hos-lg font-semibold">{{ 'recovery.actions' | transloco }}</h2>
          @if (c.actions.length === 0) {
            <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'recovery.noActions' | transloco }}</p>
          }
          <ol class="m-0 flex list-none flex-col gap-2 p-0" data-testid="recovery-actions">
            @for (action of c.actions; track action.id) {
              <li
                class="flex flex-wrap items-center gap-3 rounded-hos-md border border-hos-border bg-hos-surface px-3 py-2"
                [attr.data-kind]="action.kind"
                [attr.data-status]="action.status"
              >
                <span class="font-medium">{{ 'recovery.kind.' + action.kind | transloco }}</span>
                @if (action.amount) {
                  <span class="data-text">{{ money(action) }}</span>
                }
                <span class="min-w-0 flex-1 text-hos-sm">{{ action.text }}</span>
                @if (action.kind === 'Credit') {
                  <span class="text-hos-sm" [class.text-hos-warning]="action.status === 'PendingApproval'">
                    {{ 'recovery.credit.' + action.status | transloco }}
                  </span>
                }
                <span class="text-hos-sm text-hos-text-secondary">{{ time(action.createdAt) }}</span>
                @if (action.status === 'PendingApproval' && can('recovery.compensation.approve')) {
                  <span class="flex gap-2">
                    <button
                      mat-flat-button
                      type="button"
                      [disabled]="busy()"
                      (click)="decide(action, true)"
                      data-testid="recovery-approve"
                    >
                      {{ 'recovery.approve' | transloco }}
                    </button>
                    <button mat-button type="button" [disabled]="busy()" (click)="decide(action, false)">
                      {{ 'recovery.reject' | transloco }}
                    </button>
                  </span>
                }
              </li>
            }
          </ol>
        </section>

        @if (c.status === 'Open') {
          <section class="flex flex-col gap-3 rounded-hos-md border border-hos-border p-4">
            <h2 class="m-0 text-hos-lg font-semibold">{{ 'recovery.record' | transloco }}</h2>
            <mat-form-field>
              <mat-label>{{ 'recovery.text' | transloco }}</mat-label>
              <textarea
                matInput
                rows="2"
                maxlength="500"
                name="text"
                [(ngModel)]="text"
                data-testid="recovery-text"
              ></textarea>
            </mat-form-field>
            <div class="flex flex-wrap items-start gap-3">
              <button mat-button type="button" [disabled]="busy() || !text().trim()" (click)="record('Note')">
                {{ 'recovery.addNote' | transloco }}
              </button>
              <button
                mat-button
                type="button"
                [disabled]="busy() || !text().trim()"
                (click)="record('Gesture')"
                data-testid="recovery-gesture"
              >
                {{ 'recovery.addGesture' | transloco }}
              </button>
              @if (can('recovery.compensate')) {
                <mat-form-field class="w-48">
                  <mat-label>{{ 'recovery.amount' | transloco }}</mat-label>
                  <input
                    matInput
                    type="number"
                    min="0.01"
                    step="0.01"
                    name="amount"
                    [(ngModel)]="amount"
                    data-testid="recovery-amount"
                  />
                  <mat-hint>{{ 'recovery.amountHint' | transloco }}</mat-hint>
                </mat-form-field>
                <button
                  mat-flat-button
                  type="button"
                  [disabled]="busy() || !text().trim() || !(amount() > 0)"
                  (click)="credit()"
                  data-testid="recovery-credit"
                >
                  {{ 'recovery.addCredit' | transloco }}
                </button>
              }
            </div>
          </section>

          <section class="flex flex-col gap-3 rounded-hos-md border border-hos-border p-4">
            <h2 class="m-0 text-hos-lg font-semibold">{{ 'recovery.resolve' | transloco }}</h2>
            <mat-form-field>
              <mat-label>{{ 'recovery.resolution' | transloco }}</mat-label>
              <textarea
                matInput
                rows="2"
                maxlength="1000"
                name="resolution"
                [(ngModel)]="resolution"
                data-testid="recovery-resolution"
              ></textarea>
            </mat-form-field>
            <div>
              <button
                mat-flat-button
                type="button"
                [disabled]="busy() || !resolution().trim()"
                (click)="resolve(c.version)"
                data-testid="recovery-resolve"
              >
                {{ 'recovery.resolveAction' | transloco }}
              </button>
            </div>
          </section>
        } @else {
          <section class="flex flex-col gap-1">
            <h2 class="m-0 text-hos-lg font-semibold">{{ 'recovery.resolution' | transloco }}</h2>
            <p class="m-0">{{ c.resolution }}</p>
            @if (c.resolvedAt) {
              <p class="m-0 text-hos-sm text-hos-text-secondary">{{ time(c.resolvedAt) }}</p>
            }
          </section>
        }
      }
    </div>
  `,
})
export class RecoveryCasePage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly language = inject(LanguageService);
  private readonly businessDay = inject(BusinessDayStore);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);

  /** The case's id (route parameter). */
  readonly id = input.required<string>();

  protected readonly busy = signal(false);
  protected readonly text = signal('');
  protected readonly amount = signal(0);
  protected readonly resolution = signal('');

  protected readonly item = resource({
    params: () => ({ key: this.auth.contextKey(), id: this.id() }),
    loader: ({ params }) => this.api.invoke(getRecoveryCase, { id: params.id }),
  });

  protected groups() {
    const value = this.item.value();
    return value ? signalGroups(value) : [];
  }

  protected can(permission: string): boolean {
    return this.auth.permissionSet().has(permission);
  }

  protected time(instant: string): string {
    return `${formatDate(isoDateIn(instant, this.businessDay.timeZoneId()), this.language.current(), { year: false })} ${formatTime(instant, this.language.current(), this.businessDay.timeZoneId())}`;
  }

  protected money(action: RecoveryActionResponse): string {
    return action.amount ? formatMoney(action.amount.amount, action.amount.currency, this.language.current()) : '';
  }

  protected async record(kind: 'Note' | 'Gesture'): Promise<void> {
    await this.act(
      () => this.api.invoke(recordRecoveryAction, { id: this.id(), body: { kind, text: this.text().trim() } }),
      'recovery.saved',
      () => this.text.set(''),
    );
  }

  protected async credit(): Promise<void> {
    await this.act(
      () =>
        this.api.invoke(grantRecoveryCredit, {
          id: this.id(),
          body: { amount: this.amount(), text: this.text().trim() },
        }),
      'recovery.saved',
      () => {
        this.text.set('');
        this.amount.set(0);
      },
    );
  }

  protected async decide(action: RecoveryActionResponse, approve: boolean): Promise<void> {
    await this.act(
      () => this.api.invoke(approve ? approveRecoveryCredit : rejectRecoveryCredit, { id: action.id }),
      approve ? 'recovery.approved' : 'recovery.rejected',
    );
  }

  protected async resolve(version: number): Promise<void> {
    await this.act(
      () =>
        this.api.invoke(resolveRecoveryCase, {
          id: this.id(),
          body: { resolution: this.resolution().trim(), version },
        }),
      'recovery.resolvedDone',
      () => this.resolution.set(''),
    );
  }

  private async act(call: () => Promise<unknown>, done: string, then?: () => void): Promise<void> {
    this.busy.set(true);
    try {
      await call();
      then?.();
      this.snackBar.open(this.transloco.translate(done), undefined, { duration: 3000 });
    } catch (error) {
      const changed = problemCode(error) === 'recovery.changed';
      this.snackBar.open(this.transloco.translate(changed ? 'recovery.changed' : 'recovery.failed'), undefined, {
        duration: 5000,
      });
    } finally {
      this.busy.set(false);
      this.item.reload();
    }
  }
}
