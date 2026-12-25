import { TestBed } from '@angular/core/testing';
import { CleaningTaskResponse } from '@hos/shared/api-client';
import { I18N_OPTIONS } from '@hos/shared/i18n';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { TaskCardComponent } from './task-card.component';

const base: CleaningTaskResponse = {
  id: 't-1',
  roomId: 'r-208',
  roomNumber: '208',
  type: 'Departure',
  status: 'Open',
  assigneeId: null,
  priorityScore: 80,
  arrivalToday: true,
  expectedArrivalTime: '15:20:00',
  dueBy: null,
  stayId: null,
  businessDate: '2026-12-12',
  notes: null,
  roomCleanliness: 'Dirty',
  awaitingInspection: false,
  createdAt: '2026-12-12T09:00:00Z',
  startedAt: null,
  completedAt: null,
};

describe('TaskCardComponent', () => {
  function render(task: CleaningTaskResponse): HTMLElement {
    TestBed.configureTestingModule({
      imports: [
        TranslocoTestingModule.forRoot({
          langs: {
            en: {
              'housekeeping.task.arrivalAt': 'Arrival {{ eta }}',
              'housekeeping.task.arrivalToday': 'Arrival today',
              'housekeeping.task.doNotDisturb': 'Do not disturb',
              'housekeeping.task.earlyCheckIn': 'Early check-in {{ time }}',
            },
          },
          translocoConfig: { availableLangs: ['en'], defaultLang: 'en' },
        }),
      ],
      providers: [
        { provide: I18N_OPTIONS, useValue: { availableLanguages: ['en'], defaultLanguage: 'en', storageKey: 't' } },
      ],
    });
    const fixture = TestBed.createComponent(TaskCardComponent);
    fixture.componentRef.setInput('task', task);
    fixture.detectChanges();
    return fixture.nativeElement;
  }

  it('a_room_with_a_guest_arriving_today_shows_the_eta_and_a_warning_stripe', () => {
    const card = render(base);

    expect(card.querySelector('[data-testid="task-arrival"]')?.textContent).toContain('Arrival 15:20');
    expect(card.querySelector('article')?.className).toContain('border-s-hos-warning');
  });

  it('without_an_arrival_the_card_stays_neutral', () => {
    const card = render({ ...base, arrivalToday: false, expectedArrivalTime: null });

    expect(card.querySelector('[data-testid="task-arrival"]')).toBeNull();
    expect(card.querySelector('article')?.className).not.toContain('border-s-hos-warning');
  });

  it('do_not_disturb_and_an_early_check_in_show_on_the_card_with_words_not_only_colour', () => {
    const card = render({ ...base, privacy: 'DoNotDisturb', earlyCheckInAt: '2026-12-12T07:30:00Z' });

    expect(card.querySelector('[data-testid="task-dnd"]')?.textContent).toContain('Do not disturb');
    expect(card.querySelector('[data-testid="task-early-check-in"]')?.textContent).toContain('Early check-in');
  });

  it('no_privacy_state_no_badge', () => {
    const card = render({ ...base, privacy: 'None' });

    expect(card.querySelector('[data-testid="task-dnd"]')).toBeNull();
    expect(card.querySelector('[data-testid="task-mur"]')).toBeNull();
  });
});
