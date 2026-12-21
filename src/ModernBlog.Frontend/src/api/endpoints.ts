import { request, slugPath } from './client';
import type {
  CreatePostRequest,
  MarkdownPreview,
  Me,
  Post,
  PostSummary,
  ServerSanitisedHtml,
  UpdatePostRequest,
} from './types';

// The API's `html` has been sanitised server-side; this is the only place it is branded as such.
type WirePost = Omit<Post, 'html'> & { html: string };
const brand = (post: WirePost): Post => ({ ...post, html: post.html as ServerSanitisedHtml });

/** Typed wrappers for every API operation. No identity (user/author ids) is ever passed from here. */
export const api = {
  me: (signal?: AbortSignal) => request<Me>('GET', '/me', { signal }),

  listPosts: (signal?: AbortSignal) => request<PostSummary[]>('GET', '/posts', { signal }),

  getPost: async (slug: string, signal?: AbortSignal) =>
    brand(await request<WirePost>('GET', `/posts/${slugPath(slug)}`, { signal })),

  listDrafts: (signal?: AbortSignal) => request<PostSummary[]>('GET', '/drafts', { signal }),

  createPost: async (body: CreatePostRequest) => brand(await request<WirePost>('POST', '/posts', { body })),

  updatePost: async (slug: string, body: UpdatePostRequest) =>
    brand(await request<WirePost>('PUT', `/posts/${slugPath(slug)}`, { body })),

  deletePost: (slug: string) => request<void>('DELETE', `/posts/${slugPath(slug)}`),

  publishPost: async (slug: string) => brand(await request<WirePost>('POST', `/posts/${slugPath(slug)}/publish`)),

  unpublishPost: async (slug: string) => brand(await request<WirePost>('POST', `/posts/${slugPath(slug)}/unpublish`)),

  previewMarkdown: async (markdown: string, signal?: AbortSignal): Promise<MarkdownPreview> => {
    const result = await request<{ html: string }>('POST', '/markdown/preview', { body: { markdown }, signal });
    return { html: result.html as ServerSanitisedHtml };
  },
};
