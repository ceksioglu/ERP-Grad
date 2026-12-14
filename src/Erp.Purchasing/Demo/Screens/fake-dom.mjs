// A small fake DOM for the Purchasing screen tests: it runs purchasing.js and a page's own script in a vm context,
// with fetch answered by each test. Elements are found by id, by class (".name") or by tag.
import { readFileSync } from 'node:fs';
import { createContext, runInContext } from 'node:vm';

const shared = readFileSync(new URL('./purchasing.js', import.meta.url), 'utf8');

export class Element {
  constructor(tag = 'div') {
    Object.assign(this, {tag, value: '', checked: false, disabled: false, hidden: false, className: '', dataset: {}, children: [], listeners: {}, parent: null});
    this._text = '';
  }
  get textContent() { return this._text + this.children.map(c => c.textContent).join(''); }
  set textContent(text) { this._text = String(text ?? ''); this.children = []; }
  addEventListener(type, fn) { (this.listeners[type] ??= []).push(fn); }
  async fire(type, event = {}) { for (const fn of this.listeners[type] ?? []) await fn({preventDefault() {}, ...event}); }
  append(...children) { for (const c of children) { if (c instanceof Element) c.parent = this; this.children.push(c instanceof Element ? c : new Text(c)); } }
  add(option) { this.append(option); }
  replaceChildren(...children) { this.children = []; this._text = ''; this.append(...children); }
  replaceWith(other) { const list = this.parent.children; list[list.indexOf(this)] = other; other.parent = this.parent; }
  get options() { return this.children; }
  all() { return this.children.flatMap(c => c instanceof Element && !(c instanceof Text) ? [c, ...c.all()] : []); }
  querySelectorAll(selector) {
    return this.all().filter(e => selector.startsWith('.') ? e.className.split(' ').includes(selector.slice(1)) : e.tag === selector);
  }
  querySelector(selector) { return this.querySelectorAll(selector)[0] ?? null; }
}
class Text extends Element { constructor(text) { super('#text'); this._text = String(text ?? ''); } }

export const json = (data, status = 200) => ({ok: status < 400, status, json: async () => data});

/**
 * Loads a page. fetch(path, options) answers every request; the page starts signed in as purchasing. storage is its
 * sessionStorage: pass the same Map to a second load to act as a reload of the page. user.name is who /api/auth/me
 * says is signed in; change it to sign in as another account.
 * Returns {node(id), run(code), started}: started resolves once the page's start() has finished.
 */
export function load(file, fetch, search = '', storage = new Map([['erp.purchasing.token', 'token']]), user = {name: 'purchasing'}) {
  const html = readFileSync(new URL('./' + file, import.meta.url), 'utf8');
  const script = [...html.matchAll(/<script>([\s\S]*?)<\/script>/g)].map(m => m[1]).join('\n');
  const nodes = new Map();
  const node = id => { if (!nodes.has(id)) nodes.set(id, Object.assign(new Element(id), {id})); return nodes.get(id); };
  let keys = 0;
  const ctx = createContext({
    fetch: (path, options) => path === '/api/auth/me'
      ? Promise.resolve(json({userName: user.name, employeeName: 'Test', roles: ['Purchasing']}))
      : fetch(path, options),
    Headers, URLSearchParams, Date, Number, JSON, Promise, Math, Object, Map, Set, String, Error, TypeError,
    setTimeout, clearTimeout, AbortController,
    crypto: {randomUUID: () => `key-${++keys}`},
    location: {search, pathname: '/purchasing/' + file},
    sessionStorage: {getItem: k => storage.get(k) ?? null, setItem: (k, v) => storage.set(k, String(v)), removeItem: k => storage.delete(k)},
    Option: class extends Element { constructor(text, value) { super('option'); this._text = text; this.value = String(value); } },
    document: {getElementById: node, createElement: tag => new Element(tag), createTextNode: text => new Text(text)},
  });
  // Top-level let/const of two classic scripts share one scope, as in the browser; here they run as one.
  runInContext(shared + '\n' + script + '\n;globalThis.__started = started;', ctx);
  return {node, run: code => runInContext(code, ctx), started: ctx.__started};
}
