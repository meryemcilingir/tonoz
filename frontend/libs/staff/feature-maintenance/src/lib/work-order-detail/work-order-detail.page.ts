import {
  ChangeDetectionStrategy,
  Component,
  computed,
  DestroyRef,
  effect,
  inject,
  input,
  signal,
  untracked,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import {
  Api,
  completeWorkOrder,
  getWorkOrder,
  listWorkOrderPhotos,
  startWorkOrder,
  WorkOrderPhotoResponse,
  WorkOrderResponse,
} from '@hos/shared/api-client';
import { AuthStore } from '@hos/shared/auth';
import { LanguageService, TranslocoPipe, TranslocoService } from '@hos/shared/i18n';
import { RealtimeConnection } from '@hos/shared/realtime';
import {
  EmptyStateComponent,
  LoadErrorComponent,
  IconComponent,
  MatButton,
  MatDialog,
  MatProgressBar,
  MatSnackBar,
  type IconName,
} from '@hos/shared/ui';
import { formatTime, isNotFound } from '@hos/shared/util';
import {
  CATEGORY_ICON,
  placeOf,
  PRIORITY_TONE,
  uploadPhoto,
  WO_DELETE_PHOTOS,
  WORK_ORDERS_CHANGED,
} from '@hos/staff/data-access-maintenance';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import { maintenanceErrorKey } from '../shared/maintenance-errors';
import { WorkOrderTextComponent } from '../shared/work-order-text.component';
import { DeletePhotoDialog, type DeletePhotoData } from './delete-photo.dialog';

/**
 * The technician's work order on the phone (task 2.4): where, what, how urgent, when reported and started; one large
 * button for the next step. Completing it never returns the room to service — the supervisor is asked (task 2.7).
 */
@Component({
  selector: 'hos-work-order-detail-page',
  imports: [
    TranslocoPipe,
    IconComponent,
    WorkOrderTextComponent,
    MatButton,
    MatProgressBar,
    EmptyStateComponent,
    LoadErrorComponent,
    RouterLink,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'mx-auto flex w-full max-w-xl flex-col gap-4' },
  template: `
    <a
      routerLink="/maintenance/work-orders"
      class="flex min-h-(--touch-target-min) items-center gap-1 self-start text-hos-sm text-hos-text-secondary"
    >
      <hos-icon name="arrow_back" size="sm" />{{ 'maintenance.workOrders.title' | transloco }}
    </a>
    @if (failed() === 'notFound') {
      <hos-empty-state icon="search_off" [title]="'maintenance.detail.notFound' | transloco" />
    } @else if (failed() === 'error') {
      <hos-load-error [message]="'maintenance.detail.loadFailed' | transloco" (retry)="retry()" />
    } @else if (order(); as o) {
      <article
        class="flex flex-col gap-4 rounded-hos-md border border-hos-border bg-hos-surface p-4"
        [attr.data-status]="o.status"
      >
        <header class="flex items-start gap-3">
          <hos-icon [name]="icon(o.category)" size="lg" class="text-hos-text-secondary" />
          <div class="flex flex-1 flex-col gap-1">
            <h1 class="m-0 data-text text-hos-2xl font-semibold">{{ place(o) }}</h1>
            <span class="text-hos-sm text-hos-text-secondary">{{
              'maintenance.category.' + o.category | transloco
            }}</span>
            @if (o.roomInactive) {
              <span
                class="status-inline rounded-hos-sm bg-hos-warning-bg px-2 py-1 text-hos-xs text-hos-warning"
                data-testid="room-inactive"
              >
                <hos-icon name="domain_disabled" size="xs" variant="status" />
                {{ 'maintenance.roomInactive' | transloco }}
              </span>
            }
          </div>
          <span class="status-inline text-hos-sm font-medium" [class]="tone(o.priority)">
            {{ 'maintenance.priority.' + o.priority | transloco }}
          </span>
        </header>
        <hos-work-order-text [order]="o" />
        <dl class="m-0 grid grid-cols-[auto_1fr] gap-x-4 gap-y-1 text-hos-sm">
          <dt class="text-hos-text-secondary">{{ 'maintenance.detail.status' | transloco }}</dt>
          <dd class="m-0 font-medium">{{ 'maintenance.status.' + o.status | transloco }}</dd>
          <dt class="text-hos-text-secondary">{{ 'maintenance.detail.reported' | transloco }}</dt>
          <dd class="m-0 data-text">{{ time(o.createdAt) }}</dd>
          @if (o.startedAt) {
            <dt class="text-hos-text-secondary">{{ 'maintenance.detail.started' | transloco }}</dt>
            <dd class="m-0 data-text">{{ time(o.startedAt) }}</dd>
          }
        </dl>
        <section class="flex flex-col gap-2" aria-labelledby="photos-heading">
          <h2 id="photos-heading" class="m-0 text-hos-md font-semibold">
            {{ 'maintenance.photos.title' | transloco }}
          </h2>
          @if (photos().length === 0) {
            <p class="m-0 text-hos-sm text-hos-text-secondary">{{ 'maintenance.photos.none' | transloco }}</p>
          } @else {
            <ul class="m-0 grid list-none grid-cols-2 gap-2 p-0 sm:grid-cols-3" data-testid="work-order-photos">
              @for (photo of photos(); track photo.id; let index = $index) {
                <li class="relative">
                  <a [href]="photo.url" target="_blank" rel="noopener">
                    <img
                      class="aspect-[4/3] w-full rounded-hos-sm border border-hos-border object-cover"
                      [src]="photo.url"
                      [alt]="'maintenance.photos.alt' | transloco: { number: index + 1 }"
                      [width]="photo.width"
                      [height]="photo.height"
                      loading="lazy"
                    />
                  </a>
                  @if (canDeletePhotos()) {
                    <button
                      mat-stroked-button
                      type="button"
                      class="mt-1 min-h-(--touch-target-min) w-full"
                      (click)="deletePhoto(photo, index + 1)"
                      [attr.aria-label]="'maintenance.photos.deleteLabel' | transloco: { number: index + 1 }"
                      data-testid="delete-photo"
                    >
                      <hos-icon name="delete" size="sm" />{{ 'maintenance.photos.delete' | transloco }}
                    </button>
                  }
                </li>
              }
            </ul>
          }
          @if (photos().length < maxPhotos && o.status !== 'Completed') {
            <label
              class="flex min-h-(--touch-target-min) cursor-pointer items-center gap-2 self-start rounded-hos-md border border-hos-border px-3 text-hos-sm font-medium"
            >
              <hos-icon name="add_a_photo" size="sm" />
              {{ (uploading() ? 'maintenance.photos.uploading' : 'maintenance.photos.addMore') | transloco }}
              <input
                class="sr-only"
                type="file"
                capture="environment"
                accept="image/jpeg,image/png,image/webp"
                [disabled]="uploading()"
                (change)="addPhoto($event)"
                data-testid="add-photo-input"
              />
            </label>
          }
        </section>
        @if (o.status === 'Assigned') {
          <button
            mat-flat-button
            type="button"
            class="min-h-(--touch-target-min) w-full"
            [disabled]="busy()"
            (click)="step('start')"
          >
            {{ 'maintenance.actions.start' | transloco }}
          </button>
        } @else if (o.status === 'InProgress') {
          <button
            mat-flat-button
            type="button"
            class="min-h-(--touch-target-min) w-full"
            [disabled]="busy()"
            (click)="step('complete')"
          >
            {{ 'maintenance.actions.complete' | transloco }}
          </button>
        } @else if (o.status === 'Completed') {
          <p class="m-0 flex items-center gap-2 text-hos-sm" role="status">
            <hos-icon name="check_circle" size="sm" />{{ 'maintenance.detail.completedHint' | transloco }}
          </p>
        }
      </article>
    } @else {
      <mat-progress-bar mode="indeterminate" [attr.aria-label]="'common.loading' | transloco" />
    }
  `,
})
export class WorkOrderDetailPage {
  /** Route parameter (component input binding). */
  readonly id = input.required<string>();
  private readonly api = inject(Api);
  private readonly businessDay = inject(BusinessDayStore);
  private readonly languages = inject(LanguageService);
  private readonly snackBar = inject(MatSnackBar);
  private readonly dialog = inject(MatDialog);
  private readonly auth = inject(AuthStore);
  /** Owner, 2026-12-26: managers (GM, maintenance supervisor) may delete a photo with a reason; technicians cannot. */
  protected readonly canDeletePhotos = computed(() => this.auth.permissionSet().has(WO_DELETE_PHOTOS));
  private readonly transloco = inject(TranslocoService);
  protected readonly order = signal<WorkOrderResponse | null>(null);
  protected readonly failed = signal<'notFound' | 'error' | null>(null);
  protected readonly busy = signal(false);
  protected readonly place = placeOf;
  protected readonly photos = signal<WorkOrderPhotoResponse[]>([]);
  protected readonly uploading = signal(false);
  protected readonly maxPhotos = 6;

  constructor() {
    effect(() => {
      const id = this.id();
      untracked(() => void this.load(id));
    });
    const unsubscribe = inject(RealtimeConnection).onMessage<{ workOrderId?: string }>(
      WORK_ORDERS_CHANGED,
      (envelope) => {
        if (envelope.data.workOrderId === this.id()) {
          void this.load(this.id());
        }
      },
    );
    inject(DestroyRef).onDestroy(unsubscribe);
  }

  protected retry(): void {
    this.failed.set(null);
    void this.load(this.id());
  }

  protected icon(category: string): IconName {
    return CATEGORY_ICON[category] ?? 'handyman';
  }

  protected tone(priority: string): string {
    return PRIORITY_TONE[priority] ?? 'text-hos-text-secondary';
  }

  protected time(instant: string): string {
    return formatTime(instant, this.languages.current(), this.businessDay.timeZoneId());
  }

  protected async step(action: 'start' | 'complete'): Promise<void> {
    this.busy.set(true);
    try {
      const updated = await this.api.invoke(action === 'start' ? startWorkOrder : completeWorkOrder, { id: this.id() });
      this.order.set(updated);
      this.snackBar.open(this.transloco.translate(`maintenance.done.${action}`), undefined, { duration: 3000 });
    } catch (error) {
      this.snackBar.open(this.transloco.translate(maintenanceErrorKey(error)), undefined, { duration: 5000 });
    } finally {
      this.busy.set(false);
    }
  }

  /** Task 3.10: a photo from the camera; the server checks and re-encodes it (no location data is kept). */
  protected async addPhoto(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) {
      return;
    }
    this.uploading.set(true);
    try {
      await uploadPhoto(this.api, this.id(), file);
      await this.loadPhotos(this.id());
      this.snackBar.open(this.transloco.translate('maintenance.photos.added'), undefined, { duration: 3000 });
    } catch (error) {
      this.snackBar.open(this.transloco.translate(maintenanceErrorKey(error)), undefined, { duration: 5000 });
    } finally {
      this.uploading.set(false);
    }
  }

  protected deletePhoto(photo: WorkOrderPhotoResponse, number: number): void {
    const data: DeletePhotoData = { workOrderId: this.id(), photoId: photo.id, photoUrl: photo.url, number };
    this.dialog
      .open<DeletePhotoDialog, DeletePhotoData, boolean>(DeletePhotoDialog, { data, width: '28rem' })
      .afterClosed()
      .subscribe((deleted) => {
        if (deleted) {
          this.photos.update((photos) => photos.filter((candidate) => candidate.id !== photo.id));
          this.snackBar.open(this.transloco.translate('maintenance.photos.deleted'), undefined, { duration: 3000 });
        }
      });
  }

  /** Photos come with signed URLs that expire after a few minutes; every load signs them again. */
  private async loadPhotos(id: string): Promise<void> {
    try {
      this.photos.set(await this.api.invoke(listWorkOrderPhotos, { id }));
    } catch {
      // The work order itself shows its own load error; the photos stay as they were.
    }
  }

  private async load(id: string): Promise<void> {
    void this.loadPhotos(id);
    try {
      this.order.set(await this.api.invoke(getWorkOrder, { id }));
      this.failed.set(null);
    } catch (error) {
      // A live update of a shown order that fails keeps the order on screen; the next hint or a retry loads it again.
      if (!this.order() || isNotFound(error)) {
        this.order.set(null);
        this.failed.set(isNotFound(error) ? 'notFound' : 'error');
      }
    }
  }
}
