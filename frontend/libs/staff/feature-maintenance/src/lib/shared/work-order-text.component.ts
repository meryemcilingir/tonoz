import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';
import { WorkOrderResponse } from '@hos/shared/api-client';
import { TranslocoPipe } from '@hos/shared/i18n';
import { IconComponent } from '@hos/shared/ui';

/**
 * A work order's text (task 4.10, A8): for a work order opened from a guest request, the guest's words translated into
 * the hotel's language when the guest allowed it, with the original one tap away; otherwise the original, with the
 * reason when the guest did not allow AI processing. Machine translations say so (simulated ones too).
 */
@Component({
  selector: 'hos-work-order-text',
  imports: [TranslocoPipe, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'flex flex-col gap-1' },
  template: `
    @if (translated() && !showOriginal()) {
      <span
        class="block"
        [class]="textClass()"
        data-testid="work-order-translation"
        [attr.lang]="order().translation?.language"
      >
        {{ order().translation?.text }}
      </span>
    } @else {
      <span class="block" [class]="textClass()" data-testid="work-order-original" dir="auto">{{
        order().description
      }}</span>
    }
    @if (translated()) {
      <span class="flex flex-wrap items-center gap-2 text-hos-xs text-hos-text-secondary">
        <hos-icon name="translate" size="xs" />
        <span>{{
          (showOriginal()
            ? 'maintenance.translation.original'
            : order().translation?.simulated
              ? 'maintenance.translation.simulated'
              : 'maintenance.translation.machine'
          ) | transloco
        }}</span>
        @if (toggle()) {
          <button
            type="button"
            class="min-h-(--touch-target-min) text-hos-xs font-medium text-hos-primary underline"
            [attr.aria-pressed]="showOriginal()"
            (click)="showOriginal.set(!showOriginal())"
            data-testid="work-order-text-toggle"
          >
            {{
              (showOriginal() ? 'maintenance.translation.showTranslation' : 'maintenance.translation.showOriginal')
                | transloco
            }}
          </button>
        }
      </span>
    } @else if (order().translation?.status === 'NotAllowed') {
      <span class="block text-hos-xs text-hos-text-secondary" data-testid="work-order-translation-not-allowed">
        {{ 'maintenance.translation.notAllowed' | transloco }}
      </span>
    } @else if (order().translation?.status === 'Unavailable') {
      <span class="block text-hos-xs text-hos-text-secondary">{{
        'maintenance.translation.unavailable' | transloco
      }}</span>
    }
  `,
})
export class WorkOrderTextComponent {
  readonly order = input.required<WorkOrderResponse>();
  /** The text's size: the detail page reads larger than a card. */
  readonly size = input<'sm' | 'md'>('md');
  /** The "show original" button; off inside a card, which is one link (no button in a link). */
  readonly toggle = input(true);

  protected readonly showOriginal = signal(false);
  protected readonly translated = computed(
    () => this.order().translation?.status === 'Translated' && !!this.order().translation?.text,
  );
  protected readonly textClass = computed(() => (this.size() === 'sm' ? 'text-hos-sm' : 'text-hos-md'));
}
