import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { AllergyPanelResponse } from '@hos/shared/api-client';
import { TranslocoPipe } from '@hos/shared/i18n';
import { IconComponent } from '@hos/shared/ui';

/**
 * The allergies of an order on the kitchen ticket and the runner's card (ADR-0027 §2, owner 2026-12-25): every food
 * allergy in full — coded or not — and dietary needs, prominent and never collapsible. It never names the guest. When
 * the order carries no allergies nothing is shown: the absence is not presented as "safe".
 */
@Component({
  selector: 'hos-allergy-panel',
  imports: [TranslocoPipe, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (allergies(); as panel) {
      @if (panel.allergies.length > 0 || panel.dietary.length > 0) {
        <div
          class="flex flex-col gap-1 rounded-hos-md border-2 border-hos-danger bg-hos-danger-bg p-3 text-hos-danger"
          role="note"
          [attr.aria-label]="'dining.allergies.title' | transloco"
          data-testid="ticket-allergies"
        >
          <span class="status-inline text-hos-sm font-bold uppercase">
            <hos-icon name="warning" size="sm" variant="status" />{{ 'dining.allergies.title' | transloco }}
          </span>
          <ul class="m-0 flex list-none flex-col gap-1 p-0 text-hos-base font-semibold">
            @for (allergy of panel.allergies; track $index) {
              <li data-testid="ticket-allergy">
                {{ allergy.text }}
                @if (allergy.allergen && allergy.allergen !== 'Other') {
                  <span class="font-normal">({{ 'dining.allergen.' + allergy.allergen | transloco }})</span>
                }
              </li>
            }
          </ul>
          @if (panel.dietary.length > 0) {
            <p class="m-0 text-hos-sm">
              {{ 'dining.allergies.dietary' | transloco: { needs: panel.dietary.join(', ') } }}
            </p>
          }
        </div>
      }
    }
  `,
})
export class AllergyPanelComponent {
  readonly allergies = input<AllergyPanelResponse | null | undefined>(null);
}
