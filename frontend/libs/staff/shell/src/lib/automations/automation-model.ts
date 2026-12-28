import { ActionView, CatalogResponse, FieldView, TriggerView } from '@hos/shared/api-client';

/**
 * The rule builder's model (task 5.3, ADR-0035): a draft the form edits, converted to and from the DSL the API stores
 * (`{all|any: [...]}` groups at most two levels deep, comparisons `{field, op, value}`, actions `{type, params,
 * stopOnFailure}`). The catalog decides what the form offers: only the trigger's fields, the operators of the field's
 * type, the actions whose subject the trigger provides. The server validates everything again (AU1).
 */

export interface ComparisonDraft {
  readonly kind: 'comparison';
  readonly field: string;
  readonly op: string;
  /** Values as the form holds them (text); converted to the field's type on save. */
  readonly values: readonly string[];
}

export interface GroupDraft {
  readonly kind: 'group';
  /** `all` (every condition) or `any` (at least one). */
  readonly all: boolean;
  readonly items: readonly (ComparisonDraft | GroupDraft)[];
}

export interface ActionDraft {
  readonly type: string;
  readonly params: Readonly<Record<string, string>>;
  readonly stopOnFailure: boolean;
}

export interface RuleDraft {
  readonly name: string;
  readonly trigger: string;
  readonly enabled: boolean;
  readonly conditions: GroupDraft;
  readonly actions: readonly ActionDraft[];
}

export const EMPTY_GROUP: GroupDraft = { kind: 'group', all: true, items: [] };

export function emptyDraft(): RuleDraft {
  return { name: '', trigger: '', enabled: false, conditions: EMPTY_GROUP, actions: [] };
}

/** How many values an operator takes: `[min, max]` (the API's arity). */
export function arity(op: string): readonly [number, number] {
  switch (op) {
    case 'isTrue':
      return [0, 0];
    case 'between':
      return [2, 2];
    case 'in':
      return [1, 20];
    default:
      return [1, 1];
  }
}

export function triggerOf(catalog: CatalogResponse, eventType: string): TriggerView | undefined {
  return catalog.triggers.find((trigger) => trigger.eventType === eventType);
}

export function fieldOf(catalog: CatalogResponse, eventType: string, name: string): FieldView | undefined {
  return triggerOf(catalog, eventType)?.fields.find((field) => field.name === name);
}

export function operatorsFor(catalog: CatalogResponse, type: string): readonly string[] {
  return catalog.operators.find((entry) => entry.type === type)?.operators ?? [];
}

/** The actions the trigger can carry: their subject (room, request) is on the event. */
export function actionsFor(catalog: CatalogResponse, eventType: string): readonly ActionView[] {
  const subjects = new Set(triggerOf(catalog, eventType)?.subjects ?? []);
  return catalog.actions.filter((action) => action.needs.every((need) => subjects.has(need)));
}

/** A new comparison on the trigger's first field, with that field's first operator. */
export function newComparison(catalog: CatalogResponse, eventType: string): ComparisonDraft | null {
  const field = triggerOf(catalog, eventType)?.fields[0];
  return field ? comparisonFor(catalog, field) : null;
}

/** A comparison reset for another field: the first operator of its type, empty values. */
export function comparisonFor(catalog: CatalogResponse, field: FieldView): ComparisonDraft {
  const op = operatorsFor(catalog, field.type)[0] ?? 'eq';
  return { kind: 'comparison', field: field.name, op, values: initialValues(field, op) };
}

export function initialValues(field: FieldView, op: string): string[] {
  const [min] = arity(op);
  if (min === 0) {
    return [];
  }
  if (field.type === 'boolean') {
    return ['true'];
  }
  if (field.type === 'enum' && op !== 'in') {
    return [field.values?.[0] ?? ''];
  }
  return Array.from({ length: min }, () => '');
}

/** Every condition of the group, nested ones included. */
export function comparisons(group: GroupDraft): ComparisonDraft[] {
  return group.items.flatMap((item) => (item.kind === 'comparison' ? [item] : comparisons(item)));
}

/** "in" on a number or a text: the form keeps a comma-separated list in one box; this is its list of values. */
export function expandList(field: FieldView | undefined, comparison: ComparisonDraft): ComparisonDraft {
  if (comparison.op !== 'in' || !field || field.type === 'enum') {
    return comparison;
  }
  const values = comparison.values
    .flatMap((value) => value.split(','))
    .map((value) => value.trim())
    .filter((value) => value !== '');
  return { ...comparison, values };
}

/** Whether every comparison has the values its operator needs, typed as its field needs. */
export function comparisonComplete(field: FieldView | undefined, draft: ComparisonDraft): boolean {
  if (!field) {
    return false;
  }
  const comparison = expandList(field, draft);
  const [min, max] = arity(comparison.op);
  const values = comparison.values.filter((value) => value.trim() !== '');
  if (values.length < min || values.length > max) {
    return false;
  }
  if (field.type === 'number') {
    const numbers = values.map(Number);
    const [low = 0, high = 0] = numbers;
    return numbers.every(Number.isFinite) && (comparison.op !== 'between' || low <= high);
  }
  if (field.type === 'enum') {
    return values.every((value) => field.values?.includes(value));
  }
  return true;
}

export function actionComplete(action: ActionView | undefined, draft: ActionDraft): boolean {
  return (
    !!action &&
    action.parameters.every((parameter) => {
      const value = (draft.params[parameter.name] ?? '').trim();
      return (!parameter.required || value !== '') && value.length <= parameter.maxLength;
    })
  );
}

