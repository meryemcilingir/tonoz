import type { IconName } from '@hos/shared/design-tokens';
import { NotificationResponse } from '@hos/shared/api-client';
import { NOTIFICATION_ICON, NOTIFICATION_TONE } from '@hos/staff/data-access-notifications';
import { formatDate } from '@hos/shared/util';

/** How a notification reads, the same in the bell and the notification center (task 3.9). */
export function notificationIcon(item: NotificationResponse): IconName {
  return NOTIFICATION_ICON[item.kind] ?? 'notifications';
}

export function notificationTone(item: NotificationResponse): string {
  return NOTIFICATION_TONE[item.severity] ?? 'text-hos-text-secondary';
}

/**
 * Conflicts read differently for out of order, out of service and lost inventory; a guest emergency by its kind; an
 * automation's message with or without a room (task 5.2).
 */
export function notificationTextKey(item: NotificationResponse): string {
  if (item.kind === 'conflict') {
    return `notifications.kind.conflict.${item.parameters['reason'] ?? 'other'}`;
  }

  if (item.kind === 'guest-emergency') {
    const kind = item.parameters['kind'];
    return `notifications.kind.guest-emergency.${kind === 'Fire' || kind === 'Medical' ? kind : 'Safety'}`;
  }

  if (item.kind === 'automation-loop-prevented') {
    return `notifications.kind.automation-loop-prevented.${item.parameters['reason'] === 'Depth' ? 'Depth' : 'Cycle'}`;
  }

  if (item.kind === 'automation') {
    return `notifications.kind.automation.${item.parameters['room'] ? 'room' : 'noRoom'}`;
  }

  return `notifications.kind.${item.kind}`;
}

/** Parameters for the text: dates in the user's language, a handover's shift by its translated name. */
export function notificationParams(
  item: NotificationResponse,
  language: string,
  translate: (key: string) => string,
): Record<string, string> {
  const date = item.parameters['date'];
  const shift = item.parameters['shift'];
  return {
    ...item.parameters,
    date: date ? formatDate(date, language) : '',
    shift: shift ? translate(`handovers.shift.${shift}`) : '',
  };
}
