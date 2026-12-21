import react from '@vitejs/plugin-react';
import { defineConfig } from 'vitest/config';

// Where the ModernBlog.Api is listening. The browser only ever talks to the Vite origin; Vite forwards /api,
// so no CORS is needed in development. Playwright overrides this to point at its own isolated API instance.
const apiTarget = process.env.API_PROXY_TARGET ?? 'http://localhost:5280';
const port = Number(process.env.VITE_PORT ?? 5173);

const proxy = { '/api': { target: apiTarget, changeOrigin: false } };

export default defineConfig({
  plugins: [react()],
  server: { port, strictPort: true, proxy },
  preview: { port, strictPort: true, proxy },
  test: {
    environment: 'jsdom',
    setupFiles: ['./src/test/setup.ts'],
    include: ['src/**/*.test.{ts,tsx}'],
    css: false,
    restoreMocks: true,
  },
});
