import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  computed,
  effect,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { TranslocoPipe } from '@hos/shared/i18n';
import { IconComponent, MatButton } from '@hos/shared/ui';
import { firstValueFrom } from 'rxjs';
import { DemoStore } from '../demo.store';

/** The simulator's state as the API answers it (`/api/demo/sandboxes/{id}/simulation`, task 3.11). */
export interface SimulationStatus {
  readonly hotelTime: string;
  readonly clockSpeed: number;
  readonly speeds: readonly number[];
  readonly scenarios: readonly { readonly key: string; readonly durationMinutes: number; readonly steps: number }[];
  readonly run: {
    readonly scenario: string;
    readonly speed: number;
    readonly status: 'Running' | 'Paused' | 'Finished' | 'Stopped';
    readonly stepsDone: number;
    readonly stepsTotal: number;
    readonly steps: readonly {
      readonly index: number;
      readonly key: string;
      readonly actor: string;
      readonly succeeded: boolean;
    }[];
  } | null;
}

const POLL_MS = 2_000;

/**
 * The Hotel Day Simulator bar of the demo shell (task 3.11, ADR-0032): pick a scenario and a speed, play, pause, finish
 * at once or stop. The panels below show the hotel living through it; this bar says which step played last.
 */
@Component({
  selector: 'hos-demo-simulator',
  imports: [TranslocoPipe, MatButton, IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block' },
  template: `
    <section
      class="flex flex-wrap items-center gap-x-3 gap-y-1 border-b border-hos-border bg-hos-surface px-4 py-1.5 text-hos-sm max-md:px-3"
      aria-labelledby="simulator-title"
      data-testid="demo-simulator"
    >
      <h2 id="simulator-title" class="m-0 flex items-center gap-1 text-hos-sm font-semibold">
        <hos-icon name="play_circle" size="sm" />{{ 'demo.simulation.title' | transloco }}
      </h2>

      @if (active(); as run) {
        <span data-testid="simulation-progress">
          {{ 'demo.simulation.scenarios.' + run.scenario + '.name' | transloco }} ·
          {{ 'demo.simulation.progress' | transloco: { done: run.stepsDone, total: run.stepsTotal } }}
        </span>
        <div class="flex items-center gap-1" role="group" [attr.aria-label]="'demo.simulation.speed' | transloco">
          @for (speed of speeds(); track speed) {
            <button
              type="button"
              class="min-h-9 cursor-pointer rounded-hos-pill border border-hos-border bg-transparent px-2.5 text-hos-sm text-hos-text-secondary aria-pressed:border-hos-accent aria-pressed:bg-hos-accent aria-pressed:text-hos-on-accent"
              [attr.aria-pressed]="run.status === 'Running' && run.speed === speed"
              [disabled]="busy()"
              (click)="setSpeed(speed)"
            >
              {{ 'demo.simulation.times' | transloco: { speed } }}
            </button>
          }
        </div>
        @if (run.status === 'Paused') {
          <button mat-button type="button" [disabled]="busy()" (click)="setSpeed(run.speed)">
            <hos-icon matButtonIcon name="play_arrow" size="sm" />{{ 'demo.simulation.resume' | transloco }}
          </button>
        } @else {
          <button mat-button type="button" [disabled]="busy()" (click)="setSpeed(0)">
            <hos-icon matButtonIcon name="pause" size="sm" />{{ 'demo.simulation.pause' | transloco }}
          </button>
        }
        <button mat-button type="button" [disabled]="busy()" (click)="finish()">
          <hos-icon matButtonIcon name="skip_next" size="sm" />{{ 'demo.simulation.finish' | transloco }}
        </button>
        <button mat-button type="button" [disabled]="busy()" (click)="stop()">
          <hos-icon matButtonIcon name="stop" size="sm" />{{ 'demo.simulation.stop' | transloco }}
        </button>
      } @else {
        <label class="flex items-center gap-1">
          <span class="text-hos-text-secondary">{{ 'demo.simulation.scenario' | transloco }}</span>
          <select
            class="min-h-9 rounded-hos-sm border border-hos-border bg-hos-surface px-2 text-hos-sm text-hos-text-primary"
            [value]="scenario()"
            (change)="pick($event)"
          >
            @for (option of scenarios(); track option.key) {
              <option [value]="option.key">
                {{ 'demo.simulation.scenarios.' + option.key + '.name' | transloco }}
              </option>
            }
          </select>
        </label>
        <div class="flex items-center gap-1" role="group" [attr.aria-label]="'demo.simulation.speed' | transloco">
          @for (speed of speeds(); track speed) {
            <button
              type="button"
              class="min-h-9 cursor-pointer rounded-hos-pill border border-hos-border bg-transparent px-2.5 text-hos-sm text-hos-text-secondary aria-pressed:border-hos-accent aria-pressed:bg-hos-accent aria-pressed:text-hos-on-accent"
              [attr.aria-pressed]="chosenSpeed() === speed"
              (click)="chosenSpeed.set(speed)"
            >
              {{ 'demo.simulation.times' | transloco: { speed } }}
            </button>
          }
        </div>
        <button mat-flat-button type="button" [disabled]="busy() || !status()" (click)="start()">
          <hos-icon matButtonIcon name="play_arrow" size="sm" />{{ 'demo.simulation.play' | transloco }}
        </button>
        <span class="text-hos-xs text-hos-text-secondary">{{
          'demo.simulation.scenarios.' + scenario() + '.hint' | transloco
        }}</span>
      }

      @if (lastStep(); as step) {
        <p
          class="m-0 flex min-w-0 basis-full items-center gap-1 text-hos-xs"
          role="status"
          data-testid="simulation-last-step"
        >
          <hos-icon
            [name]="step.succeeded ? 'check_circle' : 'error'"
            size="sm"
            variant="status"
            [class.text-hos-success]="step.succeeded"
            [class.text-hos-warning]="!step.succeeded"
          />
          <span class="truncate">
            {{ 'demo.simulation.steps.' + step.scenario + '.' + step.key | transloco }}
            @if (!step.succeeded) {
              — {{ 'demo.simulation.stepRefused' | transloco }}
            }
          </span>
        </p>
      } @else if (ended(); as ending) {
        <p class="m-0 basis-full text-hos-xs text-hos-text-secondary" role="status">
          {{ 'demo.simulation.' + ending | transloco }}
        </p>
      }
      @if (failed()) {
        <p class="m-0 basis-full text-hos-xs text-hos-danger" role="alert">
          {{ 'demo.simulation.failed' | transloco }}
        </p>
      }
    </section>
  `,
})
export class DemoSimulatorComponent {
  private readonly http = inject(HttpClient);
  private readonly demo = inject(DemoStore);

  protected readonly status = signal<SimulationStatus | null>(null);
  protected readonly busy = signal(false);
  protected readonly failed = signal(false);
  /** The scenario of the chosen preset, picked for the visitor while nothing is playing. */
  readonly suggested = input<string | null>(null);

  protected readonly scenario = signal('busy-morning');
  protected readonly chosenSpeed = signal(60);

  protected readonly scenarios = computed(() => this.status()?.scenarios ?? []);
  protected readonly speeds = computed(() => this.status()?.speeds ?? [1, 10, 60]);
  protected readonly active = computed(() => {
    const run = this.status()?.run;
    return run && (run.status === 'Running' || run.status === 'Paused') ? run : null;
  });
  protected readonly lastStep = computed(() => {
    const run = this.active();
    const step = run?.steps.at(-1);
    return run && step ? { ...step, scenario: run.scenario } : null;
  });
  protected readonly ended = computed(() => {
    const run = this.status()?.run;
    return run?.status === 'Finished' ? 'finished' : run?.status === 'Stopped' ? 'stopped' : null;
  });

  constructor() {
    effect(() => {
      const suggested = this.suggested();
      if (suggested && !untracked(() => this.active())) {
        this.scenario.set(suggested);
      }
    });
    void this.refresh();
    const timer = setInterval(() => {
      if (this.active()) {
        void this.refresh();
      }
    }, POLL_MS);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  protected pick(event: Event): void {
    this.scenario.set((event.target as HTMLSelectElement).value);
  }

  protected start(): Promise<void> {
    return this.send('POST', '', { scenario: this.scenario(), speed: this.chosenSpeed() });
  }

  protected setSpeed(speed: number): Promise<void> {
    return this.send('PUT', '/speed', { speed });
  }

  protected finish(): Promise<void> {
    return this.send('POST', '/finish', {});
  }

  protected stop(): Promise<void> {
    return this.send('DELETE', '', null);
  }

  private async refresh(): Promise<void> {
    const sandbox = this.demo.sandbox();
    if (!sandbox) {
      return;
    }

    try {
      this.status.set(
        await firstValueFrom(
          this.http.get<SimulationStatus>(`/api/demo/sandboxes/${sandbox.id}/simulation`, {
            headers: { 'X-Demo-Token': sandbox.token },
          }),
        ),
      );
    } catch {
      // The next poll tries again; the panels keep working without the simulator.
    }
  }

  private async send(method: 'POST' | 'PUT' | 'DELETE', path: string, body: unknown): Promise<void> {
    const sandbox = this.demo.sandbox();
    if (!sandbox) {
      return;
    }

    this.busy.set(true);
    this.failed.set(false);
    try {
      this.status.set(
        await firstValueFrom(
          this.http.request<SimulationStatus>(method, `/api/demo/sandboxes/${sandbox.id}/simulation${path}`, {
            body,
            headers: { 'X-Demo-Token': sandbox.token },
          }),
        ),
      );
    } catch (error) {
      // 409: someone (another tab) changed the run meanwhile — showing the current state is the answer.
      this.failed.set(!(error instanceof HttpErrorResponse && error.status === 409));
      await this.refresh();
    } finally {
      this.busy.set(false);
    }
  }
}
