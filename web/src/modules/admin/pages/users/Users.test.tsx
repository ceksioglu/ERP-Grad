import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { i18n } from '@/shared/i18n';
import { Roles } from '@/shared/roles';
import { fakeApi, json, page, problem } from '@/test/fake-api';
import { renderApp } from '@/test/render';
import { suggestedUserName } from './values';

// The accounts screen, with the API's answers faked. CORE-9 and CORE-10 themselves are tested in
// tests/Erp.IntegrationTests/Core; here, what the screen shows and sends. The signed-in test user is account 7.

const me = {
  userId: 7,
  userName: 'user7',
  employeeId: 7,
  employeeNo: 'E-0007',
  employeeName: 'Test User 7',
  employeeActive: true,
  roles: ['Admin'],
  locked: false,
  lockedUntil: null,
};
const ayse = {
  ...me,
  userId: 12,
  userName: 'ayse.demir',
  employeeId: 3,
  employeeNo: 'E-0003',
  employeeName: 'Ayşe Demir',
  roles: ['Sales', 'HR'],
};
const rehired = {
  ...me,
  userId: 13,
  userName: 'mehmet.kaya',
  employeeId: 4,
  employeeNo: 'E-0004',
  employeeName: 'Mehmet Kaya',
  roles: ['Admin', 'Production'],
  locked: true,
};
const wrongPasswords = { ...ayse, locked: true, lockedUntil: '2026-12-20T14:35:00Z' };
const onLeave = { ...ayse, userId: 14, userName: 'can.yilmaz', employeeActive: false, roles: [] };

const leftAndLocked = { ...rehired, userId: 15, userName: 'mehmet.eski', employeeActive: false };

const employees = [
  { employeeId: 3, employeeNo: 'E-0003', firstName: 'Ayşe', lastName: 'Demir', isActive: true },
  { employeeId: 9, employeeNo: 'E-0009', firstName: 'İrem Nur', lastName: 'Çelik', isActive: true },
  { employeeId: 10, employeeNo: 'E-0010', firstName: 'Ali', lastName: 'Veli', isActive: true },
];
const list = '/admin/users';
const strong = 'Start-password-1';

/** Everything the browser keeps: no password may be in it. */
function stored(): string {
  return JSON.stringify({ ...sessionStorage, ...localStorage });
}

describe('the accounts list', () => {
  it('shows each account with its employee, roles and whether it can sign in', async () => {
    const server = fakeApi({ 'GET /api/users': () => json(200, page([me, ayse, rehired, wrongPasswords, onLeave])) });
    renderApp(list, [Roles.Admin]);

    const mine = (await screen.findByRole('link', { name: 'user7' })).closest('tr')!;
    expect(mine).toHaveTextContent('user7 (you)');
    expect(within(mine).getByText('Open')).toBeInTheDocument();
    const row = (name: string) => screen.getAllByRole('link', { name })[0]!.closest('tr')!;
    expect(row('ayse.demir')).toHaveTextContent('E-0003 · Ayşe Demir');
    expect(row('ayse.demir')).toHaveTextContent('Sales, HR');
    expect(within(row('mehmet.kaya')).getByText('Locked')).toBeInTheDocument();
    expect(within(row('can.yilmaz')).getByText('Employee not active')).toBeInTheDocument();
    expect(row('can.yilmaz')).toHaveTextContent('no roles, so it can only read');
    expect(screen.getByText(/^Locked until Dec 20, 2026/)).toBeInTheDocument();
    expect(Object.fromEntries(server.to('GET', '/api/users')[0]!.query)).toEqual({ page: '1', pageSize: '50' });
  });

  it('is in the menu for Admins only', async () => {
    fakeApi({ 'GET /api/users': () => json(200, page([me])) });
    renderApp('/', [Roles.Admin]);
    const menu = await screen.findByRole('navigation', { name: 'Menu' });
    expect(within(menu).getByRole('link', { name: 'User accounts' })).toHaveAttribute('href', list);
  });

  it('is not in the menu for anyone else', async () => {
    renderApp('/', [Roles.HR, Roles.Sales, Roles.Purchasing, Roles.Production]);
    const menu = await screen.findByRole('navigation', { name: 'Menu' });
    expect(within(menu).queryByRole('link', { name: 'User accounts' })).not.toBeInTheDocument();
  });
});

