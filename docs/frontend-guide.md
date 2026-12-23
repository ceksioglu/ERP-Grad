# Frontend guide

Every screen of the app, who owns it, and how to build or change one. There is **one React app for all four cycles**, in the `web/` folder, and it's complete: every cycle works from start to end through it.

It works like the backend: ceksioglu maintains the shared part, and each of us maintains the screens of our own cycles in our own folder.

## 1. Where it stands

All screens in section 2 are on `main`, in English and Turkish. Until 26 December we only fix what the rehearsal finds; the final deadline is 27 December.

**The rehearsal** runs the full story through the screens. In each cycle we also save one new record from the screens, then find that exact record, by its id, in the cycle's SQL report in `database/reports/`, run with psql on the same database. This shows that the screens write to the database, not just read the sample data. For HR: save an assignment, then find it in `database/reports/h2r/assignment-history.sql`, filtered by the employee's id and the assignment's id.

## 2. The screens

### gmgunel: Sales and HR

| Screen | Path | API |
|---|---|---|
| Sales orders: list, new order, lines, confirm, cancel | `/sales/orders` | `/api/sales-orders` |
| Ship an order: prepare, hand over and complete a shipment document, print its label, reverse a shipment | on the order, and `/sales/shipment-documents` | `/api/sales-orders/{id}/shipment-documents` |
| Customer invoices and payments, and their corrections | on the order | `/api/sales-orders/{id}/invoices`, `.../payments` |
| Customer returns, credit notes and refunds | on the invoice | `.../returns`, `.../credit-notes`, `.../refunds` |
| Weekly sales report | `/sales/weekly-report` | `/api/weekly-sales` |
| Hire an employee | `/hr/hire` | `/api/hr/employments` |
| Assign a department, position and supervisor, with the assignment history | `/hr/assignment-history` | `/api/hr/assignments`, `.../history/{employeeId}` |
| Correct an employee's name, email or phone | `/hr/employee-details` | `/api/hr/employees/{employeeId}/details` |
| Leave, suspension and return, with the status history | `/hr/employments/status` | `/api/hr/employments/{employeeId}/status`, `.../status-history` |
| Leaving the company | `/hr/separation` | `/api/hr/employments/{employeeId}/separation` |
| Rehire | `/hr/rehire` | `/api/hr/employments/{employeeId}/rehire` |

### ziyad-21: Purchasing

| Screen | Path | API |
|---|---|---|
| Purchase requisitions | `/purchasing/requisitions` | `/api/purchase-requisitions` |
| Purchase orders | `/purchasing/orders` | `/api/purchase-orders` |
| Goods receipts, each with its row from the SQL report | `/purchasing/receipts` | `/api/purchase-orders/{id}/receipts`, `/api/goods-receipts` |
| Supplier invoices with the three-way match, and credit notes | `/purchasing/invoices` | `/api/supplier-invoices` |
| Supplier payments and refunds | `/purchasing/payments` | `/api/supplier-payments` |
| Returns to suppliers | `/purchasing/returns` | `/api/purchase-returns`, `/api/goods-receipts/{receiptId}/lines/{lineId}/returns` |

### ceksioglu: shell, Manufacturing, stock and master data

| Screen | Path | API |
|---|---|---|
| The shell: sign-in, menu, language, theme, own password | `/` | `/api/auth` |
| Production plans: lines, requirements, approve, close | `/manufacturing/plans` | `/api/production-plans` |
| Production orders: release, materials, operations, receipts, hand over | `/manufacturing/orders` | `/api/production-orders` |
| Bills of materials, routings, work centres | `/manufacturing/boms`, `/routings`, `/work-centers` | `/api/boms`, `/api/routings`, `/api/work-centers` |
| Reports: late production orders, weekly production, production receipts | `/manufacturing/reports` | `/api/production-orders/late`, `/api/weekly-production`, `/api/production-receipts` |
| Stock balances and movements | `/inventory/stock`, `/movements` | `/api/stock` |
| Stock counts, transfers, items to reorder | `/inventory/count`, `/transfers`, `/below-reorder` | `/api/stock/adjustments`, `/api/stock/transfers`, `/api/stock/below-reorder` |
| Items, customers, suppliers, departments, stock locations | `/core/items`, `/customers`, … | `/api/items`, `/api/customers`, … |
| User accounts | `/admin/users` | `/api/users` |
| Closed period | `/admin/closed-period` | `/api/closed-period` |

Salaries have no screen in this release (CORE-8). Swagger (`http://localhost:5080/swagger`) has every endpoint with its fields and errors. It's on in Development; elsewhere only if `Swagger:Enabled` is set.

## 3. The shell

The shell is the part every screen uses, maintained by ceksioglu:

- **The app itself:** React, TypeScript and Vite, with sign-in, a menu that shows each role its own cycles, an English/Turkish switch and a light/dark switch.
- **The API client,** which does everything in section 6 for you. Types for every request and response are generated from the API, so a wrong field name is a build error.
- **Shared components:** tables with paging, forms, status badges, confirmation and error messages, and formatting for money, quantities and dates. [web/README.md](../web/README.md) lists them.
- **An example screen** to copy from: work centres.

Libraries: React Router (pages), TanStack Query (loading and refreshing data), openapi-fetch (typed API calls), react-i18next (languages), Vitest and Testing Library (tests). No UI component library: the shared components and CSS cover it. Please don't add others on your own; ask first (section 9).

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

**Once:** install [Node.js](https://nodejs.org) 22 or later.

**1. Start your branch** from `main`, like your API work. Name it `<cycle>/<what>`.

```
git fetch origin
git switch -c p2p/order-filters origin/main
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

**3. Build a new screen** by copying the example screen (`web/src/modules/manufacturing/pages/work-centers/`): first the list, then the details, then the actions. Follow the rules in section 6. [web/README.md](../web/README.md) lists the shared parts.

**4. Check it yourself:**

- `npm run check` passes (types, code style and tests).
- You've clicked through it on a freshly seeded database, in English and in Turkish.
- You've signed in with a role that can't write, and its buttons are hidden.

**5. Open a small pull request** into `main`, one screen or fix each:

```
git push -u origin p2p/order-filters
gh pr create --base main
```

Add a screenshot and the steps to try it. One teammate tries it in their browser and approves. CI must be green.

## 6. Rules for every screen

### What the shared client does for you

Always call the API through the shared client, never with `fetch`. It handles the problems we kept finding in the first demo pages:

| Situation | What happens |
|---|---|
| Any request | Sends your sign-in and your language |
| Any save | Sends an `Idempotency-Key`, and **Retry** sends the same one, so a retried save is recorded only once. Saving the form again later is a new save with a new key. Requests with a password don't get one, because the API refuses it there. |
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

The separate demo pages from before the app are all deleted, and nothing serves them any more. Don't add new ones: every screen belongs in `web/`.

## 9. When you need something shared

Ask ceksioglu for a new shared component, a library, a change to the shell or a fix in the shared client: send a message, or open a GitHub issue that says what you need and why. It comes as a small pull request to `main`; merge `main` into your branch to get it.

Until then, build what you need inside your own module. Don't change `app/` or `shared/` "for now": it would conflict with the next update.

## 10. Before you open a pull request

- [ ] Only your own module folder changed
- [ ] `npm run check` passes
- [ ] Every text is in both languages
- [ ] All calls go through the shared client
- [ ] Tried in the browser on a freshly seeded database, in both languages, and with a role that can't write
- [ ] The pull request has a screenshot and the steps to try it
