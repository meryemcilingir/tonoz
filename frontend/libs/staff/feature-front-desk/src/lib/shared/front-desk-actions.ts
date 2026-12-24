import { inject, Injectable, Injector } from '@angular/core';
import { Router } from '@angular/router';
import {
  Api,
  FolioEntryResponse,
  FolioResponse,
  releaseGuestVerificationLock,
  revokeGuestAccess,
  StayResponse,
} from '@hos/shared/api-client';
import { TranslocoService } from '@hos/shared/i18n';
import { MatDialog, MatSnackBar } from '@hos/shared/ui';
import { actionErrorKey } from './action-error';
import { FrontDeskStore } from '@hos/staff/data-access-front-desk';
import { BusinessDayStore } from '@hos/staff/data-access-operations';
import { firstValueFrom } from 'rxjs';
import { CheckInDialog, CheckInDialogData } from '../dialogs/check-in.dialog';
import { CheckOutDialog, CheckOutDialogData } from '../dialogs/check-out.dialog';
import { ConfirmDialog, ConfirmDialogData } from '../dialogs/confirm.dialog';
import { ChargeDialog, PaymentDialog, ReverseDialog } from '../dialogs/folio.dialogs';
import { GuestAccessDialog, GuestAccessDialogData } from '../dialogs/guest-access.dialog';
import { ExtendStayDialog, MoveRoomDialog, StayChangeData } from '../dialogs/stay-change.dialogs';
import { WalkInDialog, WalkInResult } from '../dialogs/walk-in.dialog';

const DIALOG_WIDTH = '480px';

/**
 * Opens the front desk dialogs, and after a successful action refreshes the day's lists and confirms it in a short
 * message (screen readers hear it through the snack bar's live region). Provided by each page (`providers`), so the
 * dialogs get the page's injector and see the shell's stores (`FrontDeskStore`, `BusinessDayStore`).
 */
@Injectable()
export class FrontDeskActions {
  private readonly injector = inject(Injector);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly transloco = inject(TranslocoService);
  private readonly router = inject(Router);
  private readonly api = inject(Api);

  async checkIn(
    data: CheckInDialogData,
    frontDesk: InstanceType<typeof FrontDeskStore>,
    businessDay: InstanceType<typeof BusinessDayStore>,
  ): Promise<StayResponse | undefined> {
    const stay = await this.open<StayResponse>(CheckInDialog, data);
    if (stay) {
      this.done('frontDesk.checkIn.done', { guest: data.guest, number: stay.roomNumber });
      this.refresh(frontDesk, businessDay);
      // The last step of a check-in: the guest scans their app link at the desk (F-1).
      await this.guestAccess({ stayId: stay.id, guest: data.guest, roomNumber: stay.roomNumber });
    }
    return stay;
  }

  async checkOut(
    data: CheckOutDialogData,
    frontDesk: InstanceType<typeof FrontDeskStore>,
    businessDay: InstanceType<typeof BusinessDayStore>,
  ): Promise<boolean> {
    const done = (await this.open<boolean>(CheckOutDialog, data)) === true;
    if (done) {
      this.done('frontDesk.checkOut.done', { guest: data.guest, number: data.roomNumber });
      this.refresh(frontDesk, businessDay);
    }
    return done;
  }

  async walkIn(
    frontDesk: InstanceType<typeof FrontDeskStore>,
    businessDay: InstanceType<typeof BusinessDayStore>,
  ): Promise<void> {
    const result = await this.open<WalkInResult>(WalkInDialog, null, '560px');
    if (result) {
      const { stay, guest } = result;
      this.done('frontDesk.walkIn.done', { number: stay.roomNumber });
      this.refresh(frontDesk, businessDay);
      await this.router.navigate(['/stays', stay.id]);
      await this.guestAccess({ stayId: stay.id, guest, roomNumber: stay.roomNumber });
    }
  }

  extend(data: StayChangeData): Promise<StayResponse | undefined> {
    return this.afterChange(this.open<StayResponse>(ExtendStayDialog, data), 'frontDesk.extend.done');
  }

