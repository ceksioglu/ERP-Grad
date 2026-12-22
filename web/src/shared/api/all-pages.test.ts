import { describe, expect, it } from 'vitest';
import { readAllPages } from './all-pages';

describe('readAllPages', () => {
  it('reads page after page until it has every row', async () => {
    const all = Array.from({ length: 450 }, (_, index) => index);
    const asked: number[] = [];
    const rows = await readAllPages(async ({ page, pageSize }) => {
      asked.push(page);
      return { items: all.slice((page - 1) * pageSize, page * pageSize), total: all.length };
    });
    expect(rows).toEqual(all);
    expect(asked).toEqual([1, 2, 3]);
  });

  it('stops at an empty page, even if the total says there is more', async () => {
    expect(await readAllPages(async () => ({ items: [], total: 5 }))).toEqual([]);
  });
});
