import { afterEach, expect, it, vi } from 'vitest';
import { loadConfig, parseConfig } from './config';
import * as auth from './session';

const config = { authority: 'https://issuer.example/realm', clientId: 'app', scope: 'openid blog blog openid' };
afterEach(() => { vi.unstubAllEnvs(); vi.unstubAllGlobals(); });

it('accepts explicit anonymous mode and deduplicates scopes', () => {
  expect(parseConfig({})).toBeNull();
  expect(parseConfig(config)?.scope).toBe('openid blog');
  expect(parseConfig({ ...config, authority: 'http://localhost:8080' }, true)).toBeTruthy();
});

it.each([null, [], { clientId: 'app' }, { ...config, clientSecret: 'unexpected' },
  { ...config, scope: 'openid' }, { ...config, authority: 'http://localhost' },
  { ...config, authority: 'https://user@issuer.example' }, { ...config, clientId: 1 }])(
  'rejects invalid public settings %#', value => expect(() => parseConfig(value)).toThrow());

it('loads deployment configuration before creating a session and fails closed on errors', async () => {
  vi.stubEnv('DEV', false);
  vi.stubEnv('VITE_OIDC_CLIENT_ID', 'ignored');
  const scope = 'openid modernblog-api';
  const fetcher = vi.fn().mockResolvedValueOnce(Response.json({ ...config, scope }))
    .mockResolvedValueOnce(Response.json({})).mockResolvedValueOnce(new Response('', { status: 404 }))
    .mockResolvedValueOnce(new Response('malformed'));
  vi.stubGlobal('fetch', fetcher);
  await auth.initializeSession();
  expect(fetcher).toHaveBeenCalledWith('/runtime-config.json', expect.objectContaining({ cache: 'no-store' }));
  expect(auth.session?.settings.client_id).toBe('app');
  expect(auth.session?.settings.scope).toBe(scope);
  await auth.initializeSession();
  expect(auth.session).toBeNull();
  await expect(auth.initializeSession()).rejects.toThrow();
  expect(auth.session).toBeNull();
  await expect(loadConfig()).rejects.toThrow();
});
