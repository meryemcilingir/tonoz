import { CleaningTaskResponse } from '@hos/shared/api-client';
import { myTaskGroups, supervisorGroups } from './housekeeping-model';

const task = (patch: Partial<CleaningTaskResponse>): CleaningTaskResponse =>
  ({
    id: 't',
    roomId: 'r',
    roomNumber: '101',
    type: 'Stayover',
    status: 'Open',
    assigneeId: null,
    priorityScore: 20,
    arrivalToday: false,
    expectedArrivalTime: null,
    dueBy: null,
    stayId: null,
    businessDate: '2026-12-25',
    notes: null,
    roomCleanliness: 'Dirty',
    awaitingInspection: false,
    createdAt: '2026-12-25T08:00:00Z',
    startedAt: null,
    completedAt: null,
    ...patch,
  }) as CleaningTaskResponse;

describe('H4 deferred tasks in the lists (task 3.3)', () => {
  it('a housekeeper sees their own and unassigned deferred tasks as waiting, not someone else’s', () => {
    const groups = myTaskGroups(
      [
        task({ id: 'mine', status: 'Deferred', assigneeId: 'me' }),
        task({ id: 'free', status: 'Deferred' }),
        task({ id: 'other', status: 'Deferred', assigneeId: 'colleague' }),
      ],
      'me',
    );

    expect(groups.waiting.map((item) => item.id)).toEqual(['mine', 'free']);
    expect(groups.assigned).toEqual([]);
    expect(groups.claimable).toEqual([]);
  });

  it('the supervisor keeps deferred tasks among the active ones', () => {
    expect(
      supervisorGroups([task({ id: 'deferred', status: 'Deferred', assigneeId: 'me' })]).active.map((item) => item.id),
    ).toEqual(['deferred']);
  });
});
