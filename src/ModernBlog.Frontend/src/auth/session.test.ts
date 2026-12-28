import { User, UserManager } from 'oidc-client-ts';
import { afterEach, expect, it, vi } from 'vitest';
import { initializeSession, session } from './session';

afterEach(async () => {
  session?.stopSilentRenew();
  await session?.removeUser();
  vi.restoreAllMocks();
  history.replaceState(null, '', '/');
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.unstubAllEnvs();
});

it('renews a five-minute access token before it expires', async () => {
  vi.useFakeTimers();
  vi.stubEnv('DEV', false);
  const authority = 'https://issuer.example';
  const fetcher = vi.fn()
    .mockResolvedValueOnce(Response.json({ authority, clientId: 'app', scope: 'openid blog' }))
    .mockResolvedValueOnce(Response.json({ issuer: authority, token_endpoint: authority + '/token' }))
    .mockResolvedValueOnce(Response.json({
      access_token: 'renewed', refresh_token: 'rotated', token_type: 'Bearer', expires_in: 300,
    }));
  vi.stubGlobal('fetch', fetcher);
  await initializeSession();
  const user = new User({
    access_token: 'initial', refresh_token: 'refresh', token_type: 'Bearer',
    expires_at: Math.floor(Date.now() / 1000) + 300,
    profile: { sub: 'user', iss: authority, aud: 'app', exp: 300, iat: 0 },
  });
  await session!.storeUser(user);
  await session!.events.load(user);
  await vi.advanceTimersByTimeAsync(301_000);
  expect(await session!.getUser()).toMatchObject({
    access_token: 'renewed', refresh_token: 'rotated', expired: false,
  });
});

it('forwards a framed callback to the parent session', async () => {
  vi.stubEnv('DEV', false);
  vi.stubGlobal('fetch', vi.fn().mockResolvedValue(Response.json({
    authority: 'https://issuer.example', clientId: 'app', scope: 'openid blog',
  })));
  vi.stubGlobal('self', {});
  history.replaceState(null, '', '/auth/callback?code=example');
  const url = location.href;
  const callback = vi.spyOn(UserManager.prototype, 'signinSilentCallback').mockResolvedValue();
  await initializeSession();
  expect(callback).toHaveBeenCalledWith(url);
  expect(session).toBeNull();
});
