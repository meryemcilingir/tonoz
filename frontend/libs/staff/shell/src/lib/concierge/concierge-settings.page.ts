import { ChangeDetectionStrategy, Component, effect, inject, resource, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, getConciergeSettings, setConciergeSettings } from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import {
  LoadErrorComponent,
  MatButton,
  MatFormField,
  MatHint,
  MatInput,
  MatLabel,
  MatProgressBar,
  MatSnackBar,
} from '@hos/shared/ui';
import { problemCode } from '@hos/shared/util';

interface Draft {
  enabled: boolean;
  disabledTools: string[];
  messagesPerDay: number;
  toolCallsPerHour: number;
  chatOrderDailyLimit: string;
  emergencyNumber: string;
}

/**
 * Concierge settings (task 4.6; A2, A5, A11; `concierge.configure`): whether the guests' chat is on, which actions the
 * concierge may offer, the limits per stay, the daily amount above which chat orders wait for reception, and the
 * emergency number the chat shows.
 */
@Component({
  selector: 'hos-concierge-settings-page',
  imports: [
    FormsModule,
    TranslocoPipe,
    LoadErrorComponent,
    MatButton,
    MatFormField,
    MatLabel,
    MatHint,
    MatInput,
    MatProgressBar,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-3xl flex-col gap-6 p-4 md:p-6">
      <header>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'concierge.settings.title' | transloco }}</h1>
        <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'concierge.settings.subtitle' | transloco }}</p>
      </header>

      @if (settings.error() && !settings.hasValue()) {
        <hos-load-error [message]="'concierge.loadFailed' | transloco" (retry)="settings.reload()" />
      } @else if (!settings.hasValue() || !draft()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else {
        <form class="flex flex-col gap-4" (ngSubmit)="save()" data-testid="concierge-settings">
          <label class="flex items-center gap-2">
            <input
              type="checkbox"
              name="enabled"
              [checked]="draft()!.enabled"
              (change)="edit({ enabled: !draft()!.enabled })"
            />
            {{ 'concierge.settings.enabled' | transloco }}
          </label>

          <fieldset class="m-0 flex flex-col gap-2 rounded-hos-md border border-hos-border p-4">
            <legend class="px-1 font-semibold">{{ 'concierge.settings.tools' | transloco }}</legend>
            @for (tool of settings.value()!.tools; track tool) {
              <label class="flex items-center gap-2 text-hos-sm">
                <input
                  type="checkbox"
                  [name]="'tool-' + tool"
                  [checked]="!draft()!.disabledTools.includes(tool)"
                  (change)="toggle(tool)"
                />
                {{ 'concierge.tools.' + tool | transloco }}
              </label>
            }
          </fieldset>

          <div class="flex flex-wrap gap-3">
            <mat-form-field class="w-56">
              <mat-label>{{ 'concierge.settings.messagesPerDay' | transloco }}</mat-label>
              <input
                matInput
                type="number"
                min="1"
                max="1000"
                required
                name="messages"
                [ngModel]="draft()!.messagesPerDay"
                (ngModelChange)="edit({ messagesPerDay: +$event })"
              />
            </mat-form-field>
            <mat-form-field class="w-56">
              <mat-label>{{ 'concierge.settings.toolCallsPerHour' | transloco }}</mat-label>
              <input
                matInput
                type="number"
                min="1"
                max="200"
                required
                name="tools"
                [ngModel]="draft()!.toolCallsPerHour"
                (ngModelChange)="edit({ toolCallsPerHour: +$event })"
              />
            </mat-form-field>
            <mat-form-field class="w-64">
              <mat-label>{{
                'concierge.settings.chatOrderDailyLimit' | transloco: { currency: settings.value()!.currency }
              }}</mat-label>
              <input
                matInput
                type="number"
                min="0"
                step="0.01"
                required
                name="orders"
                [ngModel]="draft()!.chatOrderDailyLimit"
                (ngModelChange)="edit({ chatOrderDailyLimit: '' + $event })"
              />
              <mat-hint>{{ 'concierge.settings.chatOrderHint' | transloco }}</mat-hint>
            </mat-form-field>
            <mat-form-field class="w-56">
              <mat-label>{{ 'concierge.settings.emergencyNumber' | transloco }}</mat-label>
              <input
                matInput
                type="tel"
                required
                maxlength="32"
                name="emergency"
                [ngModel]="draft()!.emergencyNumber"
                (ngModelChange)="edit({ emergencyNumber: $event })"
              />
            </mat-form-field>
          </div>

          <button mat-flat-button type="submit" class="self-start" [disabled]="busy()">
            {{ 'concierge.settings.save' | transloco }}
          </button>
        </form>
      }
    </div>
  `,
})
export class ConciergeSettingsPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);

  protected readonly busy = signal(false);
  protected readonly draft = signal<Draft | null>(null);

  protected readonly settings = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(getConciergeSettings),
  });

  constructor() {
    effect(() => {
      const value = this.settings.value();
      if (value) {
        this.draft.set({
          enabled: value.enabled,
          disabledTools: [...value.disabledTools],
          messagesPerDay: value.messagesPerDay,
          toolCallsPerHour: value.toolCallsPerHour,
          chatOrderDailyLimit: value.chatOrderDailyLimit,
          emergencyNumber: value.emergencyNumber,
        });
      }
    });
  }

  protected edit(change: Partial<Draft>): void {
    this.draft.update((draft) => (draft ? { ...draft, ...change } : draft));
  }

  protected toggle(tool: string): void {
    this.draft.update((draft) =>
      draft
        ? {
            ...draft,
            disabledTools: draft.disabledTools.includes(tool)
              ? draft.disabledTools.filter((name) => name !== tool)
              : [...draft.disabledTools, tool],
          }
        : draft,
    );
  }

  protected async save(): Promise<void> {
    const draft = this.draft();
    const current = this.settings.value();
    if (!draft || !current) {
      return;
    }
    this.busy.set(true);
    try {
      await this.api.invoke(setConciergeSettings, {
        body: { ...draft, chatOrderDailyLimit: Number(draft.chatOrderDailyLimit), version: current.version },
      });
      this.settings.reload();
      this.snackBar.open(this.transloco.translate('concierge.settings.saved'), undefined, { duration: 3000 });
    } catch (error) {
      const key =
        problemCode(error) === 'concierge.settings_changed' ? 'concierge.settings.changed' : 'concierge.saveFailed';
      this.snackBar.open(this.transloco.translate(key), undefined, { duration: 5000 });
      this.settings.reload();
    } finally {
      this.busy.set(false);
    }
  }
}
