import { DOCUMENT } from '@angular/common';
import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, computed, inject, signal } from '@angular/core';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import { Router, RouterLink } from '@angular/router';
import { DEMO_PANEL_PARAMETER, DEMO_ROLES, DemoRole, demoPanelName } from '@hos/shared/auth';
import { ThemeService } from '@hos/shared/design-tokens';
import { TranslocoPipe } from '@hos/shared/i18n';
import { IconComponent, LanguageSwitcherComponent, MatButton, ThemeToggleComponent } from '@hos/shared/ui';
import { PRODUCT_NAME } from '@hos/shared/util';
import { CHECKOUT_HOUSEKEEPING, DEMO_PRESETS, DemoPanelSpec, DemoPreset, ROLE_HOME } from '../demo-presets';
import { DemoStore } from '../demo.store';
import { DemoGuestComponent } from './demo-guest.component';
import { DemoSimulatorComponent } from './demo-simulator.component';
import { DemoTourComponent } from './demo-tour.component';

/** What the shell shows: a preset of panels side by side, or one role alone (role bar). */
type DemoView =
  | { readonly kind: 'preset'; readonly preset: DemoPreset }
  | { readonly kind: 'role'; readonly role: DemoRole }
  | { readonly kind: 'guest' };

interface ShownPanel {
  readonly key: string;
  readonly spec: DemoPanelSpec;
  readonly frameName: string;
  readonly url: SafeResourceUrl;
}

const TOUR_DONE_KEY = 'hos.demo.tourDone';

/**
 * The demo shell (task 2.10, demo-and-simulation.md §1, §4): the role bar signs a panel in as a real role (ADR-0007),
 * presets show up to three panels side by side — each the staff app in an iframe with its own role — and on a phone one
 * panel at a time with tabs. A banner says when the visitor's hotel resets; "Reset now" starts a fresh one.
 */