/** What still keeps the rule from being saved, as translation keys (the server checks the rest). */
export function missing(catalog: CatalogResponse, draft: RuleDraft): string[] {
  const reasons: string[] = [];
  if (!draft.name.trim()) {
    reasons.push('automations.builder.missing.name');
  }
  if (!triggerOf(catalog, draft.trigger)) {
    reasons.push('automations.builder.missing.trigger');
    return reasons;
  }
  if (
    comparisons(draft.conditions).some((item) => !comparisonComplete(fieldOf(catalog, draft.trigger, item.field), item))
  ) {
    reasons.push('automations.builder.missing.condition');
  }
  if (draft.actions.length === 0) {
    reasons.push('automations.builder.missing.action');
  } else if (
    draft.actions.some(
      (action) =>
        !actionComplete(
          catalog.actions.find((entry) => entry.type === action.type),
          action,
        ),
    )
  ) {
    reasons.push('automations.builder.missing.parameter');
  }
  return reasons;
}

// ---------- DSL <-> draft ----------

type Json = null | boolean | number | string | Json[] | { [key: string]: Json };

/** The draft's conditions in the API's form; `null` without any condition. */
export function toConditionsJson(catalog: CatalogResponse, trigger: string, group: GroupDraft): Json {
  if (comparisons(group).length === 0) {
    return null;
  }
  return groupJson(catalog, trigger, group);
}

function groupJson(catalog: CatalogResponse, trigger: string, group: GroupDraft): Json {
  const items: Json[] = group.items
    .filter((item) => item.kind === 'comparison' || comparisons(item).length > 0)
    .map((item) =>
      item.kind === 'comparison' ? comparisonJson(catalog, trigger, item) : groupJson(catalog, trigger, item),
    );
  return { [group.all ? 'all' : 'any']: items };
}

function comparisonJson(catalog: CatalogResponse, trigger: string, draft: ComparisonDraft): Json {
  const field = fieldOf(catalog, trigger, draft.field);
  const comparison = expandList(field, draft);
  const [, max] = arity(comparison.op);
  const typed = comparison.values
    .filter((value) => value.trim() !== '')
    .map((value): Json => {
      if (field?.type === 'number') {
        return Number(value);
      }
      if (field?.type === 'boolean') {
        return value === 'true';
      }
      return field?.type === 'enum' ? value : value.trim();
    });
  if (max === 0) {
    return { field: comparison.field, op: comparison.op };
  }
  return { field: comparison.field, op: comparison.op, value: max === 1 ? (typed[0] ?? null) : typed };
}

export function toActionsJson(actions: readonly ActionDraft[]): Json {
  return actions.map((action) => {
    const params: Record<string, Json> = {};
    for (const [name, value] of Object.entries(action.params)) {
      if (value.trim() !== '') {
        params[name] = value.trim();
      }
    }
    const json: Record<string, Json> = { type: action.type, params };
    if (action.stopOnFailure) {
      json['stopOnFailure'] = true;
    }
    return json;
  });
}

/** A stored rule's conditions as a draft (top level always a group). */
export function fromConditionsJson(json: unknown): GroupDraft {
  const group = readGroup(json);
  return group ?? EMPTY_GROUP;
}

function readGroup(json: unknown): GroupDraft | null {
  if (!json || typeof json !== 'object' || Array.isArray(json)) {
    return null;
  }
  const record = json as Record<string, unknown>;
  const all = Array.isArray(record['all']);
  const items = (all ? record['all'] : record['any']) as unknown;
  if (!Array.isArray(items)) {
    return null;
  }
  const read: (ComparisonDraft | GroupDraft)[] = [];
  for (const item of items) {
    const comparison = readComparison(item);
    const nested = comparison ? null : readGroup(item);
    if (comparison) {
      read.push(comparison);
    } else if (nested) {
      read.push(nested);
    }
  }
  return { kind: 'group', all, items: read };
}

function readComparison(json: unknown): ComparisonDraft | null {
  if (!json || typeof json !== 'object' || Array.isArray(json)) {
    return null;
  }
  const record = json as Record<string, unknown>;
  if (typeof record['field'] !== 'string' || typeof record['op'] !== 'string') {
    return null;
  }
  const value = record['value'];
  const values = value === undefined || value === null ? [] : Array.isArray(value) ? value : [value];
  const op = record['op'];
  // A stored "in" list of numbers or texts goes back into its one box; an enum list stays a list (a multiple select).
  const texts = values.map((item) => String(item));
  const oneBox = op === 'in' && values.length > 0 && typeof values[0] !== 'string';
  return { kind: 'comparison', field: record['field'], op, values: oneBox ? [texts.join(', ')] : texts };
}

export function fromActionsJson(json: unknown): ActionDraft[] {
  if (!Array.isArray(json)) {
    return [];
  }
  return json
    .filter(
      (item): item is Record<string, unknown> => !!item && typeof item === 'object' && typeof item['type'] === 'string',
    )
    .map((item) => {
      const params =
        item['params'] && typeof item['params'] === 'object' ? (item['params'] as Record<string, unknown>) : {};
      return {
        type: item['type'] as string,
        params: Object.fromEntries(Object.entries(params).map(([name, value]) => [name, String(value ?? '')])),
        stopOnFailure: item['stopOnFailure'] === true,
      };
    });
}

/** The translation key of a trigger's sentence ("a guest checks in"). */
export function triggerKey(eventType: string): string {
  return `automations.triggers.${eventType}`;
}

/** The translation key of a field's label; enrichment fields (`stay.night`) are nested. */
export function fieldKey(name: string): string {
  return `automations.fields.${name}`;
}

/** The translation key of an enum value (one flat list: the values do not collide across fields). */
export function valueKey(value: string): string {
  return `automations.values.${value}`;
}
