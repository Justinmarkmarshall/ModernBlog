import { expect, test } from '@playwright/test';
import { DEV_API, PROD_API, seedPost, uniqueSlug } from './support/api';

/**
 * A reader's view of a non-Development deployment: public content works, and because no identity exists
 * every authoring capability is unreachable - in the UI *and* directly against the API.
 */
const published = uniqueSlug('public');
const draft = uniqueSlug('hidden-draft');
const xss = uniqueSlug('xss');
const anchors = uniqueSlug('anchors');

test.beforeAll(async ({ request }) => {
  await seedPost(request, {
    title: 'Public e2e post',
    slug: published,
    excerpt: 'Visible to every reader.',
    markdown: '# Public heading\n\nSome **bold** text and `inline code`.\n\n```csharp\nvar answer = 42;\n```\n\n| A | B |\n|---|---|\n| 1 | 2 |',
    publish: true,
  });
  await seedPost(request, { title: 'Secret draft', slug: draft, markdown: 'not for readers' });
  await seedPost(request, {
    title: 'Hostile content',
    slug: xss,
    markdown: [
      'Intro paragraph.',
      '',
      '<script>window.__pwned = 1</script>',
      '',
      '<img src=x onerror="window.__pwned = 2">',
      '',
      '[click me](javascript:window.__pwned=3)',
      '',
      '<iframe src="https://example.com"></iframe>',
    ].join('\n'),
    publish: true,
  });
  await seedPost(request, {
    title: 'Anchors',
    slug: anchors,
    markdown: ['# Top', '', '[Jump to details](#details)', '', ...Array(60).fill('Filler paragraph.\n'), '## Details', '', 'A note[^1]', '', '[^1]: The footnote text.'].join('\n'),
    publish: true,
  });
});

