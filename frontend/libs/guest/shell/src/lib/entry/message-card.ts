import { ChangeDetectionStrategy, Component, input } from '@angular/core';

/** A centred card with a heading and one paragraph: the welcome, "contact reception" and "access ended" states. */
@Component({
  selector: 'hos-guest-message',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <section
      class="flex flex-col gap-3 rounded-hos-lg border border-hos-border bg-hos-surface p-6"
      [attr.aria-labelledby]="headingId"
    >
      <h1 class="m-0 font-hos-brand text-hos-2xl font-semibold" [id]="headingId">{{ heading() }}</h1>
      <p class="m-0 text-hos-base text-hos-text-secondary">{{ body() }}</p>
      <ng-content />
    </section>
  `,
})
export class GuestMessage {
  readonly heading = input.required<string>();
  readonly body = input.required<string>();
  protected readonly headingId = `guest-message-${Math.random().toString(36).slice(2, 8)}`;
}
