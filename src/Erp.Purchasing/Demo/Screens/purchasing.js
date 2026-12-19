"use strict";
// Shared by the Purchasing screens (served in Development under /purchasing). Each page has its own script that
// calls screen({start, refresh, update}). The rules here are the ones the goods receipt screen follows:
//  - every write sends an Idempotency-Key; when its answer is lost or unclear (no answer, 408 or 5xx such as 503),
//    the screen keeps the values that were sent, locks the form and offers Retry, which sends the same request with
//    the same key, so it is saved once;
//  - once a write is saved, its confirmation stays on the screen even if the lists fail to refresh, and Refresh only
//    reads again, it never saves again;
//  - a request whose whole answer (status and body) doesn't arrive within requestTimeoutMs is given up on, so a save
//    never stays locked for ever; a success whose body can't be read counts as unclear too;
//  - a write is kept in sessionStorage before it is sent, under the account that sends it, and dropped only once
//    its answer is read. So after a timeout, a session that ends, or a reload during the save, that same account
//    signs in and retries the same save with the same key; another account never sees or sends it.
//  - an answer for an earlier choice (a slow load, a late error, an earlier list filter) is ignored once the user
//    has chosen something else;
//  - every sign-in and sign-out starts a new session. Signing out clears everything the account saw or typed, and an
//    answer (or error) for a request sent in an earlier session never reaches the screen: its promise is left
//    unsettled, so no page code runs for it. An unconfirmed write stays kept for its own account only.

const $ = id => document.getElementById(id);
const TOKEN_KEY = "erp.purchasing.token"; // the same key as the goods receipt screen: one sign-in for all screens
let token = sessionStorage.getItem(TOKEN_KEY);
let me = null;        // GET /api/auth/me
let canWrite = false; // Purchasing and Admin record; anyone signed in reads
let requestTimeoutMs = 20000; // give up on a request with no answer after this long
let session = 0;      // bumped on every sign-in and sign-out

const today = () => new Date().toISOString().slice(0, 10);
const fmt = n => n === null || n === undefined || n === "" ? "" : Number(n).toLocaleString("en-US", {maximumFractionDigits: 3});
const money = (n, currency) => n === null || n === undefined ? "" :
  Number(n).toLocaleString("en-US", {minimumFractionDigits: 2, maximumFractionDigits: 2}) + (currency ? " " + currency : "");
const cents = n => Math.round(Number(n) * 100);

/** Makes an element: el("td", {className: "num"}, "text", otherElement). */
function el(tag, props = {}, ...children) {
  const node = document.createElement(tag);
  for (const [key, value] of Object.entries(props)) {
    if (key === "dataset") Object.assign(node.dataset, value);
    else if (key.startsWith("on")) node.addEventListener(key.slice(2), value);
    else node[key] = value;
  }
  for (const child of children) node.append(child instanceof Object ? child : document.createTextNode(String(child ?? "")));
  return node;
}
const cell = (text, cls) => { const td = document.createElement("td"); td.textContent = text ?? ""; if (cls) td.className = cls; return td; };
function say(node, text, error = false) { node.textContent = text; node.dataset.error = String(error); }
function fill(select, placeholder, rows, text, value) {
  filled.add(select);
  select.replaceChildren(new Option(placeholder, ""));
  for (const row of rows) select.add(new Option(text(row), value(row)));
}
const param = name => new URLSearchParams(globalThis.location?.search ?? "").get(name);

// What a request from an earlier session gets: an answer that never comes, so nothing waiting on it runs.
const dropped = () => new Promise(() => {});

async function api(path, options = {}) {
  const mine = session;
  let result, error = null;
  try { result = await request(path, options, mine); } catch (err) { error = err; }
  // The account that asked has signed out: its answer goes nowhere. (A 401 that ends this very session still rejects,
  // as signedOut, so the code that sent it can stop.)
  if (mine !== session && !error?.signedOut) return dropped();
  if (error) throw error;
  return result;
}

