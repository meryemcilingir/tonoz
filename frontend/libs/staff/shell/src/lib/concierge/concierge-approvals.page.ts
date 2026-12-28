import { ChangeDetectionStrategy, Component, inject, resource, signal } from '@angular/core';
import {
  Api,
  approveConciergeOrder,
  declineConciergeOrder,
  listConciergeOrderApprovals,
  OrderApprovalResponse,
} from '@hos/shared/api-client';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import { AuthStore, idempotent } from '@hos/shared/auth';
import { LanguageService, TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import { EmptyStateComponent, LoadErrorComponent, MatButton, MatProgressBar, MatSnackBar } from '@hos/shared/ui';
import { formatMoney, formatTime } from '@hos/shared/util';

/** A line of the confirmation card the guest saw (the server's prices). */
interface CardLine {
  readonly name: string;
  readonly quantity: number;
  readonly lineTotal: string;
}

/**
 * Chat orders to approve (task 4.6, A5; `folio.post-charge`): room-service orders a guest confirmed in the concierge chat
 * that take the stay's chat orders today above the hotel's limit. Reception calls the guest if needed, then approves
 * (the kitchen gets it, the room is charged on delivery) or declines (nothing is charged); the guest reads it in the chat.
 */
@Component({
  selector: 'hos-concierge-approvals-page',
  imports: [TranslocoPipe, EmptyStateComponent, LoadErrorComponent, MatButton, MatProgressBar],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-4xl flex-col gap-6 p-4 md:p-6">
      <header>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'concierge.approvals.title' | transloco }}</h1>
        <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'concierge.approvals.subtitle' | transloco }}</p>
      </header>

      @if (approvals.error() && !approvals.hasValue()) {
        <hos-load-error [message]="'concierge.loadFailed' | transloco" (retry)="approvals.reload()" />
      } @else if (!approvals.hasValue()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else if (approvals.value()!.length === 0) {
        <hos-empty-state icon="task_alt" [title]="'concierge.approvals.empty' | transloco" />
      } @else {
        <ul class="m-0 flex list-none flex-col gap-3 p-0" data-testid="concierge-approvals">
          @for (approval of approvals.value(); track approval.id) {
            <li class="flex flex-col gap-2 rounded-hos-md border border-hos-border bg-hos-surface px-4 py-3">
              <div class="flex flex-wrap items-baseline gap-2">
                <h2 class="m-0 text-hos-md font-semibold">
                  {{ 'concierge.approvals.room' | transloco: { room: approval.room ?? '–' } }}
                </h2>
                <span class="text-hos-sm text-hos-text-secondary">{{ time(approval.confirmedAt) }}</span>
                <span class="data-text ml-auto font-semibold">{{ total(approval) }}</span>
              </div>
              <ul class="m-0 list-none p-0 text-hos-sm">
                @for (line of lines(approval); track $index) {
                  <li>{{ line.quantity }} × {{ line.name }} — {{ money(line.lineTotal, approval) }}</li>
                }
              </ul>
              <div class="flex flex-wrap gap-2">
                <button mat-flat-button type="button" [disabled]="busy()" (click)="approve(approval)">
                  {{ 'concierge.approvals.approve' | transloco }}
                </button>
                <button mat-button type="button" [disabled]="busy()" (click)="decline(approval)">
                  {{ 'concierge.approvals.decline' | transloco }}
                </button>
              </div>
            </li>
          }
        </ul>
      }
    </div>
  `,
})
export class ConciergeApprovalsPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly language = inject(LanguageService);
  private readonly businessDay = inject(BusinessDayStore);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);

  protected readonly busy = signal(false);
  /** One key per approval tap: a retry of the same tap places the order once (A4). */
  private readonly keys = new Map<string, string>();

  protected readonly approvals = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(listConciergeOrderApprovals),
  });

  protected lines(approval: OrderApprovalResponse): CardLine[] {
    return (approval.details?.lines ?? []) as CardLine[];
  }

  protected total(approval: OrderApprovalResponse): string {
    return this.money(approval.details?.total ?? '0', approval);
  }

  protected money(amount: string, approval: OrderApprovalResponse): string {
    return formatMoney(amount, approval.details?.currency ?? 'EUR', this.language.current());
  }

  protected time(instant: string): string {
    return formatTime(instant, this.language.current(), this.businessDay.timeZoneId());
  }

  protected async approve(approval: OrderApprovalResponse): Promise<void> {
    const key = this.keys.get(approval.id) ?? crypto.randomUUID();
    this.keys.set(approval.id, key);
    await this.act(
      () => this.api.invoke(approveConciergeOrder, { id: approval.id }, idempotent(key)),
      'concierge.approvals.approved',
    );
  }

  protected async decline(approval: OrderApprovalResponse): Promise<void> {
    await this.act(() => this.api.invoke(declineConciergeOrder, { id: approval.id }), 'concierge.approvals.declined');
  }

  private async act(call: () => Promise<unknown>, done: string): Promise<void> {
    this.busy.set(true);
    try {
      await call();
      this.snackBar.open(this.transloco.translate(done), undefined, { duration: 3000 });
    } catch {
      this.snackBar.open(this.transloco.translate('concierge.approvals.failed'), undefined, { duration: 5000 });
    } finally {
      this.busy.set(false);
      this.approvals.reload();
    }
  }
}
