/** A calendar date (`YYYY-MM-DD`, the hotel's business date) in the guest's language — no time zone shift. */
export function formatStayDate(date: string, language: string): string {
  const [year, month, day] = date.split('-').map(Number);
  return new Intl.DateTimeFormat(language, { weekday: 'short', day: 'numeric', month: 'long', timeZone: 'UTC' }).format(
    new Date(Date.UTC(year ?? 1970, (month ?? 1) - 1, day ?? 1)),
  );
}

/** A time of day (`HH:mm:ss`, the hotel's local time) in the guest's language and clock convention. */
export function formatHotelTime(time: string, language: string): string {
  const [hours, minutes] = time.split(':').map(Number);
  return new Intl.DateTimeFormat(language, { hour: 'numeric', minute: '2-digit', timeZone: 'UTC' }).format(
    new Date(Date.UTC(1970, 0, 1, hours ?? 0, minutes ?? 0)),
  );
}

/** An instant (ISO 8601) as the hotel's local time of day, in the guest's language (task 3.3: when a request was sent). */
export function formatHotelInstant(instant: string, timeZoneId: string, language: string): string {
  return new Intl.DateTimeFormat(language, { hour: 'numeric', minute: '2-digit', timeZone: timeZoneId }).format(
    new Date(instant),
  );
}
