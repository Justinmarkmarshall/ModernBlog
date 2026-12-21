import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { meHandler, post, problem, summary } from '../test/fixtures';
import { server } from '../test/server';
import { renderApp } from '../test/utils';

const previewHandler = (render: (markdown: string) => string = (m) => `<p data-testid="server-preview">${m.length} chars</p>`) =>
  http.post('/api/markdown/preview', async ({ request }) => {
    const { markdown } = (await request.json()) as { markdown: string };
    return HttpResponse.json({ html: render(markdown) });
  });

describe('new post', () => {
  it('validates before sending anything to the API', async () => {
    let created = false;
    server.use(
      meHandler(true),
      previewHandler(),
      http.post('/api/posts', () => {
        created = true;
        return HttpResponse.json(post());
      }),
    );
    renderApp('/posts/new');

    await userEvent.click(await screen.findByRole('button', { name: 'Save post' }));

    expect(await screen.findByText('Title is required.')).toBeInTheDocument();
    expect(screen.getByText('Slug is required.')).toBeInTheDocument();
    expect(screen.getByText('Content is required.')).toBeInTheDocument();
    expect(created).toBe(false);
  });

  it('rejects slugs the server would reject', async () => {
    server.use(meHandler(true), previewHandler());
    renderApp('/posts/new');
    await userEvent.type(await screen.findByLabelText('Title'), 'Hello');
    await userEvent.clear(screen.getByLabelText('Slug'));
    await userEvent.type(screen.getByLabelText('Slug'), 'not a slug');
    await userEvent.type(screen.getByLabelText('Content'), 'body');

    await userEvent.click(screen.getByRole('button', { name: 'Save post' }));

    expect(await screen.findByText('Use letters, digits and single hyphens only.')).toBeInTheDocument();
  });

  it('derives the slug from the title until it is edited by hand', async () => {
    server.use(meHandler(true), previewHandler());
    renderApp('/posts/new');

    await userEvent.type(await screen.findByLabelText('Title'), 'Hello, Wörld! 2026');

    expect(screen.getByLabelText('Slug')).toHaveValue('hello-world-2026');
    await userEvent.clear(screen.getByLabelText('Slug'));
    await userEvent.type(screen.getByLabelText('Slug'), 'custom');
    await userEvent.type(screen.getByLabelText('Title'), ' more');
    expect(screen.getByLabelText('Slug')).toHaveValue('custom');
  });

  it('sends exactly the post fields - never an author or user id - and opens the new post', async () => {
    let body: Record<string, unknown> | undefined;
    server.use(
      meHandler(true),
      previewHandler(),
      http.post('/api/posts', async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(post({ title: 'Hello', slug: 'hello', status: 'Draft', publishedAtUtc: null, canEdit: true }), { status: 201 });
      }),
      http.get('/api/posts/hello', () => HttpResponse.json(post({ title: 'Hello', slug: 'hello', status: 'Draft', publishedAtUtc: null, canEdit: true }))),
    );
    renderApp('/posts/new');

    await userEvent.type(await screen.findByLabelText('Title'), 'Hello');
    await userEvent.type(screen.getByLabelText('Content'), '# Hi');
    await userEvent.click(screen.getByLabelText('Publish immediately'));
    await userEvent.click(screen.getByRole('button', { name: 'Save post' }));

    expect(await screen.findByText('Draft preview')).toBeInTheDocument();
    expect(Object.keys(body!).sort()).toEqual(['excerpt', 'markdown', 'publish', 'seoDescription', 'seoTitle', 'slug', 'title']);
    expect(body).toMatchObject({ title: 'Hello', slug: 'hello', markdown: '# Hi', publish: true, excerpt: null });
  });

  it('shows server-side slug rejections (e.g. reserved slugs) beside the slug field', async () => {
    server.use(
      meHandler(true),
      previewHandler(),
      http.post('/api/posts', () =>
        problem(400, 'One or more validation errors occurred.', { errors: { Slug: ["The slug 'new' is reserved. Choose a different slug."] } }),
      ),
    );
    renderApp('/posts/new');
    await userEvent.type(await screen.findByLabelText('Title'), 'New');
    await userEvent.type(screen.getByLabelText('Content'), 'body');

    await userEvent.click(screen.getByRole('button', { name: 'Save post' }));

    const slug = screen.getByLabelText('Slug');
    expect(await screen.findByText(/is reserved/i)).toBeInTheDocument();
    expect(slug).toHaveAttribute('aria-invalid', 'true');
  });

  it('shows a slug conflict from the server as a form-level error', async () => {
    server.use(
      meHandler(true),
      previewHandler(),
      http.post('/api/posts', () => problem(409, 'Slug already in use', { detail: "A post with slug 'taken' already exists." })),
    );
    renderApp('/posts/new');
    await userEvent.type(await screen.findByLabelText('Title'), 'Taken');
    await userEvent.type(screen.getByLabelText('Content'), 'body');

    await userEvent.click(screen.getByRole('button', { name: 'Save post' }));

    expect(await screen.findByRole('alert')).toHaveTextContent("A post with slug 'taken' already exists.");
  });
});

