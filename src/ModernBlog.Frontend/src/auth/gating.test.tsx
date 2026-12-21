import { screen, waitFor } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { meHandler, post, problem, summary } from '../test/fixtures';
import { server } from '../test/server';
import { renderApp } from '../test/utils';

/**
 * The UI only decides what to *show*. These tests pin down that it fails closed when the server does not
 * grant authoring, and that it never treats cached capabilities or its own route guards as authorisation.
 */
describe('authoring gate: fail closed', () => {
  const routes = ['/admin', '/posts/new', '/posts/drafts', '/posts/some-post/edit'];

  it.each(routes)('shows "not available" at %s and makes no authoring calls when the server says canAuthor=false', async (route) => {
    const authoringCalls: string[] = [];
    server.use(
      meHandler(false),
      http.all('/api/drafts', () => {
        authoringCalls.push('drafts');
        return HttpResponse.json([]);
      }),
      http.all('/api/markdown/preview', () => {
        authoringCalls.push('preview');
        return HttpResponse.json({ html: '' });
      }),
      http.all('/api/posts/some-post', () => {
        authoringCalls.push('post');
        return HttpResponse.json(post());
      }),
      http.get('/api/posts', () => {
        authoringCalls.push('posts');
        return HttpResponse.json([]);
      }),
    );

    renderApp(route);

    expect(await screen.findByTestId('authoring-unavailable')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /save|publish|delete/i })).not.toBeInTheDocument();
    expect(authoringCalls).toEqual([]);
  });

  it('treats a failure to learn the capabilities as "cannot author"', async () => {
    server.use(http.get('/api/me', () => problem(500, 'An unexpected error occurred')));

    renderApp('/admin');

    expect(await screen.findByTestId('authoring-unavailable')).toBeInTheDocument();
  });

  it('treats an unreachable API as "cannot author"', async () => {
    server.use(http.get('/api/me', () => HttpResponse.error()));

    renderApp('/posts/new');

    expect(await screen.findByTestId('authoring-unavailable')).toBeInTheDocument();
  });

  it('says it is checking access while the capability request is in flight', async () => {
    server.use(http.get('/api/me', () => new Promise<Response>(() => undefined)));

    renderApp('/admin');

    expect(await screen.findByText('Checking access…')).toBeInTheDocument();
    expect(screen.queryByTestId('authoring-unavailable')).not.toBeInTheDocument();
  });
});

describe('the API, not the UI, is the authority', () => {
  it('re-checks capabilities and withdraws the UI when an authoring read is rejected with 401', async () => {
    let meCalls = 0;
    server.use(
      http.get('/api/me', () => {
        meCalls += 1;
        // The first answer is what a stale cache would hold; the server has since stopped allowing authoring.
        return HttpResponse.json({ isAuthenticated: meCalls === 1, canAuthor: meCalls === 1 });
      }),
      http.get('/api/drafts', () => problem(401, 'Authentication required')),
      http.get('/api/posts', () => HttpResponse.json([summary()])),
    );

    renderApp('/admin');

    // Whatever the UI believed, it ends up following the server.
    expect(await screen.findByTestId('authoring-unavailable')).toBeInTheDocument();
    expect(meCalls).toBeGreaterThanOrEqual(2);
  });

  it('still lets the server reject a write even though the UI offered the form', async () => {
    let meCalls = 0;
    let createCalls = 0;
    server.use(
      http.get('/api/me', () => {
        meCalls += 1;
        const allowed = meCalls === 1;
        return HttpResponse.json({ isAuthenticated: allowed, canAuthor: allowed });
      }),
      http.post('/api/markdown/preview', () => HttpResponse.json({ html: '<p>x</p>' })),
      http.post('/api/posts', () => {
        createCalls += 1;
        return problem(401, 'Authentication required', { detail: 'This operation requires an authenticated user.' });
      }),
    );
    renderApp('/posts/new');
    const { default: userEvent } = await import('@testing-library/user-event');

    await userEvent.type(await screen.findByLabelText('Title'), 'Sneaky');
    await userEvent.type(screen.getByLabelText('Content'), 'body');
    await userEvent.click(screen.getByRole('button', { name: 'Save post' }));

    // The request was made (the client does not pre-empt the server), the server said no, and the UI follows.
    await waitFor(() => expect(createCalls).toBe(1));
    expect(await screen.findByTestId('authoring-unavailable')).toBeInTheDocument();
    expect(meCalls).toBeGreaterThanOrEqual(2);
  });

  it('does not assume authoring after navigation: every mount asks the server again', async () => {
    let meCalls = 0;
    server.use(
      http.get('/api/me', () => {
        meCalls += 1;
        return HttpResponse.json({ isAuthenticated: false, canAuthor: false });
      }),
      http.get('/api/posts', () => HttpResponse.json([])),
    );

    const first = renderApp('/posts');
    await screen.findByRole('heading', { name: 'No posts yet' });
    first.unmount();
    renderApp('/posts');
    await screen.findByRole('heading', { name: 'No posts yet' });

    expect(meCalls).toBeGreaterThanOrEqual(2);
  });
});
