import { ChangeDetectionStrategy, Component, effect, inject, resource, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, getRecoverySettings, setRecoverySettings } from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import {
  LoadErrorComponent,
  MatButton,
  MatFormField,
  MatHint,
  MatInput,
  MatLabel,
  MatProgressBar,
  MatSnackBar,
} from '@hos/shared/ui';
import { problemCode } from '@hos/shared/util';

interface Draft {
  unresolvedHours: number;
  threshold: number;
  ownerAlertAmount: number;
  weights: Record<string, number>;
}

/** The signals in the order the page shows them. */
const kinds = ['SlaBreach', 'Escalation', 'Repeat', 'Unresolved', 'Reopen', 'NegativeWords'] as const;

/**
 * Recovery settings (task 4.7, S4; `sla.policies.manage`): how long an open request may wait before it counts against
 * the stay, the weight of each signal and the score at which a case opens.
 */
@Component({
  selector: 'hos-recovery-settings-page',
  imports: [
    FormsModule,
    TranslocoPipe,
    LoadErrorComponent,
    MatButton,
    MatFormField,
    MatLabel,
    MatHint,
    MatInput,
    MatProgressBar,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-3xl flex-col gap-6 p-4 md:p-6">
      <header>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'recovery.settings.title' | transloco }}</h1>
        <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'recovery.settings.subtitle' | transloco }}</p>
      </header>

      @if (settings.error() && !settings.hasValue()) {
        <hos-load-error [message]="'recovery.loadFailed' | transloco" (retry)="settings.reload()" />
      } @else if (!settings.hasValue() || !draft()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else {
        <form class="flex flex-col gap-4" (ngSubmit)="save()" data-testid="recovery-settings">
          <div class="flex flex-wrap gap-3">
            <mat-form-field class="w-64">
              <mat-label>{{ 'recovery.settings.unresolvedHours' | transloco }}</mat-label>
              <input
                matInput
                type="number"
                min="1"
                max="72"
                required
                name="hours"
                [ngModel]="draft()!.unresolvedHours"
                (ngModelChange)="edit({ unresolvedHours: +$event })"
              />
            </mat-form-field>
            <mat-form-field class="w-64">
              <mat-label>{{ 'recovery.settings.threshold' | transloco }}</mat-label>
              <input
                matInput
                type="number"
                min="1"
                max="1000"
                required
                name="threshold"
                [ngModel]="draft()!.threshold"
                (ngModelChange)="edit({ threshold: +$event })"
              />
              <mat-hint>{{ 'recovery.settings.thresholdHint' | transloco }}</mat-hint>
            </mat-form-field>
            <mat-form-field class="w-72">
              <mat-label>{{
                'recovery.settings.ownerAlertAmount' | transloco: { currency: settings.value()!.currency }
              }}</mat-label>
              <input
                matInput
                type="number"
                min="0"
                step="0.01"
                required
                name="ownerAlert"
                [ngModel]="draft()!.ownerAlertAmount"
                (ngModelChange)="edit({ ownerAlertAmount: +$event })"
              />
              <mat-hint>{{ 'recovery.settings.ownerAlertHint' | transloco }}</mat-hint>
            </mat-form-field>
          </div>

          <fieldset class="m-0 flex flex-wrap gap-3 rounded-hos-md border border-hos-border p-4">
            <legend class="px-1 font-semibold">{{ 'recovery.settings.weights' | transloco }}</legend>
            @for (kind of kinds; track kind) {
              <mat-form-field class="w-56">
                <mat-label>{{ 'recovery.signals.' + kind | transloco }}</mat-label>
                <input
                  matInput
                  type="number"
                  min="0"
                  max="100"
                  required
                  [name]="'weight-' + kind"
                  [ngModel]="draft()!.weights[kind]"
                  (ngModelChange)="weight(kind, +$event)"
                />
              </mat-form-field>
            }
          </fieldset>

          <div>
            <button mat-flat-button type="submit" [disabled]="busy()">{{ 'common.save' | transloco }}</button>
          </div>
        </form>
      }
    </div>
  `,
})
export class RecoverySettingsPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);

  protected readonly kinds = kinds;
  protected readonly busy = signal(false);
  protected readonly draft = signal<Draft | null>(null);

  protected readonly settings = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(getRecoverySettings),
  });

  constructor() {
    effect(() => {
      const value = this.settings.value();
      if (value) {
        this.draft.set({
          unresolvedHours: value.unresolvedHours,
          threshold: value.threshold,
          ownerAlertAmount: value.ownerAlertAmount,
          weights: { ...value.weights },
        });
      }
    });
  }

  protected edit(change: Partial<Draft>): void {
    this.draft.update((draft) => (draft ? { ...draft, ...change } : draft));
  }

  protected weight(kind: string, value: number): void {
    this.draft.update((draft) => (draft ? { ...draft, weights: { ...draft.weights, [kind]: value } } : draft));
  }

  protected async save(): Promise<void> {
    const draft = this.draft();
    if (!draft) {
      return;
    }
    this.busy.set(true);
    try {
      await this.api.invoke(setRecoverySettings, {
        body: { ...draft, version: this.settings.value()?.version ?? null },
      });
      this.snackBar.open(this.transloco.translate('recovery.settings.saved'), undefined, { duration: 3000 });
    } catch (error) {
      const changed = problemCode(error) === 'recovery.changed';
      this.snackBar.open(this.transloco.translate(changed ? 'recovery.changed' : 'recovery.failed'), undefined, {
        duration: 5000,
      });
    } finally {
      this.busy.set(false);
      this.settings.reload();
    }
  }
}
