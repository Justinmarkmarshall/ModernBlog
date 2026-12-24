// Disposable Rancher Desktop fixture only. Never log tokens, requests or Keycloak credentials.
import { execFileSync } from 'node:child_process';
import { createHash, X509Certificate } from 'node:crypto';
import { createRequire } from 'node:module';
import assert from 'node:assert/strict';
import { setTimeout as wait } from 'node:timers/promises';

const { chromium } = createRequire(new URL('../../src/ModernBlog.Frontend/package.json', import.meta.url))('@playwright/test');
const mode = process.argv[2];
assert(['report', 'enforced', 'persisted', 'outage'].includes(mode));
const root = 'http://modernblog.localhost';
const issuer = 'https://id.localhost:18443/realms/modernblog';
const read = (...args) => execFileSync('kubectl', ['--context', 'rancher-desktop', '-n', 'modernblog-3d', ...args], { encoding: 'utf8' });
const cert = new X509Certificate(read('get', 'configmap', 'modernblog-ca', '-o', 'go-template={{index .data "ca.crt"}}'));
const pin = createHash('sha256').update(cert.publicKey.export({ type: 'spki', format: 'der' })).digest('base64');
const browser = await chromium.launch({
  channel: 'chrome',
  args: ['--ignore-certificate-errors-spki-list=' + pin, '--host-resolver-rules=MAP *.localhost 127.0.0.1'],
});
async function signIn(user) {
  const page = await browser.newPage();
  page.setDefaultTimeout(20000);
  page.on('dialog', async dialog => { console.log('Unexpected dialog during login'); await dialog.dismiss(); });
  const response = await page.goto(root + '/posts');
  assert.equal(response.status(), 200);
  const settings = await page.evaluate(async () => (await fetch('/runtime-config.json')).json());
  assert.equal(settings.authority, issuer);
  await page.getByRole('button', { name: 'Sign in' }).click();
  await page.locator('#username').waitFor();
  assert.equal(new URL(page.url()).origin, new URL(issuer).origin);
  const password = Buffer.from(read('get', 'secret', 'test-login', '-o', 'jsonpath={.data.password}'), 'base64').toString();
  await page.locator('#username').fill(user);
  await page.locator('#password').fill(password);
  const tokenResponse = page.waitForResponse(r => r.url() === issuer + '/protocol/openid-connect/token' && r.request().method() === 'POST');
  await page.locator('#kc-login').click();
  const token = (await (await tokenResponse).json()).access_token;
  const claims = JSON.parse(Buffer.from(token.split('.')[1], 'base64url'));
  assert.equal(claims.iss, issuer);
  assert.ok(claims.sub && !claims.email);
  await page.getByRole('button', { name: 'Sign out' }).waitFor();
  assert.equal(page.url(), root + '/');
  console.log('PKCE and React callback passed');
  return { page, token, exp: claims.exp };
}

async function check(actor, path, expected, body, token = actor.token) {
  const result = await actor.page.evaluate(async ({ path, body, token }) => {
    const headers = token ? { Authorization: 'Bearer ' + token } : {};
    if (body) headers['Content-Type'] = 'application/json';
    const response = await fetch('/api/' + path, { method: body ? 'POST' : 'GET', headers, body: JSON.stringify(body) });
    return { status: response.status, data: await response.json().catch(() => null) };
  }, { path, body, token });
  console.log(path, result.status);
  assert.equal(result.status, expected);
  return result.data;
}

try {
  const author = await signIn('writer');
  await check(author, 'posts', 200, undefined, null);
  await check(author, 'drafts', 401, undefined, null);
  await check(author, 'drafts', 401, undefined, 'invalid');
  const me = await check(author, 'me', 200);
  assert.equal(me.canAuthor, mode !== 'report');
  await check(author, 'drafts', mode === 'report' ? 401 : 200);
  if (mode === 'enforced' || mode === 'outage') {
    const slug = 'fixture-' + Date.now();
    await check(author, 'posts', 201, { slug, title: 'Fixture', markdown: 'Local validation' });
    const other = await signIn('reader');
    await check(other, 'posts/' + slug, 404);
    await check(other, 'posts/' + slug + '/publish', 404, {});
    const again = await signIn('writer');
    await check(again, 'posts/' + slug, 200);
    await check(again, 'posts/' + slug + '/publish', 200, {});
    await check(again, 'posts/' + slug, 200, undefined, null);
    console.log('Published', slug);
    if (mode === 'enforced') {
      await wait(Math.max(0, (author.exp + 32) * 1000 - Date.now()));
      await check(author, 'drafts', 401);
    }
  }
  if (mode === 'persisted') {
    const slug = process.argv[3];
    assert.match(slug, /^fixture-\d+$/);
    await check(author, 'posts/' + slug, 200, undefined, null);
    await check(author, 'posts/' + slug + '/unpublish', 200, {});
    await check(author, 'posts/' + slug + '/publish', 200, {});
  }
  console.log(mode, 'passed');
} finally {
  await browser.close();
}
