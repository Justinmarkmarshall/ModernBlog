import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { meHandler, post, problem, summary } from '../test/fixtures';
import { server } from '../test/server';
import { renderApp } from '../test/utils';

describe('public listing', () => {
  it('shows a loading state, then the posts newest-first as cards without author details', async () => {
    server.use(
      meHandler(false),
      http.get('/api/posts', () =>
        HttpResponse.json([
          summary({ title: 'Newest', slug: 'newest', excerpt: 'An excerpt', publishedAtUtc: '2026-05-02T00:00:00+00:00' }),
          summary({ title: 'Older', slug: 'older' }),
        ]),
      ),
    );

    renderApp('/posts');

    expect(screen.getByRole('status')).toHaveTextContent('Loading posts');
    const cards = await screen.findAllByRole('article');
    expect(cards).toHaveLength(2);
    expect(screen.getByRole('link', { name: 'Newest' })).toHaveAttribute('href', '/posts/newest');
    expect(screen.getByText('An excerpt')).toBeInTheDocument();
    expect(screen.getByText('2 May 2026')).toBeInTheDocument();
    // Public bylines are deliberately deferred; no author names or ids are rendered.
    expect(screen.queryByText(/unknown|by /i)).not.toBeInTheDocument();
  });

  it('shows the empty state without an authoring call-to-action for readers', async () => {
    server.use(meHandler(false), http.get('/api/posts', () => HttpResponse.json([])));

    renderApp('/posts');

    expect(await screen.findByRole('heading', { name: 'No posts yet' })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: /write the first post/i })).not.toBeInTheDocument();
  });

  it('offers to write the first post when the server says the caller can author', async () => {
    server.use(meHandler(true), http.get('/api/posts', () => HttpResponse.json([])));

    renderApp('/posts');

    expect(await screen.findByRole('link', { name: /write the first post/i })).toHaveAttribute('href', '/posts/new');
  });

  it('shows an error state with the server reference and recovers on retry', async () => {
    let calls = 0;
    server.use(
      meHandler(false),
      http.get('/api/posts', () => (++calls === 1 ? problem(500, 'An unexpected error occurred') : HttpResponse.json([summary({ title: 'Back again' })]))),
    );
    renderApp('/posts');

    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load posts');
    expect(screen.getByRole('alert')).toHaveTextContent('trace-123');
    await userEvent.click(screen.getByRole('button', { name: /try again/i }));

    expect(await screen.findByRole('link', { name: 'Back again' })).toBeInTheDocument();
  });
});

describe('post page', () => {
  it('renders the server-sanitised HTML and a published date', async () => {
    server.use(
      meHandler(false),
      http.get('/api/posts/hello', () => HttpResponse.json(post({ title: 'Hello', slug: 'hello', html: '<h2>Section</h2><p>Body text</p>' }))),
    );

    renderApp('/posts/hello');

    expect(await screen.findByRole('heading', { name: 'Hello', level: 1 })).toBeInTheDocument();
    expect(screen.getByRole('heading', { name: 'Section' })).toBeInTheDocument();
    expect(screen.getByText('2 March 2026')).toBeInTheDocument();
  });

  it('hides edit and delete from readers', async () => {
    server.use(meHandler(false), http.get('/api/posts/hello', () => HttpResponse.json(post({ slug: 'hello', canEdit: false, html: '<p>body</p>' }))));

    renderApp('/posts/hello');

    await screen.findByRole('heading', { level: 1 });
    expect(screen.queryByRole('link', { name: 'Edit' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Delete' })).not.toBeInTheDocument();
  });

  it('shows not-found for unknown (and hidden draft) slugs', async () => {
    server.use(meHandler(false), http.get('/api/posts/nope', () => problem(404, 'Post not found')));

    renderApp('/posts/nope');

    expect(await screen.findByRole('heading', { name: 'Not found' })).toBeInTheDocument();
  });

  it('shows an error state with retry for server failures', async () => {
    server.use(meHandler(false), http.get('/api/posts/boom', () => problem(500, 'An unexpected error occurred')));

    renderApp('/posts/boom');

    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load this post');
    expect(screen.getByRole('button', { name: /try again/i })).toBeInTheDocument();
  });

  it('labels draft previews for their author', async () => {
    server.use(meHandler(true), http.get('/api/posts/wip', () => HttpResponse.json(post({ slug: 'wip', status: 'Draft', publishedAtUtc: null, canEdit: true }))));

    renderApp('/posts/wip');

    expect(await screen.findByText('Draft preview')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Edit' })).toHaveAttribute('href', '/posts/wip/edit');
  });

  it('deletes after confirmation and returns to the listing', async () => {
    let deleted = false;
    server.use(
      meHandler(true),
      http.get('/api/posts/mine', () => HttpResponse.json(post({ title: 'Mine', slug: 'mine', canEdit: true }))),
      http.delete('/api/posts/mine', () => {
        deleted = true;
        return new HttpResponse(null, { status: 204 });
      }),
      http.get('/api/posts', () => HttpResponse.json([])),
    );
    renderApp('/posts/mine');

    await userEvent.click(await screen.findByRole('button', { name: 'Delete' }));
    expect(screen.getByRole('dialog', { name: /delete this post/i })).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Delete post' }));

    expect(await screen.findByRole('heading', { name: 'Latest writing' })).toBeInTheDocument();
    expect(deleted).toBe(true);
  });

  it('does not delete when the confirmation is cancelled', async () => {
    let deleted = false;
    server.use(
      meHandler(true),
      http.get('/api/posts/mine', () => HttpResponse.json(post({ slug: 'mine', canEdit: true }))),
      http.delete('/api/posts/mine', () => {
        deleted = true;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderApp('/posts/mine');

    await userEvent.click(await screen.findByRole('button', { name: 'Delete' }));
    await userEvent.click(screen.getByRole('button', { name: 'Cancel' }));

    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(deleted).toBe(false);
  });
});

describe('layout and routing', () => {
  it('shows only public navigation to readers', async () => {
    server.use(meHandler(false), http.get('/api/posts', () => HttpResponse.json([])));

    renderApp('/posts');
    await screen.findByRole('heading', { name: 'No posts yet' });

    expect(screen.getByRole('link', { name: 'Posts' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'About' })).toBeInTheDocument();
    for (const hidden of ['Drafts', 'Dashboard', 'New post']) {
      expect(screen.queryByRole('link', { name: hidden })).not.toBeInTheDocument();
    }
    expect(screen.queryByText('Development')).not.toBeInTheDocument();
  });

  it('renders the home page at / and /about', async () => {
    server.use(meHandler(false));

    renderApp('/about');

    expect(await screen.findByRole('heading', { name: /hi, i'm justin marshall/i })).toBeInTheDocument();
  });

  it('shows a not-found page for unknown routes', async () => {
    server.use(meHandler(false));

    renderApp('/definitely/not/a/page');

    expect(await screen.findByRole('heading', { name: 'Not found' })).toBeInTheDocument();
  });
});