describe('markdown preview', () => {
  it('renders only what the server returns, debounced, and never interprets the Markdown itself', async () => {
    const requests: string[] = [];
    server.use(
      meHandler(true),
      http.post('/api/markdown/preview', async ({ request }) => {
        const { markdown } = (await request.json()) as { markdown: string };
        requests.push(markdown);
        return HttpResponse.json({ html: '<p data-testid="from-server">server says hi</p>' });
      }),
    );
    renderApp('/posts/new');

    await userEvent.type(await screen.findByLabelText('Content'), '<img src=x onerror=alert(1)>');

    expect(await screen.findByTestId('from-server')).toHaveTextContent('server says hi');
    // The raw text is not echoed into the preview pane as HTML.
    expect(document.querySelector('.markdown-preview img')).toBeNull();
    // Typing many characters yields far fewer requests than keystrokes.
    expect(requests.length).toBeLessThan(5);
    expect(requests.at(-1)).toBe('<img src=x onerror=alert(1)>');
  });

  it('degrades gracefully when the preview endpoint fails', async () => {
    server.use(meHandler(true), http.post('/api/markdown/preview', () => problem(500, 'An unexpected error occurred')));
    renderApp('/posts/new');

    await userEvent.type(await screen.findByLabelText('Content'), 'hello');

    expect(await screen.findByText('Preview unavailable right now.')).toBeInTheDocument();
  });
});

describe('edit post', () => {
  const draft = post({
    title: 'Draft title',
    slug: 'draft-title',
    markdown: 'draft body',
    excerpt: 'Kept excerpt',
    seoTitle: 'Kept SEO title',
    seoDescription: 'Kept SEO description',
    status: 'Draft',
    publishedAtUtc: null,
    canEdit: true,
  });

  it('round-trips the excerpt and SEO fields so saving never wipes them', async () => {
    let body: Record<string, unknown> | undefined;
    server.use(
      meHandler(true),
      previewHandler(),
      http.get('/api/posts/draft-title', () => HttpResponse.json(draft)),
      http.put('/api/posts/draft-title', async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(draft);
      }),
    );
    renderApp('/posts/draft-title/edit');

    await userEvent.type(await screen.findByLabelText('Title'), ' (edited)');
    await userEvent.click(screen.getByRole('button', { name: 'Save changes' }));

    await waitFor(() => expect(body).toBeDefined());
    expect(body).toMatchObject({ title: 'Draft title (edited)', slug: 'draft-title', excerpt: 'Kept excerpt', seoTitle: 'Kept SEO title', seoDescription: 'Kept SEO description' });
    expect(Object.keys(body!).filter((key) => /author|user|owner/i.test(key))).toEqual([]);
  });

  it('publishes a draft', async () => {
    let published = false;
    server.use(
      meHandler(true),
      previewHandler(),
      http.get('/api/posts/draft-title', () => HttpResponse.json(draft)),
      http.post('/api/posts/draft-title/publish', () => {
        published = true;
        return HttpResponse.json({ ...draft, status: 'Published' });
      }),
    );
    renderApp('/posts/draft-title/edit');

    await userEvent.click(await screen.findByRole('button', { name: 'Publish' }));

    await waitFor(() => expect(published).toBe(true));
  });

  it('returns a published post to draft', async () => {
    let unpublished = false;
    const live = { ...draft, status: 'Published' as const, publishedAtUtc: '2026-03-02T10:00:00+00:00' };
    server.use(
      meHandler(true),
      previewHandler(),
      http.get('/api/posts/draft-title', () => HttpResponse.json(live)),
      http.post('/api/posts/draft-title/unpublish', () => {
        unpublished = true;
        return HttpResponse.json(draft);
      }),
      http.get('/api/drafts', () => HttpResponse.json([])),
    );
    renderApp('/posts/draft-title/edit');

    await userEvent.click(await screen.findByRole('button', { name: 'Return to draft' }));

    await waitFor(() => expect(unpublished).toBe(true));
  });

  it("explains when the post isn't the caller's (the server still enforces this)", async () => {
    server.use(meHandler(true), http.get('/api/posts/theirs', () => HttpResponse.json(post({ slug: 'theirs', canEdit: false }))));
    renderApp('/posts/theirs/edit');

    expect(await screen.findByRole('heading', { name: /can’t edit this post/i })).toBeInTheDocument();
  });

  it('shows not-found for a missing post', async () => {
    server.use(meHandler(true), http.get('/api/posts/gone', () => problem(404, 'Post not found')));
    renderApp('/posts/gone/edit');

    expect(await screen.findByRole('heading', { name: 'Not found' })).toBeInTheDocument();
  });
});

