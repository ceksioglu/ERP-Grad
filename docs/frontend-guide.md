# Frontend guide

Who builds which screens, in what order, and how. We build **one React app for all four cycles**, in the `web/` folder. It replaces the separate demo pages (section 8).

It works like the backend: ceksioglu builds the shared part first, then each of us builds the screens of our own cycles in our own folder.

**`web/` doesn't exist yet.** It arrives on `main` with the first frontend pull request, the shell (section 3). The commands in this guide work from then on.

## 1. Schedule

| When | What |
|---|---|
| Wed 17 – Sat 19 Dec | ceksioglu builds the shell. Everyone else finishes their open API pull requests: a screen can only use endpoints that are on its branch. |
| Sat 19 – Wed 23 Dec | Everyone builds their screens, the "First" ones before the "Then" ones (section 2) |
| Sat 19 Dec | Every cycle's API is on `main` |
| Thu 24 – Sat 26 Dec | We run the whole business through the screens together, fix what we find and delete the demo pages |
| **Sun 27 Dec** | **Final deadline** |

If you're running late, say so early and drop a "Then" screen, not a "First" one.

**The rehearsal** runs the full story through the screens. In each cycle we also save one new record from the screens, then find that exact record, by its id, in the cycle's SQL report in `database/reports/`, run with psql on the same database. This shows that the screens write to the database, not just read the sample data. For HR: save an assignment, then find it in `database/reports/h2r/assignment-history.sql` (arriving with #67), filtered by the employee's id and the assignment's id.

## 2. Who builds what

**First** = needed to show the full story: buy wood, build a table, sell it, get paid. **Then** = the rest.

### gmgunel: Sales and HR

| Screen | | API |
|---|---|---|
| Sales orders: list, new order, lines, confirm | First | `/api/sales-orders` |
| Ship an order: prepare a shipment document and complete it | First | `/api/sales-orders/{id}/shipment-documents` |
| Customer invoices and payments | First | `/api/sales-orders/{id}/invoices`, `.../payments` |
| Hire an employee, assign a department, position and supervisor, and their assignment history: a saved assignment shows in it | First | `/api/hr/employments`, `/api/hr/assignments`, `/api/hr/assignments/history/{employeeId}` |
| Rehire, leave, suspension and status history | Then | `/api/hr/employments/{employeeId}/…` |
| Customer returns, credit notes and refunds | Then | `/api/sales-orders/{id}/invoices/{invoiceId}/returns`, `.../credit-notes`, `.../refunds` |
| Leaving the company, salaries | Then | Not built yet |

### ziyad-21: Purchasing

| Screen | | API |
|---|---|---|
| Purchase requisitions | First | `/api/purchase-requisitions` |
| Purchase orders | First | `/api/purchase-orders` |
| Goods receipts | First | `/api/purchase-orders/{id}/receipts`, `/api/goods-receipts` |
| Supplier invoices with the three-way match | First | `/api/supplier-invoices` |
| Supplier payments | First | `/api/supplier-payments` |
| Returns to suppliers and credit notes | Then | `/api/goods-receipts/{receiptId}/lines/{lineId}/returns` (new return), `/api/purchase-returns` (list and read), `/api/supplier-invoices/{id}/credit-notes` |

### ceksioglu: shell, Manufacturing, stock and master data

| Screen | | API |
|---|---|---|
| The shell: sign-in, menu, language, shared components | First | `/api/auth` |
| Production plans: lines, requirements, approve | First | `/api/production-plans` |
| Production orders: release, materials, operations, receipts | First | `/api/production-orders` |
| Stock balances and movements | First | `/api/stock` |
| Bills of materials, routings, work centres | Then | `/api/boms`, `/api/routings`, `/api/work-centers` |
| Items, customers, suppliers, departments, stock locations | Then | `/api/items`, `/api/customers`, … |
| Stock counts and transfers, items to reorder | Then | `/api/stock/adjustments`, `/api/stock/transfers`, `/api/stock/below-reorder` |
| User accounts | Then | `/api/users` |
| Closed period | Then | `/api/closed-period` |
| Reports: late production orders, weekly production, production receipts | Then | `/api/production-orders/late`, `/api/weekly-production`, `/api/production-receipts` |

Swagger (`http://localhost:5080/swagger`) has every endpoint with its fields and errors.

## 3. The shell comes first

The shell is the part every screen uses. ceksioglu builds it in one pull request to `main`:

- **The app itself:** React, TypeScript and Vite, with sign-in, a menu that shows each role its own cycles, an English/Turkish switch and a light/dark switch.
- **The API client,** which does everything in section 6 for you. Types for every request and response are generated from the API, so a wrong field name is a build error.
- **Shared components:** tables with paging, forms, status badges, confirmation and error messages, and formatting for money, quantities and dates.
- **One small example screen** to copy from.
- **Project setup:** a CI job for `web/`, owners for each folder in `.github/CODEOWNERS`, and the API serving the finished app.

Libraries: React Router (pages), TanStack Query (loading and refreshing data), react-i18next (languages), Vitest and Testing Library (tests). No UI component library: the shared components and CSS cover it. Please don't add others on your own; ask first (section 9).

## 4. Where your code goes

```
web/
  src/
    app/                 the shell: sign-in, menu, languages      ceksioglu
    shared/              API client, components, formatting       ceksioglu
    modules/
      sales/             gmgunel
      hr/                gmgunel
      purchasing/        ziyad-21
      manufacturing/     ceksioglu
      core/              ceksioglu (master data)
      admin/             ceksioglu (user accounts, closed period)
      inventory/         ceksioglu (stock)
```

Every module folder looks the same:

