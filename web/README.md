# The ERP-Grad app

One React and TypeScript app for all four cycles. [docs/frontend-guide.md](../docs/frontend-guide.md) lists every screen, its owner and the rules for all of them; this page is the reference for the code.

## Run it

You need [Node.js](https://nodejs.org) 22 or later, and the API running with its database ([README](../README.md#run-it)).

```
cd web
npm install          # the first time, and after pulling changes
npm run api:types    # the API's types; again whenever its endpoints change
npm run dev          # then open http://localhost:5173
```

Sign in with the development users: `admin`, `sales`, `production`, `purchasing` or `hr`, with the password you chose in `scripts/dev-secrets.sh`. The dev server passes `/api` to the API on port 5080; set `ERP_API_URL` for another address.

`npm run build` puts the finished app into the API (`src/Erp.Api/wwwroot`, not in git), and the API then serves it at http://localhost:5080/.

## Commands

| Command             | What it does                                                                                                                         |
| ------------------- | ------------------------------------------------------------------------------------------------------------------------------------ |
| `npm run dev`       | The app with instant reload                                                                                                          |
| `npm run api:types` | Builds this branch's API, starts it for a moment (no database needed) and writes its TypeScript types to `src/shared/api/generated/` |
| `npm run check`     | Everything CI checks: the API's types, the type check, lint, formatting and the tests. Run it before every pull request              |
| `npm test`          | Only the tests (`npx vitest` keeps them running while you work)                                                                      |
| `npm run format`    | Formats every file                                                                                                                   |
| `npm run build`     | Builds the app into the API                                                                                                          |

## Folders

```
src/
  app/                  the shell: sign-in, menu, start page, password, languages   ceksioglu
  shared/               the API client, components, formatting, roles            ceksioglu
  modules/<module>/     one per cycle; only its owner changes it
    routes.tsx          its pages and menu entries
    pages/<screen>/     one folder per screen, with its tests
    locales/en.json     its texts in English
    locales/tr.json     the same texts in Turkish
  test/                 test helpers: a fake API and the whole app in a test
```

## Building a screen

Copy the example: `src/modules/manufacturing/pages/work-centers/`. It has a list with filters and paging, a details page, a form for new and changed records, an action that asks first, and its tests. Add your pages to your module's `routes.tsx`, with the routes nested as there, so that `..` goes back to the list.

What the shared parts give you, all from `@/shared/...`:

| You want to                                   | Use                                                                                                                                                                                                                                                                        |
| --------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| Read from the API                             | `useQuery` with `read(...)` and `api.GET(...)` from `shared/api/client`, as in `queries.ts`. Paths, parameters and answers are typed from the API                                                                                                                          |
| Save                                          | `useSave({ id, refresh })` and `saveRequest(...)` from `shared/api/saves`, with `<SaveBar>` under the form. It adds the Idempotency-Key (never pass it yourself), the retry rules and field errors                                                                         |
| Show a list                                   | `<QueryView>`, `<DataTable>` and `<Pager>`, with `useListParams` for filters and page in the address, and `placeholderData: keepPreviousPage(query)` so a new filter never shows the old rows. Give date and code columns `nowrap: true`                                   |
| Keep a form open when a background read fails | `<QueryView keepDataOnTransientError>`: what's loaded stays on screen after a failed refresh. Block saving yourself while the data may be old                                                                                                                              |
| Build a form                                  | `TextField`, `NumberField` (read it with `parseDecimal`; it keeps its value when the language changes, so keep its text in the form's state and render it while the form is open), `SelectField`, `DateField`, `CheckboxField`; pass `save.fieldErrors.<field>` as `error` |
| Search a list by text                         | `<SearchField>` in the filters: it searches a moment after the last key, not on every letter                                                                                                                                                                               |
| Group checkboxes                              | `<CheckboxGroup label hint error>`: one label and one error for them all, such as "tick at least one"                                                                                                                                                                      |
| Split a page into parts                       | `<Section title actions>`: a titled card, such as an order's lines with **Add line** on the right                                                                                                                                                                          |
| Ask before an action                          | `<ConfirmButton>`                                                                                                                                                                                                                                                          |
| Show a status                                 | `<StatusBadge label={row.statusLabel}>`, the tone chosen from `row.status`                                                                                                                                                                                                 |
| Show money, quantities and dates              | `useFormat()`: `money`, `quantity`, `date`, `dateTime`                                                                                                                                                                                                                     |
| Hide what a role can't do                     | `useCan('Write.Sales')` and the other policies in `shared/roles.ts`                                                                                                                                                                                                        |
| Use texts                                     | `useTranslation()` and `t('<module>:key')`; every key in both `en.json` and `tr.json`                                                                                                                                                                                      |

Lay pages out with `ui-stack`, `ui-row`, `ui-card` and `ui-filters`, and use the colours and spacing in `shared/ui/theme.css`, so both themes work.

## Tests

Tests run in Node with a fake API: `fakeApi({ 'GET /api/work-centers': () => json(200, page([...])) })` answers the requests, records them, and can answer `'no answer'` or never. `renderApp('/manufacturing/work-centers', [Roles.Sales])` shows the whole app at that address, signed in with those roles. Test what the screen does: its data, empty and error states, what a save sends, and which actions each role sees. The API's rules have their own tests.

A test also checks that every text exists in both languages, and another that `shared/roles.ts` matches the API's policies.
