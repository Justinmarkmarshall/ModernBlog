import { readdirSync, readFileSync, statSync } from 'node:fs';
import { join, relative } from 'node:path';
import { render, screen } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { api } from '../api/endpoints';
import type { ServerSanitisedHtml } from '../api/types';
import { server } from '../test/server';
import { post } from '../test/fixtures';
import { SafeHtml } from './SafeHtml';

function sourceFiles(dir: string): string[] {
  return readdirSync(dir).flatMap((entry) => {
    const path = join(dir, entry);
    return statSync(path).isDirectory() ? sourceFiles(path) : /\.(ts|tsx)$/.test(entry) ? [path] : [];
  });
}

describe('SafeHtml', () => {
  it('renders server-provided HTML', () => {
    render(<SafeHtml html={'<h1>Hello</h1><p>World</p>' as ServerSanitisedHtml} className="body" />);

    expect(screen.getByRole('heading', { name: 'Hello' })).toBeInTheDocument();
    expect(document.querySelector('.body')).toContainElement(screen.getByText('World'));
  });

  it('only accepts HTML that came from the API client (compile-time guarantee)', () => {
    // @ts-expect-error a plain string is not ServerSanitisedHtml
    const rejected = <SafeHtml html="<img src=x onerror=alert(1)>" />;
    expect(rejected).toBeTruthy();
  });

  it('receives HTML from the API unchanged: the client does no sanitising of its own', async () => {
    const html = '<p>from the <strong>server</strong></p>';
    server.use(http.get('/api/posts/x', () => HttpResponse.json(post({ html }))));

    const result = await api.getPost('x');

    expect(result.html).toBe(html);
  });

  it('is the only place in the codebase that injects HTML', () => {
    const root = join(process.cwd(), 'src');
    const offenders = sourceFiles(root)
      .filter((file) => !file.endsWith('.test.ts') && !file.endsWith('.test.tsx'))
      .filter((file) => /dangerouslySetInnerHTML|\.innerHTML|\.outerHTML|insertAdjacentHTML/.test(readFileSync(file, 'utf8')))
      .map((file) => relative(root, file).replaceAll('\\', '/'));

    expect(offenders).toEqual(['components/SafeHtml.tsx']);
  });

  it('allows browser storage only for OIDC redirect state', () => {
    const root = join(process.cwd(), 'src');
    const offenders = sourceFiles(root)
      .filter((file) => !/\.test\.tsx?$/.test(file) && !file.includes(`${join('src', 'test')}`))
      .filter((file) => {
        const source = readFileSync(file, 'utf8');
        const checked = file === join(root, 'auth', 'session.ts')
          ? source.replace('stateStore: new WebStorageStateStore({ store: window.sessionStorage })', '')
          : source;
        return /localStorage|sessionStorage|document\.cookie|indexedDB/.test(checked);
      })
      .map((file) => relative(root, file));

    expect(offenders).toEqual([]);
  });
});
