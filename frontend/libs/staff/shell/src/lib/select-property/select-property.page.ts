import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { AUTH_ROUTES, AuthStore } from '@hos/shared/auth';
import { TranslocoPipe } from '@hos/shared/i18n';
import { IconComponent, MatButton, MatCard, MatProgressBar, PublicFrameComponent } from '@hos/shared/ui';

interface PropertyChoice {
  readonly tenantId: string;
  readonly propertyId: string | null;
  readonly name: string;
  readonly current: boolean;
}

interface TenantChoices {
  readonly id: string;
  readonly name: string;
  readonly choices: readonly PropertyChoice[];
}

/**
 * Property picker (apps-pages-and-flows.md §1): after login when the session has no usable context, and from the
 * shell to switch. Lists only what the session response says the user may select (ADR-0013 §8); the API checks the
 * choice again.
 */
@Component({
  selector: 'hos-select-property-page',
  imports: [TranslocoPipe, MatCard, MatButton, MatProgressBar, IconComponent, PublicFrameComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <hos-public-frame>
      <h1 class="mt-0 mb-1 text-hos-xl font-semibold">{{ 'selectProperty.title' | transloco }}</h1>
      <p class="mt-0 mb-6 text-hos-sm text-hos-text-secondary">
        {{ 'selectProperty.subtitle' | transloco: { name: auth.user()?.displayName } }}
      </p>

      <div class="mb-4 h-1">
        @if (busy()) {
          <mat-progress-bar mode="indeterminate" />
        }
      </div>
      @if (error()) {
        <p class="critical-status mt-0 mb-4 flex items-start gap-2 px-3 py-2 text-hos-sm" role="alert">
          <hos-icon name="error" size="sm" variant="critical" class="mt-0.5" />
          <span>{{ 'selectProperty.error' | transloco }}</span>
        </p>
      }

      @for (tenant of tenants(); track tenant.id) {
        <mat-card appearance="outlined" class="mb-4 overflow-hidden">
          <h2
            class="m-0 border-b border-hos-divider bg-hos-surface-subtle px-4 py-3 text-hos-xs font-medium tracking-wider text-hos-text-muted uppercase"
          >
            {{ tenant.name }}
          </h2>
          <ul class="m-0 list-none divide-y divide-hos-divider p-0">
            @for (choice of tenant.choices; track choice.propertyId) {
              <li>
                <button
                  type="button"
                  class="flex min-h-hos-touch w-full cursor-pointer items-center gap-3 border-0 bg-hos-surface px-4 py-3 text-left text-hos-base font-medium text-hos-text-primary hover:bg-hos-surface-hover disabled:cursor-default disabled:text-hos-text-disabled"
                  [disabled]="busy()"
                  [attr.aria-current]="choice.current ? 'true' : null"
                  (click)="choose(choice)"
                >
                  <hos-icon [name]="choice.propertyId ? 'apartment' : 'domain'" class="text-hos-text-secondary" />
                  <span class="min-w-0 flex-1 truncate">{{
                    choice.propertyId ? choice.name : ('selectProperty.organisation' | transloco)
                  }}</span>
                  @if (choice.current) {
                    <span
                      class="rounded-hos-pill border border-hos-border-strong px-2 text-hos-xs font-medium text-hos-text-secondary"
                      >{{ 'selectProperty.current' | transloco }}</span
                    >
                  }
                  <hos-icon name="chevron_right" class="text-hos-text-muted rtl:rotate-180" />
                </button>
              </li>
            } @empty {
              <li class="px-4 py-3 text-hos-sm text-hos-text-secondary">
                {{ 'selectProperty.noProperties' | transloco }}
              </li>
            }
          </ul>
        </mat-card>
      } @empty {
        <p class="text-hos-sm">{{ 'selectProperty.nothing' | transloco }}</p>
      }

      <button mat-button type="button" (click)="logout()">
        <hos-icon matButtonIcon name="logout" size="sm" class="mr-2" />{{ 'shell.logout' | transloco }}
      </button>
    </hos-public-frame>
  `,
})
export class SelectPropertyPage {
  protected readonly auth = inject(AuthStore);
  private readonly router = inject(Router);
  private readonly home = inject(AUTH_ROUTES).home;

  protected readonly busy = signal(false);
  protected readonly error = signal(false);

  protected readonly tenants = computed<TenantChoices[]>(() => {
    const session = this.auth.session();
    if (!session) {
      return [];
    }

    return session.tenants.map((tenant) => {
      const organisationLevel = session.roleAssignments.some(
        (assignment) => assignment.tenantId === tenant.id && assignment.scopeType === 'Organization',
      );
      const properties: PropertyChoice[] = tenant.properties.map((property) => ({
        tenantId: tenant.id,
        propertyId: property.id,
        name: property.name,
        current: session.tenantId === tenant.id && session.propertyId === property.id,
      }));
      const organisation: PropertyChoice[] = organisationLevel
        ? [
            {
              tenantId: tenant.id,
              propertyId: null,
              name: tenant.name,
              current: session.tenantId === tenant.id && !session.propertyId,
            },
          ]
        : [];
      return { id: tenant.id, name: tenant.name, choices: [...organisation, ...properties] };
    });
  });

  protected async choose(choice: PropertyChoice): Promise<void> {
    this.busy.set(true);
    this.error.set(false);
    try {
      await this.auth.selectProperty(choice.tenantId, choice.propertyId);
      await this.router.navigateByUrl(this.home);
    } catch {
      // 401/403 (session ended, membership or assignment removed): the message asks to pick again or sign in again.
      this.error.set(true);
    } finally {
      this.busy.set(false);
    }
  }

  protected async logout(): Promise<void> {
    await this.auth.logout();
    await this.router.navigateByUrl('/login');
  }
}