describe('a new account', () => {
  const routes = {
    'GET /api/users': () => json(200, page([me, ayse])),
    'GET /api/employees': () => json(200, page(employees)),
  };

  it('picks an active employee, marks one that has an account, and creates it without keeping the password', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...routes,
      'POST /api/users': () => json(201, { ...ayse, userId: 20, userName: 'irem.nur.celik', employeeId: 9 }),
      'GET /api/users/{id}': () => json(200, { ...ayse, userId: 20 }),
    });
    const { router } = renderApp(`${list}/new`, [Roles.Admin]);

    const taken = (await screen.findByText('E-0003')).closest('tr')!;
    expect(await within(taken).findByRole('link', { name: 'ayse.demir' })).toHaveAttribute('href', `${list}/12`);
    expect(within(taken).queryByRole('button')).not.toBeInTheDocument();
    await user.type(screen.getByLabelText('Number or name'), 'çelik');
    await waitFor(() => expect(server.to('GET', '/api/employees').at(-1)!.query.get('search')).toBe('çelik'));
    await user.click(screen.getByRole('button', { name: 'Choose E-0010' }));
    expect(screen.getByLabelText('Username')).toHaveValue('ali.veli');
    await user.click(screen.getByRole('button', { name: 'Choose another' }));
    await user.click(await screen.findByRole('button', { name: 'Choose E-0009' }));

    expect(screen.getByText('E-0009 · İrem Nur Çelik')).toBeInTheDocument();
    expect(screen.getByLabelText('Username')).toHaveValue('irem.nur.celik'); // the suggestion follows the employee
    await user.type(screen.getByLabelText('Password'), strong);
    await user.type(screen.getByLabelText('Password again'), strong);
    await user.click(screen.getByLabelText('Production: Plan to Manufacture'));
    await user.click(screen.getByLabelText('Admin: everything, user accounts too'));
    await user.click(screen.getByRole('button', { name: 'Create account' }));

    await waitFor(() => expect(router.state.location.pathname).toBe(`${list}/20`));
    const [post] = server.writes();
    expect(post!.body).toEqual({
      userName: 'irem.nur.celik',
      employeeId: 9,
      password: strong,
      roles: ['Admin', 'Production'],
    });
    expect(post!.headers.get('Idempotency-Key')).toBeNull();
    expect(stored()).not.toContain(strong);
  });

  it('checks the employee, username and password before sending', async () => {
    const user = userEvent.setup();
    const server = fakeApi(routes);
    renderApp(`${list}/new`, [Roles.Admin]);

    await screen.findByText('E-0009');
    await user.type(screen.getByLabelText('Username'), 'ayşe demir');
    await user.type(screen.getByLabelText('Password'), 'no-upper-case-1');
    await user.click(screen.getByRole('button', { name: 'Create account' }));

    expect(screen.getByRole('alert')).toHaveTextContent('Choose an employee.');
    expect(screen.getByLabelText('Username')).toHaveAccessibleDescription(
      'English letters, digits and - . _ @ + Only these characters: no spaces and no Turkish letters.',
    );
    expect(screen.getByLabelText('Password')).toHaveAccessibleDescription(
      "At least 8 characters, with an upper-case letter, a lower-case letter and a digit. This password doesn't meet these rules.",
    );

    await user.clear(screen.getByLabelText('Password'));
    await user.type(screen.getByLabelText('Password'), 'Şifre-uzun-1'); // Turkish capitals count, as in Identity
    await user.type(screen.getByLabelText('Password again'), 'Şifre-uzun-2');
    await user.click(screen.getByRole('button', { name: 'Create account' }));
    expect(screen.getByLabelText('Password')).toHaveAccessibleDescription(
      'At least 8 characters, with an upper-case letter, a lower-case letter and a digit.',
    );
    expect(screen.getByLabelText('Password again')).toHaveAccessibleDescription("The two passwords aren't the same.");
    expect(server.writes()).toEqual([]);
  });

  it("shows the API's refusal, and says to look in the list when there's no answer", async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      ...routes,
      'POST /api/users': [problem(409, 'username_taken', 'Another account already has this username.'), 'no answer'],
    });
    renderApp(`${list}/new`, [Roles.Admin]);

    await user.click(await screen.findByRole('button', { name: 'Choose E-0009' }));
    await user.type(screen.getByLabelText('Password'), strong);
    await user.type(screen.getByLabelText('Password again'), strong);
    await user.click(screen.getByRole('button', { name: 'Create account' }));
    expect(await screen.findByText('Another account already has this username.')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Create account' }));
    expect(await screen.findByText(/the account may have been created\. Look for it in the list/)).toBeInTheDocument();
    expect(server.writes()).toHaveLength(2);
    expect(screen.queryByRole('button', { name: 'Retry' })).not.toBeInTheDocument();
    expect(stored()).not.toContain(strong);
  });
});