async function request(path, options, mine) {
  const headers = new Headers(options.headers || {});
  headers.set("Accept", "application/json");
  if (options.body) headers.set("Content-Type", "application/json");
  if (token) headers.set("Authorization", "Bearer " + token);
  // One timer covers the whole answer, the body included: a body that stalls halfway is given up on too.
  const abort = new AbortController();
  let timer;
  const timedOut = new Promise((_, reject) => {
    timer = setTimeout(() => { abort.abort(); reject(new Error(`No complete answer within ${requestTimeoutMs / 1000} seconds`)); }, requestTimeoutMs);
  });
  timedOut.catch(() => {}); // handled where it is raced
  const unclearError = err => Object.assign(new Error(err.message), {status: 0}); // status 0: may or may not have been saved
  let res, data = null, unreadable = false;
  try {
    res = await Promise.race([fetch(path, {...options, headers, cache: "no-store", signal: abort.signal}), timedOut]);
    if (res.status !== 204 && !(res.status === 401 && token)) {
      try { data = await Promise.race([res.json(), timedOut]); }
      catch (err) { if (abort.signal.aborted) throw err; unreadable = true; } // not JSON (a proxy page, an empty body)
    }
  } catch (err) {
    throw unclearError(abort.signal.aborted ? {message: `No complete answer within ${requestTimeoutMs / 1000} seconds`} : err);
  } finally { clearTimeout(timer); }
  if (res.status === 401 && token && mine === session) {
    signOut(posting.busy || posting.pending ? "Your session ended before the save was confirmed. Sign in again, then Retry sends the same request with the same key."
      : "Your session ended. Sign in again.");
    throw Object.assign(new Error("Signed out"), {status: 401, signedOut: true});
  }
  if (res.ok && unreadable) throw unclearError({message: `The server answered ${res.status} but its answer couldn't be read`});
  if (!res.ok) {
    const error = new Error(data?.detail || data?.title || `Request failed (${res.status})`);
    error.status = res.status; error.code = data?.code; throw error;
  }
  return data;
}

/** True when a write may or may not have been saved: no answer, a timeout, or a server error such as 503. */
const unclear = err => !err.status || err.status === 408 || err.status >= 500;

// The unconfirmed write, kept per screen and per account in sessionStorage, so a reload or a new sign-in doesn't lose
// its key, and another account signing in on the same tab never sees or sends it.
const pendingKey = userName => `erp.purchasing.pending:${globalThis.location?.pathname ?? ""}:${userName}`;
function keepPending(attempt) {
  posting.pending = attempt;
  const {what, path, method, body, key, userName} = attempt;
  try { sessionStorage.setItem(pendingKey(userName), JSON.stringify({what, path, method, body, key, userName})); }
  catch { /* storage full or off: memory only */ }
}
function dropPending() {
  if (posting.pending) { try { sessionStorage.removeItem(pendingKey(posting.pending.userName)); } catch { /* nothing kept */ } }
  posting.pending = null;
}
/** This account's write kept from before a reload: its own confirmation code is gone, so the screen shows a plain one. */
function restoredPending(userName) {
  let stored = null;
  try { stored = JSON.parse(sessionStorage.getItem(pendingKey(userName)) ?? "null"); } catch { stored = null; }
  if (!stored?.key || !stored.path || stored.userName !== userName) return null;
  return {...stored, saved: () => { say($("notice"), `${stored.what}: saved.`); showSaved(`${stored.what}: saved`, "The screen has reloaded to show it."); }};
}

/** Returns a function that starts a turn; each turn's check() is false once a newer turn has started. */
function turns() {
  let current = 0;
  return () => { const mine = ++current; return () => mine === current; };
}

// One write at a time per screen. While it runs, or while its answer is unclear, the forms stay locked.
const posting = {busy: false, pending: null};
const locked = () => posting.busy || posting.pending !== null;
let page = {start: async () => {}, refresh: async () => {}, update: () => {}};

/**
 * Sends a write. attempt = {what, path, method, body, key, saved(result), refresh(result)}. saved shows the
 * confirmation and must not fail; refresh reloads lists and may fail without hiding the confirmation.
 */