test.describe('public browsing', () => {
  test('lists published posts and never lists drafts', async ({ page }) => {
    await page.goto('/posts');

    await expect(page.getByRole('heading', { name: 'Latest writing' })).toBeVisible();
    await expect(page.getByRole('link', { name: 'Public e2e post' })).toBeVisible();
    await expect(page.getByText('Visible to every reader.')).toBeVisible();
    await expect(page.getByText('Secret draft')).toHaveCount(0);
  });

  test('opens a post from the listing and renders its Markdown', async ({ page }) => {
    await page.goto('/posts');
    await page.getByRole('link', { name: 'Public e2e post' }).first().click();

    await expect(page).toHaveURL(new RegExp(`/posts/${published}$`));
    await expect(page.getByRole('heading', { name: 'Public e2e post', level: 1 })).toBeVisible();
    await expect(page.locator('.post-view__body h1')).toHaveText('Public heading');
    await expect(page.locator('.post-view__body strong')).toHaveText('bold');
    await expect(page.locator('.post-view__body pre code')).toContainText('var answer = 42;');
    await expect(page.locator('.post-view__body table')).toBeVisible();
    // No edit controls for a reader.
    await expect(page.getByRole('link', { name: 'Edit' })).toHaveCount(0);
    await expect(page.getByRole('button', { name: 'Delete' })).toHaveCount(0);
  });

  test('shows not-found for unknown slugs and for drafts (which stay hidden)', async ({ page }) => {
    await page.goto('/posts/this-does-not-exist');
    await expect(page.getByRole('heading', { name: 'Not found' })).toBeVisible();

    await page.goto(`/posts/${draft}`);
    await expect(page.getByRole('heading', { name: 'Not found' })).toBeVisible();
    await expect(page.getByText('not for readers')).toHaveCount(0);
  });

  test('renders the about page at / and /about and handles unknown routes', async ({ page }) => {
    for (const path of ['/', '/about']) {
      await page.goto(path);
      await expect(page.getByRole('heading', { name: /Hi, I'm Justin Marshall/ })).toBeVisible();
    }
    await page.goto('/no/such/page');
    await expect(page.getByRole('heading', { name: 'Not found' })).toBeVisible();
  });

  test('heading and footnote anchors work', async ({ page }) => {
    await page.goto(`/posts/${anchors}`);

    await page.getByRole('link', { name: 'Jump to details' }).click();
    await expect(page).toHaveURL(/#md-details$/);
    await expect(page.locator('#md-details')).toBeInViewport();

    await page.locator('a.footnote-ref').click();
    await expect(page).toHaveURL(/#md-fn:1$/);
    await expect(page.locator('[id="md-fn:1"]')).toBeInViewport();
  });

  test('hostile content in a published post does not execute', async ({ page }) => {
    const dialogs: string[] = [];
    page.on('dialog', async (dialog) => {
      dialogs.push(dialog.message());
      await dialog.dismiss();
    });

    await page.goto(`/posts/${xss}`);
    await expect(page.getByText('Intro paragraph.')).toBeVisible();
    // Give any injected handler time to fire.
    await page.waitForTimeout(500);
    await page.getByText('click me').click().catch(() => undefined);

    expect(await page.evaluate(() => (window as unknown as { __pwned?: number }).__pwned)).toBeUndefined();
    expect(dialogs).toEqual([]);
    await expect(page.locator('.post-view__body script, .post-view__body iframe')).toHaveCount(0);
    expect(await page.locator('.post-view__body *[onerror], .post-view__body a[href^="javascript:"]').count()).toBe(0);
  });
});

test.describe('layout and responsiveness', () => {
  test('keeps the header, cards and footer usable on a phone-sized screen', async ({ page }) => {
    await page.setViewportSize({ width: 375, height: 800 });
    await page.goto('/posts');
    await expect(page.getByRole('link', { name: 'Public e2e post' })).toBeVisible();

    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow).toBeLessThanOrEqual(0);
    await expect(page.getByRole('navigation', { name: 'Primary' })).toBeVisible();
    await expect(page.locator('.site-footer')).toBeVisible();
  });

  test('keeps a long post readable on a phone-sized screen', async ({ page }) => {
    await page.setViewportSize({ width: 375, height: 800 });
    await page.goto(`/posts/${published}`);
    await expect(page.locator('.post-view__body h1')).toBeVisible();

    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow).toBeLessThanOrEqual(0);
  });
});

test.describe('authoring is unavailable outside Development', () => {
  test('hides every authoring entry point from the navigation', async ({ page }) => {
    await page.goto('/posts');
    await expect(page.getByRole('heading', { name: 'Latest writing' })).toBeVisible();

    for (const name of ['Drafts', 'Dashboard', 'New post']) {
      await expect(page.getByRole('link', { name })).toHaveCount(0);
    }
    await expect(page.getByText('Development', { exact: true })).toHaveCount(0);
  });

  for (const route of ['/admin', '/posts/new', '/posts/drafts', `/posts/${published}/edit`]) {
    test(`direct navigation to ${route.replace(published, ':slug')} shows "not available"`, async ({ page }) => {
      await page.goto(route);

      await expect(page.getByTestId('authoring-unavailable')).toBeVisible();
      await expect(page.getByRole('button', { name: /save|publish|delete/i })).toHaveCount(0);
      await expect(page.locator('textarea')).toHaveCount(0);
    });
  }

  test('the server itself refuses authoring, whatever the UI does (including a spoofed identity header)', async ({ request }) => {
    const requests: [string, string, object | undefined][] = [
      ['GET', '/api/drafts', undefined],
      ['POST', '/api/posts', { title: 't', slug: uniqueSlug('x'), markdown: 'm' }],
      ['PUT', `/api/posts/${published}`, { title: 't', slug: published, markdown: 'm' }],
      ['DELETE', `/api/posts/${published}`, undefined],
      ['POST', `/api/posts/${published}/publish`, undefined],
      ['POST', `/api/posts/${published}/unpublish`, undefined],
      ['POST', '/api/markdown/preview', { markdown: 'x' }],
    ];

    for (const [method, path, data] of requests) {
      const response = await request.fetch(`${PROD_API}${path}`, { method, data, headers: { 'X-Test-User': 'e2e-user', 'X-User-Id': 'e2e-user' } });
      expect(response.status(), `${method} ${path}`).toBe(401);
      expect(response.headers()['content-type']).toContain('application/problem+json');
    }

    // ...and nothing was changed by those attempts.
    expect((await request.get(`${PROD_API}/api/posts/${published}`)).status()).toBe(200);
  });

  test('/api/me reports no capabilities and exposes no identity', async ({ request }) => {
    const response = await request.get(`${PROD_API}/api/me`, { headers: { 'X-Test-User': 'e2e-user' } });
    const body = await response.json();

    expect(body).toEqual({ isAuthenticated: false, canAuthor: false });
    expect(response.headers()['cache-control']).toContain('no-store');
  });

  test('the same data is writable only through the Development API', async ({ request }) => {
    // Sanity check that the fail-closed result above is because of the environment, not a broken stack.
    const me = await (await request.get(`${DEV_API}/api/me`)).json();
    expect(me).toEqual({ isAuthenticated: true, canAuthor: true });
  });
});