@Component({
  selector: 'hos-demo-shell-page',
  imports: [
    TranslocoPipe,
    RouterLink,
    MatButton,
    IconComponent,
    ThemeToggleComponent,
    LanguageSwitcherComponent,
    DemoTourComponent,
    DemoSimulatorComponent,
    DemoGuestComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'flex h-dvh flex-col bg-hos-bg text-hos-text-primary' },
  template: `
    <!-- On a phone: brand and tools first, then the role and preset bars as one scrollable row each, so the panel keeps
         most of the screen. -->
    <header
      class="flex flex-wrap items-center gap-x-3 gap-y-2 border-b border-hos-border bg-hos-surface px-4 py-2 max-md:gap-x-2 max-md:px-3"
    >
      <p class="m-0 flex min-w-0 items-baseline gap-2">
        <span class="brand-wordmark text-[20px] leading-6">{{ productName }}</span>
        <span class="truncate text-hos-sm text-hos-text-secondary">{{ demo.sandbox()?.hotel?.name }}</span>
      </p>

      <div
        class="bar flex flex-wrap items-center gap-1 max-md:order-last max-md:w-full max-md:flex-nowrap max-md:overflow-x-auto"
        role="group"
        [attr.aria-label]="'demo.roleBar' | transloco"
      >
        <span class="mr-1 shrink-0 text-hos-xs text-hos-text-muted" aria-hidden="true">{{
          'demo.roleBar' | transloco
        }}</span>
        @for (role of roles; track role) {
          <button
            type="button"
            class="min-h-9 shrink-0 cursor-pointer rounded-hos-pill border border-hos-border bg-transparent px-2.5 text-hos-sm whitespace-nowrap text-hos-text-secondary hover:border-hos-border-strong aria-pressed:border-hos-accent aria-pressed:bg-hos-accent aria-pressed:text-hos-on-accent"
            [attr.aria-pressed]="selectedRole() === role"
            (click)="showRole(role)"
          >
            {{ 'demo.roles.' + role | transloco }}
          </button>
        }
        <button
          type="button"
          class="min-h-9 shrink-0 cursor-pointer rounded-hos-pill border border-hos-border bg-transparent px-2.5 text-hos-sm whitespace-nowrap text-hos-text-secondary hover:border-hos-border-strong aria-pressed:border-hos-accent aria-pressed:bg-hos-accent aria-pressed:text-hos-on-accent"
          [attr.aria-pressed]="view().kind === 'guest'"
          (click)="showGuest()"
        >
          {{ 'demo.roles.Guest' | transloco }}
        </button>
      </div>

      <div
        class="bar flex flex-wrap items-center gap-1 max-md:order-last max-md:w-full max-md:flex-nowrap max-md:overflow-x-auto"
        role="group"
        [attr.aria-label]="'demo.presetBar' | transloco"
      >
        <span class="mr-1 shrink-0 text-hos-xs text-hos-text-muted" aria-hidden="true">{{
          'demo.presetBar' | transloco
        }}</span>
        @for (preset of presets; track preset.id) {
          <button
            type="button"
            class="min-h-9 shrink-0 cursor-pointer rounded-hos-pill border border-hos-border bg-transparent px-2.5 text-hos-sm whitespace-nowrap text-hos-text-secondary hover:border-hos-border-strong aria-pressed:border-hos-accent aria-pressed:bg-hos-accent aria-pressed:text-hos-on-accent"
            [attr.aria-pressed]="selectedPreset() === preset.id"
            (click)="showPreset(preset.id)"
          >
            {{ preset.titleKey | transloco }}
          </button>
        }
      </div>

      <div class="ms-auto flex flex-wrap items-center justify-end gap-x-1">
        <a mat-button routerLink="/demo/isolation"
          ><hos-icon matButtonIcon name="shield" size="sm" />{{ 'demo.isolation.open' | transloco }}</a
        >
        <button mat-button type="button" (click)="tourOpen.set(true)">
          <hos-icon matButtonIcon name="tour" size="sm" />{{ 'demo.tour.open' | transloco }}
        </button>
        <hos-language-switcher />
        <hos-theme-toggle />
      </div>
    </header>

    <div
      class="flex flex-wrap items-center gap-x-3 border-b border-hos-border bg-hos-warning-bg px-4 py-1 text-hos-sm max-md:px-3"
      role="status"
      data-testid="demo-expiry"
    >
      <hos-icon name="schedule" size="sm" variant="status" class="text-hos-warning" />
      <span>
        @if (demo.expired()) {
          {{ 'demo.expired' | transloco }}
        } @else {
          {{ 'demo.resetsIn' | transloco: { hours: hoursLeft(), minutes: minutesPart() } }}
        }
      </span>
      @if (confirmReset()) {
        <span class="font-semibold">{{ 'demo.resetConfirm' | transloco }}</span>
        <button mat-flat-button type="button" [disabled]="demo.busy()" (click)="reset()">
          {{ 'demo.resetYes' | transloco }}
        </button>
        <button mat-button type="button" (click)="confirmReset.set(false)">{{ 'demo.resetNo' | transloco }}</button>
      } @else {
        <button
          mat-button
          type="button"
          [disabled]="demo.busy()"
          (click)="demo.expired() ? reset() : confirmReset.set(true)"
        >
          {{ 'demo.reset' | transloco }}
        </button>
      }
    </div>

    <hos-demo-simulator [suggested]="suggestedScenario()" />

    @if (view().kind === 'guest') {
      <hos-demo-guest />
    } @else {
      <main
        class="grid min-h-0 flex-1 gap-2 p-2"
        [class.md:grid-cols-3]="panels().length === 3"
        [attr.aria-label]="'demo.panels' | transloco"
      >
        @for (panel of panels(); track panel.key; let index = $index) {
          <section
            class="flex min-h-0 flex-col overflow-hidden rounded-hos-md border border-hos-border bg-hos-surface"
            [class.max-md:hidden]="index !== activeTab()"
            [attr.id]="'demo-panel-' + index"
            [attr.aria-labelledby]="'demo-panel-title-' + index"
            [attr.data-demo-role]="panel.spec.role"
          >
            <div class="border-b border-hos-divider px-3 py-2">
              <h2 [id]="'demo-panel-title-' + index" class="m-0 text-hos-sm font-semibold">
                {{ 'demo.roles.' + panel.spec.role | transloco }}
              </h2>
              <p class="m-0 text-hos-xs text-hos-text-secondary">{{ panel.spec.hintKey | transloco }}</p>
            </div>
            <div class="flex min-h-0 flex-1 justify-center bg-hos-surface-subtle">
              <iframe
                class="h-full w-full border-0 bg-hos-bg"
                [class.max-w-[400px]]="panel.spec.phone"
                [attr.name]="panel.frameName"
                [src]="panel.url"
                [title]="('demo.roles.' + panel.spec.role | transloco) + ' — ' + (panel.spec.hintKey | transloco)"
              ></iframe>
            </div>
          </section>
        }
      </main>
    }

    @if (panels().length > 1) {
      <nav
        class="flex border-t border-hos-border bg-hos-surface md:hidden"
        [attr.aria-label]="'demo.panels' | transloco"
      >
        @for (panel of panels(); track panel.key; let index = $index) {
          <button
            type="button"
            class="min-h-12 flex-1 cursor-pointer border-0 border-t-2 border-transparent bg-transparent px-2 text-hos-sm text-hos-text-secondary aria-pressed:border-hos-accent aria-pressed:font-semibold aria-pressed:text-hos-text-primary"
            [attr.aria-pressed]="index === activeTab()"
            [attr.aria-controls]="'demo-panel-' + index"
            (click)="activeTab.set(index)"
          >
            {{ 'demo.roles.' + panel.spec.role | transloco }}
          </button>
        }
      </nav>
    }

    @if (tourOpen()) {
      <hos-demo-tour [minutesLeft]="demo.minutesLeft()" (presetWanted)="showPreset($event)" (closed)="closeTour()" />
    }
  `,
  styles: `
    /* The bars scroll sideways on a phone; the scrollbar would only take height there. */
    .bar {
      scrollbar-width: none;
    }
  `,
})
export class DemoShellPage implements OnInit {
  protected readonly productName = PRODUCT_NAME;
  protected readonly demo = inject(DemoStore);
  private readonly router = inject(Router);
  private readonly sanitizer = inject(DomSanitizer);
  private readonly theme = inject(ThemeService);
  private readonly storage = inject(DOCUMENT).defaultView?.localStorage;

