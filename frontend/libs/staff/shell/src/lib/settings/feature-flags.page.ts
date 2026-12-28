import { ChangeDetectionStrategy, Component, inject, resource, signal } from '@angular/core';
import { Api, FeatureFlagResponse, listFeatureFlags, setFeatureFlag } from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import {
  LoadErrorComponent,
  MatFormField,
  MatLabel,
  MatOption,
  MatProgressBar,
  MatSelect,
  MatSnackBar,
} from '@hos/shared/ui';

type Choice = 'inherit' | 'on' | 'off';

/**
 * Feature flags (task 5.9; `property.setup.manage`): each feature of the hotel on, off or as the group decides — and,
 * for whoever manages the group's hotels (`org.properties.manage`), for all hotels at once. The effective value is shown
 * in words; the default applies when nobody chose.
 */
@Component({
  selector: 'hos-feature-flags-page',
  imports: [TranslocoPipe, LoadErrorComponent, MatFormField, MatLabel, MatSelect, MatOption, MatProgressBar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-3xl flex-col gap-6 p-4 md:p-6">
      <header>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'featureFlags.title' | transloco }}</h1>
        <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'featureFlags.subtitle' | transloco }}</p>
      </header>
      @if (flags.error() && !flags.hasValue()) {
        <hos-load-error [message]="'featureFlags.loadFailed' | transloco" (retry)="flags.reload()" />
      } @else if (!flags.hasValue()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else {
        <ul class="m-0 flex list-none flex-col gap-3 p-0" data-testid="feature-flags">
          @for (flag of flags.value()!; track flag.key) {
            <li
              class="flex flex-col gap-3 rounded-hos-md border border-hos-border bg-hos-surface p-4"
              [attr.data-flag]="flag.key"
            >
              <div>
                <span class="font-medium">{{ 'featureFlags.flags.' + flag.key + '.name' | transloco }}</span>
                <p class="m-0 text-hos-sm text-hos-text-secondary">
                  {{ 'featureFlags.flags.' + flag.key + '.description' | transloco }}
                </p>
              </div>
              <div class="flex flex-wrap items-center gap-3">
                <mat-form-field class="w-56" subscriptSizing="dynamic">
                  <mat-label>{{ 'featureFlags.thisHotel' | transloco }}</mat-label>
                  <mat-select
                    [value]="choice(flag.propertyValue)"
                    [disabled]="busy()"
                    (valueChange)="set(flag, 'Property', $event)"
                  >
                    <mat-option value="inherit">{{ 'featureFlags.inherit' | transloco }}</mat-option>
                    <mat-option value="on">{{ 'featureFlags.on' | transloco }}</mat-option>
                    <mat-option value="off">{{ 'featureFlags.off' | transloco }}</mat-option>
                  </mat-select>
                </mat-form-field>
                @if (flag.canSetTenant) {
                  <mat-form-field class="w-56" subscriptSizing="dynamic">
                    <mat-label>{{ 'featureFlags.allHotels' | transloco }}</mat-label>
                    <mat-select
                      [value]="choice(flag.tenantValue)"
                      [disabled]="busy()"
                      (valueChange)="set(flag, 'Tenant', $event)"
                    >
                      <mat-option value="inherit">{{ 'featureFlags.default' | transloco }}</mat-option>
                      <mat-option value="on">{{ 'featureFlags.on' | transloco }}</mat-option>
                      <mat-option value="off">{{ 'featureFlags.off' | transloco }}</mat-option>
                    </mat-select>
                  </mat-form-field>
                }
                <span
                  class="text-hos-sm"
                  [class.text-hos-success]="flag.enabled"
                  [class.text-hos-warning]="!flag.enabled"
                >
                  {{ (flag.enabled ? 'featureFlags.isOn' : 'featureFlags.isOff') | transloco }}
                </span>
              </div>
            </li>
          }
        </ul>
      }
    </div>
  `,
})
export class FeatureFlagsPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);
  protected readonly busy = signal(false);

  protected readonly flags = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(listFeatureFlags),
  });

  protected choice(value: boolean | null | undefined): Choice {
    return value === true ? 'on' : value === false ? 'off' : 'inherit';
  }

  protected async set(flag: FeatureFlagResponse, scope: 'Property' | 'Tenant', choice: Choice): Promise<void> {
    this.busy.set(true);
    try {
      await this.api.invoke(setFeatureFlag, {
        key: flag.key,
        body: { scope, value: choice === 'inherit' ? null : choice === 'on' },
      });
      this.snackBar.open(this.transloco.translate('featureFlags.saved'), undefined, { duration: 3000 });
    } catch {
      this.snackBar.open(this.transloco.translate('featureFlags.failed'), undefined, { duration: 5000 });
    } finally {
      this.busy.set(false);
      this.flags.reload();
    }
  }
}
