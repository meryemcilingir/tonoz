import { ChangeDetectionStrategy, Component, inject, OnInit } from '@angular/core';
import { RouterLink } from '@angular/router';
import { formatStayDate, GuestBillStore } from '@hos/guest/data-access';
import { GuestFolioLine, MoneyDto } from '@hos/shared/api-client';
import { LanguageService, TranslocoPipe } from '@hos/shared/i18n';
import { formatMoney } from '@hos/shared/util';

/**
 * My bill (task 3.5): what is on the stay's folio so far — charges, payments and corrections, each with its business date
 * — and the balance, live. Nothing is ever removed from a bill: a cancelled charge stays, marked, next to its correction.
 */
@Component({
  selector: 'hos-guest-bill',
  imports: [TranslocoPipe, RouterLink],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <a routerLink="/" class="self-start text-hos-sm text-hos-text-secondary">
      <span aria-hidden="true" class="inline-block rtl:rotate-180">‹</span> {{ 'hotel.back' | transloco }}
    </a>
    <h1 class="m-0 font-hos-brand text-hos-2xl font-semibold">{{ 'bill.title' | transloco }}</h1>
    @switch (store.status()) {
      @case ('loaded') {
        @let bill = store.bill()!;
        <section
          class="flex flex-col gap-1 rounded-hos-lg border border-hos-tenant-accent bg-hos-surface p-5"
          aria-labelledby="bill-balance"
        >
          <h2 class="m-0 text-hos-base font-medium text-hos-text-secondary" id="bill-balance">
            {{ 'bill.balance' | transloco }}
          </h2>
          <p class="m-0 text-hos-2xl font-semibold" data-testid="guest-bill-balance" aria-live="polite">
            {{ money(bill.balance) }}
          </p>
          <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'bill.settleAtCheckOut' | transloco }}</p>
        </section>
        @if (bill.lines.length === 0) {
          <p class="m-0 text-hos-base text-hos-text-secondary">{{ 'bill.nothingYet' | transloco }}</p>
        } @else {
          <ul class="m-0 flex list-none flex-col gap-2 p-0" data-testid="guest-bill-lines">
            @for (line of bill.lines; track line.id) {
              <li
                class="flex items-start justify-between gap-4 rounded-hos-md border border-hos-border bg-hos-surface px-4 py-3"
                [attr.data-type]="line.type"
              >
                <span class="flex flex-col">
                  <span class="text-hos-base font-medium" [class.line-through]="line.isReversed">{{
                    line.description
                  }}</span>
                  <span class="text-hos-sm text-hos-text-secondary">
                    {{ date(line.businessDate) }} · {{ 'bill.types.' + line.type | transloco }}
                    @if (line.isReversed) {
                      · {{ 'bill.corrected' | transloco }}
                    }
                  </span>
                </span>
                <span class="shrink-0 text-hos-base font-semibold tabular-nums">{{ signed(line) }}</span>
              </li>
            }
          </ul>
        }
      }
      @case ('empty') {
        <p class="m-0 text-hos-base text-hos-text-secondary">{{ 'bill.nothingYet' | transloco }}</p>
      }
      @case ('failed') {
        <section class="flex flex-col gap-3 rounded-hos-lg border border-hos-border bg-hos-surface p-6" role="alert">
          <p class="m-0 text-hos-base">{{ 'bill.loadFailed' | transloco }}</p>
          <button
            type="button"
            class="min-h-hos-touch self-start rounded-hos-md bg-hos-tenant-accent px-4 font-semibold text-hos-tenant-on-accent"
            (click)="store.load()"
          >
            {{ 'common.retry' | transloco }}
          </button>
        </section>
      }
      @default {
        <div
          class="h-48 animate-pulse rounded-hos-lg bg-hos-skeleton motion-reduce:animate-none"
          role="status"
          [attr.aria-label]="'common.loading' | transloco"
        ></div>
      }
    }
  `,
})
export class BillPage implements OnInit {
  protected readonly store = inject(GuestBillStore);
  private readonly language = inject(LanguageService);

  ngOnInit(): void {
    void this.store.start();
  }

  protected money(value: MoneyDto): string {
    return formatMoney(value.amount, value.currency, this.language.current());
  }

  protected date(value: string): string {
    return formatStayDate(value, this.language.current());
  }

  /** Charges add to the bill; payments and corrections of charges take away from it (B2). */
  protected signed(line: GuestFolioLine): string {
    return `${line.lowersBalance ? '−' : ''}${this.money(line.amount)}`;
  }
}
