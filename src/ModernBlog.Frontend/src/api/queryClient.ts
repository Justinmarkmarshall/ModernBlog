import { MutationCache, QueryCache, QueryClient } from '@tanstack/react-query';
import { ApiError } from './client';
import { queryKeys } from './queryKeys';

/**
 * Capabilities are advisory UI state. Whenever the server rejects a request as unauthenticated we drop
 * the cached answer and re-ask, so the UI converges on what the server actually allows. The API is the
 * only authority; nothing on the client grants access.
 */
function revalidateCapabilitiesOnUnauthorized(client: QueryClient) {
  return (error: unknown) => {
    if (error instanceof ApiError && error.isUnauthorized) {
      void client.invalidateQueries({ queryKey: queryKeys.me });
    }
  };
}

export function createQueryClient(): QueryClient {
  const client: QueryClient = new QueryClient({
    queryCache: new QueryCache({ onError: (error) => revalidateCapabilitiesOnUnauthorized(client)(error) }),
    mutationCache: new MutationCache({ onError: (error) => revalidateCapabilitiesOnUnauthorized(client)(error) }),
    defaultOptions: {
      queries: {
        staleTime: 15_000,
        // Client errors (404, 401, 400...) will not get better by retrying.
        retry: (failureCount, error) => !(error instanceof ApiError && error.status >= 400 && error.status < 500) && failureCount < 2,
      },
    },
  });
  return client;
}
