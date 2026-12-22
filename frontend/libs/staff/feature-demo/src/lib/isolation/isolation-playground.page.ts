import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { RlsDiagnosticResponse, SessionResponse } from '@hos/shared/api-client';
import { DemoHotel, DemoHotelSide } from '@hos/shared/auth';
import { ThemeService, checkAccent } from '@hos/shared/design-tokens';
import { TranslocoPipe } from '@hos/shared/i18n';
import { IconComponent, LanguageSwitcherComponent, MatButton, ThemeToggleComponent } from '@hos/shared/ui';
import { SOURCE_REPOSITORY_URL } from '@hos/shared/util';
import { firstValueFrom } from 'rxjs';
import { DemoStore } from '../demo.store';

/** Counts of one hotel as its own receptionist sees them. */
interface HotelFigures {
  readonly rooms: number;
  readonly reservations: number;
  readonly inHouse: number;
}

/** A request and its answer as the page shows them: no token, no trace id. */
interface ShownExchange {
  readonly request: string;
  readonly status: number;
  readonly statusText: string;
  readonly body: string;
}

/** The CI numbers of the tenant isolation suite (`tenant-isolation.json`, written and checked by the suite). */
interface IsolationSummary {
  readonly endpointChecks: number;
  readonly endpoints: number;
  readonly violations: number;
}

const REPOSITORY = SOURCE_REPOSITORY_URL;

/**
 * Tenant Isolation Playground (task 2.11, demo-and-simulation.md §5): the visitor's hotel and its sibling Harbor City
 * Hotel side by side, each in its own accent colour; Aurora's receptionist tries to read one of Harbor's reservations
 * (404, shown with the request and answer); the application role counts rows without a tenant context (0); and the
 * numbers of the isolation suite CI runs on every push.
 */
