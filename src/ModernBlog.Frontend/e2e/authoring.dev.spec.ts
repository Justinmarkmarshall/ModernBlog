import { expect, test, type Page } from '@playwright/test';
import { DEV_API, deletePost, uniqueSlug } from './support/api';

/**
 * The author's journey in a Development environment, driven through the real UI against the real API
 * (isolated temp database). The browser never states who it is - the server's development-only identity does.
 */
const created: string[] = [];

test.afterAll(async ({ request }) => {
  for (const slug of created) await deletePost(request, slug);
});

async function writePost(page: Page, { title, slug, content }: { title: string; slug?: string; content: string }) {
  await page.goto('/posts/new');
  await page.getByLabel('Title', { exact: true }).fill(title);
  if (slug) await page.getByLabel('Slug').fill(slug);
  await page.getByLabel('Content').fill(content);
}

test.describe('development authoring', () => {
  test('shows the authoring navigation and the Development badge', async ({ page }) => {
    await page.goto('/posts');

    await expect(page.getByRole('link', { name: 'Drafts' })).toBeVisible();
    await expect(page.getByRole('link', { name: 'Dashboard' })).toBeVisible();
    await expect(page.getByRole('link', { name: 'New post' })).toBeVisible();
    await expect(page.getByText('Development', { exact: true })).toBeVisible();
  });

  test('create a draft, preview it live, publish, edit, unpublish and delete it', async ({ page, request }) => {
    const slug = uniqueSlug('journey');
    created.push(slug);
    const publicList = async () => (await (await request.get(`${DEV_API}/api/posts`)).json()) as { slug: string }[];

    // 1. Create as a draft, watching the server-rendered preview update while typing.
    await page.goto('/posts/new');
    await page.getByLabel('Title', { exact: true }).fill('Journey post');
    await expect(page.getByLabel('Slug')).toHaveValue('journey-post');
    await page.getByLabel('Slug').fill(slug);
    await page.getByLabel('Content').fill('# Live heading\n\nHello **world**');
    await expect(page.locator('.markdown-preview h1')).toHaveText('Live heading');
    await expect(page.locator('.markdown-preview strong')).toHaveText('world');
    await page.getByRole('button', { name: 'Save post' }).click();

    // 2. It's a draft: visible to the author only, with a preview banner.
    await expect(page).toHaveURL(new RegExp(`/posts/${slug}$`));
    await expect(page.getByText('Draft preview')).toBeVisible();
    expect((await publicList()).map((p) => p.slug)).not.toContain(slug);
    await page.goto('/posts/drafts');
    await expect(page.getByRole('link', { name: 'Journey post' })).toBeVisible();

    // 3. Edit it: the preview follows the Markdown and the change is saved.
    await page.getByRole('link', { name: 'Edit' }).click();
    await expect(page.getByLabel('Title', { exact: true })).toHaveValue('Journey post');
    await page.getByLabel('Content').fill('# Edited heading\n\nUpdated body.');
    await expect(page.locator('.markdown-preview h1')).toHaveText('Edited heading');
    await page.getByRole('button', { name: 'Save changes' }).click();
    await expect(page.locator('.post-view__body h1')).toHaveText('Edited heading');

    // 4. Publish it: now it is public.
    await page.goto(`/posts/${slug}/edit`);
    await page.getByRole('button', { name: 'Publish', exact: true }).click();
    await expect(page.getByText('Draft preview')).toHaveCount(0);
    await expect.poll(async () => (await publicList()).map((p) => p.slug)).toContain(slug);
    await page.goto('/posts');
    await expect(page.getByRole('link', { name: 'Journey post' })).toBeVisible();

    // 5. Return it to draft: it disappears from the public list again.
    await page.goto(`/posts/${slug}/edit`);
    await page.getByRole('button', { name: 'Return to draft' }).click();
    await expect(page).toHaveURL(/\/posts\/drafts$/);
    expect((await publicList()).map((p) => p.slug)).not.toContain(slug);

    // 6. Delete it, after confirming.
    await page.goto(`/posts/${slug}`);
    await page.getByRole('button', { name: 'Delete' }).click();
    await expect(page.getByRole('dialog', { name: /delete this post/i })).toBeVisible();
    await page.getByRole('button', { name: 'Delete post' }).click();
    await expect(page).toHaveURL(/\/posts$/);
    expect((await request.get(`${DEV_API}/api/posts/${slug}`)).status()).toBe(404);
  });

  test('publish immediately makes the post public straight away', async ({ page, request }) => {
    const slug = uniqueSlug('instant');
    created.push(slug);

    await writePost(page, { title: 'Instant post', slug, content: 'Published at once.' });
    await page.getByLabel('Publish immediately').check();
    await page.getByRole('button', { name: 'Save post' }).click();

    await expect(page.getByText('Published at once.')).toBeVisible();
    await expect(page.getByText('Draft preview')).toHaveCount(0);
    expect((await request.get(`${DEV_API}/api/posts/${slug}`)).status()).toBe(200);
  });

  test('cancelling the delete confirmation keeps the post', async ({ page, request }) => {
    const slug = uniqueSlug('keepme');
    created.push(slug);
    await writePost(page, { title: 'Keep me', slug, content: 'body' });
    await page.getByRole('button', { name: 'Save post' }).click();
    await expect(page).toHaveURL(new RegExp(`/posts/${slug}$`));

    await page.getByRole('button', { name: 'Delete' }).click();
    await page.getByRole('button', { name: 'Cancel' }).click();

    await expect(page.getByRole('dialog')).toHaveCount(0);
    expect((await request.get(`${DEV_API}/api/posts/${slug}`)).status()).toBe(200);
  });

  test('validates input and shows server-side slug problems next to the field', async ({ page }) => {
    await page.goto('/posts/new');
    await page.getByRole('button', { name: 'Save post' }).click();
    await expect(page.getByText('Title is required.')).toBeVisible();
    await expect(page.getByText('Content is required.')).toBeVisible();

    // A reserved slug passes client-side checks but is refused by the server.
    await page.getByLabel('Title', { exact: true }).fill('Reserved');
    await page.getByLabel('Slug').fill('new');
    await page.getByLabel('Content').fill('body');
    await page.getByRole('button', { name: 'Save post' }).click();
    await expect(page.getByText(/is reserved/i)).toBeVisible();
    await expect(page.getByLabel('Slug')).toHaveAttribute('aria-invalid', 'true');
  });

  test('reports a slug conflict', async ({ page }) => {
    const slug = uniqueSlug('taken');
    created.push(slug);
    await writePost(page, { title: 'First', slug, content: 'one' });
    await page.getByRole('button', { name: 'Save post' }).click();
    await expect(page).toHaveURL(new RegExp(`/posts/${slug}$`));

    await writePost(page, { title: 'Second', slug: slug.toUpperCase(), content: 'two' });
    await page.getByRole('button', { name: 'Save post' }).click();

    await expect(page.getByRole('alert')).toContainText('already exists');
  });

  test('the dashboard summarises posts and manages them', async ({ page, request }) => {
    const draftSlug = uniqueSlug('dash-draft');
    const liveSlug = uniqueSlug('dash-live');
    created.push(draftSlug, liveSlug);
    for (const [slug, publish] of [[draftSlug, false], [liveSlug, true]] as const) {
      await request.post(`${DEV_API}/api/posts`, { data: { title: `Dash ${slug}`, slug, markdown: 'x', publish } });
    }

    await page.goto('/admin');

    await expect(page.getByRole('heading', { name: 'Dashboard' })).toBeVisible();
    const drafts = page.getByRole('list', { name: 'Drafts' });
    const live = page.getByRole('list', { name: 'Published posts' });
    await expect(drafts.getByRole('link', { name: `Dash ${draftSlug}` })).toBeVisible();
    await expect(live.getByRole('link', { name: `Dash ${liveSlug}` })).toBeVisible();

    // Publish the draft from the dashboard, then unpublish the live one.
    await drafts.getByRole('listitem').filter({ hasText: `Dash ${draftSlug}` }).getByRole('button', { name: 'Publish' }).click();
    await expect(live.getByRole('link', { name: `Dash ${draftSlug}` })).toBeVisible();
    await live.getByRole('listitem').filter({ hasText: `Dash ${liveSlug}` }).getByRole('button', { name: 'Unpublish' }).click();
    await expect(drafts.getByRole('link', { name: `Dash ${liveSlug}` })).toBeVisible();
  });

  test('empty drafts list offers to create a post', async ({ page, request }) => {
    // Clear any drafts the author has (other tests clean up after themselves, but be explicit).
    const drafts = (await (await request.get(`${DEV_API}/api/drafts`)).json()) as { slug: string }[];
    for (const d of drafts) await deletePost(request, d.slug);

    await page.goto('/posts/drafts');

    await expect(page.getByRole('heading', { name: 'No drafts found' })).toBeVisible();
    await page.getByRole('link', { name: 'Create a new post' }).click();
    await expect(page).toHaveURL(/\/posts\/new$/);
  });

  test('hostile Markdown in the editor and in a saved post never executes', async ({ page }) => {
    const slug = uniqueSlug('xss-dev');
    created.push(slug);
    const dialogs: string[] = [];
    page.on('dialog', async (dialog) => {
      dialogs.push(dialog.message());
      await dialog.dismiss();
    });
    const payload = 'Safe text\n\n<img src=x onerror="window.__pwned=1">\n\n<script>window.__pwned=2</script>\n\n[x](javascript:window.__pwned=3)';

    await writePost(page, { title: 'Hostile', slug, content: payload });
    await expect(page.locator('.markdown-preview')).toContainText('Safe text');
    await page.waitForTimeout(500);
    expect(await page.evaluate(() => (window as unknown as { __pwned?: number }).__pwned)).toBeUndefined();
    await expect(page.locator('.markdown-preview script')).toHaveCount(0);

    await page.getByRole('button', { name: 'Save post' }).click();
    await expect(page).toHaveURL(new RegExp(`/posts/${slug}$`));
    await expect(page.locator('.post-view__body')).toContainText('Safe text');
    await page.waitForTimeout(500);
    expect(await page.evaluate(() => (window as unknown as { __pwned?: number }).__pwned)).toBeUndefined();
    expect(dialogs).toEqual([]);
  });

  test('the editor keeps the two-pane layout on wide screens and stacks on small ones', async ({ page }) => {
    await page.setViewportSize({ width: 1280, height: 900 });
    await page.goto('/posts/new');
    const [editor, preview] = await Promise.all([page.locator('.markdown-editor').boundingBox(), page.locator('.markdown-preview').boundingBox()]);
    expect(Math.abs(editor!.y - preview!.y)).toBeLessThan(8);

    await page.setViewportSize({ width: 375, height: 800 });
    const overflow = await page.evaluate(() => document.documentElement.scrollWidth - document.documentElement.clientWidth);
    expect(overflow).toBeLessThanOrEqual(0);
  });
});
