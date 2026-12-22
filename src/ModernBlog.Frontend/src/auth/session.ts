import { InMemoryWebStorage, UserManager, WebStorageStateStore } from 'oidc-client-ts';
import { setAccessTokenProvider } from '../api/client';

const authority = import.meta.env.VITE_OIDC_AUTHORITY;
const clientId = import.meta.env.VITE_OIDC_CLIENT_ID;
const callback = '/auth/callback';

export const session = authority && clientId ? new UserManager({
  authority,
  client_id: clientId,
  redirect_uri: location.origin + callback,
  post_logout_redirect_uri: location.origin + '/',
  response_type: 'code',
  disablePKCE: false,
  scope: 'openid ' + (import.meta.env.VITE_OIDC_SCOPE || 'modernblog.api'),
  loadUserInfo: false,
  automaticSilentRenew: false,
  monitorSession: false,
  userStore: new WebStorageStateStore({ store: new InMemoryWebStorage() }),
  stateStore: new WebStorageStateStore({ store: window.sessionStorage }),
}) : null;

export async function initializeSession() {
  if (!session) return;
  const manager = session;
  if (location.pathname === callback) {
    const url = location.href;
    history.replaceState(null, '', '/');
    await manager.signinRedirectCallback(url);
  }
  setAccessTokenProvider(async () => {
    const user = await manager.getUser();
    return user && !user.expired ? user.access_token : null;
  });
  manager.events.addAccessTokenExpired(() => location.replace('/'));
}
