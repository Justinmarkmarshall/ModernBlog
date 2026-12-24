export interface OidcConfig {
  authority: string;
  clientId: string;
  scope: string;
}

export function parseConfig(value: unknown, local = false): OidcConfig | null {
  const invalid = new Error('Invalid public OIDC configuration.');
  if (!value || typeof value !== 'object' || Array.isArray(value)) throw invalid;
  const keys = Object.keys(value);
  if (!keys.length) return null;
  if (keys.some(k => !['authority', 'clientId', 'scope'].includes(k))) throw invalid;
  const { authority, clientId, scope } = value as Record<string, unknown>;
  if (typeof authority !== 'string' || typeof clientId !== 'string' || !clientId ||
      /\s/.test(clientId) || typeof scope !== 'string' || /\s|[?#\\]/.test(authority) ||
      !URL.canParse(authority)) throw invalid;
  const url = new URL(authority);
  const loopback = local && url.protocol === 'http:' && ['localhost', '127.0.0.1', '[::1]'].includes(url.hostname);
  if ((!loopback && url.protocol !== 'https:') || url.username || url.password) throw invalid;
  const scopes = new Set(['openid', ...scope.trim().split(/\s+/)]);
  if (scopes.size < 2 || [...scopes].some(s => !/^[\x21\x23-\x5b\x5d-\x7e]+$/.test(s))) throw invalid;
  return { authority, clientId, scope: [...scopes].join(' ') };
}

export async function loadConfig(): Promise<OidcConfig | null> {
  if (import.meta.env.DEV) {
    const authority = import.meta.env.VITE_OIDC_AUTHORITY;
    const clientId = import.meta.env.VITE_OIDC_CLIENT_ID;
    const scope = import.meta.env.VITE_OIDC_SCOPE;
    if (!authority && !clientId && !scope) return null;
    return parseConfig({ authority, clientId, scope: scope || 'modernblog.api' }, true);
  }
  const response = await fetch('/runtime-config.json', {
    cache: 'no-store', redirect: 'error', credentials: 'omit', signal: AbortSignal.timeout(5000),
  });
  if (!response.ok) throw new Error('Public configuration unavailable.');
  return parseConfig(await response.json());
}
