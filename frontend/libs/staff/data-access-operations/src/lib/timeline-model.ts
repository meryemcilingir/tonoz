import { TimelineEntryResponse } from '@hos/shared/api-client';

/** How many entries the client keeps (the API returns at most 200 per page). */
export const TIMELINE_KEEP = 500;

/**
 * Merges timeline entries by their sequence (the timeline's own number per property, realtime.md §5): duplicates from
 * a live message and a catch-up page collapse, the newest entry comes first, at most `keep` are kept.
 */
export function mergeTimeline(
  current: readonly TimelineEntryResponse[],
  incoming: readonly TimelineEntryResponse[],
  keep = TIMELINE_KEEP,
): TimelineEntryResponse[] {
  const bySequence = new Map<number, TimelineEntryResponse>();
  for (const entry of [...current, ...incoming]) {
    bySequence.set(entry.sequence, entry);
  }
  return [...bySequence.values()].sort((a, b) => b.sequence - a.sequence).slice(0, keep);
}

/** Module of an entry, for filters and icons (`frontdesk`, `reservations`, `billing`, `housekeeping`, `maintenance`). */
export const TIMELINE_MODULES = [
  'frontdesk',
  'reservations',
  'billing',
  'housekeeping',
  'maintenance',
  'guestservices',
  'dining',
  'concierge',
  'automation',
] as const;

/** Who caused an entry (the envelope's actor type): a person, an automation rule or the system. */
export const TIMELINE_ACTORS = ['Staff', 'Automation', 'System'] as const;

export interface TimelineFilter {
  readonly module: string | null;
  /** Room number, matched exactly (empty = any). */
  readonly room: string;
  /** Actor type (task 5.4a), `null` = anyone. */
  readonly actor: string | null;
  /** A day `yyyy-MM-dd` in the property's time zone (task 5.4a), `null` = the latest entries. */
  readonly date: string | null;
}

export const EMPTY_TIMELINE_FILTER: TimelineFilter = { module: null, room: '', actor: null, date: null };

export function isEmptyTimelineFilter(filter: TimelineFilter): boolean {
  return filter.module === null && filter.room.trim() === '' && filter.actor === null && filter.date === null;
}

/** Whether a live entry belongs in a filtered list (the date filter shows one past or present day: live entries are today's). */
export function matchesTimelineFilter(entry: TimelineEntryResponse, filter: TimelineFilter, today?: string): boolean {
  const room = filter.room.trim();
  return (
    (filter.module === null || entry.module === filter.module) &&
    (room === '' || entry.roomNumber === room) &&
    (filter.actor === null || entry.actorType === filter.actor) &&
    (filter.date === null || today === undefined || filter.date === today)
  );
}
