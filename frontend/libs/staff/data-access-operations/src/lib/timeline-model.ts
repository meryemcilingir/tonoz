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
] as const;

export interface TimelineFilter {
  readonly module: string | null;
  /** Room number, matched exactly (empty = any). */
  readonly room: string;
}

export const EMPTY_TIMELINE_FILTER: TimelineFilter = { module: null, room: '' };

export function matchesTimelineFilter(entry: TimelineEntryResponse, filter: TimelineFilter): boolean {
  const room = filter.room.trim();
  return (filter.module === null || entry.module === filter.module) && (room === '' || entry.roomNumber === room);
}
