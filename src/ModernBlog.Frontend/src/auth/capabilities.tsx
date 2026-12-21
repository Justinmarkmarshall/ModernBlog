import type { ReactNode } from 'react';
import { useMe } from '../api/hooks';
import { LoadingState } from '../components/StateViews';
import { AuthoringUnavailable } from '../pages/AuthoringUnavailable';

/**
 * What the UI should *offer* the user. This is a convenience, not security:
 *  - the answer comes from `GET /api/me`, is re-checked on every mount/focus and is never persisted;
 *  - every authoring request is still authenticated and authorised by the API, which is the only authority;
 *  - a 401 from any request invalidates this query (see queryClient.ts), so the UI re-converges on the server.
 * Failing to learn the capabilities is treated as "cannot author".
 */
export function useCapabilities() {
  const me = useMe();
  return {
    isLoading: me.isPending,
    isError: me.isError,
    canAuthor: me.data?.canAuthor === true,
  };
}

/** Renders authoring screens only while the server reports they are usable; never a security boundary. */
export function AuthoringGate({ children }: { children: ReactNode }) {
  const { isLoading, canAuthor } = useCapabilities();

  if (isLoading) return <LoadingState label="Checking access…" />;
  if (!canAuthor) return <AuthoringUnavailable />;
  return <>{children}</>;
}
