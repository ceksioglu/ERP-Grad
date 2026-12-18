import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

test('login never uses a URL query on native form fallback', async () => {
  const html = await readFile(new URL('./index.html', import.meta.url), 'utf8');
  const declaration = html.match(/<form\b[^>]*\bid="login-form"[^>]*>/i)?.[0];
  assert.ok(declaration);
  assert.match(declaration, /\bmethod="post"/i);
});
