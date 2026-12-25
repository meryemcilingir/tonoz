import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, resource, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import {
  Api,
  getGrantableRoles,
  InvitationResponse,
  inviteStaff,
  listInvitations,
  resendInvitation,
  revokeInvitation,
} from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import {
  IconComponent,
  LoadErrorComponent,
  MatButton,
  MatError,
  MatFormField,
  MatInput,
  MatLabel,
  MatOption,
  MatRadioButton,
  MatRadioGroup,
  MatSelect,
  MatSnackBar,
} from '@hos/shared/ui';
import { problemCode } from '@hos/shared/util';

/** Error codes of the invitation endpoints with their own message. */
const KNOWN = new Set([
  'identity.role_not_grantable',
  'identity.invite_other_property',
  'identity.already_member',
  'identity.invitation_closed',
  'identity.property_required',
  'request.validation_failed',
]);

/**
 * Staff (task 3.8): invite a colleague by e-mail with a role the caller may give (the server decides which: matrix
 * note 1, ADR-0024), and follow the invitations — status, whether the e-mail went out, resend, withdraw.
 */
@Component({
  selector: 'hos-staff-page',
  imports: [
    ReactiveFormsModule,
    DatePipe,
    TranslocoPipe,
    IconComponent,
    LoadErrorComponent,
    MatButton,
    MatFormField,
    MatLabel,
    MatInput,
    MatError,
    MatSelect,
    MatOption,
    MatRadioGroup,
    MatRadioButton,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-5xl flex-col gap-6 p-4 md:p-6">
      <header>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'staff.title' | transloco }}</h1>
        <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'staff.subtitle' | transloco }}</p>
      </header>

      <section class="rounded-hos-lg border border-hos-border bg-hos-surface p-4" aria-labelledby="invite-heading">
        <h2 id="invite-heading" class="mt-0 mb-4 text-hos-lg font-semibold">{{ 'staff.invite.title' | transloco }}</h2>
        @if (roles().length === 0 && grantable.hasValue()) {
          <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'staff.invite.noRoles' | transloco }}</p>
        } @else {
          <form
            class="grid gap-4 md:grid-cols-[2fr_1fr_1fr_auto] md:items-start"
            [formGroup]="form"
            (ngSubmit)="invite()"
            novalidate
          >
            <mat-form-field>
              <mat-label>{{ 'login.email' | transloco }}</mat-label>
              <input matInput type="email" formControlName="email" autocomplete="off" required />
              @if (form.controls.email.hasError('email')) {
                <mat-error>{{ 'login.emailInvalid' | transloco }}</mat-error>
              } @else {
                <mat-error>{{ 'login.required' | transloco }}</mat-error>
              }
            </mat-form-field>
            <mat-form-field>
              <mat-label>{{ 'staff.invite.role' | transloco }}</mat-label>
              <mat-select formControlName="roleCode" required>
                @for (role of roles(); track role) {
                  <mat-option [value]="role">{{ 'roles.' + role | transloco }}</mat-option>
                }
              </mat-select>
              <mat-error>{{ 'login.required' | transloco }}</mat-error>
            </mat-form-field>
            <mat-form-field>
              <mat-label>{{ 'staff.invite.language' | transloco }}</mat-label>
              <mat-select formControlName="language">
                <mat-option value="en">English</mat-option>
                <mat-option value="tr">Türkçe</mat-option>
              </mat-select>
            </mat-form-field>
            <button mat-flat-button type="submit" class="md:mt-2" [disabled]="busy()">
              <hos-icon matButtonIcon name="person_add" size="sm" />{{ 'staff.invite.submit' | transloco }}
            </button>
            @if (organization()) {
              <mat-radio-group
                class="flex flex-wrap gap-4 md:col-span-4"
                formControlName="scope"
                [attr.aria-label]="'staff.invite.scope' | transloco"
              >
                <mat-radio-button value="property">{{ 'staff.invite.thisHotel' | transloco }}</mat-radio-button>
                <mat-radio-button value="organization">{{ 'staff.invite.organization' | transloco }}</mat-radio-button>
              </mat-radio-group>
            }
            @if (error(); as key) {
              <p class="critical-status m-0 flex items-start gap-2 px-3 py-2 text-hos-sm md:col-span-4" role="alert">
                <hos-icon name="error" size="sm" variant="critical" class="mt-0.5" />
                <span>{{ key | transloco }}</span>
              </p>
            }
          </form>
        }
      </section>

      <section aria-labelledby="invitations-heading">
        <h2 id="invitations-heading" class="mt-0 mb-3 text-hos-lg font-semibold">
          {{ 'staff.list.title' | transloco }}
        </h2>
        @if (invitations.error()) {
          <hos-load-error [message]="'staff.list.loadFailed' | transloco" (retry)="invitations.reload()" />
        } @else if (invitations.hasValue() && invitations.value().length === 0) {
          <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'staff.list.empty' | transloco }}</p>
        } @else if (invitations.hasValue()) {
          <div class="overflow-x-auto">
            <table class="w-full border-collapse text-left text-hos-sm" data-testid="invitations">
              <thead class="text-hos-text-secondary">
                <tr>
                  <th scope="col" class="py-2 pr-4 font-medium">{{ 'login.email' | transloco }}</th>
                  <th scope="col" class="py-2 pr-4 font-medium">{{ 'staff.invite.role' | transloco }}</th>
                  <th scope="col" class="py-2 pr-4 font-medium">{{ 'staff.list.status' | transloco }}</th>
                  <th scope="col" class="py-2 pr-4 font-medium">{{ 'staff.list.expires' | transloco }}</th>
                  <th scope="col" class="py-2 font-medium">
                    <span class="sr-only">{{ 'staff.list.actions' | transloco }}</span>
                  </th>
                </tr>
              </thead>
              <tbody>
                @for (invitation of invitations.value(); track invitation.id) {
                  <tr class="border-t border-hos-divider" [attr.data-email]="invitation.email">
                    <td class="py-2 pr-4 break-all">{{ invitation.email }}</td>
                    <td class="py-2 pr-4">
                      {{ 'roles.' + invitation.roleCode | transloco }}
                      @if (invitation.scope === 'Organization') {
                        <span class="text-hos-text-secondary">· {{ 'staff.invite.organization' | transloco }}</span>
                      }
                    </td>
                    <td class="py-2 pr-4" data-testid="invitation-status">
                      <span>{{ 'staff.status.' + invitation.status | transloco }}</span>
                      @if (invitation.status === 'Pending' && invitation.emailStatus === 'Failed') {
                        <span
                          class="warning-status mt-1 flex items-center gap-1 px-2 py-0.5"
                          data-testid="email-failed"
                        >
                          <hos-icon name="warning" size="sm" variant="status" />{{ 'staff.emailFailed' | transloco }}
                        </span>
                      }
                    </td>
                    <td class="py-2 pr-4">{{ invitation.expiresAt | date: 'mediumDate' : undefined : language() }}</td>
                    <td class="py-2 whitespace-nowrap">
                      @if (invitation.status === 'Pending' || invitation.status === 'Expired') {
                        <button mat-button type="button" (click)="resend(invitation)" [disabled]="busy()">
                          {{ 'staff.resend' | transloco }}
                        </button>
                      }
                      @if (invitation.status === 'Pending') {
                        <button mat-button type="button" (click)="revoke(invitation)" [disabled]="busy()">
                          {{ 'staff.withdraw' | transloco }}
                        </button>
                      }
                    </td>
                  </tr>
                }
              </tbody>
            </table>
          </div>
        } @else {
          <div
            class="h-24 animate-pulse rounded-hos-md bg-hos-skeleton motion-reduce:animate-none"
            role="status"
            [attr.aria-label]="'common.loading' | transloco"
          ></div>
        }
      </section>
    </div>
  `,
})
export class StaffPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);

  protected readonly grantable = resource({ loader: () => this.api.invoke(getGrantableRoles, {}) });
  protected readonly invitations = resource({ loader: () => this.api.invoke(listInvitations, {}) });
  protected readonly roles = computed(() => (this.grantable.hasValue() ? this.grantable.value().roles : []));
  protected readonly organization = computed(() => this.grantable.hasValue() && this.grantable.value().organization);
  protected readonly language = computed(() => this.transloco.getActiveLang());
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly form = inject(NonNullableFormBuilder).group({
    email: ['', [Validators.required, Validators.email]],
    roleCode: ['', Validators.required],
    language: [this.transloco.getActiveLang() === 'tr' ? 'tr' : 'en'],
    scope: ['property' as 'property' | 'organization'],
  });

  protected async invite(): Promise<void> {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const { email, roleCode, language, scope } = this.form.getRawValue();
    const propertyId = scope === 'organization' ? null : (this.auth.currentProperty()?.id ?? null);
    await this.run(async () => {
      await this.api.invoke(inviteStaff, { body: { email, roleCode, language, propertyId } });
      this.form.reset({ email: '', roleCode: '', language, scope: 'property' });
      this.notify('staff.invited', { email });
    });
  }

  protected resend(invitation: InvitationResponse): Promise<void> {
    return this.run(async () => {
      await this.api.invoke(resendInvitation, { id: invitation.id });
      this.notify('staff.resent', { email: invitation.email });
    });
  }

  protected revoke(invitation: InvitationResponse): Promise<void> {
    return this.run(async () => {
      await this.api.invoke(revokeInvitation, { id: invitation.id });
      this.notify('staff.withdrawn', { email: invitation.email });
    });
  }

  private async run(action: () => Promise<void>): Promise<void> {
    this.busy.set(true);
    this.error.set(null);
    try {
      await action();
    } catch (failure) {
      const code = problemCode(failure);
      this.error.set(code && KNOWN.has(code) ? `staff.errors.${code}` : 'account.errors.generic');
    } finally {
      this.busy.set(false);
      this.invitations.reload();
    }
  }

  private notify(key: string, params: Record<string, string>): void {
    this.snackBar.open(this.transloco.translate(key, params), undefined, { duration: 4000 });
  }
}
