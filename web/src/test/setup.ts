import '@testing-library/jest-dom/vitest';
import '@/app/modules'; // registers every module's texts
import { cleanup } from '@testing-library/react';
import { afterEach } from 'vitest';
import { i18n } from '@/shared/i18n';

afterEach(async () => {
  cleanup();
  sessionStorage.clear();
  localStorage.clear();
  await i18n.changeLanguage('en');
});
