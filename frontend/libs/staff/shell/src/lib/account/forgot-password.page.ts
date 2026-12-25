import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { Api, requestPasswordReset } from '@hos/shared/api-client';
import { TranslocoPipe } from '@hos/shared/i18n';
import {
  IconComponent,
  MatButton,
  MatCard,
  MatCardContent,
  MatError,
  MatFormField,
  MatInput,
  MatLabel,
  MatProgressBar,
  PublicFrameComponent,
} from '@hos/shared/ui';
import { problemCode } from '@hos/shared/util';

/**
 * Forgot password (task 3.8): asks for a reset link. The answer is the same whether or not the address has an account
 * (the server answers 202 for every e-mail), so the page never tells which addresses exist.
 */
@Component({
  selector: 'hos-forgot-password-page',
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
            <h1 class="mt-0 mb-1 text-hos-xl font-semibold">{{ 'account.forgot.title' | transloco }}</h1>
            @if (sentTo(); as email) {
              <p class="mt-0 mb-6 text-hos-sm" role="status" data-testid="reset-requested">
                {{ 'account.forgot.sent' | transloco: { email } }}
              </p>
            } @else {
              <p class="mt-0 mb-6 text-hos-sm text-hos-text-secondary">{{ 'account.forgot.subtitle' | transloco }}</p>
              <form class="flex flex-col gap-4" [formGroup]="form" (ngSubmit)="submit()" novalidate>
                <mat-form-field>
                  <mat-label>{{ 'login.email' | transloco }}</mat-label>
                  <input matInput type="email" formControlName="email" autocomplete="username" required />
                  @if (form.controls.email.hasError('email')) {
                    <mat-error>{{ 'login.emailInvalid' | transloco }}</mat-error>
                  } @else {
                    <mat-error>{{ 'login.required' | transloco }}</mat-error>
                  }
                </mat-form-field>
                @if (error(); as key) {
                  <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
                    <hos-icon name="error" size="sm" variant="critical" class="mt-0.5" />
                    <span>{{ key | transloco }}</span>
                  </p>
                }
                <button mat-flat-button type="submit" [disabled]="busy()">
                  {{ 'account.forgot.submit' | transloco }}
                </button>
              </form>
            }
            <p class="mt-6 mb-0 border-t border-hos-divider pt-4 text-center text-hos-sm">
              <a routerLink="/login">{{ 'account.backToLogin' | transloco }}</a>
            </p>
          </div>
        </mat-card-content>
      </mat-card>
    </hos-public-frame>
  `,
})
export class ForgotPasswordPage {
  private readonly api = inject(Api);
  protected readonly form = inject(NonNullableFormBuilder).group({
    email: ['', [Validators.required, Validators.email]],
  });
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly sentTo = signal<string | null>(null);

  protected async submit(): Promise<void> {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    const { email } = this.form.getRawValue();
    try {
      await this.api.invoke(requestPasswordReset, { body: { email } });
      this.sentTo.set(email);
    } catch (failure) {
      this.error.set(
        problemCode(failure) === 'rate_limit.exceeded' ? 'account.errors.tooMany' : 'account.errors.generic',
      );
    } finally {
      this.busy.set(false);
    }
  }
}
