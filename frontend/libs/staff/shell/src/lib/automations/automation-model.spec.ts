import { CatalogResponse } from '@hos/shared/api-client';
import {
  actionsFor,
  emptyDraft,
  fromActionsJson,
  fromConditionsJson,
  missing,
  RuleDraft,
  toActionsJson,
  toConditionsJson,
} from './automation-model';

const catalog: CatalogResponse = {
  triggers: [
    {
      eventType: 'guestservices.sla-breached',
      module: 'GuestServices',
      subjects: ['request'],
      fields: [
        { name: 'category', type: 'enum', source: 'payload', inTimeline: true, values: ['Towels', 'Amenities'] },
        { name: 'minutesLate', type: 'number', source: 'payload', inTimeline: true, values: null },
      ],
    },
    {
      eventType: 'frontdesk.stay-checked-in',
      module: 'FrontDesk',
      subjects: ['room', 'stay'],
      fields: [{ name: 'vip', type: 'boolean', source: 'payload', inTimeline: true, values: null }],
    },
  ],
  actions: [
    {
      type: 'notify',
      needs: [],
      permitted: true,
      parameters: [
        { name: 'audience', type: 'enum', required: true, values: ['Housekeeping'], maxLength: 200 },
        { name: 'message', type: 'string', required: true, values: null, maxLength: 200 },
      ],
    },
    { type: 'set-request-priority', needs: ['request'], permitted: true, parameters: [] },
    { type: 'create-hk-task', needs: ['room'], permitted: false, parameters: [] },
  ],
  templates: [],
  operators: [
    { type: 'number', operators: ['eq', 'neq', 'in', 'gt', 'gte', 'lt', 'lte', 'between'] },
    { type: 'enum', operators: ['eq', 'neq', 'in'] },
    { type: 'boolean', operators: ['isTrue', 'eq'] },
    { type: 'string', operators: ['eq', 'neq', 'in', 'contains'] },
  ],
  limits: { maxGroupDepth: 2, maxComparisons: 10, maxActions: 5, maxNameLength: 120, maxDepth: 3 },
};

describe('automation model (task 5.3)', () => {
  it('converts a draft to the stored DSL with typed values and reads it back', () => {
    const draft: RuleDraft = {
      name: 'Late towels',
      trigger: 'guestservices.sla-breached',
      enabled: true,
      conditions: {
        kind: 'group',
        all: true,
        items: [
          { kind: 'comparison', field: 'category', op: 'in', values: ['Towels', 'Amenities'] },
          {
            kind: 'group',
            all: false,
            items: [
              { kind: 'comparison', field: 'minutesLate', op: 'between', values: ['10', '60'] },
              { kind: 'comparison', field: 'minutesLate', op: 'in', values: ['5, 6'] },
            ],
          },
        ],
      },
      actions: [{ type: 'notify', params: { audience: 'Housekeeping', message: '  Late  ' }, stopOnFailure: true }],
    };

    const conditions = toConditionsJson(catalog, draft.trigger, draft.conditions);
    expect(conditions).toEqual({
      all: [
        { field: 'category', op: 'in', value: ['Towels', 'Amenities'] },
        {
          any: [
            { field: 'minutesLate', op: 'between', value: [10, 60] },
            { field: 'minutesLate', op: 'in', value: [5, 6] },
          ],
        },
      ],
    });
    expect(toActionsJson(draft.actions)).toEqual([
      { type: 'notify', params: { audience: 'Housekeeping', message: 'Late' }, stopOnFailure: true },
    ]);

    const read = fromConditionsJson(conditions);
    expect(toConditionsJson(catalog, draft.trigger, read)).toEqual(conditions);
    expect(fromActionsJson(toActionsJson(draft.actions))[0]?.stopOnFailure).toBe(true);
  });

  it('writes no conditions for an empty group and a boolean without a value for isTrue', () => {
    expect(toConditionsJson(catalog, 'frontdesk.stay-checked-in', { kind: 'group', all: true, items: [] })).toBeNull();
    expect(
      toConditionsJson(catalog, 'frontdesk.stay-checked-in', {
        kind: 'group',
        all: true,
        items: [{ kind: 'comparison', field: 'vip', op: 'isTrue', values: [] }],
      }),
    ).toEqual({ all: [{ field: 'vip', op: 'isTrue' }] });
  });

  it('offers only actions whose subject the trigger has, and says what is missing', () => {
    expect(actionsFor(catalog, 'guestservices.sla-breached').map((action) => action.type)).toEqual([
      'notify',
      'set-request-priority',
    ]);
    expect(actionsFor(catalog, 'frontdesk.stay-checked-in').map((action) => action.type)).toEqual([
      'notify',
      'create-hk-task',
    ]);

    expect(missing(catalog, emptyDraft())).toEqual([
      'automations.builder.missing.name',
      'automations.builder.missing.trigger',
    ]);
    const draft: RuleDraft = {
      ...emptyDraft(),
      name: 'x',
      trigger: 'guestservices.sla-breached',
      conditions: {
        kind: 'group',
        all: true,
        items: [{ kind: 'comparison', field: 'minutesLate', op: 'between', values: ['60', '10'] }],
      },
      actions: [{ type: 'notify', params: { audience: 'Housekeeping' }, stopOnFailure: false }],
    };
    expect(missing(catalog, draft)).toEqual([
      'automations.builder.missing.condition',
      'automations.builder.missing.parameter',
    ]);
  });
});