async function send(attempt) {
  const mine = session;
  keepPending(attempt); // kept before it is sent: a reload or a lost answer can't lose its key
  posting.busy = true; page.update(); updateBar();
  say($("notice"), `${attempt.what}…`); say($("refresh-notice"), "");
  let result;
  try {
    result = await api(attempt.path, {
      method: attempt.method || "POST", headers: {"Idempotency-Key": attempt.key},
      body: attempt.body === undefined ? undefined : JSON.stringify(attempt.body),
    });
  } catch (err) {
    // The session ended on this request (401): signOut has kept it for its account and cleared the screen.
    if (mine !== session) return null;
    posting.busy = false;
    if (err.signedOut) {
      // Refused before it ran; but if an earlier try got no answer, that one may have been saved. Keep the key.
      say($("notice"), `${attempt.what}: not confirmed, because the session ended. Sign in again, then Retry sends the same request with the same key.`, true);
    } else if (unclear(err)) {
      say($("notice"), `No clear answer from the server (${err.status ? "HTTP " + err.status : err.message}), so it may or may not be saved. ` +
        "Retry sends the same values with the same key, so it's saved only once. Refresh only reads, so you can check first.", true);
    } else { dropPending(); say($("notice"), err.message, true); }
    page.update(); updateBar();
    return null;
  }
  posting.busy = false; dropPending();
  attempt.saved(result);
  page.update(); updateBar();
  if (mine !== session) return result;
  await refreshAfter(() => attempt.refresh ? attempt.refresh(result) : page.refresh());
  return result;
}

/** Reloads after a save. If that fails, the confirmation stays and Refresh reads again without saving. */
async function refreshAfter(load) {
  // A request of an earlier session never answers (see api), so its refresh stops where it waits. The checks below
  // make sure that nothing of it touches the screen even if a page's refresh awaits something else.
  const mine = session;
  try { await load(); if (mine !== session) return; $("refresh").dataset.failed = "false"; }
  catch (err) {
    if (err.signedOut || mine !== session) return;
    $("refresh").dataset.failed = "true";
    say($("refresh-notice"), `Saved, but the screen didn't refresh: ${err.message}. Press Refresh; it only reads, it doesn't save again.`, true);
    return;
  }
  say($("refresh-notice"), "");
}

/** Starts a write with a new key. */
function write(attempt) {
  if (locked() || !canWrite) return Promise.resolve(null);
  return send({...attempt, key: crypto.randomUUID(), userName: me.userName});
}

/** The confirmation box: a title and some lines, kept until the next write. */
function showSaved(title, ...lines) {
  const box = $("saved"); box.hidden = false;
  box.replaceChildren(el("strong", {textContent: title}), ...lines.map(line => line instanceof Object ? line : el("p", {textContent: line})));
}

function updateBar() {
  $("retry").hidden = posting.busy || posting.pending === null;
  $("refresh").disabled = posting.busy;
}

function show(signedIn) {
  $("login-panel").hidden = signedIn;
  $("app").hidden = !signedIn;
}

// Unconfirmed writes of accounts that signed out, by user name, so the same account gets its own back (with its own
// confirmation) even when sessionStorage is off. Nobody else's sign-in reads them.
const keptForAccount = new Map();

function signOut(message) {
  // A new session: whatever the last account still has on its way is dropped (see api).
  session++;
  if (posting.pending) keptForAccount.set(posting.pending.userName, posting.pending); // and in sessionStorage, under its account
  posting.busy = false; posting.pending = null;
  token = null; me = null; canWrite = false; ready = false; sessionStorage.removeItem(TOKEN_KEY);
  $("password").value = ""; // the sign-in form comes back empty for whoever signs in next
  clearAccount();
  show(false);
  if (message) { const p = $("login-note"); p.textContent = message; p.dataset.error = "true"; }
}

// Everything the last account saw or typed: shared parts here, the page's own in page.reset().
const filled = new Set(); // the selects filled from the API
function clearAccount() {
  for (const name of Object.keys(cache)) delete cache[name]; // master data is read again by the next account
  for (const form of document.forms ?? []) if (form.id !== "login") form.reset();
  for (const select of filled) { select.replaceChildren(); select.value = ""; }
  for (const id of ["who", "list-note", "detail-title"]) { const node = $(id); if (node) node.textContent = ""; }
  for (const id of ["list", "facts", "lines", "next"]) $(id)?.replaceChildren();
  if ($("detail-empty")) $("detail-empty").hidden = false;
  if ($("detail-body")) $("detail-body").hidden = true;
  say($("notice"), ""); say($("refresh-notice"), ""); $("refresh").dataset.failed = "false";
  $("saved").hidden = true; $("saved").replaceChildren();
  page.reset?.();
  page.update(); updateBar();
}

