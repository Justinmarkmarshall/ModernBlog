import { User } from 'oidc-client-ts';
import { expect, it, vi } from 'vitest';
import { request } from '../api/client';

it('sends only the in-memory access token and drops it on logout', async () => {
  vi.stubEnv('VITE_OIDC_AUTHORITY', 'https://issuer.example');
  vi.stubEnv('VITE_OIDC_CLIENT_ID', 'spa');
  try {
    const auth = await import('./session');
    await auth.initializeSession();
    const { session } = auth;
    expect(session!.settings.disablePKCE).toBe(false);
    expect(session!.settings.response_type).toBe('code');
    await session!.storeUser(User.fromStorageString(JSON.stringify({
      id_token: 'private-id', access_token: 'private-access', token_type: 'Bearer',
      expires_at: Math.floor(Date.now() / 1000) + 600,
    })));
    for (const storage of [window.sessionStorage, window.localStorage]) {
      expect(JSON.stringify(storage)).not.toContain('private-');
    }
    const fetchMock = vi.fn<typeof fetch>().mockImplementation(async () => Response.json({}));
    vi.stubGlobal('fetch', fetchMock);
    await request('GET', '/me');
    expect(new Headers(fetchMock.mock.calls[0]![1]?.headers).get('Authorization')).toBe('Bearer private-access');
    await session!.removeUser();
    await request('GET', '/me');
    expect(new Headers(fetchMock.mock.calls[1]![1]?.headers).has('Authorization')).toBe(false);
  } finally {
    vi.unstubAllEnvs();
    vi.unstubAllGlobals();
  }
});