@Component({
  selector: 'hos-isolation-playground-page',
  imports: [TranslocoPipe, RouterLink, MatButton, IconComponent, ThemeToggleComponent, LanguageSwitcherComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block min-h-dvh bg-hos-bg text-hos-text-primary' },
  template: `
    <header class="flex flex-wrap items-center gap-3 border-b border-hos-border bg-hos-surface px-4 py-2">
      <a routerLink="/demo" class="inline-flex items-center gap-1 text-hos-sm">
        <hos-icon name="arrow_back" size="sm" />{{ 'demo.isolation.back' | transloco }}
      </a>
      <span class="flex-1"></span>
      <hos-language-switcher />
      <hos-theme-toggle />
    </header>

    <main class="mx-auto flex max-w-6xl flex-col gap-6 px-4 py-6">
      <div>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'demo.isolation.title' | transloco }}</h1>
        <p class="mt-2 mb-0 max-w-3xl text-hos-sm text-hos-text-secondary">{{ 'demo.isolation.lead' | transloco }}</p>
      </div>

      <section class="grid gap-4 md:grid-cols-2" aria-labelledby="hotels-title">
        <h2 id="hotels-title" class="sr-only">{{ 'demo.isolation.hotels' | transloco }}</h2>
        @for (side of sides; track side) {
          @if (hotel(side); as current) {
            <article
              class="rounded-hos-md border border-l-4 border-hos-border bg-hos-surface p-4"
              [style.border-left-color]="accent(current)"
              [attr.data-hotel]="side"
            >
              <p class="m-0 text-hos-xs text-hos-text-muted">
                {{ (side === 'Hotel' ? 'demo.isolation.yourHotel' : 'demo.isolation.otherHotel') | transloco }}
              </p>
              <h3 class="mt-1 mb-3 text-hos-lg font-semibold">{{ current.name }}</h3>
              @if (figures()[side]; as numbers) {
                <dl class="m-0 grid grid-cols-3 gap-2">
                  <div>
                    <dt class="text-hos-xs text-hos-text-secondary">{{ 'demo.isolation.rooms' | transloco }}</dt>
                    <dd class="m-0 font-mono text-hos-xl" data-testid="count-rooms">{{ numbers.rooms }}</dd>
                  </div>
                  <div>
                    <dt class="text-hos-xs text-hos-text-secondary">{{ 'demo.isolation.reservations' | transloco }}</dt>
                    <dd class="m-0 font-mono text-hos-xl" data-testid="count-reservations">
                      {{ numbers.reservations }}
                    </dd>
                  </div>
                  <div>
                    <dt class="text-hos-xs text-hos-text-secondary">{{ 'demo.isolation.inHouse' | transloco }}</dt>
                    <dd class="m-0 font-mono text-hos-xl" data-testid="count-in-house">{{ numbers.inHouse }}</dd>
                  </div>
                </dl>
              } @else if (loadFailed()) {
                <p class="m-0 text-hos-sm text-hos-danger" role="alert">
                  {{ 'demo.isolation.loadFailed' | transloco }}
                </p>
              } @else {
                <div class="h-12 rounded-hos-sm bg-hos-skeleton" aria-hidden="true"></div>
                <span class="sr-only">{{ 'demo.isolation.loading' | transloco }}</span>
              }
            </article>
          }
        }
      </section>

      <section class="rounded-hos-md border border-hos-border bg-hos-surface p-4" aria-labelledby="attempt-title">
        <h2 id="attempt-title" class="mt-0 mb-1 text-hos-md font-semibold">
          {{ 'demo.isolation.attempt.title' | transloco }}
        </h2>
        <p class="mt-0 mb-3 text-hos-sm text-hos-text-secondary">
          {{
            'demo.isolation.attempt.text'
              | transloco: { hotel: sandbox()?.hotel?.name, other: sandbox()?.sibling?.name }
          }}
        </p>
        <button mat-flat-button type="button" [disabled]="attempting() || !harborReservation()" (click)="attempt()">
          {{ 'demo.isolation.attempt.button' | transloco: { other: sandbox()?.sibling?.name } }}
        </button>
        @if (attemptResult(); as exchange) {
          <div class="mt-4 grid gap-3 md:grid-cols-2" data-testid="attempt-result">
            <div>
              <h3 class="mt-0 mb-1 text-hos-sm font-semibold">{{ 'demo.isolation.request' | transloco }}</h3>
              <pre
                tabindex="0"
                [attr.aria-label]="'demo.isolation.request' | transloco"
                class="m-0 overflow-x-auto rounded-hos-sm border border-hos-divider bg-hos-surface-subtle p-3 font-mono text-hos-xs"
                >{{ exchange.request }}</pre
              >
            </div>
            <div>
              <h3 class="mt-0 mb-1 text-hos-sm font-semibold">{{ 'demo.isolation.response' | transloco }}</h3>
              <pre
                tabindex="0"
                [attr.aria-label]="'demo.isolation.response' | transloco"
                class="m-0 overflow-x-auto rounded-hos-sm border border-hos-divider bg-hos-surface-subtle p-3 font-mono text-hos-xs"
                data-testid="attempt-response"
                >{{ exchange.status }} {{ exchange.statusText }}
{{ exchange.body }}</pre
              >
            </div>
          </div>
          <p class="mt-3 mb-0 flex items-start gap-2 text-hos-sm" role="status">
            <hos-icon name="verified_user" size="sm" variant="status" class="mt-0.5 text-hos-success" />
            <span>{{
              'demo.isolation.attempt.outcome'
                | transloco: { hotel: sandbox()?.hotel?.name, other: sandbox()?.sibling?.name, ownStatus: ownStatus() }
            }}</span>
          </p>
        }
      </section>

      <section class="rounded-hos-md border border-hos-border bg-hos-surface p-4" aria-labelledby="sql-title">
        <h2 id="sql-title" class="mt-0 mb-1 text-hos-md font-semibold">{{ 'demo.isolation.sql.title' | transloco }}</h2>
        <p class="mt-0 mb-3 text-hos-sm text-hos-text-secondary">{{ 'demo.isolation.sql.text' | transloco }}</p>
        <button mat-flat-button type="button" [disabled]="diagnosing()" (click)="diagnose()">
          {{ 'demo.isolation.sql.button' | transloco }}
        </button>
        @if (diagnostic(); as result) {
          <pre
            tabindex="0"
            [attr.aria-label]="'demo.isolation.sql.title' | transloco"
            class="mt-4 mb-0 overflow-x-auto rounded-hos-sm border border-hos-divider bg-hos-surface-subtle p-3 font-mono text-hos-xs"
            data-testid="sql-result"
          >
-- {{ 'demo.isolation.sql.as' | transloco: { role: result.databaseRole } }}
SELECT set_config('app.tenant_id', '', true);
{{ reservationsSql() }}   → {{ reservationsWithout() }} {{ 'demo.isolation.sql.rows' | transloco }}

SELECT set_config('app.tenant_id', '{{ sandbox()?.hotel?.tenantId }}', true);
{{ reservationsSql() }}   → {{ reservationsWith() }} {{ 'demo.isolation.sql.rows' | transloco }}</pre
          >
          <p class="mt-3 mb-0 text-hos-sm" role="status" data-testid="sql-summary">
            {{
              'demo.isolation.sql.summary'
                | transloco
                  : { tables: result.tables.length, without: result.totalWithoutTenant, with: result.totalInYourHotel }
            }}
          </p>
        }
        <p class="mt-4 mb-0 max-w-3xl text-hos-sm text-hos-text-secondary">
          {{ 'demo.isolation.sql.explain' | transloco }}
          <a [href]="adrUrl" target="_blank" rel="noopener">{{ 'demo.isolation.sql.adr' | transloco }}</a>
        </p>
      </section>

      <section class="rounded-hos-md border border-hos-border bg-hos-surface p-4" aria-labelledby="ci-title">
        <h2 id="ci-title" class="mt-0 mb-1 text-hos-md font-semibold">{{ 'demo.isolation.ci.title' | transloco }}</h2>
        @if (summary(); as ci) {
          <p class="m-0 text-hos-sm" data-testid="ci-summary">
            {{
              'demo.isolation.ci.text'
                | transloco: { checks: ci.endpointChecks, endpoints: ci.endpoints, leaks: ci.violations }
            }}
          </p>
        }
        <p class="mt-2 mb-0 text-hos-sm">
          <a [href]="ciUrl" target="_blank" rel="noopener">{{ 'demo.isolation.ci.link' | transloco }}</a>
        </p>
      </section>
    </main>
  `,
})
export class IsolationPlaygroundPage implements OnInit {
  private readonly http = inject(HttpClient);
  private readonly theme = inject(ThemeService);
  private readonly demo = inject(DemoStore);

  protected readonly sides: readonly DemoHotelSide[] = ['Hotel', 'Sibling'];
  protected readonly sandbox = this.demo.sandbox;
  protected readonly adrUrl = `${REPOSITORY}/blob/main/docs/adr/0002-shared-schema-multitenancy-with-rls.md`;
  protected readonly ciUrl = `${REPOSITORY}/actions/workflows/ci.yml`;

  protected readonly figures = signal<Partial<Record<DemoHotelSide, HotelFigures>>>({});
  protected readonly loadFailed = signal(false);
  protected readonly harborReservation = signal<string | null>(null);
  protected readonly attempting = signal(false);
  protected readonly attemptResult = signal<ShownExchange | null>(null);
  protected readonly ownStatus = signal<number | null>(null);
  protected readonly diagnosing = signal(false);
  protected readonly diagnostic = signal<RlsDiagnosticResponse | null>(null);
  protected readonly summary = signal<IsolationSummary | null>(null);

  private readonly tokens: Partial<Record<DemoHotelSide, string>> = {};

  private readonly reservations = computed(() =>
    this.diagnostic()?.tables.find((table) => table.table === 'reservations.reservations'),
  );
  protected readonly reservationsSql = computed(() => this.reservations()?.sql ?? '');
  protected readonly reservationsWithout = computed(() => this.reservations()?.withoutTenant ?? 0);
  protected readonly reservationsWith = computed(() => this.reservations()?.inYourHotel ?? 0);

  protected hotel(side: DemoHotelSide): DemoHotel | null {
    const sandbox = this.sandbox();
    return sandbox ? (side === 'Hotel' ? sandbox.hotel : sandbox.sibling) : null;
  }

  /** The hotel's accent for the current theme when it passes the contrast check, else the neutral strong border. */
  protected accent(hotel: DemoHotel): string | null {
    const value = this.theme.theme() === 'dark' ? (hotel.accentDark ?? null) : hotel.accentLight;
    return value && typeof checkAccent(value, this.theme.theme()) !== 'string' ? value : null;
  }

  async ngOnInit(): Promise<void> {
    void this.loadSummary();
    try {
      const [hotel, sibling] = await Promise.all([this.signIn('Hotel'), this.signIn('Sibling')]);
      this.tokens.Hotel = hotel;
      this.tokens.Sibling = sibling;
      const [hotelFigures, siblingFigures] = await Promise.all([this.figuresOf('Hotel'), this.figuresOf('Sibling')]);
      this.figures.set({ Hotel: hotelFigures, Sibling: siblingFigures });
    } catch {
      this.loadFailed.set(true);
    }
  }

  /** Aurora's receptionist asks for one of Harbor's reservations; then Harbor's own receptionist for contrast. */
  protected async attempt(): Promise<void> {
    const id = this.harborReservation();
    if (!id) {
      return;
    }

    this.attempting.set(true);
    const path = `/api/reservations/${id}`;
    try {
      const response = await this.send(path, 'Hotel');
      this.attemptResult.set({
        request: `GET ${path}\nAuthorization: Bearer •••  (${this.sandbox()?.hotel.name} · Receptionist)`,
        status: response.status,
        statusText: response.statusText,
        body: response.body,
      });
      this.ownStatus.set((await this.send(path, 'Sibling')).status);
    } finally {
      this.attempting.set(false);
    }
  }

  protected async diagnose(): Promise<void> {
    const sandbox = this.sandbox();
    if (!sandbox) {
      return;
    }

    this.diagnosing.set(true);
    try {
      this.diagnostic.set(
        await firstValueFrom(
          this.http.get<RlsDiagnosticResponse>(`/api/demo/sandboxes/${sandbox.id}/diagnostics/rls`, {
            headers: { 'X-Demo-Token': sandbox.token },
          }),
        ),
      );
    } finally {
      this.diagnosing.set(false);
    }
  }

  private async signIn(hotel: DemoHotelSide): Promise<string> {
    const sandbox = this.sandbox();
    if (!sandbox) {
      throw new Error('No demo sandbox.');
    }

    const session = await firstValueFrom(
      this.http.post<SessionResponse>(
        `/api/demo/sandboxes/${sandbox.id}/switch-role`,
        { role: 'Receptionist', hotel },
        { headers: { 'X-Demo-Token': sandbox.token } },
      ),
    );
    return session.accessToken;
  }

  private async figuresOf(side: DemoHotelSide): Promise<HotelFigures> {
    const headers = { Authorization: `Bearer ${this.tokens[side]}` };
    const today = new Date();
    const from = new Date(today.getTime() - 30 * 86_400_000).toISOString().slice(0, 10);
    const to = new Date(today.getTime() + 30 * 86_400_000).toISOString().slice(0, 10);
    const [board, reservations, stays] = await Promise.all([
      firstValueFrom(this.http.get<{ rooms: unknown[] }>('/api/insights/room-board', { headers })),
      firstValueFrom(
        this.http.get<{ id: string }[]>(`/api/reservations?arrivalFrom=${from}&arrivalTo=${to}`, { headers }),
      ),
      firstValueFrom(this.http.get<unknown[]>('/api/stays', { headers })),
    ]);
    if (side === 'Sibling') {
      this.harborReservation.set(reservations[0]?.id ?? null);
    }
    return { rooms: board.rooms.length, reservations: reservations.length, inHouse: stays.length };
  }

  /** One GET with a hotel's token; the body without the trace id (an internal detail). */
  private async send(path: string, side: DemoHotelSide): Promise<{ status: number; statusText: string; body: string }> {
    try {
      const response = await firstValueFrom(
        this.http.get(path, { headers: { Authorization: `Bearer ${this.tokens[side]}` }, observe: 'response' }),
      );
      return { status: response.status, statusText: response.statusText || 'OK', body: '{ … }' };
    } catch (error) {
      if (!(error instanceof HttpErrorResponse)) {
        throw error;
      }
      const problem = { ...((error.error ?? {}) as Record<string, unknown>) };
      delete problem['traceId'];
      return {
        status: error.status,
        statusText: error.statusText || 'Not Found',
        body: JSON.stringify(problem, null, 2),
      };
    }
  }

  private async loadSummary(): Promise<void> {
    try {
      this.summary.set(await firstValueFrom(this.http.get<IsolationSummary>('/tenant-isolation.json')));
    } catch {
      // The section keeps its link to CI.
    }
  }
}