let ready = false; // the page has started: its lists and choices are loaded

/** Starts the page once signed in. If something fails to load (other than the session), the user stays signed in
 * and sees why; Refresh starts it again. */
async function begin() {
  ready = false;
  show(true);
  try { await startPage(); ready = true; say($("refresh-notice"), ""); }
  catch (err) {
    if (err.signedOut) return; // signOut has already said why
    say($("refresh-notice"), `The screen couldn't load: ${err.message}. Press Refresh to try again.`, true);
    updateBar();
  }
}

async function startPage() {
  me = await api("/api/auth/me");
  canWrite = me.roles.includes("Purchasing") || me.roles.includes("Admin");
  $("who").textContent = `Signed in as ${me.userName}${me.employeeName ? " (" + me.employeeName + ")" : ""}` +
    (canWrite ? "" : ". This account can read but not record purchasing documents.");
  // Only the account that started an unconfirmed write gets it back; another account's stays kept for that account.
  if (!posting.busy && !posting.pending) {
    posting.pending = keptForAccount.get(me.userName) ?? restoredPending(me.userName);
    keptForAccount.delete(me.userName);
  }
  updateBar();
  await page.start();
  page.update(); updateBar();
  if (posting.pending && !posting.busy) {
    say($("notice"), `${posting.pending.what} is still unconfirmed. Retry sends the same request with the same key, so it's saved only once; Refresh only reads.`, true);
  }
}

/** Wires up sign-in, Retry, Refresh and Sign out, then starts the page if already signed in. */
function screen(definition) {
  page = definition;
  $("login").addEventListener("submit", async e => {
    e.preventDefault();
    $("sign-in").disabled = true;
    session++; // a new sign-in: answers still on their way for an earlier one are dropped
    clearAccount(); // and nothing a request ended by the last 401 wrote stays on the screen
    const credentials = JSON.stringify({userName: $("username").value, password: $("password").value});
    $("password").value = ""; // not kept in the form once it is sent, whatever the answer
    try {
      const result = await api("/api/auth/login", {method: "POST", body: credentials});
      token = result.accessToken; sessionStorage.setItem(TOKEN_KEY, token);
      await begin();
    } catch (err) { const p = $("login-note"); p.textContent = err.message; p.dataset.error = "true"; }
    finally { $("sign-in").disabled = false; }
  });
  $("sign-out").addEventListener("click", () => signOut());
  // Retry only ever sends the signed-in account's own write.
  $("retry").addEventListener("click", () => posting.pending && !posting.busy && posting.pending.userName === me?.userName ? send(posting.pending) : null);
  $("refresh").addEventListener("click", () => ready ? refreshAfter(() => page.refresh()) : begin());
  started = token ? begin() : Promise.resolve();
  return started;
}
let started = Promise.resolve(); // the page's start, for the tests

// Master data, read once per page.
const cache = {};
const lookup = {
  suppliers: () => cache.suppliers ??= api("/api/suppliers?pageSize=200").then(p => p.items),
  departments: () => cache.departments ??= api("/api/departments?pageSize=200").then(p => p.items),
  items: () => cache.items ??= api("/api/items?pageSize=200").then(p => p.items.filter(i => i.isPurchasable)),
  locations: () => cache.locations ??= api("/api/stock-locations?pageSize=200").then(p => p.items),
};
for (const [name, load] of Object.entries(lookup)) lookup[name] = () => load().catch(err => { delete cache[name]; throw err; });
const byId = (rows, key) => new Map(rows.map(r => [r[key], r]));

/** Every page of a list endpoint (pageSize 200), up to 2,000 rows. */
async function all(path) {
  const rows = [];
  for (let pageNo = 1; pageNo <= 10; pageNo++) {
    const result = await api(`${path}${path.includes("?") ? "&" : "?"}pageSize=200&page=${pageNo}`);
    rows.push(...result.items);
    if (rows.length >= result.total || result.items.length === 0) break;
  }
  return rows;
}
