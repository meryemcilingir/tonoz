import { ChangeDetectionStrategy, Component, computed, inject, resource, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Api,
  createMenuItem,
  createMenuSection,
  getDiningMenu,
  listStockItems,
  MenuItemResponse,
  MenuSectionResponse,
  OutletResponse,
  setMenuItemAvailability,
} from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { LanguageService, TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import {
  EmptyStateComponent,
  LoadErrorComponent,
  MatButton,
  MatFormField,
  MatInput,
  MatLabel,
  MatOption,
  MatProgressBar,
  MatSelect,
  MatSnackBar,
} from '@hos/shared/ui';
import { formatMoney } from '@hos/shared/util';

/** The 14 EU allergens (Regulation (EU) No 1169/2011) as the server codes them (ADR-0027 §3). */
const EU_ALLERGENS = [
  'Gluten',
  'Crustaceans',
  'Eggs',
  'Fish',
  'Peanuts',
  'Soybeans',
  'Milk',
  'Nuts',
  'Celery',
  'Mustard',
  'Sesame',
  'Sulphites',
  'Lupin',
  'Molluscs',
] as const;

const STATIONS = ['Kitchen', 'Bar'] as const;

/** A new dish as the form holds it. */
interface DishDraft {
  sectionId: string;
  nameEn: string;
  nameTr: string;
  price: string;
  station: string;
  stockItemId: string;
  allergens: string[];
}

const EMPTY_DISH: DishDraft = {
  sectionId: '',
  nameEn: '',
  nameTr: '',
  price: '',
  station: 'Kitchen',
  stockItemId: '',
  allergens: [],
};

/**
 * The room-service menu (task 3.12; D1, ADR-0027): sections and dishes per outlet with their price, station and EU
 * allergens; a dish is taken off the guests' menu and put back with one tap, new sections and dishes are added here.
 * Names are kept per language (English required, Turkish optional; guests see their language or English).
 */
@Component({
  selector: 'hos-menu-page',
  imports: [
    FormsModule,
    TranslocoPipe,
    EmptyStateComponent,
    LoadErrorComponent,
    MatButton,
    MatFormField,
    MatLabel,
    MatInput,
    MatSelect,
    MatOption,
    MatProgressBar,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-5xl flex-col gap-6 p-4 md:p-6">
      <header>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'dining.menu.title' | transloco }}</h1>
        <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'dining.menu.subtitle' | transloco }}</p>
      </header>

      @if (menu.error() && !menu.hasValue()) {
        <hos-load-error [message]="'dining.loadFailed' | transloco" (retry)="menu.reload()" />
      } @else if (!menu.hasValue()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else if (menu.value().outlets.length === 0) {
        <hos-empty-state icon="restaurant_menu" [title]="'dining.menu.noOutlet' | transloco" />
      } @else {
        @for (outlet of menu.value().outlets; track outlet.id) {
          <section class="flex flex-col gap-4" [attr.aria-labelledby]="'outlet-' + outlet.id">
            <h2 [id]="'outlet-' + outlet.id" class="m-0 text-hos-xl font-semibold">{{ text(outlet.name) }}</h2>
            @for (section of sectionsOf(outlet); track section.id) {
              <div class="flex flex-col gap-2" [attr.data-section]="text(section.name)">
                <h3 class="m-0 text-hos-md font-semibold">{{ text(section.name) }}</h3>
                <ul class="m-0 flex list-none flex-col gap-2 p-0">
                  @for (item of itemsOf(section); track item.id) {
                    <li
                      class="flex flex-wrap items-center gap-3 rounded-hos-md border border-hos-border bg-hos-surface px-4 py-3"
                      [attr.data-item]="text(item.name)"
                    >
                      <span class="min-w-0 flex-1">
                        <span class="block font-medium">{{ text(item.name) }}</span>
                        <span class="block text-hos-xs text-hos-text-secondary">
                          {{ 'dining.station.' + item.station | transloco }}
                          @if (item.allergens.length > 0) {
                            · {{ allergenList(item) }}
                          }
                          @if (item.stockQuantity !== null && item.stockQuantity !== undefined) {
                            · {{ 'dining.menu.inStock' | transloco: { count: item.stockQuantity } }}
                          }
                        </span>
                      </span>
                      <span class="data-text font-semibold">{{ price(item) }}</span>
                      <span class="text-hos-sm" [class.text-hos-text-secondary]="!item.isAvailable">
                        {{ (item.isAvailable ? 'dining.menu.available' : 'dining.menu.unavailable') | transloco }}
                      </span>
                      <button mat-stroked-button type="button" [disabled]="busy()" (click)="toggle(item)">
                        {{ (item.isAvailable ? 'dining.menu.takeOff' : 'dining.menu.putBack') | transloco }}
                      </button>
                    </li>
                  } @empty {
                    <li class="text-hos-sm text-hos-text-secondary">{{ 'dining.menu.noDishes' | transloco }}</li>
                  }
                </ul>
              </div>
            }
            <form class="flex flex-wrap items-start gap-3" (ngSubmit)="addSection(outlet)">
              <mat-form-field class="w-64">
                <mat-label>{{ 'dining.menu.newSection' | transloco }}</mat-label>
                <input matInput maxlength="80" [name]="'section-' + outlet.id" [(ngModel)]="sectionName" />
              </mat-form-field>
              <button mat-button type="submit" class="mt-2" [disabled]="busy() || !sectionName().trim()">
                {{ 'dining.menu.addSection' | transloco }}
              </button>
            </form>
          </section>
        }

        <section class="flex flex-col gap-3 border-t border-hos-divider pt-4" aria-labelledby="new-dish">
          <h2 id="new-dish" class="m-0 text-hos-lg font-semibold">{{ 'dining.menu.newDish' | transloco }}</h2>
          <form class="flex flex-col gap-2" (ngSubmit)="addDish()">
            <div class="flex flex-wrap gap-3">
              <mat-form-field class="w-56">
                <mat-label>{{ 'dining.menu.section' | transloco }}</mat-label>
                <mat-select
                  name="sectionId"
                  required
                  [ngModel]="dish().sectionId"
                  (ngModelChange)="patch({ sectionId: $event })"
                >
                  @for (section of menu.value().sections; track section.id) {
                    <mat-option [value]="section.id">{{ text(section.name) }}</mat-option>
                  }
                </mat-select>
              </mat-form-field>
              <mat-form-field class="w-56">
                <mat-label>{{ 'dining.menu.nameEn' | transloco }}</mat-label>
                <input
                  matInput
                  name="nameEn"
                  required
                  maxlength="120"
                  [ngModel]="dish().nameEn"
                  (ngModelChange)="patch({ nameEn: $event })"
                />
              </mat-form-field>
              <mat-form-field class="w-56">
                <mat-label>{{ 'dining.menu.nameTr' | transloco }}</mat-label>
                <input
                  matInput
                  name="nameTr"
                  maxlength="120"
                  [ngModel]="dish().nameTr"
                  (ngModelChange)="patch({ nameTr: $event })"
                />
              </mat-form-field>
              <mat-form-field class="w-36">
                <mat-label>{{ 'dining.menu.price' | transloco: { currency: currency() } }}</mat-label>
                <input
                  matInput
                  name="price"
                  required
                  inputmode="decimal"
                  pattern="^\\d{1,6}([.,]\\d{1,2})?$"
                  [ngModel]="dish().price"
                  (ngModelChange)="patch({ price: $event })"
                />
              </mat-form-field>
              <mat-form-field class="w-40">
                <mat-label>{{ 'dining.menu.station' | transloco }}</mat-label>
                <mat-select name="station" [ngModel]="dish().station" (ngModelChange)="patch({ station: $event })">
                  @for (station of stations; track station) {
                    <mat-option [value]="station">{{ 'dining.station.' + station | transloco }}</mat-option>
                  }
                </mat-select>
              </mat-form-field>
              <mat-form-field class="w-56">
                <mat-label>{{ 'dining.menu.stockItem' | transloco }}</mat-label>
                <mat-select
                  name="stockItemId"
                  [ngModel]="dish().stockItemId"
                  (ngModelChange)="patch({ stockItemId: $event })"
                >
                  <mat-option value="">{{ 'dining.menu.noStock' | transloco }}</mat-option>
                  @for (stock of stockItems.value() ?? []; track stock.id) {
                    <mat-option [value]="stock.id">{{ stock.name }}</mat-option>
                  }
                </mat-select>
              </mat-form-field>
            </div>
            <fieldset class="m-0 flex flex-wrap gap-x-4 gap-y-1 border-0 p-0">
              <legend class="mb-1 p-0 text-hos-sm font-medium">{{ 'dining.menu.allergens' | transloco }}</legend>
              @for (code of allergens; track code) {
                <label class="flex min-h-9 items-center gap-1 text-hos-sm">
                  <input type="checkbox" [checked]="dish().allergens.includes(code)" (change)="toggleAllergen(code)" />
                  {{ 'dining.allergen.' + code | transloco }}
                </label>
              }
            </fieldset>
            <div>
              <button mat-flat-button type="submit" [disabled]="busy() || !canAddDish()">
                {{ 'dining.menu.addDish' | transloco }}
              </button>
            </div>
          </form>
        </section>
      }
    </div>
  `,
})
export class MenuPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly language = inject(LanguageService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);

  protected readonly allergens = EU_ALLERGENS;
  protected readonly stations = STATIONS;
  protected readonly busy = signal(false);
  protected readonly sectionName = signal('');
  protected readonly dish = signal<DishDraft>(EMPTY_DISH);

  protected readonly menu = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(getDiningMenu),
  });
  protected readonly stockItems = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(listStockItems),
  });
  /** The menu's currency (every dish of a property is priced in it). */
  protected readonly currency = computed(() => this.menu.value()?.items[0]?.price.currency ?? 'EUR');
  protected readonly canAddDish = computed(() => {
    const dish = this.dish();
    return !!dish.sectionId && !!dish.nameEn.trim() && /^\d{1,6}([.,]\d{1,2})?$/.test(dish.price.trim());
  });

  protected text(names: Readonly<Record<string, string>>): string {
    return names[this.language.current()] ?? names['en'] ?? Object.values(names)[0] ?? '';
  }

  protected sectionsOf(outlet: OutletResponse): MenuSectionResponse[] {
    return (this.menu.value()?.sections ?? [])
      .filter((section) => section.outletId === outlet.id)
      .sort((a, b) => a.sortOrder - b.sortOrder);
  }

  protected itemsOf(section: MenuSectionResponse): MenuItemResponse[] {
    return (this.menu.value()?.items ?? []).filter((item) => item.sectionId === section.id);
  }

  protected price(item: MenuItemResponse): string {
    return formatMoney(item.price.amount, item.price.currency, this.language.current());
  }

  protected allergenList(item: MenuItemResponse): string {
    return item.allergens.map((code) => this.transloco.translate(`dining.allergen.${code}`)).join(', ');
  }

  protected patch(change: Partial<DishDraft>): void {
    this.dish.update((dish) => ({ ...dish, ...change }));
  }

  protected toggleAllergen(code: string): void {
    this.dish.update((dish) => ({
      ...dish,
      allergens: dish.allergens.includes(code)
        ? dish.allergens.filter((candidate) => candidate !== code)
        : [...dish.allergens, code],
    }));
  }

  protected toggle(item: MenuItemResponse): Promise<void> {
    return this.run(
      () => this.api.invoke(setMenuItemAvailability, { id: item.id, body: { available: !item.isAvailable } }),
      'dining.menu.saved',
    );
  }

  protected addSection(outlet: OutletResponse): Promise<void> {
    const name = this.sectionName().trim();
    const sortOrder = this.sectionsOf(outlet).length + 1;
    return this.run(async () => {
      await this.api.invoke(createMenuSection, { id: outlet.id, body: { name: { en: name }, sortOrder } });
      this.sectionName.set('');
    }, 'dining.menu.sectionAdded');
  }

  protected addDish(): Promise<void> {
    const dish = this.dish();
    const name: Record<string, string> = { en: dish.nameEn.trim() };
    if (dish.nameTr.trim()) {
      name['tr'] = dish.nameTr.trim();
    }
    const section = this.menu.value()?.sections.find((candidate) => candidate.id === dish.sectionId);
    return this.run(async () => {
      await this.api.invoke(createMenuItem, {
        body: {
          sectionId: dish.sectionId,
          name,
          description: null,
          price: { amount: dish.price.trim().replace(',', '.'), currency: this.currency() },
          allergens: dish.allergens,
          station: dish.station,
          stockItemId: dish.stockItemId || null,
          sortOrder: section ? this.itemsOf(section).length + 1 : 1,
        },
      });
      this.dish.set({ ...EMPTY_DISH, sectionId: dish.sectionId });
    }, 'dining.menu.dishAdded');
  }

  private async run(action: () => Promise<unknown>, done: string): Promise<void> {
    this.busy.set(true);
    try {
      await action();
      this.menu.reload();
      this.snackBar.open(this.transloco.translate(done), undefined, { duration: 3000 });
    } catch {
      this.snackBar.open(this.transloco.translate('dining.menu.failed'), undefined, { duration: 5000 });
    } finally {
      this.busy.set(false);
    }
  }
}
