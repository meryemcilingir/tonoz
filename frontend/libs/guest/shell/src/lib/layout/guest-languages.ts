/** The guest app's languages (frontend-architecture.md §7): English is the source, Arabic is written right to left. */
export const GUEST_LANGUAGES = ['en', 'tr', 'de', 'ru', 'ar'] as const;

/** Each language in its own name, so a guest finds theirs whatever the current language is. */
export const LANGUAGE_NAMES: Readonly<Record<(typeof GUEST_LANGUAGES)[number], string>> = {
  en: 'English',
  tr: 'Türkçe',
  de: 'Deutsch',
  ru: 'Русский',
  ar: 'العربية',
};
