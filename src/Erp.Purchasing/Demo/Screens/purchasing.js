"use strict";
// Shared by the Purchasing screens (served in Development under /purchasing). Each page has its own script that
// calls screen({start, refresh, update}). The rules here are the ones the goods receipt screen follows:
//  - every write sends an Idempotency-Key; when its answer is lost or unclear (no answer, 408 or 5xx such as 503),
//    the screen keeps the values that were sent, locks the form and offers Retry, which sends the same request with
//    the same key, so it is saved once;
//  - once a write is saved, its confirmation stays on the screen even if the lists fail to refresh, and Refresh only
//    reads again, it never saves again;
//  - an answer for an earlier choice (a slow load or a late error) is ignored once the user has chosen something else.

const $ = id => document.getElementById(id);
const TOKEN_KEY = "erp.purchasing.token"; // the same key as the goods receipt screen: one sign-in for all screens
let token = sessionStorage.getItem(TOKEN_KEY);
let me = null;        // GET /api/auth/me
let canWrite = false; // Purchasing and Admin record; anyone signed in reads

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
  select.replaceChildren(new Option(placeholder, ""));
  for (const row of rows) select.add(new Option(text(row), value(row)));
}
const param = name => new URLSearchParams(globalThis.location?.search ?? "").get(name);

async function api(path, options = {}) {
  const headers = new Headers(options.headers || {});
  headers.set("Accept", "application/json");
  if (options.body) headers.set("Content-Type", "application/json");
  if (token) headers.set("Authorization", "Bearer " + token);
  const res = await fetch(path, {...options, headers, cache: "no-store"});
  if (res.status === 401 && token) {
    signOut("Your session ended. Sign in again.");
    throw Object.assign(new Error("Signed out"), {status: 401});
  }
  const data = res.status === 204 ? null : await res.json().catch(() => null);
  if (!res.ok) {
    const error = new Error(data?.detail || data?.title || `Request failed (${res.status})`);
    error.status = res.status; error.code = data?.code; throw error;
  }
  return data;
}

/** True when a write may or may not have been saved: no answer, a timeout, or a server error such as 503. */
const unclear = err => !err.status || err.status === 408 || err.status >= 500;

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
  posting.busy = true; page.update(); updateBar();
  say($("notice"), `${attempt.what}…`); say($("refresh-notice"), "");
  let result;
  try {
    result = await api(attempt.path, {
      method: attempt.method || "POST", headers: {"Idempotency-Key": attempt.key},
      body: attempt.body === undefined ? undefined : JSON.stringify(attempt.body),
    });
  } catch (err) {
    posting.busy = false;
    if (err.message === "Signed out") { posting.pending = null; }
    else if (unclear(err)) {
      posting.pending = attempt;
      say($("notice"), `No clear answer from the server (${err.status ? "HTTP " + err.status : "no response"}), so it may or may not be saved. ` +
        "Retry sends the same values with the same key, so it's saved only once.", true);
    } else { posting.pending = null; say($("notice"), err.message, true); }
    page.update(); updateBar();
    return null;
  }
  posting.busy = false; posting.pending = null;
  attempt.saved(result);
  page.update(); updateBar();
  await refreshAfter(() => attempt.refresh ? attempt.refresh(result) : page.refresh());
  return result;
}

/** Reloads after a save. If that fails, the confirmation stays and Refresh reads again without saving. */
async function refreshAfter(load) {
  try { await load(); $("refresh").dataset.failed = "false"; }
  catch (err) {
    if (err.message === "Signed out") return;
    $("refresh").dataset.failed = "true";
    say($("refresh-notice"), `Saved, but the screen didn't refresh: ${err.message}. Press Refresh; it only reads, it doesn't save again.`, true);
    return;
  }
  say($("refresh-notice"), "");
}

/** Starts a write with a new key. */
function write(attempt) {
  if (locked() || !canWrite) return Promise.resolve(null);
  return send({...attempt, key: crypto.randomUUID()});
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

function signOut(message) {
  token = null; me = null; canWrite = false; sessionStorage.removeItem(TOKEN_KEY);
  posting.pending = null; posting.busy = false;
  show(false); say($("notice"), ""); $("saved").hidden = true;
  if (message) { const p = $("login-note"); p.textContent = message; p.dataset.error = "true"; }
}

async function begin() {
  show(true);
  me = await api("/api/auth/me");
  canWrite = me.roles.includes("Purchasing") || me.roles.includes("Admin");
  $("who").textContent = `Signed in as ${me.userName}${me.employeeName ? " (" + me.employeeName + ")" : ""}` +
    (canWrite ? "" : ". This account can read but not record purchasing documents.");
  await page.start();
  page.update(); updateBar();
}

/** Wires up sign-in, Retry, Refresh and Sign out, then starts the page if already signed in. */
function screen(definition) {
  page = definition;
  $("login").addEventListener("submit", async e => {
    e.preventDefault();
    $("sign-in").disabled = true;
    try {
      const result = await api("/api/auth/login", {method: "POST", body: JSON.stringify({userName: $("username").value, password: $("password").value})});
      token = result.accessToken; sessionStorage.setItem(TOKEN_KEY, token);
      await begin();
    } catch (err) { const p = $("login-note"); p.textContent = err.message; p.dataset.error = "true"; }
    finally { $("sign-in").disabled = false; }
  });
  $("sign-out").addEventListener("click", () => signOut());
  $("retry").addEventListener("click", () => posting.pending && !posting.busy ? send(posting.pending) : null);
  $("refresh").addEventListener("click", () => refreshAfter(() => page.refresh()));
  started = token ? begin().catch(() => signOut()) : Promise.resolve();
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