// CORE-2: an employee who isn't active can't sign in, whatever the lock says.
describe.each([
  {
    language: 'en',
    cannot: "Can't sign in",
    inactive: 'Employee not active',
    open: 'Open',
    locked: 'Locked',
    lock: 'Lock',
    unlock: 'Unlock',
    promise: 'It will sign in with these roles',
    still: "This only takes the lock off. E-0004 isn't an active employee, so the account still can't sign in",
  },
  {
    language: 'tr',
    cannot: 'Giriş yapamaz',
    inactive: 'Çalışan etkin değil',
    open: 'Açık',
    locked: 'Kilitli',
    lock: 'Kilitle',
    unlock: 'Kilidi aç',
    promise: 'Hesap şu rollerle giriş yapacak',
    still: 'Bu işlem yalnızca kilidi açar. E-0004 etkin bir çalışan olmadığı için',
  },
])('an account whose employee is not active, in $language', (text) => {
  const badges = (place: Element) => [...place.querySelectorAll('.ui-badge')].map((badge) => badge.textContent);

  it("says first that it can't sign in, in the list", async () => {
    await i18n.changeLanguage(text.language);
    fakeApi({ 'GET /api/users': () => json(200, page([ayse, rehired, onLeave, leftAndLocked])) });
    renderApp(list, [Roles.Admin]);

    const row = async (name: string) => badges((await screen.findByRole('link', { name })).closest('tr')!);
    expect(await row('can.yilmaz')).toEqual([text.cannot, text.inactive]);
    expect(await row('mehmet.eski')).toEqual([text.cannot, text.inactive, text.locked]);
    expect(await row('ayse.demir')).toEqual([text.open]);
    expect(await row('mehmet.kaya')).toEqual([text.locked]);
  });

  it("says so on its page, and that unlocking doesn't change it", async () => {
    await i18n.changeLanguage(text.language);
    const user = userEvent.setup();
    fakeApi({ 'GET /api/users/{id}': (call) => json(200, call.path.endsWith('/14') ? onLeave : leftAndLocked) });
    const first = renderApp(`${list}/14`, [Roles.Admin]);
    expect(await screen.findByRole('button', { name: text.lock })).toBeInTheDocument();
    expect(badges(first.container)).toEqual([text.cannot, text.inactive]);
    first.unmount();

    const second = renderApp(`${list}/15`, [Roles.Admin]);
    await user.click(await screen.findByRole('button', { name: text.unlock }));
    expect(badges(second.container)).toEqual([text.cannot, text.inactive, text.locked]);
    expect(screen.getByRole('dialog')).toHaveTextContent(text.still);
    expect(screen.getByRole('dialog')).toHaveTextContent('Admin, Production');
    expect(screen.getByRole('dialog')).not.toHaveTextContent(text.promise);
  });
});

