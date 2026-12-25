import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  inject,
  Injector,
  resource,
  signal,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { Api, LateChargeResponse, listLateCharges } from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import { RealtimeConnection } from '@hos/shared/realtime';
import {
  EmptyStateComponent,
  IconComponent,
  LoadErrorComponent,
  MatButton,
  MatDialog,
  MatProgressBar,
  MatSnackBar,
} from '@hos/shared/ui';
import { firstValueFrom } from 'rxjs';
import { FrontDeskFormat } from '../shared/front-desk-format';
import { FrontDeskPermissions } from '../shared/permissions';
import { SettleLateChargeDialog, WriteOffLateChargeDialog } from './late-charge.dialogs';

/** Realtime hint of Billing to the property group (`BillingMessageTypes.LateChargesChanged`, task 3.5). */
const LATE_CHARGES_CHANGED = 'billing.late-charges-changed';

/**
 * Late charges (task 3.5, B7, ADR-0028): amounts that reached a stay after its folio closed — a room-service delivery in
 * the seconds of the check-out, or a cancellation the hotel owes back. The closed folio stays closed; reception settles
 * each one (the guest paid) or writes it off with a reason, once, and both are in the audit log. Live.
 */
@Component({
  selector: 'hos-late-charges-page',
  imports: [
    TranslocoPipe,
    RouterLink,
    IconComponent,
    EmptyStateComponent,
    LoadErrorComponent,
    MatButton,
    MatProgressBar,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-5xl flex-col gap-4 p-4 md:p-6">
      <header class="flex flex-wrap items-end justify-between gap-3">
        <div>
          <h1 class="m-0 text-hos-2xl font-semibold">{{ 'frontDesk.lateCharges.title' | transloco }}</h1>
          <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">
            {{ 'frontDesk.lateCharges.subtitle' | transloco }}
          </p>
        </div>
        <div class="flex gap-2" role="group" [attr.aria-label]="'frontDesk.lateCharges.filter' | transloco">
          <button mat-stroked-button type="button" [attr.aria-pressed]="openOnly()" (click)="openOnly.set(true)">
            {{ 'frontDesk.lateCharges.open' | transloco }}
          </button>
          <button mat-stroked-button type="button" [attr.aria-pressed]="!openOnly()" (click)="openOnly.set(false)">
            {{ 'frontDesk.lateCharges.all' | transloco }}
          </button>
        </div>
      </header>
      @if (charges.isLoading() && !charges.hasValue()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else if (charges.error() && !charges.hasValue()) {
        <hos-load-error [message]="'frontDesk.lateCharges.loadFailed' | transloco" (retry)="charges.reload()" />
      } @else if (charges.hasValue()) {
        @if (charges.value().length === 0) {
          <hos-empty-state
            icon="receipt_long"
            [title]="(openOnly() ? 'frontDesk.lateCharges.noneOpen' : 'frontDesk.lateCharges.none') | transloco"
          />
        } @else {
          <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="late-charges">
            @for (charge of charges.value(); track charge.id) {
              <li
                class="flex flex-wrap items-center gap-3 rounded-hos-md border border-hos-border bg-hos-surface p-4"
                [attr.data-status]="charge.status"
                [attr.data-room]="charge.roomNumber"
              >
                <span class="flex min-w-0 flex-1 flex-col gap-1">
                  <span class="flex flex-wrap items-center gap-2">
                    @if (charge.roomNumber) {
                      <span class="data-text font-semibold">{{
                        'frontDesk.lateCharges.room' | transloco: { room: charge.roomNumber }
                      }}</span>
                    }
                    <span class="status-inline text-hos-sm">
                      <hos-icon
                        [name]="charge.kind === 'Credit' ? 'undo' : 'receipt_long'"
                        size="sm"
                        variant="status"
                      />
                      {{ 'frontDesk.lateCharges.kinds.' + charge.kind | transloco }}
                    </span>
                    <span class="status-inline text-hos-sm" [attr.data-testid]="'late-charge-status'">
                      <hos-icon [name]="statusIcon(charge)" size="sm" variant="status" />
                      {{ 'frontDesk.lateCharges.statuses.' + charge.status | transloco }}
                    </span>
                  </span>
                  <span class="text-hos-base">{{ charge.description }}</span>
                  <span class="text-hos-sm text-hos-text-secondary">
                    {{ format.date(charge.businessDate) }}
                    @if (charge.resolution?.reason; as reason) {
                      · {{ reason }}
                    }
                    · <a [routerLink]="['/stays', charge.stayId]">{{ 'frontDesk.lateCharges.openStay' | transloco }}</a>
                  </span>
                </span>
                <span class="data-text text-hos-lg font-semibold">{{ format.money(charge.amount) }}</span>
                @if (charge.status === 'Open') {
                  <span class="flex gap-2">
                    @if (can(permissions.payment)) {
                      <button mat-flat-button type="button" (click)="settle(charge)" data-action="settle">
                        {{
                          (charge.kind === 'Credit' ? 'frontDesk.lateCharges.refund' : 'frontDesk.lateCharges.settle')
                            | transloco
                        }}
                      </button>
                    }
                    @if (can(permissions.reverse)) {
                      <button mat-stroked-button type="button" (click)="writeOff(charge)" data-action="write-off">
                        {{ 'frontDesk.lateCharges.writeOff' | transloco }}
                      </button>
                    }
                  </span>
                }
              </li>
            }
          </ul>
        }
      }
    </div>
  `,
})
export class LateChargesPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly dialog = inject(MatDialog);
  private readonly injector = inject(Injector);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);
  protected readonly format = inject(FrontDeskFormat);
  protected readonly permissions = FrontDeskPermissions;
  protected readonly openOnly = signal(true);

  protected readonly charges = resource({
    params: () => ({ open: this.openOnly(), context: this.auth.contextKey() }),
    loader: ({ params }) => this.api.invoke(listLateCharges, { open: params.open }),
  });
  private readonly permissionSet = computed(() => this.auth.permissionSet());

  constructor() {
    const realtime = inject(RealtimeConnection);
    const offs = [
      realtime.onMessage(LATE_CHARGES_CHANGED, () => this.charges.reload()),
      realtime.onReconnected(() => this.charges.reload()),
    ];
    inject(DestroyRef).onDestroy(() => offs.forEach((off) => off()));
  }

  protected can(permission: string): boolean {
    return this.permissionSet().has(permission);
  }

  protected statusIcon(charge: LateChargeResponse) {
    return charge.status === 'Open' ? ('schedule' as const) : ('check_circle' as const);
  }

  protected settle(charge: LateChargeResponse): Promise<void> {
    return this.open(SettleLateChargeDialog, charge, 'frontDesk.lateCharges.settled');
  }

  protected writeOff(charge: LateChargeResponse): Promise<void> {
    return this.open(WriteOffLateChargeDialog, charge, 'frontDesk.lateCharges.writtenOff');
  }

  private async open(component: unknown, charge: LateChargeResponse, done: string): Promise<void> {
    const ref = this.dialog.open(component as never, {
      data: charge,
      width: '28rem',
      maxWidth: 'calc(100vw - 2rem)',
      autoFocus: 'first-tabbable',
      injector: this.injector,
    });
    if (await firstValueFrom(ref.afterClosed())) {
      this.snackBar.open(this.transloco.translate(done), undefined, { duration: 4000 });
      this.charges.reload();
    }
  }
}
