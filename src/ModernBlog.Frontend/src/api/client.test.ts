import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { server } from '../test/server';
import { ApiError, request, setAccessTokenProvider } from './client';
import { api } from './endpoints';

/** Captures what the browser actually put on the wire. */
function captureRequests() {
  const seen: { method: string; url: URL; headers: Record<string, string>; body: unknown }[] = [];
  server.use(
    http.all('/api/*', async ({ request: req }) => {
      const text = await req.clone().text();
      seen.push({
        method: req.method,
        url: new URL(req.url),
        headers: Object.fromEntries(req.headers.entries()),
        body: text ? JSON.parse(text) : undefined,
      });
      return HttpResponse.json({ ok: true });
    }),
  );
  return seen;
}

describe('api client: identity', () => {
  it('sends no identity or authorization headers by default', async () => {
    const seen = captureRequests();

    await request('GET', '/posts');

    const names = Object.keys(seen[0]!.headers);
    expect(names).not.toContain('authorization');
    expect(names.filter((name) => /^x-|^user(?!-agent)|author|identity|principal/i.test(name))).toEqual([]);
  });

  it('never adds an author or user id to request bodies', async () => {
    const seen = captureRequests();

    await api.createPost({ title: 't', slug: 's', markdown: 'm', publish: true });
    await api.updatePost('s', { title: 't', slug: 's', markdown: 'm' });

    for (const call of seen) {
      expect(Object.keys(call.body as object).filter((key) => /author|user|owner|identity/i.test(key))).toEqual([]);
    }
  });

  it('is prepared for bearer tokens: sends Authorization only when a provider supplies one', async () => {
    const seen = captureRequests();

    await request('GET', '/posts');
    setAccessTokenProvider(async () => 'abc.def.ghi');
    await request('GET', '/posts');
    setAccessTokenProvider(() => null);
    await request('GET', '/posts');

    expect(seen.map((call) => call.headers.authorization)).toEqual([undefined, 'Bearer abc.def.ghi', undefined]);
  });
});

describe('api client: requests', () => {
  it('uses /api paths and encodes slugs', async () => {
    const seen = captureRequests();

    await request('GET', '/posts/a%2Fb c');
    await api.getPost('weird slug/?#');

    expect(seen[0]!.url.pathname).toBe('/api/posts/a%2Fb%20c');
    expect(seen[1]!.url.pathname).toBe('/api/posts/weird%20slug%2F%3F%23');
  });

  it('sends JSON bodies with a content type, and none for GET', async () => {
    const seen = captureRequests();

    await request('POST', '/markdown/preview', { body: { markdown: '# hi' } });
    await request('GET', '/posts');

    expect(seen[0]!.headers['content-type']).toContain('application/json');
    expect(seen[0]!.body).toEqual({ markdown: '# hi' });
    expect(seen[1]!.headers['content-type']).toBeUndefined();
  });

  it('returns undefined for 204 responses', async () => {
    server.use(http.delete('/api/posts/x', () => new HttpResponse(null, { status: 204 })));

    await expect(api.deletePost('x')).resolves.toBeUndefined();
  });

  it('rejects with AbortError when the request is aborted', async () => {
    server.use(http.get('/api/posts', async () => new Promise<Response>(() => undefined)));
    const controller = new AbortController();

    const pending = api.listPosts(controller.signal);
    controller.abort();

    await expect(pending).rejects.toMatchObject({ name: 'AbortError' });
  });
});

describe('api client: errors', () => {
  it('parses problem+json into an ApiError', async () => {
    server.use(
      http.post('/api/posts', () =>
        HttpResponse.json(
          { title: 'One or more validation errors occurred.', status: 400, traceId: 'trace-1', errors: { Slug: ['Slug is reserved.'] } },
          { status: 400, headers: { 'content-type': 'application/problem+json' } },
        ),
      ),
    );

    const error = await api.createPost({ title: 't', slug: 'new', markdown: 'm' }).catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect(error).toMatchObject({ status: 400, traceId: 'trace-1', fieldErrors: { Slug: ['Slug is reserved.'] } });
  });

  it('exposes the server detail as the user message for client errors', async () => {
    server.use(
      http.get('/api/posts/missing', () =>
        HttpResponse.json({ title: 'Post not found', detail: "No post was found with slug 'missing'.", status: 404 }, { status: 404, headers: { 'content-type': 'application/problem+json' } }),
      ),
    );

    const error = (await api.getPost('missing').catch((e: unknown) => e)) as ApiError;

    expect(error.isNotFound).toBe(true);
    expect(error.userMessage).toBe("No post was found with slug 'missing'.");
  });

  it('hides server internals for 5xx responses', async () => {
    server.use(http.get('/api/posts', () => HttpResponse.text('stack trace here', { status: 500 })));

    const error = (await api.listPosts().catch((e: unknown) => e)) as ApiError;

    expect(error.status).toBe(500);
    expect(error.userMessage).not.toContain('stack trace');
  });

  it('flags 401s', async () => {
    server.use(http.get('/api/drafts', () => HttpResponse.json({ title: 'Authentication required', status: 401 }, { status: 401 })));

    expect(((await api.listDrafts().catch((e: unknown) => e)) as ApiError).isUnauthorized).toBe(true);
  });

  it('turns network failures into a status-0 ApiError', async () => {
    server.use(http.get('/api/posts', () => HttpResponse.error()));

    const error = (await api.listPosts().catch((e: unknown) => e)) as ApiError;

    expect(error).toBeInstanceOf(ApiError);
    expect(error.status).toBe(0);
    expect(error.userMessage).toMatch(/could not reach the server/i);
  });
});
