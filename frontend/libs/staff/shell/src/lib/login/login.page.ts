import { ChangeDetectionStrategy, Component, inject, input, signal, viewChild } from '@angular/core';
import { FormGroupDirective, NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { AUTH_ROUTES, AuthStore } from '@hos/shared/auth';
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
import { pendingInvitation } from '../account/link-secret';

/** Error codes of `POST /api/sessions` with their own message; anything else is a generic failure. */
const KNOWN_ERRORS = ['auth.invalid_credentials', 'auth.no_active_membership'];

@Component({
  selector: 'hos-login-page',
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
            <h1 class="mt-0 mb-1 text-hos-xl font-semibold">{{ 'login.title' | transloco }}</h1>
            <p class="mt-0 mb-6 text-hos-sm text-hos-text-secondary">{{ 'login.subtitle' | transloco }}</p>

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

              <mat-form-field>
                <mat-label>{{ 'login.password' | transloco }}</mat-label>
                <input matInput type="password" formControlName="password" autocomplete="current-password" required />
                <mat-error>{{ 'login.required' | transloco }}</mat-error>
              </mat-form-field>
              <p class="-mt-2 mb-0 text-right text-hos-sm">
                <a routerLink="/forgot-password">{{ 'login.forgotPassword' | transloco }}</a>
              </p>

              @if (error(); as code) {
                <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
                  <hos-icon name="error" size="sm" variant="critical" class="mt-0.5" />
                  <span>{{ 'login.errors.' + code | transloco }}</span>
                </p>
              }

              <button mat-flat-button type="submit" class="mt-2" [disabled]="busy()">
                {{ 'login.submit' | transloco }}
              </button>
            </form>
            <p class="mt-6 mb-0 border-t border-hos-divider pt-4 text-center text-hos-sm text-hos-text-secondary">
              {{ 'login.demoPrompt' | transloco }} <a routerLink="/demo">{{ 'login.demoLink' | transloco }}</a>
            </p>
          </div>
        </mat-card-content>
      </mat-card>
    </hos-public-frame>
  `,
})
export class LoginPage {
  /** Where the auth guard wanted to go (query parameter). */
  readonly returnUrl = input<string>();

  private readonly auth = inject(AuthStore);
  private readonly router = inject(Router);
  private readonly home = inject(AUTH_ROUTES).home;

  protected readonly form = inject(NonNullableFormBuilder).group({
    email: ['', [Validators.required, Validators.email]],
    password: ['', Validators.required],
  });
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  private readonly formDirective = viewChild.required(FormGroupDirective);

  protected async submit(): Promise<void> {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.busy.set(true);
    this.error.set(null);
    try {
      const { email, password } = this.form.getRawValue();
      await this.auth.login(email, password);
      // An invitation for this account waits (task 3.8): accept it right after the sign-in.
      if (pendingInvitation.get()) {
        await this.router.navigateByUrl('/accept-invitation');
        return;
      }

      await this.router.navigateByUrl(this.auth.contextSelected() ? this.safeReturnUrl() : '/select-property');
    } catch (failure) {
      const code = problemCode(failure);
      this.error.set(code && KNOWN_ERRORS.includes(code) ? code : 'generic');
      // Clear the password and the form's submitted state, so the empty field is not flagged as an error.
      this.formDirective().resetForm({ email: this.form.controls.email.value, password: '' });
    } finally {
      this.busy.set(false);
    }
  }

  /** Only app-internal paths: an open redirect to another origin is never followed. */
  private safeReturnUrl(): string {
    const url = this.returnUrl();
    return url && url.startsWith('/') && !url.startsWith('//') && !url.startsWith('/login') ? url : this.home;
  }
}
