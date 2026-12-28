import { ChangeDetectionStrategy, Component, computed, forwardRef, input, output } from '@angular/core';
import { CatalogResponse, FieldView } from '@hos/shared/api-client';
import { TranslocoPipe } from '@hos/shared/i18n';
import {
  IconComponent,
  MatButton,
  MatFormField,
  MatIconButton,
  MatInput,
  MatLabel,
  MatOption,
  MatSelect,
} from '@hos/shared/ui';
import {
  arity,
  comparisonComplete,
  comparisonFor,
  ComparisonDraft,
  expandList,
  fieldKey,
  GroupDraft,
  initialValues,
  newComparison,
  operatorsFor,
  triggerOf,
  valueKey,
} from './automation-model';

/**
 * One group of a rule's conditions (task 5.3): "all"/"any" of its conditions and, on the first level, of nested groups
 * (the DSL allows two levels). Each condition offers only the trigger's fields, the operators of the field's type and
 * values of that type — a list for an enum, yes/no for a boolean, numbers for a number.
 */
@Component({
  selector: 'hos-condition-group',
  imports: [
    TranslocoPipe,
    IconComponent,
    MatButton,
    MatIconButton,
    MatFormField,
    MatLabel,
    MatInput,
    MatSelect,
    MatOption,
    forwardRef(() => ConditionGroupComponent),
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block' },
  template: `
    <fieldset
      class="m-0 flex flex-col gap-3 rounded-hos-md border border-hos-border p-3"
      [class.bg-hos-surface-subtle]="depth() > 1"
    >
      <legend class="px-1 text-hos-sm">
        <mat-form-field class="w-60" subscriptSizing="dynamic">
          <mat-label>{{ 'automations.builder.match' | transloco }}</mat-label>
          <mat-select [value]="group().all" (valueChange)="changed.emit({ ...group(), all: $event })">
            <mat-option [value]="true">{{ 'automations.builder.all' | transloco }}</mat-option>
            <mat-option [value]="false">{{ 'automations.builder.any' | transloco }}</mat-option>
          </mat-select>
        </mat-form-field>
      </legend>

      @for (item of group().items; track $index; let index = $index) {
        @if (item.kind === 'comparison') {
          <div class="flex flex-wrap items-start gap-2" [attr.data-testid]="'condition-' + depth() + '-' + index">
            <mat-form-field class="w-60" subscriptSizing="dynamic">
              <mat-label>{{ 'automations.builder.field' | transloco }}</mat-label>
              <mat-select [value]="item.field" (valueChange)="setField(index, $event)">
                @for (field of fields(); track field.name) {
                  <mat-option [value]="field.name">{{ fieldKey(field.name) | transloco }}</mat-option>
                }
              </mat-select>
            </mat-form-field>
            <mat-form-field class="w-48" subscriptSizing="dynamic">
              <mat-label>{{ 'automations.builder.operator' | transloco }}</mat-label>
              <mat-select [value]="item.op" (valueChange)="setOperator(index, $event)">
                @for (op of operators(item); track op) {
                  <mat-option [value]="op">{{ 'automations.operators.' + op | transloco }}</mat-option>
                }
              </mat-select>
            </mat-form-field>
            @if (field(item); as field) {
              @switch (valueKind(field, item.op)) {
                @case ('enum-many') {
                  <mat-form-field class="w-64" subscriptSizing="dynamic">
                    <mat-label>{{ 'automations.builder.values' | transloco }}</mat-label>
                    <mat-select multiple [value]="item.values" (valueChange)="setValues(index, $event)">
                      @for (value of field.values ?? []; track value) {
                        <mat-option [value]="value">{{ valueKey(value) | transloco }}</mat-option>
                      }
                    </mat-select>
                  </mat-form-field>
                }
                @case ('enum') {
                  <mat-form-field class="w-56" subscriptSizing="dynamic">
                    <mat-label>{{ 'automations.builder.value' | transloco }}</mat-label>
                    <mat-select [value]="item.values[0]" (valueChange)="setValues(index, [$event])">
                      @for (value of field.values ?? []; track value) {
                        <mat-option [value]="value">{{ valueKey(value) | transloco }}</mat-option>
                      }
                    </mat-select>
                  </mat-form-field>
                }
                @case ('boolean') {
                  <mat-form-field class="w-36" subscriptSizing="dynamic">
                    <mat-label>{{ 'automations.builder.value' | transloco }}</mat-label>
                    <mat-select [value]="item.values[0]" (valueChange)="setValues(index, [$event])">
                      <mat-option value="true">{{ 'automations.yes' | transloco }}</mat-option>
                      <mat-option value="false">{{ 'automations.no' | transloco }}</mat-option>
                    </mat-select>
                  </mat-form-field>
                }
                @case ('none') {}
                @default {
                  @for (slot of slots(item); track slot) {
                    <mat-form-field class="w-36" subscriptSizing="dynamic">
                      <mat-label>{{
                        (item.op === 'between'
                          ? slot === 0
                            ? 'automations.builder.from'
                            : 'automations.builder.to'
                          : 'automations.builder.value'
                        ) | transloco
                      }}</mat-label>
                      <input
                        matInput
                        [type]="field.type === 'number' ? 'number' : 'text'"
                        [attr.inputmode]="field.type === 'number' ? 'decimal' : null"
                        [value]="item.values[slot] ?? ''"
                        (input)="setValue(index, slot, $event)"
                      />
                    </mat-form-field>
                  }
                }
              }
              @if (!complete(field, item)) {
                <span class="self-center text-hos-xs text-hos-warning">{{
                  'automations.builder.incomplete' | transloco
                }}</span>
              }
            }
            <button
              mat-icon-button
              type="button"
              class="self-center"
              [attr.aria-label]="'automations.builder.removeCondition' | transloco"
              (click)="remove(index)"
            >
              <hos-icon name="delete" size="sm" />
            </button>
          </div>
        } @else {
          <div class="flex items-start gap-2">
            <hos-condition-group
              class="flex-1"
              [catalog]="catalog()"
              [trigger]="trigger()"
              [group]="item"
              [depth]="depth() + 1"
              (changed)="replace(index, $event)"
            />
            <button
              mat-icon-button
              type="button"
              [attr.aria-label]="'automations.builder.removeGroup' | transloco"
              (click)="remove(index)"
            >
              <hos-icon name="delete" size="sm" />
            </button>
          </div>
        }
      } @empty {
        <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'automations.builder.noConditions' | transloco }}</p>
      }

      <div class="flex flex-wrap gap-2">
        <button mat-button type="button" [disabled]="!canAdd()" (click)="addCondition()">
          <hos-icon matButtonIcon name="add" size="sm" class="me-1" />{{
            'automations.builder.addCondition' | transloco
          }}
        </button>
        @if (depth() < maxDepth()) {
          <button mat-button type="button" [disabled]="!canAdd()" (click)="addGroup()">
            <hos-icon matButtonIcon name="account_tree" size="sm" class="me-1" />{{
              'automations.builder.addGroup' | transloco
            }}
          </button>
        }
      </div>
    </fieldset>
  `,
})
export class ConditionGroupComponent {
  readonly catalog = input.required<CatalogResponse>();
  readonly trigger = input.required<string>();
  readonly group = input.required<GroupDraft>();
  readonly depth = input(1);
  /** Whether more conditions may be added (the rule's total is limited). */
  readonly canAdd = input(true);
  readonly changed = output<GroupDraft>();

  protected readonly fieldKey = fieldKey;
  protected readonly valueKey = valueKey;
  protected readonly fields = computed(() => triggerOf(this.catalog(), this.trigger())?.fields ?? []);
  protected readonly maxDepth = computed(() => this.catalog().limits.maxGroupDepth);

  protected field(item: ComparisonDraft): FieldView | undefined {
    return this.fields().find((field) => field.name === item.field);
  }

  protected operators(item: ComparisonDraft): readonly string[] {
    const field = this.field(item);
    return field ? operatorsFor(this.catalog(), field.type) : [];
  }

  protected valueKind(field: FieldView, op: string): 'enum-many' | 'enum' | 'boolean' | 'none' | 'input' {
    if (arity(op)[1] === 0) {
      return 'none';
    }
    if (field.type === 'enum') {
      return op === 'in' ? 'enum-many' : 'enum';
    }
    return field.type === 'boolean' ? 'boolean' : 'input';
  }

  /** Input boxes for a number or a text: two for "between", one otherwise ("in" takes a comma-separated list). */
  protected slots(item: ComparisonDraft): number[] {
    return item.op === 'between' ? [0, 1] : [0];
  }

  protected complete(field: FieldView, item: ComparisonDraft): boolean {
    return comparisonComplete(field, this.expand(field, item));
  }

  protected setField(index: number, name: string): void {
    const field = this.fields().find((candidate) => candidate.name === name);
    if (field) {
      this.replace(index, comparisonFor(this.catalog(), field));
    }
  }

  protected setOperator(index: number, op: string): void {
    const item = this.group().items[index] as ComparisonDraft;
    const field = this.field(item);
    if (field) {
      this.replace(index, { ...item, op, values: initialValues(field, op) });
    }
  }

  protected setValues(index: number, values: readonly string[]): void {
    const item = this.group().items[index] as ComparisonDraft;
    this.replace(index, { ...item, values: [...values] });
  }

  protected setValue(index: number, slot: number, event: Event): void {
    const item = this.group().items[index] as ComparisonDraft;
    const field = this.field(item);
    const text = (event.target as HTMLInputElement).value;
    const values = [...item.values];
    values[slot] = text;
    // "in" on a number or a text keeps the typed list in one box; it is split on save.
    this.replace(index, field ? { ...item, values } : item);
  }

  protected addCondition(): void {
    const comparison = newComparison(this.catalog(), this.trigger());
    if (comparison) {
      this.changed.emit({ ...this.group(), items: [...this.group().items, comparison] });
    }
  }

  protected addGroup(): void {
    const comparison = newComparison(this.catalog(), this.trigger());
    if (comparison) {
      this.changed.emit({
        ...this.group(),
        items: [...this.group().items, { kind: 'group', all: false, items: [comparison] }],
      });
    }
  }

  protected remove(index: number): void {
    this.changed.emit({ ...this.group(), items: this.group().items.filter((_, position) => position !== index) });
  }

  protected replace(index: number, item: ComparisonDraft | GroupDraft): void {
    this.changed.emit({
      ...this.group(),
      items: this.group().items.map((current, position) => (position === index ? item : current)),
    });
  }

  private expand(field: FieldView, item: ComparisonDraft): ComparisonDraft {
    return expandList(field, item);
  }
}
