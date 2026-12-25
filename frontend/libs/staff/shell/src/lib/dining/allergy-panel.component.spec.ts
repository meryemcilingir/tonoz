import { TestBed } from '@angular/core/testing';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { AllergyPanelComponent } from './allergy-panel.component';

/** Task 3.4 (ADR-0027 §2): the allergies of a kitchen ticket — every one in full, never collapsible, never a name. */
describe('allergy panel', () => {
  function render(allergies: unknown) {
    TestBed.configureTestingModule({
      imports: [
        AllergyPanelComponent,
        TranslocoTestingModule.forRoot({
          langs: {
            en: {
              dining: {
                allergies: { title: 'Allergies', dietary: 'Dietary: {{ needs }}' },
                allergen: { Milk: 'Milk' },
              },
            },
          },
          translocoConfig: { availableLangs: ['en'], defaultLang: 'en' },
        }),
      ],
    });
    const fixture = TestBed.createComponent(AllergyPanelComponent);
    fixture.componentRef.setInput('allergies', allergies);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('shows every food allergy in full, coded or not, and the dietary needs, with nothing to collapse', () => {
    const element = render({
      allergies: [
        { allergen: 'Milk', text: 'Severe milk allergy (anaphylaxis)' },
        { allergen: 'Other', text: 'Kiwi' },
      ],
      dietary: ['Vegetarian'],
    });

    const items = [...element.querySelectorAll('[data-testid="ticket-allergy"]')].map((item) =>
      item.textContent?.trim(),
    );
    expect(items).toEqual(['Severe milk allergy (anaphylaxis) (Milk)', 'Kiwi']);
    expect(element.textContent).toContain('Dietary: Vegetarian');
    expect(element.querySelector('button, details, [aria-expanded]')).toBeNull();
  });

  it('shows nothing — not a "no allergies" line — when the order carries none', () => {
    expect(render(null).querySelector('[data-testid="ticket-allergies"]')).toBeNull();
  });

  it('shows nothing for an empty snapshot either', () => {
    expect(render({ allergies: [], dietary: [] }).textContent?.trim()).toBe('');
  });
});
