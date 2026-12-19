import i18n from 'i18next';
import { initReactI18next } from 'react-i18next';
import en from './locales/en.json';
import tr from './locales/tr.json';

export const languages = ['en', 'tr'] as const;
export type Language = (typeof languages)[number];

/** Each namespace's texts, in both languages. A test checks that both have the same keys. */
export interface Texts {
  en: Record<string, unknown>;
  tr: Record<string, unknown>;
}

const storageKey = 'erp.language';

function isLanguage(value: unknown): value is Language {
  return languages.includes(value as Language);
}

/** The saved choice, else Turkish for a Turkish browser, else English. */
function initialLanguage(): Language {
  try {
    const saved = localStorage.getItem(storageKey);
    if (isLanguage(saved)) return saved;
  } catch {
    // storage blocked: use the browser's language
  }
  return navigator.language.toLowerCase().startsWith('tr') ? 'tr' : 'en';
}

void i18n.use(initReactI18next).init({
  lng: initialLanguage(),
  fallbackLng: 'en',
  supportedLngs: languages,
  ns: ['shared'],
  defaultNS: 'shared',
  resources: { en: { shared: en }, tr: { shared: tr } },
  interpolation: { escapeValue: false }, // React escapes
  initAsync: false,
});
document.documentElement.lang = i18n.language;

/** Adds a namespace's texts: the app's, or a module's (its id is the namespace). */
export function addTexts(namespace: string, texts: Texts): void {
  for (const language of languages) {
    i18n.addResourceBundle(language, namespace, texts[language], true, true);
  }
}

export function currentLanguage(): Language {
  return isLanguage(i18n.language) ? i18n.language : 'en';
}

export async function setLanguage(language: Language): Promise<void> {
  try {
    localStorage.setItem(storageKey, language);
  } catch {
    // not saved; it still changes for this page
  }
  await i18n.changeLanguage(language);
  document.documentElement.lang = language;
}

/** The Accept-Language the API gets: it answers labels and errors in it. */
export function apiLanguage(): string {
  return currentLanguage() === 'tr' ? 'tr-TR' : 'en-US';
}

export { i18n };
