import { HttpErrorResponse } from '@angular/common/http';
import { computed, inject, Injectable, signal } from '@angular/core';
import {
  Api,
  cancelMyOrder,
  getMyMenu,
  GuestMenuItemResponse,
  GuestMenuResponse,
  GuestOrderResponse,
  listMyOrders,
  placeMyOrder,
} from '@hos/shared/api-client';
import { idempotent } from '@hos/shared/auth';
import { problemCode } from '@hos/shared/util';
import { RealtimeConnection } from '@hos/shared/realtime';

/** Realtime hints of Dining to the guest's stay group (task 3.4). */
export const ORDERS_CHANGED = 'dining.orders-changed';
export const MENU_CHANGED = 'dining.menu-changed';

/** The 14 EU allergens (Regulation (EU) No 1169/2011) as the server codes them, plus `Other`. */
export const EU_ALLERGENS = [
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

export interface CartLine {
  readonly item: GuestMenuItemResponse;
  readonly quantity: number;
}

/** The outcome of placing an order, in the guest's terms. */
export type OrderOutcome =
  | { readonly kind: 'placed'; readonly order: GuestOrderResponse }
  | { readonly kind: 'unavailable'; readonly items: readonly string[] }
  | { readonly kind: 'failed' };

export const MAX_QUANTITY = 20;

/** Orders that are still on their way (the guest may cancel only while `Placed`). */
export function isOrderOpen(status: string): boolean {
  return ['Placed', 'Accepted', 'Preparing', 'Ready', 'PickedUp'].includes(status);
}

/**
 * Room service for the guest (task 3.4): the menu in the guest's language, a cart kept in memory only (never in the
 * browser's storage), orders and their status — live through the guest hub. Prices on screen are the menu's; the server
 * prices the order itself (D5), the cart only names items and quantities.
 */
@Injectable({ providedIn: 'root' })
export class GuestDiningStore {
  private readonly api = inject(Api);
  private readonly realtime = inject(RealtimeConnection);
  private readonly menuSignal = signal<GuestMenuResponse | null>(null);
  private readonly ordersSignal = signal<GuestOrderResponse[] | null>(null);
  private readonly cartSignal = signal<CartLine[]>([]);
  private readonly failedSignal = signal(false);
  private language = 'en';
  private listening = false;

  readonly menu = this.menuSignal.asReadonly();
  readonly orders = this.ordersSignal.asReadonly();
  readonly cart = this.cartSignal.asReadonly();
  readonly failed = this.failedSignal.asReadonly();
  readonly openOrders = computed(() => (this.ordersSignal() ?? []).filter((order) => isOrderOpen(order.status)));
  readonly cartCount = computed(() => this.cartSignal().reduce((sum, line) => sum + line.quantity, 0));
  /** The guest's coded food allergies (and hints from older records) the menu can warn about. */
  readonly myAllergens = computed(() => this.menuSignal()?.myAllergens ?? []);

  /** Cart lines whose item contains one of the guest's allergens: the warning before ordering (ADR-0027 §3). */
  readonly cartWarnings = computed(() =>
    this.cartSignal()
      .map((line) => ({ line, allergens: this.matches(line.item) }))
      .filter((entry) => entry.allergens.length > 0),
  );

  /** Loads menu and orders in `language` and starts listening (idempotent). */
  async start(language: string): Promise<void> {
    this.language = language;
    if (!this.listening) {
      this.listening = true;
      this.realtime.onMessage(ORDERS_CHANGED, () => void this.loadOrders());
      this.realtime.onMessage(MENU_CHANGED, () => void this.loadMenu());
      this.realtime.onReconnected(() => void this.reload());
      void this.realtime.start();
    }
    await this.reload();
  }

  async reload(): Promise<void> {
    await Promise.all([this.loadMenu(), this.loadOrders()]);
  }

  /** The menu again, in another language (the cart keeps its items). */
  async useLanguage(language: string): Promise<void> {
    if (language !== this.language) {
      this.language = language;
      await this.loadMenu();
    }
  }

  /** The guest's allergens found in an item (codes). */
  matches(item: GuestMenuItemResponse): string[] {
    const mine = new Set(this.myAllergens().map((allergen) => allergen.allergen));
    return item.allergens.filter((allergen) => mine.has(allergen));
  }

  add(item: GuestMenuItemResponse): void {
    this.setQuantity(item, (this.cartSignal().find((line) => line.item.id === item.id)?.quantity ?? 0) + 1);
  }

  setQuantity(item: GuestMenuItemResponse, quantity: number): void {
    const bounded = Math.max(0, Math.min(MAX_QUANTITY, quantity));
    const others = this.cartSignal().filter((line) => line.item.id !== item.id);
    const existing = this.cartSignal().findIndex((line) => line.item.id === item.id);
    if (bounded === 0) {
      this.cartSignal.set(others);
    } else if (existing >= 0) {
      this.cartSignal.update((lines) =>
        lines.map((line) => (line.item.id === item.id ? { item, quantity: bounded } : line)),
      );
    } else {
      this.cartSignal.set([...this.cartSignal(), { item, quantity: bounded }]);
    }
  }

  clearCart(): void {
    this.cartSignal.set([]);
  }

  /** `key` is the user action's Idempotency-Key: a retry of the same tap is placed once (D1). */
  async place(outletId: string, notes: string, key: string): Promise<OrderOutcome> {
    const lines = this.cartSignal();
    try {
      const order = await this.api.invoke(
        placeMyOrder,
        {
          body: {
            outletId,
            lines: lines.map((line) => ({ menuItemId: line.item.id, quantity: line.quantity, notes: null })),
            notes: notes.trim() || null,
            language: this.language,
          },
        },
        idempotent(key),
      );
      this.cartSignal.set([]);
      await Promise.all([this.loadOrders(), this.loadMenu()]);
      return { kind: 'placed', order };
    } catch (error) {
      const code = error instanceof HttpErrorResponse ? problemCode(error) : null;
      if (code === 'dining.item_unavailable' || code === 'dining.sold_out') {
        // The menu changed since the guest filled the cart: reload and name what can no longer be ordered.
        await this.loadMenu();
        const available = new Set(
          this.allItems()
            .filter((item) => item.available)
            .map((item) => item.id),
        );
        const gone = lines.filter((line) => !available.has(line.item.id));
        this.cartSignal.set(lines.filter((line) => available.has(line.item.id)));
        return { kind: 'unavailable', items: gone.map((line) => line.item.name) };
      }
      return { kind: 'failed' };
    }
  }

  /** Cancels an order the kitchen has not accepted yet; returns whether it worked. */
  async cancel(orderId: string): Promise<boolean> {
    try {
      await this.api.invoke(cancelMyOrder, { id: orderId });
      await Promise.all([this.loadOrders(), this.loadMenu()]);
      return true;
    } catch {
      await this.loadOrders();
      return false;
    }
  }

  private allItems(): GuestMenuItemResponse[] {
    return (this.menuSignal()?.outlets ?? []).flatMap((outlet) => outlet.sections.flatMap((section) => section.items));
  }

  private async loadMenu(): Promise<void> {
    try {
      this.menuSignal.set(await this.api.invoke(getMyMenu, { language: this.language }));
      this.failedSignal.set(false);
      // An item switched off meanwhile leaves the cart's prices and availability as the menu now shows them.
      const items = new Map(this.allItems().map((item) => [item.id, item]));
      this.cartSignal.update((lines) =>
        lines.map((line) => ({
          item: items.get(line.item.id) ?? { ...line.item, available: false },
          quantity: line.quantity,
        })),
      );
    } catch {
      this.failedSignal.set(this.menuSignal() === null);
    }
  }

  private async loadOrders(): Promise<void> {
    try {
      this.ordersSignal.set(await this.api.invoke(listMyOrders));
    } catch {
      // The list stays as it was; the menu shows a load failure if there is one.
    }
  }
}