```
modules/purchasing/
  routes.tsx             your pages and menu entries
  pages/                 one folder per screen, with its tests
  locales/en.json        your texts in English
  locales/tr.json        the same texts in Turkish
```

**Change only your own module folder.** `app/`, `shared/`, the settings files and the other modules aren't yours to change, and modules don't import from each other. Your routes and texts live in your own folder, so our pull requests don't conflict.

## 5. Building a screen

**Once, when the shell is on `main`:** install [Node.js](https://nodejs.org) 22 or later.

**1. Start your branch.** Screens go into your cycle branch, like your API work. Name the branch `<cycle>/ui-<screen>`.

```
git fetch origin
git switch cycle/p2p && git merge origin/main && git push   # picks up the shell and its updates
git switch -c p2p/ui-orders
```

**2. Run the API and the app,** in two terminals:

```
dotnet run --project src/Erp.Api     # the API, with the database from the README
```

```
cd web
npm install                          # the first time, and after pulling changes
npm run api:types                    # when the API's endpoints have changed; it builds and starts the API itself
npm run dev                          # then open http://localhost:5173
```

**3. Build the screen** by copying the example screen (`web/src/modules/manufacturing/pages/work-centers/`): first the list, then the details, then the actions. Follow the rules in section 6. [web/README.md](../web/README.md) lists the shared parts.

**4. Check it yourself:**

- `npm run check` passes (types, code style and tests).
- You've clicked through it on a freshly seeded database, in English and in Turkish.
- You've signed in with a role that can't write, and its buttons are hidden.

**5. Open a small pull request,** one screen each:

```
git push -u origin p2p/ui-orders
gh pr create --base cycle/p2p
```

Add a screenshot and the steps to try it. One teammate tries it in their browser and approves. CI must be green.

**6. Move it to `main`** with a pull request from your cycle branch whenever a group of screens works. Don't save it all for the end.

## 6. Rules for every screen

### What the shared client does for you

Always call the API through the shared client, never with `fetch`. It handles the problems we kept finding in the demo pages:

| Situation | What happens |
|---|---|
| Any request | Sends your sign-in and your language |
| Any save | Sends a new `Idempotency-Key`, so the same save is never recorded twice. Requests with a password don't get one, because the API refuses it there. |
| No clear answer: nothing within 20 seconds, a 408 or 5xx error, or a success that can't be read | It may or may not be saved. The form stays locked with its values, and **Retry** sends the same request with the same key. |
| The page reloads or the session ends during a save | Retry is still there after signing in again, but only for the same user |
| The API refuses (other 4xx errors) | Nothing was saved. The form unlocks and shows the API's message. |
| The save worked but the list didn't reload | The confirmation stays. **Refresh** only reads; it never saves again. |
| A slow answer arrives for an earlier choice or filter | It's ignored |
| Someone signs out, or another account signs in | Everything account-specific on the screen is cleared, and answers to requests from the earlier session are dropped. A late 401 from that session doesn't sign out the new account, and Retry stays with the account that started it |

### What you do

- **Statuses:** show the label from the API (`statusLabel`), already in the right language. Use the code (`status`) in your logic.
- **Errors:** show the API's message, which is already translated. Use `code` in your logic, never the text. Put validation errors next to their field.
- **Amounts:** show the totals the API returns. Don't calculate them in the browser, where rounding can differ by a cent. A preview while someone types is fine if it's marked as one.
- **Roles:** hide the actions a user can't do. Anyone signed in can read. The API still checks every request.
- **Actions that can't be undone,** such as posting, approving or cancelling, ask for confirmation first.
- **Lists:** let the API do the paging and filtering (at most 200 rows per page). Keep the filters in the address, so a reload or a shared link shows the same list.
- **Empty, loading and error states:** every list has all three.
- **Texts:** no text in the code. Every text goes into both `en.json` and `tr.json`.
- **Look:** use the shared components and the shared CSS variables, not your own colours, fonts or spacing, so every screen works in the light and the dark theme.

**If the API is missing something:** a field or endpoint in your own cycle is yours to add, in a separate API pull request first. For another cycle or the foundation, ask its owner.

## 7. Tests

The API's rules already have tests, so don't test them again. Test what the screen does, with the API's answers faked. At least:

- the screen shows its data, and its empty and error states
- a save sends the right values
- an action is hidden when the role or the status doesn't allow it

The retry rules in section 6 are tested once, in the shared client.

## 8. The demo pages

We have demo pages for HR and Sales; the Purchasing ones are gone. They stay until the new app replaces them, so we can keep rehearsing.

- **Finish the open ones:** fix the review findings and merge them.
- **Don't start new ones.** New screens go into `web/`.
- **Reuse them:** the steps, texts and test cases are already reviewed, so start from them when you build the real screen.
- **Delete each one** in the pull request that adds the same screen to `web/`, along with the controller action that serves it and its tests. The last ones go by 26 December.

## 9. When you need something shared

Ask ceksioglu for a new shared component, a library, a change to the shell or a fix in the shared client: send a message, or open a GitHub issue that says what you need and why. It comes as a small pull request to `main`, and you merge `main` into your cycle branch to get it.

Until then, build what you need inside your own module. Don't change `app/` or `shared/` "for now": it would conflict with the next update.

## 10. Before you open a pull request

- [ ] Only your own module folder changed, apart from a demo page you deleted
- [ ] `npm run check` passes
- [ ] Every text is in both languages
- [ ] All calls go through the shared client
- [ ] Tried in the browser on a freshly seeded database, in both languages, and with a role that can't write
- [ ] The pull request has a screenshot and the steps to try it
- [ ] The demo page it replaces is deleted