  protected readonly roles = DEMO_ROLES;
  protected readonly presets = DEMO_PRESETS;
  protected readonly view = signal<DemoView>({ kind: 'preset', preset: CHECKOUT_HOUSEKEEPING });
  protected readonly selectedRole = computed(() => {
    const view = this.view();
    return view.kind === 'role' ? view.role : null;
  });
  protected readonly selectedPreset = computed(() => {
    const view = this.view();
    return view.kind === 'preset' ? view.preset.id : null;
  });
  protected readonly activeTab = signal(0);
  protected readonly confirmReset = signal(false);
  protected readonly tourOpen = signal(this.storage?.getItem(TOUR_DONE_KEY) !== 'true');

  /** Bumped by a reset, so every panel reloads and signs in to the new hotel. */
  private readonly generation = signal(0);

  protected readonly hoursLeft = computed(() => Math.floor(this.demo.minutesLeft() / 60));
  protected readonly minutesPart = computed(() => this.demo.minutesLeft() % 60);

  /** The scenario that shows the chosen preset at work, offered first in the simulator bar. */
  protected readonly suggestedScenario = computed(() => {
    const view = this.view();
    return view.kind === 'preset' ? view.preset.scenario : null;
  });

  protected readonly panels = computed<ShownPanel[]>(() => {
    const view = this.view();
    if (view.kind === 'guest') {
      return [];
    }
    const specs = view.kind === 'preset' ? view.preset.panels : [ROLE_HOME[view.role]];
    const generation = this.generation();
    return specs.map((spec, index) => ({
      key: `${generation}:${view.kind}:${index}:${spec.role}:${spec.path}`,
      spec,
      frameName: demoPanelName({ role: spec.role, hotel: 'Hotel' }),
      // Fixed in-app paths from the presets only, never user input.
      url: this.sanitizer.bypassSecurityTrustResourceUrl(`${spec.path}?${DEMO_PANEL_PARAMETER}=${spec.role}:Hotel`),
    }));
  });

  constructor() {
    const timer = setInterval(() => this.demo.tick(), 30_000);
    inject(DestroyRef).onDestroy(() => {
      clearInterval(timer);
      this.theme.setTenantAccent(null);
    });
  }

  async ngOnInit(): Promise<void> {
    this.applyAccent();
    if (!(await this.demo.verify())) {
      await this.router.navigateByUrl('/demo', { onSameUrlNavigation: 'reload' });
    }
  }

  protected showRole(role: DemoRole): void {
    this.view.set({ kind: 'role', role });
    this.activeTab.set(0);
  }

  protected showGuest(): void {
    this.view.set({ kind: 'guest' });
    this.activeTab.set(0);
  }

  protected showPreset(id: DemoPreset['id']): void {
    const preset = DEMO_PRESETS.find((candidate) => candidate.id === id) ?? CHECKOUT_HOUSEKEEPING;
    if (this.selectedPreset() !== preset.id) {
      this.view.set({ kind: 'preset', preset });
      this.activeTab.set(0);
    }
  }

  protected async reset(): Promise<void> {
    this.confirmReset.set(false);
    if (await this.demo.reset()) {
      this.generation.set(this.generation() + 1);
      this.applyAccent();
    } else {
      await this.router.navigateByUrl('/demo', { onSameUrlNavigation: 'reload' });
    }
  }

  protected closeTour(): void {
    this.tourOpen.set(false);
    try {
      this.storage?.setItem(TOUR_DONE_KEY, 'true');
    } catch {
      // The tour comes back next time; nothing else depends on it.
    }
  }

  private applyAccent(): void {
    const hotel = this.demo.sandbox()?.hotel;
    this.theme.setTenantAccent(
      hotel?.accentLight ? { light: hotel.accentLight, dark: hotel.accentDark ?? undefined } : null,
    );
  }
}
