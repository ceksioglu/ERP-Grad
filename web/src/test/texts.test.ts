import { describe, expect, it } from 'vitest';

// Every text exists in both languages (docs/frontend-guide.md, section 6): en.json and tr.json of each folder have
// the same keys, and no empty texts.
const files = import.meta.glob<Record<string, unknown>>('/src/**/locales/*.json', { eager: true, import: 'default' });

function keys(texts: Record<string, unknown>, prefix = ''): string[] {
  return Object.entries(texts).flatMap(([key, value]) =>
    typeof value === 'object' && value !== null
      ? keys(value as Record<string, unknown>, `${prefix}${key}.`)
      : [`${prefix}${key}`],
  );
}

function empties(texts: Record<string, unknown>): string[] {
  return keys(texts).filter((key) => {
    const value = key.split('.').reduce<unknown>((node, part) => (node as Record<string, unknown>)[part], texts);
    return typeof value !== 'string' || value.trim() === '';
  });
}

const folders = [...new Set(Object.keys(files).map((path) => path.replace(/\/(en|tr)\.json$/, '')))];

describe.each(folders)('%s', (folder) => {
  const en = files[`${folder}/en.json`];
  const tr = files[`${folder}/tr.json`];

  it('has English and Turkish', () => {
    expect(en).toBeDefined();
    expect(tr).toBeDefined();
  });

  it('has the same texts in both', () => {
    expect(keys(tr!).sort()).toEqual(keys(en!).sort());
  });

  it('has no empty texts', () => {
    expect([...empties(en!), ...empties(tr!)]).toEqual([]);
  });
});
