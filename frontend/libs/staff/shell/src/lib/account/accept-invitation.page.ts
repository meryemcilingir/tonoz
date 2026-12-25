import { ChangeDetectionStrategy, Component, inject, OnInit, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import {
  acceptInvitation,
  acceptInvitationAsCurrentUser,
  Api,
  InvitationPreviewResponse,
  previewInvitation,
} from '@hos/shared/api-client';
import { AUTH_ROUTES, AuthStore } from '@hos/shared/auth';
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
import { pendingInvitation, takeLinkSecret } from './link-secret';
import { PASSWORD_MIN_LENGTH, passwordsMatch } from './reset-password.page';

type View = 'loading' | 'invalid' | 'new' | 'signIn' | 'otherAccount' | 'error';

/**
 * Accept invitation (task 3.8, ADR-0024), from the e-mail's link (`/accept-invitation#t=…`). A new e-mail chooses a name
 * and a password here and is signed in. An e-mail that already has an account signs in on the normal sign-in page
 * (the only place a password is checked) and comes back here, where the invitation is accepted for that account —
 * unless it is another account's invitation.
 */
@Component({
  selector: 'hos-accept-invitation-page',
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
          @if (busy() || view() === 'loading') {
            <mat-progress-bar mode="indeterminate" />
          }
        </div>
        <mat-card-content>
          <div class="px-2 pt-4 pb-2">
            <h1 class="mt-0 mb-1 text-hos-xl font-semibold">{{ 'account.invitation.title' | transloco }}</h1>
            @if (preview(); as invitation) {
              <p class="mt-0 mb-6 text-hos-sm text-hos-text-secondary" data-testid="invitation-summary">
                {{
                  'account.invitation.summary'
                    | transloco: { hotel: invitation.hotel, role: 'roles.' + invitation.roleCode | transloco }
                }}
              </p>
            }
            @switch (view()) {
              @case ('loading') {
                <p class="m-0 text-hos-sm text-hos-text-secondary" role="status">{{ 'common.loading' | transloco }}</p>
              }
              @case ('invalid') {
                <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
                  <hos-icon name="error" size="sm" variant="critical" class="mt-0.5" />
                  <span>{{ 'account.invitation.invalid' | transloco }}</span>
                </p>
              }
              @case ('otherAccount') {
                <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
                  <hos-icon name="error" size="sm" variant="critical" class="mt-0.5" />
                  <span>{{ 'account.invitation.otherAccount' | transloco }}</span>
                </p>
                <div class="mt-4 flex flex-wrap gap-2">
                  <button mat-flat-button type="button" (click)="switchAccount()">
                    {{ 'account.invitation.switchAccount' | transloco }}
                  </button>
                  <a mat-button [routerLink]="home">{{ 'account.invitation.continue' | transloco }}</a>
                </div>
              }
              @case ('signIn') {
                <p class="mt-0 mb-4 text-hos-sm">
                  {{ 'account.invitation.existingAccount' | transloco: { email: preview()?.email } }}
                </p>
                <a mat-flat-button routerLink="/login">{{ 'account.invitation.signInToAccept' | transloco }}</a>
              }
              @case ('new') {
                <form class="flex flex-col gap-4" [formGroup]="form" (ngSubmit)="submit()" novalidate>
                  <mat-form-field>
                    <mat-label>{{ 'login.email' | transloco }}</mat-label>
                    <input matInput [value]="preview()?.email ?? ''" readonly autocomplete="username" />
                  </mat-form-field>
                  <mat-form-field>
                    <mat-label>{{ 'account.invitation.name' | transloco }}</mat-label>
                    <input matInput formControlName="displayName" autocomplete="name" required />
                    <mat-error>{{ 'login.required' | transloco }}</mat-error>
                  </mat-form-field>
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
                  <button mat-flat-button type="submit" [disabled]="busy()">
                    {{ 'account.invitation.accept' | transloco }}
                  </button>
                </form>
              }
              @case ('error') {
                <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
                  <hos-icon name="error" size="sm" variant="critical" class="mt-0.5" />
                  <span>{{ 'account.errors.generic' | transloco }}</span>
                </p>
              }
            }
          </div>
        </mat-card-content>
      </mat-card>
    </hos-public-frame>
  `,
})
export class AcceptInvitationPage implements OnInit {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly router = inject(Router);
  protected readonly home = inject(AUTH_ROUTES).home;
  protected readonly minLength = PASSWORD_MIN_LENGTH;
  protected readonly form = inject(NonNullableFormBuilder).group(
    {
      displayName: ['', Validators.required],
      password: ['', [Validators.required, Validators.minLength(PASSWORD_MIN_LENGTH)]],
      confirm: ['', Validators.required],
    },
    { validators: passwordsMatch },
  );
  protected readonly view = signal<View>('loading');
  protected readonly preview = signal<InvitationPreviewResponse | null>(null);
  protected readonly busy = signal(false);
  private secret: string | null = null;

  async ngOnInit(): Promise<void> {
    const fromLink = takeLinkSecret();
    if (fromLink) {
      pendingInvitation.set(fromLink);
    }

    this.secret = fromLink ?? pendingInvitation.get();
    if (!this.secret) {
      this.view.set('invalid');
      return;
    }

    if (this.auth.isAuthenticated()) {
      await this.acceptSignedIn(this.secret);
      return;
    }

    try {
      const invitation = await this.api.invoke(previewInvitation, { body: { token: this.secret } });
      this.preview.set(invitation);
      if (invitation.accountExists) {
        this.view.set('signIn');
      } else {
        pendingInvitation.clear();
        this.view.set('new');
      }
    } catch (failure) {
      this.fail(failure);
    }
  }

  protected async submit(): Promise<void> {
    const invitation = this.preview();
    if (this.form.invalid || !this.secret || !invitation) {
      this.form.markAllAsTouched();
      return;
    }

    this.busy.set(true);
    const { displayName, password } = this.form.getRawValue();
    try {
      const accepted = await this.api.invoke(acceptInvitation, { body: { token: this.secret, displayName, password } });
      this.secret = null;
      await this.auth.login(invitation.email, password);
      await this.enter(accepted.tenantId, accepted.propertyId);
    } catch (failure) {
      this.fail(failure);
    } finally {
      this.busy.set(false);
    }
  }

  /** Signed in with another account: sign out and sign in with the invited one (the invitation stays pending). */
  protected async switchAccount(): Promise<void> {
    await this.auth.logout();
    await this.router.navigateByUrl('/login');
  }

  private async acceptSignedIn(secret: string): Promise<void> {
    try {
      const accepted = await this.api.invoke(acceptInvitationAsCurrentUser, { body: { token: secret } });
      pendingInvitation.clear();
      await this.enter(accepted.tenantId, accepted.propertyId);
    } catch (failure) {
      this.fail(failure);
    }
  }

  private async enter(tenantId: string, propertyId: string): Promise<void> {
    await this.auth.selectProperty(tenantId, propertyId);
    await this.router.navigateByUrl(this.home);
  }

  private fail(failure: unknown): void {
    const code = problemCode(failure);
    if (code === 'identity.invitation_other_account') {
      this.view.set('otherAccount');
      return;
    }

    pendingInvitation.clear();
    this.view.set(
      code === 'identity.invitation_invalid' || code === 'identity.invitation_sign_in_required' ? 'invalid' : 'error',
    );
  }
}
