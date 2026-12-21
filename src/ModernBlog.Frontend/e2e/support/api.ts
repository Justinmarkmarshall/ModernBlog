import type { APIRequestContext } from '@playwright/test';

/** The Development-mode API started by playwright.config.ts (an isolated temp database, never a real one). */
export const DEV_API = 'http://127.0.0.1:5290';
/** The Production-mode API: no identity exists, so authoring must be refused. */
export const PROD_API = 'http://127.0.0.1:5291';

export const uniqueSlug = (prefix: string) => `${prefix}-${Math.random().toString(36).slice(2, 8)}`;

interface SeedPost {
  title: string;
  slug: string;
  markdown: string;
  excerpt?: string;
  publish?: boolean;
}

/** Creates a post through the Development API. Sends no identity: the server decides who the author is. */
export async function seedPost(request: APIRequestContext, post: SeedPost): Promise<void> {
  const response = await request.post(`${DEV_API}/api/posts`, { data: { publish: false, ...post } });
  if (!response.ok()) {
    throw new Error(`Seeding ${post.slug} failed: ${response.status()} ${await response.text()}`);
  }
}

export async function deletePost(request: APIRequestContext, slug: string): Promise<void> {
  await request.delete(`${DEV_API}/api/posts/${slug}`);
}
