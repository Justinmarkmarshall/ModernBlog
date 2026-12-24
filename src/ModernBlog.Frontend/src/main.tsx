import 'bootstrap/dist/css/bootstrap-reboot.min.css';
import './styles/app.css';
import './styles/extra.css';

import { QueryClientProvider } from '@tanstack/react-query';
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { BrowserRouter } from 'react-router';
import { createQueryClient } from './api/queryClient';
import { App } from './App';
import { initializeSession } from './auth/session';

await initializeSession().catch(() => {
  window.alert('Sign-in failed. Please try again.');
});
const queryClient = createQueryClient();

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queryClient}>
      <BrowserRouter>
        <App />
      </BrowserRouter>
    </QueryClientProvider>
  </StrictMode>,
);
