import { cleanup } from '@testing-library/react';
import '@testing-library/jest-dom/vitest';
import { afterAll, afterEach, beforeAll } from 'vitest';
import { setAccessTokenProvider } from '../api/client';
import { server } from './server';

// Any request without an explicit handler fails the test: unit tests can never reach a real API or database.
beforeAll(() => server.listen({ onUnhandledFrame: 'error' }));

afterEach(() => {
  cleanup();
  server.resetHandlers();
  setAccessTokenProvider(() => null);
});

afterAll(() => server.close());
