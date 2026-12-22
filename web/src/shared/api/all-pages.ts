/** The most rows the API sends at once. */
const pageSize = 200;

/**
 * Every row of a list, page after page, for a choice that has to offer them all. Not for lists that keep growing, such
 * as orders or movements: show those a page at a time.
 */
export async function readAllPages<Row>(
  readPage: (paging: { page: number; pageSize: number }) => Promise<{ items: Row[]; total: number }>,
): Promise<Row[]> {
  const rows: Row[] = [];
  for (let page = 1; ; page++) {
    const answer = await readPage({ page, pageSize });
    rows.push(...answer.items);
    if (answer.items.length === 0 || rows.length >= answer.total) return rows;
  }
}
