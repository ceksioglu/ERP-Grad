import { act, render } from '@testing-library/react';
import { createMemoryRouter, RouterProvider } from 'react-router';
import { expect, it } from 'vitest';
import { useListParams } from './list-params';

it('keeps both filters when they change before the page shows the first one', async () => {
  let list!: ReturnType<typeof useListParams<{ search: string; category: string }>>;
  function List() {
    list = useListParams({ search: '', category: '' });
    return null;
  }
  const router = createMemoryRouter([{ path: '/', element: <List /> }], { initialEntries: ['/?page=3'] });
  render(<RouterProvider router={router} />);

  // Both from the same render, like a delayed search that starts just as a category is chosen.
  await act(async () => {
    list.setFilter('search', 'oak');
    list.setFilter('category', 'RAW');
  });
  expect(router.state.location.search).toBe('?search=oak&category=RAW');

  // An address that changes from outside (a link, Back) is what the next filter starts from.
  await act(() => router.navigate('/?search=table'));
  await act(async () => list.setFilter('category', 'RAW'));
  expect(router.state.location.search).toBe('?search=table&category=RAW');
});
