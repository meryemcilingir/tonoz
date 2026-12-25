import ar from '../../public/i18n/ar.json';
import de from '../../public/i18n/de.json';
import en from '../../public/i18n/en.json';
import ru from '../../public/i18n/ru.json';
import tr from '../../public/i18n/tr.json';

type Translations = { readonly [key: string]: string | Translations };

function flatten(translations: Translations, prefix = ''): Record<string, string> {
  return Object.entries(translations).reduce<Record<string, string>>((flat, [key, value]) => {
    const path = prefix ? `${prefix}.${key}` : key;
    return typeof value === 'string' ? { ...flat, [path]: value } : { ...flat, ...flatten(value, path) };
  }, {});
}

const parameters = (text: string) => [...text.matchAll(/\{\{\s*(\w+)\s*\}\}/g)].map((match) => match[1]).sort();

/**
 * The guest app's five languages (task 3.2) are complete: every key of the English source in every language, the same
 * parameters, nothing empty, nothing left in English. DE, RU and AR are AI-drafted and not reviewed by native speakers
 * (Q22, frontend-architecture.md §7); TR is reviewed by the owner.
 */
describe('guest translations', () => {
  const english = flatten(en as Translations);
  const others = { tr, de, ru, ar } as Record<string, Translations>;

  for (const [language, file] of Object.entries(others)) {
    const translated = flatten(file);

    it(`${language}: same keys as English`, () => {
      expect(Object.keys(translated).sort()).toEqual(Object.keys(english).sort());
    });

    it(`${language}: no empty text, same parameters, nothing left in English`, () => {
      expect(Object.entries(translated).filter(([, text]) => !text.trim())).toEqual([]);
      expect(
        Object.entries(english).filter(
          ([key, text]) => parameters(text).join() !== parameters(translated[key] ?? '').join(),
        ),
      ).toEqual([]);
      expect(Object.entries(english).filter(([key, text]) => text === translated[key])).toEqual([]);
    });
  }

  it('Arabic texts are written in Arabic script', () => {
    const arabic = flatten(ar as Translations);
    expect(Object.entries(arabic).filter(([, text]) => !/[؀-ۿ]/.test(text))).toEqual([]);
  });

  // frontend-architecture.md §7 (owner, 2026-12-25): vowel harmony depends on the value, so a Turkish suffix never
  // attaches to an interpolated value ({{ hotel }}'e, {{ time }}'da); rephrase so the value stands alone.
  it('no Turkish suffix is attached to an interpolated value', () => {
    const glued = Object.entries(flatten(tr as Translations)).filter(([, text]) => /\}\}['’]?\p{L}/u.test(text));
    expect(glued).toEqual([]);
  });
});
