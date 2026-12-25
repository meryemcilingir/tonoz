import { ChangeDetectionStrategy, Component, inject, OnInit, signal } from '@angular/core';
import {
  AbstractControl,
  NonNullableFormBuilder,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, resetPassword } from '@hos/shared/api-client';
import { TranslocoPipe } from '@hos/shared/i18n';
import {
  IconComponent,
  MatButton,
  MatCard,
  MatCardContent,
  MatError,
  MatFormField,
  MatHint,
  MatInput,
  MatLabel,
  MatProgressBar,
  PublicFrameComponent,
} from '@hos/shared/ui';
import { problemCode } from '@hos/shared/util';
import { takeLinkSecret } from './link-secret';

/** New passwords: at least 10 characters (the server checks it again). */
export const PASSWORD_MIN_LENGTH = 10;

/** The two password fields match (group validator). */
export function passwordsMatch(group: AbstractControl): ValidationErrors | null {
  const password = group.get('password')?.value as string | undefined;
  const confirm = group.get('confirm')?.value as string | undefined;
  return password && confirm && password !== confirm ? { mismatch: true } : null;
}

/**
 * Reset password (task 3.8): the link from the e-mail (`/reset-password#t=…`) sets a new password. Every session of the
 * account ends; the user signs in again with the new password.
 */
@Component({
  selector: 'hos-reset-password-page',
  imports: [
    ReactiveFormsModule,
    RouterLink,
    TranslocoPipe,
    MatCard,
    MatCardContent,
    MatFormField,
    MatLabel,
    MatInput,
    MatError,
    MatHint,
    MatButton,
    MatProgressBar,
    IconComponent,
    PublicFrameComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <hos-public-frame>
      <mat-card appearance="outlined" class="overflow-hidden">
        <div class="h-1">
          @if (busy()) {
            <mat-progress-bar mode="indeterminate" />
          }
        </div>
        <mat-card-content>
          <div class="px-2 pt-4 pb-2">
            <h1 class="mt-0 mb-1 text-hos-xl font-semibold">{{ 'account.reset.title' | transloco }}</h1>
            @if (done()) {
              <p class="mt-0 mb-4 text-hos-sm" role="status" data-testid="password-reset-done">
                {{ 'account.reset.done' | transloco }}
              </p>
              <a mat-flat-button routerLink="/login">{{ 'login.submit' | transloco }}</a>
            } @else if (invalid()) {
              <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
                <hos-icon name="error" size="sm" variant="critical" class="mt-0.5" />
                <span>{{ 'account.reset.invalid' | transloco }}</span>
              </p>
              <p class="mt-4 mb-0 text-hos-sm">
                <a routerLink="/forgot-password">{{ 'account.reset.requestNew' | transloco }}</a>
              </p>
            } @else {
              <p class="mt-0 mb-6 text-hos-sm text-hos-text-secondary">{{ 'account.reset.subtitle' | transloco }}</p>
              <form class="flex flex-col gap-4" [formGroup]="form" (ngSubmit)="submit()" novalidate>
                <mat-form-field>
                  <mat-label>{{ 'account.newPassword' | transloco }}</mat-label>
                  <input matInput type="password" formControlName="password" autocomplete="new-password" required />
                  <mat-hint>{{ 'account.passwordHint' | transloco: { min: minLength } }}</mat-hint>
                  <mat-error>{{ 'account.passwordHint' | transloco: { min: minLength } }}</mat-error>
                </mat-form-field>
                <mat-form-field>
                  <mat-label>{{ 'account.confirmPassword' | transloco }}</mat-label>
                  <input matInput type="password" formControlName="confirm" autocomplete="new-password" required />
                  <mat-error>{{ 'login.required' | transloco }}</mat-error>
                </mat-form-field>
                @if (form.hasError('mismatch') && form.controls.confirm.touched) {
                  <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
                    <hos-icon name="error" size="sm" variant="critical" class="mt-0.5" />
                    <span>{{ 'account.passwordsDiffer' | transloco }}</span>
                  </p>
                }
                @if (error(); as key) {
                  <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
                    <hos-icon name="error" size="sm" variant="critical" class="mt-0.5" />
                    <span>{{ key | transloco }}</span>
                  </p>
                }
                <button mat-flat-button type="submit" [disabled]="busy()">
                  {{ 'account.reset.submit' | transloco }}
                </button>
              </form>
            }
          </div>
        </mat-card-content>
      </mat-card>
    </hos-public-frame>
  `,
})
export class ResetPasswordPage implements OnInit {
  private readonly api = inject(Api);
  protected readonly minLength = PASSWORD_MIN_LENGTH;
  protected readonly form = inject(NonNullableFormBuilder).group(
    {
      password: ['', [Validators.required, Validators.minLength(PASSWORD_MIN_LENGTH)]],
      confirm: ['', Validators.required],
    },
    { validators: passwordsMatch },
  );
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly invalid = signal(false);
  protected readonly done = signal(false);
  /** Kept in memory only, never written anywhere. */
  private secret: string | null = null;

  ngOnInit(): void {
    this.secret = takeLinkSecret();
    this.invalid.set(this.secret === null);
  }

  protected async submit(): Promise<void> {
    if (this.form.invalid || !this.secret) {
      this.form.markAllAsTouched();
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      await this.api.invoke(resetPassword, {
        body: { token: this.secret, newPassword: this.form.getRawValue().password },
      });
      this.secret = null;
      this.done.set(true);
    } catch (failure) {
      const code = problemCode(failure);
      if (code === 'identity.reset_link_invalid') {
        this.invalid.set(true);
      } else {
        this.error.set(code === 'rate_limit.exceeded' ? 'account.errors.tooMany' : 'account.errors.generic');
      }
    } finally {
      this.busy.set(false);
    }
  }
}
