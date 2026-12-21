import { lazy, Suspense } from 'react';
import { Route, Routes } from 'react-router';
import { AuthoringGate } from './auth/capabilities';
import { Layout } from './components/Layout';
import { LoadingState } from './components/StateViews';
import { Home } from './pages/Home';
import { NotFound } from './pages/NotFound';
import { PostsList } from './pages/PostsList';
import { PostView } from './pages/PostView';

// Authoring screens are split into their own chunk so public readers never download them.
const NewPost = lazy(() => import('./pages/NewPost').then((m) => ({ default: m.NewPost })));
const EditPost = lazy(() => import('./pages/EditPost').then((m) => ({ default: m.EditPost })));
const Drafts = lazy(() => import('./pages/Drafts').then((m) => ({ default: m.Drafts })));
const Dashboard = lazy(() => import('./pages/Dashboard').then((m) => ({ default: m.Dashboard })));

const authoring = (element: React.ReactNode) => (
  <AuthoringGate>
    <Suspense fallback={<LoadingState />}>{element}</Suspense>
  </AuthoringGate>
);

/**
 * Same URLs as the Blazor app. Static segments (`new`, `drafts`) outrank `:slug`, which is why the API
 * reserves those two slugs. The gates below only decide what to *show*; the API enforces access.
 */
export function App() {
  return (
    <Routes>
      <Route element={<Layout />}>
        <Route index element={<Home />} />
        <Route path="about" element={<Home />} />
        <Route path="posts" element={<PostsList />} />
        <Route path="posts/new" element={authoring(<NewPost />)} />
        <Route path="posts/drafts" element={authoring(<Drafts />)} />
        <Route path="posts/:slug" element={<PostView />} />
        <Route path="posts/:slug/edit" element={authoring(<EditPost />)} />
        <Route path="admin" element={authoring(<Dashboard />)} />
        <Route path="not-found" element={<NotFound />} />
        <Route path="*" element={<NotFound />} />
      </Route>
    </Routes>
  );
}
