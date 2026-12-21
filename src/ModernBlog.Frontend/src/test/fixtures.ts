import { http, HttpResponse } from 'msw';
import type { Post, PostSummary, ServerSanitisedHtml } from '../api/types';

export const summary = (overrides: Partial<PostSummary> = {}): PostSummary => ({
  id: crypto.randomUUID(),
  title: 'A post',
  slug: 'a-post',
  excerpt: null,
  status: 'Published',
  createdAtUtc: '2026-03-01T10:00:00+00:00',
  updatedAtUtc: '2026-03-01T10:00:00+00:00',
  publishedAtUtc: '2026-03-02T10:00:00+00:00',
  canEdit: false,
  ...overrides,
});

export const post = (overrides: Partial<Omit<Post, 'html'>> & { html?: string } = {}): Post => ({
  id: crypto.randomUUID(),
  title: 'A post',
  slug: 'a-post',
  markdown: '# A post',
  excerpt: null,
  seoTitle: null,
  seoDescription: null,
  status: 'Published',
  createdAtUtc: '2026-03-01T10:00:00+00:00',
  updatedAtUtc: '2026-03-01T10:00:00+00:00',
  publishedAtUtc: '2026-03-02T10:00:00+00:00',
  canEdit: false,
  ...overrides,
  html: (overrides.html ?? '<h1>A post</h1>') as ServerSanitisedHtml,
});

export const problem = (status: number, title: string, extra: Record<string, unknown> = {}) =>
  HttpResponse.json({ status, title, traceId: 'trace-123', ...extra }, { status, headers: { 'content-type': 'application/problem+json' } });

export const meHandler = (canAuthor: boolean) =>
  http.get('/api/me', () => HttpResponse.json({ isAuthenticated: canAuthor, canAuthor }));