  move(data: StayChangeData): Promise<StayResponse | undefined> {
    return this.afterChange(this.open<StayResponse>(MoveRoomDialog, data), 'frontDesk.move.done');
  }

  payment(folio: FolioResponse): Promise<FolioResponse | undefined> {
    return this.afterChange(this.open<FolioResponse>(PaymentDialog, folio), 'frontDesk.payment.done');
  }

  charge(folio: FolioResponse): Promise<FolioResponse | undefined> {
    return this.afterChange(this.open<FolioResponse>(ChargeDialog, folio), 'frontDesk.charge.done');
  }

  reverse(folio: FolioResponse, entry: FolioEntryResponse): Promise<FolioResponse | undefined> {
    return this.afterChange(this.open<FolioResponse>(ReverseDialog, { folio, entry }), 'frontDesk.reverse.done');
  }

  /** The check-in QR for the guest to scan (task 3.1); every opening shows a new code and ends the previous one. */
  async guestAccess(data: GuestAccessDialogData): Promise<void> {
    await this.open<void>(GuestAccessDialog, data, '400px');
  }

  /** Ends every guest link and device of the stay after a confirmation (lost phone, wrong person). */
  async revokeGuestAccess(stayId: string, guest: string): Promise<boolean> {
    const confirmed = await this.confirm({
      title: 'frontDesk.guestAccess.revokeTitle',
      message: 'frontDesk.guestAccess.revokeMessage',
      confirm: 'frontDesk.guestAccess.revoke',
      params: { guest },
    });
    if (!confirmed) {
      return false;
    }

    try {
      await this.api.invoke(revokeGuestAccess, { id: stayId });
      this.done('frontDesk.guestAccess.revoked');
      return true;
    } catch (error) {
      this.done(actionErrorKey(error));
      return false;
    }
  }

  /**
   * Lets the guest of the room sign in with the room's QR and their last name again after too many wrong names were
   * tried there (the guest is at the desk). Recorded in the audit log.
   */
  async releaseRoomLock(stayId: string, roomNumber: string | null | undefined): Promise<boolean> {
    const confirmed = await this.confirm({
      title: 'frontDesk.guestAccess.unlockTitle',
      message: 'frontDesk.guestAccess.unlockMessage',
      confirm: 'frontDesk.guestAccess.unlock',
      params: { number: roomNumber },
    });
    if (!confirmed) {
      return false;
    }

    try {
      await this.api.invoke(releaseGuestVerificationLock, { id: stayId });
      this.done('frontDesk.guestAccess.unlocked', { number: roomNumber });
      return true;
    } catch (error) {
      this.done(actionErrorKey(error));
      return false;
    }
  }

  async confirm(data: ConfirmDialogData): Promise<boolean> {
    return (await this.open<boolean>(ConfirmDialog, data, '400px')) === true;
  }

  /** A short confirmation of an action, in the user's language. */
  done(key: string, params?: Record<string, unknown>): void {
    this.snackBar.open(this.transloco.translate(key, params), undefined, { duration: 4000 });
  }

  private async afterChange<T>(result: Promise<T | undefined>, key: string): Promise<T | undefined> {
    const value = await result;
    if (value) {
      this.done(key);
    }
    return value;
  }

  private refresh(
    frontDesk: InstanceType<typeof FrontDeskStore>,
    businessDay: InstanceType<typeof BusinessDayStore>,
  ): void {
    const date = businessDay.date();
    if (date) {
      void frontDesk.load(date);
    }
  }

  private open<T>(component: unknown, data: unknown, width = DIALOG_WIDTH): Promise<T | undefined> {
    const ref = this.dialog.open(component as never, {
      data,
      width,
      maxWidth: 'calc(100vw - 2rem)',
      autoFocus: 'first-tabbable',
      injector: this.injector,
    });
    return firstValueFrom(ref.afterClosed()) as Promise<T | undefined>;
  }
}
