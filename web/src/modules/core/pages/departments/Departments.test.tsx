import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';
import { possibleParents, type Department } from './values';

// What the department screen does, with the API's answers faked.

const department = (id: number, code: string, name: string, parent?: Department, isActive = true): Department => ({
  departmentId: id,
  departmentCode: code,
  departmentName: name,
  description: null,
  location: 'İdari Bina',
  parentDepartmentId: parent?.departmentId ?? null,
  parentDepartmentCode: parent?.departmentCode ?? null,
  isActive,
});
const management = department(7, 'YON', 'Yönetim');
const production = department(8, 'URT', 'Üretim', management);
const sales = department(9, 'SAT', 'Satış', management);
const quality = department(10, 'KKT', 'Kalite Kontrol', production);
const archive = department(11, 'ARS', 'Arşiv', management, false);
const all = [management, production, sales, quality, archive];
const lookups = { 'GET /api/departments': () => json(200, page(all)) };
const list = '/master-data/departments';

describe('the parents a department can have', () => {
  it('leave out the department itself and every department below it', () => {
    expect(possibleParents(all, production.departmentId).map((row) => row.departmentCode)).toEqual([
      'YON',
      'SAT',
      'ARS',
    ]);
    expect(possibleParents(all, management.departmentId)).toEqual([]);
    expect(possibleParents(all)).toHaveLength(5);
  });
});

describe('the department list', () => {
  it('shows each department with the one it belongs to', async () => {
    const server = fakeApi(lookups);
    renderApp(list, [Roles.Admin]);

    const row = (await screen.findByRole('link', { name: 'KKT' })).closest('tr')!;
    expect(within(row).getByText('Kalite Kontrol')).toBeInTheDocument();
    expect(within(row).getByRole('link', { name: 'URT' })).toHaveAttribute('href', `${list}/8`);
    expect(server.to('GET', '/api/departments')[0]!.query.get('includeInactive')).toBe('false');
  });
});

describe('one department', () => {
  it('offers only active parents that make no loop, keeping the saved one', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...lookups,
      'GET /api/departments/{id}': () => json(200, production),
      'PUT /api/departments/{id}': () =>
        json(200, { ...production, parentDepartmentId: null, parentDepartmentCode: null }),
    });
    renderApp(`${list}/8`, [Roles.Admin]);

    await screen.findByRole('option', { name: 'SAT – Satış' });
    const parent = screen.getByLabelText(/Part of/);
    expect(
      within(parent)
        .getAllByRole('option')
        .map((option) => option.textContent),
    ).toEqual(['None: a top-level department', 'YON – Yönetim', 'SAT – Satış']);
    expect(parent).toHaveDisplayValue('YON – Yönetim');

    await user.selectOptions(parent, 'None: a top-level department');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    expect(await screen.findByText('Saved.')).toBeInTheDocument();
    expect(server.writes()[0]!.body).toEqual({
      departmentCode: 'URT',
      departmentName: 'Üretim',
      description: null,
      location: 'İdari Bina',
      parentDepartmentId: null,
    });
  });

  it("shows why a department with staff can't close", async () => {
    const user = userEvent.setup();
    fakeApi({
      ...lookups,
      'GET /api/departments/{id}': () => json(200, sales),
      'POST /api/departments/{id}/deactivate': () =>
        problem(409, 'department_has_staff', 'Department SAT still has staff (3).'),
    });
    renderApp(`${list}/9`, [Roles.Admin]);

    await user.click(await screen.findByRole('button', { name: 'Close' }));
    await user.click(within(screen.getByRole('dialog', { name: 'Close SAT?' })).getByRole('button', { name: 'Close' }));

    expect(await screen.findByText('Department SAT still has staff (3).')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Close' })).toBeInTheDocument();
  });

  it('opens the parent from the read-only page, with its own fields', async () => {
    const user = userEvent.setup();
    fakeApi({
      ...lookups,
      'GET /api/departments/{id}': (call) => json(200, call.path.endsWith('/10') ? quality : production),
    });
    const { router } = renderApp(`${list}/10`, [Roles.HR]);

    await user.click(await screen.findByRole('link', { name: 'URT' }));
    await waitFor(() => expect(router.state.location.pathname).toBe(`${list}/8`));
    expect(await screen.findByRole('heading', { name: 'URT · Üretim' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'YON' })).toBeInTheDocument();
  });
});

describe('a new department', () => {
  it('sends a top-level department with no parent', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...lookups,
      'POST /api/departments': () => json(201, department(12, 'BT', 'Bilgi Teknolojileri')),
      'GET /api/departments/{id}': () => json(200, department(12, 'BT', 'Bilgi Teknolojileri')),
    });
    const { router } = renderApp(`${list}/new`, [Roles.Admin]);

    await user.type(await screen.findByLabelText('Code'), 'BT');
    await user.type(screen.getByLabelText('Name'), 'Bilgi Teknolojileri');
    await user.click(screen.getByRole('button', { name: 'Add department' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`${list}/12`));
    expect(server.writes()[0]!.body).toMatchObject({ departmentCode: 'BT', parentDepartmentId: null, location: null });
  });
});