describe('drafts', () => {
  it('shows an empty state with a link to create a post', async () => {
    server.use(meHandler(true), http.get('/api/drafts', () => HttpResponse.json([])));
    renderApp('/posts/drafts');

    expect(await screen.findByRole('heading', { name: 'No drafts found' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Create a new post' })).toHaveAttribute('href', '/posts/new');
  });

  it('lists drafts and publishes one', async () => {
    let published: string | undefined;
    server.use(
      meHandler(true),
      http.get('/api/drafts', () => HttpResponse.json([summary({ title: 'WIP', slug: 'wip', status: 'Draft', publishedAtUtc: null, canEdit: true })])),
      http.post('/api/posts/wip/publish', () => {
        published = 'wip';
        return HttpResponse.json(post({ slug: 'wip' }));
      }),
    );
    renderApp('/posts/drafts');

    const list = await screen.findByRole('list', { name: 'Drafts' });
    expect(within(list).getByRole('link', { name: 'WIP' })).toBeInTheDocument();
    await userEvent.click(within(list).getByRole('button', { name: 'Publish' }));

    await waitFor(() => expect(published).toBe('wip'));
  });

  it('shows an error state when drafts cannot be loaded', async () => {
    server.use(meHandler(true), http.get('/api/drafts', () => problem(500, 'An unexpected error occurred')));
    renderApp('/posts/drafts');

    expect(await screen.findByRole('alert')).toHaveTextContent('Could not load drafts');
  });
});

describe('dashboard', () => {
  const handlers = () => [
    meHandler(true),
    http.get('/api/drafts', () => HttpResponse.json([summary({ title: 'Draft one', slug: 'draft-one', status: 'Draft', publishedAtUtc: null, canEdit: true })])),
    http.get('/api/posts', () =>
      HttpResponse.json([
        summary({ title: 'Mine', slug: 'mine', canEdit: true }),
        summary({ title: 'Theirs', slug: 'theirs', canEdit: false }),
      ]),
    ),
  ];

  it('summarises drafts and published posts', async () => {
    server.use(...handlers());
    renderApp('/admin');

    await waitFor(() => expect(screen.getByTestId('stat-drafts')).toHaveTextContent('1'));
    await waitFor(() => expect(screen.getByTestId('stat-published')).toHaveTextContent('2'));
  });

  it('offers management actions only on posts the server says the caller can edit', async () => {
    server.use(...handlers());
    renderApp('/admin');

    const published = await screen.findByRole('list', { name: 'Published posts' });
    const rows = within(published).getAllByRole('listitem');
    expect(within(rows[0]!).getByRole('button', { name: 'Unpublish' })).toBeInTheDocument();
    expect(within(rows[1]!).queryByRole('button', { name: 'Unpublish' })).not.toBeInTheDocument();
    expect(within(rows[1]!).getByRole('link', { name: 'View' })).toBeInTheDocument();
  });

  it('shows the API’s rejection when an action is refused', async () => {
    server.use(...handlers(), http.post('/api/posts/mine/unpublish', () => problem(403, 'Forbidden', { detail: 'You are not allowed to modify the post.' })));
    renderApp('/admin');

    await userEvent.click(await screen.findByRole('button', { name: 'Unpublish' }));

    expect(await screen.findByRole('alert')).toHaveTextContent('You are not allowed to modify the post.');
  });

  it('deletes after confirmation', async () => {
    let deleted: string | undefined;
    server.use(
      ...handlers(),
      http.delete('/api/posts/draft-one', () => {
        deleted = 'draft-one';
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderApp('/admin');

    const drafts = await screen.findByRole('list', { name: 'Drafts' });
    await userEvent.click(within(drafts).getByRole('button', { name: 'Delete' }));
    await userEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Delete post' }));

    await waitFor(() => expect(deleted).toBe('draft-one'));
  });
});
