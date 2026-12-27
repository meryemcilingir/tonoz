import { ChangeDetectionStrategy, Component, computed, inject, resource, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import {
  Api,
  createKnowledgeEntry,
  deleteKnowledgeEntry,
  KnowledgeEntryResponse,
  listKnowledgeEntries,
  updateKnowledgeEntry,
} from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import {
  EmptyStateComponent,
  IconComponent,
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
import { problemCode } from '@hos/shared/util';

/** The guest-app languages the knowledge base is searched in (ADR-0033 §2). */
export const KNOWLEDGE_LANGUAGES = ['en', 'tr', 'de', 'ru', 'ar'] as const;

interface Draft {
  id: string | null;
  language: string;
  title: string;
  body: string;
  isActive: boolean;
  version: number | null;
}

const EMPTY: Draft = { id: null, language: 'en', title: '', body: '', isActive: true, version: null };

/**
 * The concierge's knowledge base (task 4.6, A10; `concierge.configure`): what the concierge may answer from — opening
 * hours, Wi-Fi, parking, policies — one entry per language. The concierge answers only from these entries, the menu and
 * the guest's bill; a question none of them answers is passed to reception.
 */
@Component({
  selector: 'hos-concierge-knowledge-page',
  imports: [
    FormsModule,
    TranslocoPipe,
    IconComponent,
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
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'concierge.knowledge.title' | transloco }}</h1>
        <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'concierge.knowledge.subtitle' | transloco }}</p>
      </header>

      <section
        class="flex flex-col gap-3 rounded-hos-md border border-hos-border bg-hos-surface p-4"
        aria-labelledby="knowledge-form"
      >
        <h2 id="knowledge-form" class="m-0 text-hos-lg font-semibold">
          {{ (draft().id ? 'concierge.knowledge.edit' : 'concierge.knowledge.add') | transloco }}
        </h2>
        <form class="flex flex-col gap-2" (ngSubmit)="save()" data-testid="knowledge-form">
          <div class="flex flex-wrap gap-3">
            <mat-form-field class="w-44">
              <mat-label>{{ 'concierge.knowledge.language' | transloco }}</mat-label>
              <mat-select name="language" [ngModel]="draft().language" (ngModelChange)="edit({ language: $event })">
                @for (language of languages; track language) {
                  <mat-option [value]="language">{{ 'concierge.languages.' + language | transloco }}</mat-option>
                }
              </mat-select>
            </mat-form-field>
            <mat-form-field class="min-w-64 flex-1">
              <mat-label>{{ 'concierge.knowledge.entryTitle' | transloco }}</mat-label>
              <input
                matInput
                name="title"
                required
                maxlength="120"
                [ngModel]="draft().title"
                (ngModelChange)="edit({ title: $event })"
              />
            </mat-form-field>
          </div>
          <mat-form-field>
            <mat-label>{{ 'concierge.knowledge.body' | transloco }}</mat-label>
            <textarea
              matInput
              name="body"
              rows="4"
              required
              maxlength="2000"
              [ngModel]="draft().body"
              (ngModelChange)="edit({ body: $event })"
            ></textarea>
          </mat-form-field>
          <label class="flex items-center gap-2 text-hos-sm">
            <input
              type="checkbox"
              name="active"
              [checked]="draft().isActive"
              (change)="edit({ isActive: !draft().isActive })"
            />
            {{ 'concierge.knowledge.active' | transloco }}
          </label>
          <div class="flex flex-wrap gap-2">
            <button mat-flat-button type="submit" [disabled]="busy() || !draft().title.trim() || !draft().body.trim()">
              {{ 'concierge.knowledge.save' | transloco }}
            </button>
            @if (draft().id) {
              <button mat-button type="button" (click)="reset()">{{ 'concierge.knowledge.cancel' | transloco }}</button>
            }
          </div>
        </form>
      </section>

      @if (entries.error() && !entries.hasValue()) {
        <hos-load-error [message]="'concierge.loadFailed' | transloco" (retry)="entries.reload()" />
      } @else if (!entries.hasValue()) {
        <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
      } @else if (entries.value()!.length === 0) {
        <hos-empty-state icon="menu_book" [title]="'concierge.knowledge.empty' | transloco" />
      } @else {
        @for (group of groups(); track group.language) {
          <section class="flex flex-col gap-2" [attr.aria-labelledby]="'knowledge-' + group.language">
            <h2 [id]="'knowledge-' + group.language" class="m-0 text-hos-lg font-semibold">
              {{ 'concierge.languages.' + group.language | transloco }}
            </h2>
            <ul class="m-0 flex list-none flex-col gap-2 p-0">
              @for (entry of group.entries; track entry.id) {
                <li
                  class="flex flex-col gap-1 rounded-hos-md border border-hos-border bg-hos-surface px-4 py-3"
                  [attr.data-entry]="entry.title"
                >
                  <div class="flex flex-wrap items-center gap-2">
                    <h3 class="m-0 flex-1 text-hos-md font-semibold">{{ entry.title }}</h3>
                    @if (!entry.isActive) {
                      <span class="status-inline text-hos-sm text-hos-text-secondary">
                        <hos-icon name="visibility_off" size="sm" variant="status" />{{
                          'concierge.knowledge.inactive' | transloco
                        }}
                      </span>
                    }
                    <button mat-button type="button" (click)="open(entry)">
                      {{ 'concierge.knowledge.editEntry' | transloco }}
                    </button>
                    <button mat-button type="button" (click)="remove(entry)">
                      {{ 'concierge.knowledge.delete' | transloco }}
                    </button>
                  </div>
                  <p class="m-0 whitespace-pre-wrap text-hos-sm">{{ entry.body }}</p>
                </li>
              }
            </ul>
          </section>
        }
      }
    </div>
  `,
})
export class ConciergeKnowledgePage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);

  protected readonly languages = KNOWLEDGE_LANGUAGES;
  protected readonly busy = signal(false);
  protected readonly draft = signal<Draft>(EMPTY);

  protected readonly entries = resource({
    params: () => this.auth.contextKey(),
    loader: () => this.api.invoke(listKnowledgeEntries),
  });

  protected readonly groups = computed(() =>
    KNOWLEDGE_LANGUAGES.map((language) => ({
      language,
      entries: (this.entries.value() ?? []).filter((entry) => entry.language === language),
    })).filter((group) => group.entries.length > 0),
  );

  protected edit(change: Partial<Draft>): void {
    this.draft.update((draft) => ({ ...draft, ...change }));
  }

  protected open(entry: KnowledgeEntryResponse): void {
    this.draft.set({
      id: entry.id,
      language: entry.language,
      title: entry.title,
      body: entry.body,
      isActive: entry.isActive,
      version: entry.version,
    });
  }

  protected reset(): void {
    this.draft.set(EMPTY);
  }

  protected async save(): Promise<void> {
    const draft = this.draft();
    const body = {
      language: draft.language,
      title: draft.title,
      body: draft.body,
      isActive: draft.isActive,
      version: draft.version,
    };
    this.busy.set(true);
    try {
      if (draft.id) {
        await this.api.invoke(updateKnowledgeEntry, { id: draft.id, body });
      } else {
        await this.api.invoke(createKnowledgeEntry, { body });
      }
      this.reset();
      this.entries.reload();
      this.snackBar.open(this.transloco.translate('concierge.knowledge.saved'), undefined, { duration: 3000 });
    } catch (error) {
      const key =
        problemCode(error) === 'concierge.entry_changed' ? 'concierge.knowledge.changed' : 'concierge.saveFailed';
      this.snackBar.open(this.transloco.translate(key), undefined, { duration: 5000 });
      this.entries.reload();
    } finally {
      this.busy.set(false);
    }
  }

  protected async remove(entry: KnowledgeEntryResponse): Promise<void> {
    this.busy.set(true);
    try {
      await this.api.invoke(deleteKnowledgeEntry, { id: entry.id });
      if (this.draft().id === entry.id) {
        this.reset();
      }
      this.entries.reload();
      this.snackBar.open(this.transloco.translate('concierge.knowledge.deleted'), undefined, { duration: 3000 });
    } catch {
      this.snackBar.open(this.transloco.translate('concierge.saveFailed'), undefined, { duration: 5000 });
    } finally {
      this.busy.set(false);
    }
  }
}
