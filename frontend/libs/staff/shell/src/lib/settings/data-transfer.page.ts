import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import {
  Api,
  CsvImportReport,
  exportGuests,
  exportRates,
  exportRooms,
  importRates,
  importRooms,
} from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import { MatButton, MatSnackBar } from '@hos/shared/ui';

type Kind = 'rooms' | 'rates' | 'guests';

interface Section {
  readonly kind: Kind;
  readonly permission: string;
  readonly canImport: boolean;
}

/** Each kind with the permission of its module's endpoints (the API checks them again). */
const SECTIONS: readonly Section[] = [
  { kind: 'rooms', permission: 'property.setup.manage', canImport: true },
  { kind: 'rates', permission: 'rates.manage', canImport: true },
  { kind: 'guests', permission: 'guests.export', canImport: false },
];

/**
 * Data import and export (task 5.9): rooms and nightly rates as CSV both ways, guest profiles out (personal data: OW/GM,
 * recorded). An import is first checked — every line, every problem in the hotel user's words — and only a file
 * without problems can be imported (all or nothing).
 */
@Component({
  selector: 'hos-data-transfer-page',
  imports: [TranslocoPipe, MatButton],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="mx-auto flex max-w-3xl flex-col gap-6 p-4 md:p-6">
      <header>
        <h1 class="m-0 text-hos-2xl font-semibold">{{ 'dataTransfer.title' | transloco }}</h1>
        <p class="mt-1 mb-0 text-hos-sm text-hos-text-secondary">{{ 'dataTransfer.subtitle' | transloco }}</p>
      </header>
      @for (section of sections(); track section.kind) {
        <section
          class="flex flex-col gap-3 rounded-hos-md border border-hos-border bg-hos-surface p-4"
          [attr.data-kind]="section.kind"
        >
          <h2 class="m-0 text-hos-lg font-semibold">
            {{ 'dataTransfer.kinds.' + section.kind + '.title' | transloco }}
          </h2>
          <p class="m-0 text-hos-sm text-hos-text-secondary">
            {{ 'dataTransfer.kinds.' + section.kind + '.columns' | transloco }}
          </p>
          <div class="flex flex-wrap gap-2">
            <button mat-stroked-button type="button" [disabled]="busy()" (click)="download(section.kind)">
              {{ 'dataTransfer.export' | transloco }}
            </button>
            @if (section.canImport) {
              <label class="inline-flex items-center gap-2 text-hos-sm">
                <span>{{ 'dataTransfer.chooseFile' | transloco }}</span>
                <input
                  type="file"
                  accept=".csv,text/csv"
                  (change)="choose(section.kind, $event)"
                  [attr.data-testid]="'file-' + section.kind"
                />
              </label>
            }
          </div>
          @if (reports()[section.kind]; as report) {
            <div class="flex flex-col gap-2 text-hos-sm" role="status">
              <p class="m-0">
                {{
                  (report.dryRun
                    ? 'dataTransfer.checked'
                    : report.written > 0
                      ? 'dataTransfer.imported'
                      : 'dataTransfer.notImported'
                  ) | transloco: { rows: report.rows, valid: report.valid, written: report.written }
                }}
              </p>
              @if (report.errors.length) {
                <table class="w-full">
                  <thead>
                    <tr>
                      <th class="text-start font-medium">{{ 'dataTransfer.line' | transloco }}</th>
                      <th class="text-start font-medium">{{ 'dataTransfer.column' | transloco }}</th>
                      <th class="text-start font-medium">{{ 'dataTransfer.problem' | transloco }}</th>
                    </tr>
                  </thead>
                  <tbody>
                    @for (error of report.errors; track $index) {
                      <tr>
                        <td class="data-text">{{ error.line }}</td>
                        <td>{{ error.column ?? '—' }}</td>
                        <td>{{ problemText(error.code, error.message) }}</td>
                      </tr>
                    }
                  </tbody>
                </table>
              } @else if (report.dryRun && pending()[section.kind]) {
                <div>
                  <button mat-flat-button type="button" [disabled]="busy()" (click)="run(section.kind, false)">
                    {{ 'dataTransfer.importNow' | transloco: { rows: report.valid } }}
                  </button>
                </div>
              }
            </div>
          }
        </section>
      } @empty {
        <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'dataTransfer.nothing' | transloco }}</p>
      }
    </div>
  `,
})
export class DataTransferPage {
  private readonly api = inject(Api);
  private readonly auth = inject(AuthStore);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);

  protected readonly busy = signal(false);
  protected readonly reports = signal<Partial<Record<Kind, CsvImportReport>>>({});
  /** The chosen file's text per kind, until it is imported. */
  protected readonly pending = signal<Partial<Record<Kind, string>>>({});
  protected readonly sections = computed(() =>
    SECTIONS.filter((section) => this.auth.permissionSet().has(section.permission)),
  );

  /** The problem in the user's language; an unknown code shows the server's English text. */
  protected problemText(code: string, message: string): string {
    const key = `dataTransfer.errors.${code}`;
    const text = this.transloco.translate(key);
    return text && text !== key ? text : message;
  }

  protected async download(kind: Kind): Promise<void> {
    this.busy.set(true);
    try {
      const text =
        kind === 'rooms'
          ? await this.api.invoke(exportRooms)
          : kind === 'rates'
            ? await this.api.invoke(exportRates, {})
            : await this.api.invoke(exportGuests);
      const url = URL.createObjectURL(new Blob([text], { type: 'text/csv;charset=utf-8' }));
      const link = document.createElement('a');
      link.href = url;
      link.download = `${kind}.csv`;
      link.click();
      URL.revokeObjectURL(url);
    } catch {
      this.snackBar.open(this.transloco.translate('dataTransfer.failed'), undefined, { duration: 5000 });
    } finally {
      this.busy.set(false);
    }
  }

  protected async choose(kind: Kind, event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) {
      return;
    }
    this.pending.update((pending) => ({ ...pending, [kind]: '' }));
    const text = await file.text();
    input.value = '';
    this.pending.update((pending) => ({ ...pending, [kind]: text }));
    await this.run(kind, true);
  }

  /** Checks (`dryRun`) or imports the chosen file. */
  protected async run(kind: Kind, dryRun: boolean): Promise<void> {
    const csv = this.pending()[kind];
    if (csv === undefined) {
      return;
    }
    this.busy.set(true);
    try {
      const body = { csv };
      const report =
        kind === 'rooms'
          ? await this.api.invoke(importRooms, { dryRun, body })
          : await this.api.invoke(importRates, { dryRun, body });
      this.reports.update((reports) => ({ ...reports, [kind]: report }));
      if (!dryRun && report.written > 0) {
        this.pending.update((pending) => ({ ...pending, [kind]: undefined }));
      }
    } catch {
      this.snackBar.open(this.transloco.translate('dataTransfer.unreadable'), undefined, { duration: 5000 });
    } finally {
      this.busy.set(false);
    }
  }
}
