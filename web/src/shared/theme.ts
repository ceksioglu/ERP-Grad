import { useSyncExternalStore } from 'react';

export type Theme = 'light' | 'dark';

const storageKey = 'erp.theme';
const listeners = new Set<() => void>();

/** index.html sets it before the first paint: the saved choice, else the system's. */
function read(): Theme {
  return document.documentElement.dataset.theme === 'dark' ? 'dark' : 'light';
}

export function setTheme(theme: Theme): void {
  document.documentElement.dataset.theme = theme;
  try {
    localStorage.setItem(storageKey, theme);
  } catch {
    // not saved; it still changes for this page
  }
  listeners.forEach((listener) => listener());
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

export function useTheme(): Theme {
  return useSyncExternalStore(subscribe, read, read);
}
