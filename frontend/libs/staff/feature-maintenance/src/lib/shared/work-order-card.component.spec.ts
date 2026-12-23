import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { WorkOrderResponse } from '@hos/shared/api-client';
import { TranslocoTestingModule } from '@jsverse/transloco';
import { WorkOrderCardComponent } from './work-order-card.component';

const order: WorkOrderResponse = {
  id: 'w-1',
  roomId: 'r-305',
  roomNumber: '305',
  location: null,
  category: 'Hvac',
  priority: 'Urgent',
  status: 'Assigned',
  description: 'AC broken',
  assigneeId: 'u-1',
  reportedBy: 'u-2',
  createdAt: '2026-12-12T09:00:00Z',
  startedAt: null,
  completedAt: null,
  roomInactive: false,
};

describe('WorkOrderCardComponent', () => {
  function render(value: WorkOrderResponse): HTMLElement {
    TestBed.configureTestingModule({
      imports: [
        TranslocoTestingModule.forRoot({
          langs: { en: {} },
          translocoConfig: { availableLangs: ['en'], defaultLang: 'en' },
        }),
      ],
      providers: [provideRouter([])],
    });
    const fixture = TestBed.createComponent(WorkOrderCardComponent);
    fixture.componentRef.setInput('order', value);
    fixture.detectChanges();
    return fixture.nativeElement;
  }

  it('urgent_work_is_coloured_and_marked_and_links_to_the_detail', () => {
    const card = render(order);

    expect(card.querySelector('.text-hos-danger')).not.toBeNull();
    expect(card.querySelector('a')?.getAttribute('href')).toBe('/maintenance/work-orders/w-1');
    expect(card.textContent).toContain('305');
  });

  it('a_work_order_of_an_inactive_room_stays_visible_and_says_so_in_words', () => {
    const active = render(order);
    expect(active.querySelector('[data-testid="room-inactive"]')).toBeNull();

    TestBed.resetTestingModule();
    const inactive = render({ ...order, roomInactive: true });
    const marker = inactive.querySelector('[data-testid="room-inactive"]');
    expect(marker?.textContent).toContain('maintenance.roomInactive');
    expect(inactive.textContent).toContain('305');
  });

  it('normal_priority_stays_neutral', () => {
    const card = render({ ...order, priority: 'Normal' });

    expect(card.querySelector('.text-hos-danger')).toBeNull();
    expect(card.querySelector('.text-hos-warning')).toBeNull();
  });
});