describe('one account', () => {
  it('stays locked after its employee is rehired, until an Admin unlocks it (CORE-10)', async () => {
    const user = userEvent.setup();
    let account = leftAndLocked;
    const server = fakeApi({
      'GET /api/users/{id}': () => json(200, account),
      'POST /api/users/{id}/unlock': () => {
        account = { ...account, locked: false };
        return json(200, account);
      },
    });
    const left = renderApp(`${list}/15`, [Roles.Admin]);
    expect(await screen.findByText("Can't sign in")).toBeInTheDocument();
    left.unmount();

    account = { ...account, employeeActive: true }; // HR rehires them
    renderApp(`${list}/15`, [Roles.Admin]);
    expect(await screen.findByText('Locked')).toBeInTheDocument();
    expect(screen.queryByText("Can't sign in")).not.toBeInTheDocument();
    expect(screen.queryByText('Open')).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Unlock' }));
    const dialog = screen.getByRole('dialog');
    expect(dialog).toHaveTextContent('It will sign in with these roles: Admin, Production.');
    await user.click(within(dialog).getByRole('button', { name: 'Unlock' }));

    expect(await screen.findByText('Open')).toBeInTheDocument();
    expect(server.writes()).toHaveLength(1);
  });

  it('asks before locking, then locks it with a key', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'GET /api/users/{id}': [json(200, ayse), json(200, { ...ayse, locked: true })],
      'POST /api/users/{id}/lock': () => json(200, { ...ayse, locked: true }),
    });
    renderApp(`${list}/12`, [Roles.Admin]);

    await user.click(await screen.findByRole('button', { name: 'Lock' }));
    const dialog = screen.getByRole('dialog', { name: 'Lock ayse.demir?' });
    expect(dialog).toHaveTextContent("it can't sign in again until an Admin unlocks it");
    await user.click(within(dialog).getByRole('button', { name: 'Lock' }));

    expect(await screen.findByRole('button', { name: 'Unlock' })).toBeInTheDocument();
    const [post] = server.writes();
    expect(post!.path).toBe('/api/users/12/lock');
    expect(post!.headers.get('Idempotency-Key')).toBeTruthy();
  });

  it('names the roles it gets back before unlocking (CORE-10)', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'GET /api/users/{id}': [json(200, rehired), json(200, { ...rehired, locked: false })],
      'POST /api/users/{id}/unlock': () => json(200, { ...rehired, locked: false }),
    });
    renderApp(`${list}/13`, [Roles.Admin]);

    await user.click(await screen.findByRole('button', { name: 'Unlock' }));
    const dialog = screen.getByRole('dialog', { name: 'Unlock mehmet.kaya?' });
    expect(dialog).toHaveTextContent('It will sign in with these roles: Admin, Production.');
    expect(dialog).toHaveTextContent('If its employee was rehired, check them first');
    await user.click(within(dialog).getByRole('button', { name: 'Unlock' }));

    expect(await screen.findByRole('button', { name: 'Lock' })).toBeInTheDocument();
    expect(server.writes()[0]!.path).toBe('/api/users/13/unlock');
  });

  it("says why it can't sign in: wrong passwords, or an employee who isn't active", async () => {
    fakeApi({ 'GET /api/users/{id}': (call) => json(200, call.path.endsWith('/12') ? wrongPasswords : onLeave) });
    const first = renderApp(`${list}/12`, [Roles.Admin]);
    expect(await screen.findByText(/^Locked after too many wrong passwords, until Dec 20, 2026/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Unlock' })).toBeInTheDocument();
    first.unmount();

    renderApp(`${list}/14`, [Roles.Admin]);
    expect(await screen.findByText(/^E-0003 isn't an active employee now/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Lock' })).toBeInTheDocument();
  });

  it("saves another account's roles with PUT, without signing anyone out", async () => {
    const user = userEvent.setup();
    const changed = { ...ayse, roles: ['Sales', 'Purchasing', 'HR'] };
    const server = fakeApi({
      'GET /api/users/{id}': [json(200, ayse), json(200, changed)],
      'PUT /api/users/{id}/roles': () => json(200, changed),
    });
    const { session } = renderApp(`${list}/12`, [Roles.Admin]);

    const save = await screen.findByRole('button', { name: 'Save roles' });
    expect(save).toBeDisabled();
    await user.click(screen.getByLabelText('Purchasing: Purchase to Pay'));
    await user.click(save);

    expect(await screen.findByText('Saved.')).toBeInTheDocument();
    expect(server.writes()[0]!.body).toEqual({ roles: ['Sales', 'Purchasing', 'HR'] });
    expect(session.signOut).not.toHaveBeenCalled();
  });

  it("guards the Admin's own account, and signs them out after their roles change", async () => {
    const user = userEvent.setup();
    const changed = { ...me, roles: ['Admin', 'Sales'] };
    const server = fakeApi({
      'GET /api/users/{id}': () => json(200, me),
      'PUT /api/users/{id}/roles': () => json(200, changed),
    });
    const { session } = renderApp(`${list}/7`, [Roles.Admin]);

    expect(await screen.findByLabelText('Admin: everything, user accounts too')).toBeDisabled();
    expect(screen.getByLabelText('Admin: everything, user accounts too')).toBeChecked();
    expect(screen.queryByRole('button', { name: 'Lock' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Reset password' })).not.toBeInTheDocument();
    const password = screen.getByRole('region', { name: 'Password' });
    expect(within(password).getByRole('link', { name: 'Change password' })).toHaveAttribute(
      'href',
      '/account/password',
    );

    await user.click(screen.getByLabelText('Sales: Order to Cash'));
    await user.click(screen.getByRole('button', { name: 'Save roles' }));

    await waitFor(() => expect(session.signOut).toHaveBeenCalledWith('rolesChanged'));
    expect(server.writes()[0]!.body).toEqual({ roles: ['Admin', 'Sales'] });
  });

  it('resets the password in a dialog, checks it first, and keeps nothing', async () => {
    const user = userEvent.setup();
    const server = fakeApi({
      'GET /api/users/{id}': () => json(200, ayse),
      'POST /api/users/{id}/reset-password': ['no answer', json(204)],
    });
    renderApp(`${list}/12`, [Roles.Admin]);

    await user.click(await screen.findByRole('button', { name: 'Reset password' }));
    const dialog = screen.getByRole('dialog', { name: 'New password for ayse.demir' });
    await user.type(within(dialog).getByLabelText('New password'), 'short');
    await user.click(within(dialog).getByRole('button', { name: 'Reset password' }));
    expect(within(dialog).getByLabelText('New password')).toHaveAccessibleDescription(/doesn't meet these rules\.$/);
    expect(server.writes()).toEqual([]);

    await user.clear(within(dialog).getByLabelText('New password'));
    await user.type(within(dialog).getByLabelText('New password'), strong);
    await user.type(within(dialog).getByLabelText('Password again'), strong);
    await user.click(within(dialog).getByRole('button', { name: 'Reset password' }));
    expect(await within(dialog).findByText(/the password may or may not have changed/)).toBeInTheDocument();

    await user.click(within(dialog).getByRole('button', { name: 'Reset password' }));
    expect(await screen.findByText('ayse.demir has a new password, and its sign-ins have ended.')).toBeInTheDocument();
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
    const [, post] = server.writes();
    expect(post!.path).toBe('/api/users/12/reset-password');
    expect(post!.body).toEqual({ newPassword: strong });
    expect(post!.headers.get('Idempotency-Key')).toBeNull();
    expect(stored()).not.toContain(strong);

    await user.click(screen.getByRole('button', { name: 'Reset password' }));
    expect(screen.getByLabelText('New password')).toHaveValue('');
  });
});

describe('the suggested username', () => {
  it('drops Turkish letters and spaces', () => {
    expect(suggestedUserName({ firstName: 'İrem Nur', lastName: 'Çelik' })).toBe('irem.nur.celik');
    expect(suggestedUserName({ firstName: 'IŞIK', lastName: "O'Brien-Güneş" })).toBe('isik.obrien-gunes');
    expect(suggestedUserName({ firstName: 'José', lastName: 'Ağaoğlu' })).toBe('jose.agaoglu');
  });
});
