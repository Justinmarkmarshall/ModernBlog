import { InMemoryWebStorage, UserManager, WebStorageStateStore } from 'oidc-client-ts';
import { setAccessTokenProvider } from '../api/client';
import { loadConfig } from './config';

export let session: UserManager | null = null;

export async function initializeSession() {
  const callback = '/auth/callback';
  const url = location.pathname === callback ? location.href : null;
  if (url) history.replaceState(null, '', '/');
  session?.stopSilentRenew();
  session = null;
  setAccessTokenProvider(() => null);
  const config = await loadConfig();
  if (!config) return;
  const manager = new UserManager({
    authority: config.authority,
    client_id: config.clientId,
    redirect_uri: location.origin + callback,
    post_logout_redirect_uri: location.origin + '/',
    response_type: 'code',
    disablePKCE: false,
    scope: config.scope,
    loadUserInfo: false,
    automaticSilentRenew: true,
    monitorSession: false,
    userStore: new WebStorageStateStore({ store: new InMemoryWebStorage() }),
    stateStore: new WebStorageStateStore({ store: window.sessionStorage }),
  });
  // Without a refresh token, oidc-client-ts uses the callback in a hidden frame.
  if (url && window.self !== window.top) {
    await manager.signinSilentCallback(url);
    return;
  }
  session = manager;
  if (url) await manager.signinRedirectCallback(url);
  setAccessTokenProvider(async () => {
    const user = await manager.getUser();
    return user && !user.expired ? user.access_token : null;
  });
  manager.events.addAccessTokenExpired(() => location.replace('/'));
}
