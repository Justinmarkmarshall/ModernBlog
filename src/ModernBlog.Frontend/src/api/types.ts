import type { components } from './schema';

type Schemas = components['schemas'];

/**
 * HTML that came from the API's `html` fields, which the server has already sanitised.
 * The brand makes it a compile-time error to pass any other string (e.g. `markdown`, user input)
 * to <SafeHtml>. Values of this type are created only in `endpoints.ts`.
 */
export type ServerSanitisedHtml = string & { readonly __brand: 'ServerSanitisedHtml' };

export type PostStatus = Schemas['PostStatus'];
export type PostSummary = Schemas['PostSummaryResponse'];
export type Post = Omit<Schemas['PostResponse'], 'html'> & { html: ServerSanitisedHtml };
export type CreatePostRequest = Schemas['CreatePostRequest'];
export type UpdatePostRequest = Schemas['UpdatePostRequest'];
export type Me = Schemas['MeResponse'];
export type MarkdownPreview = { html: ServerSanitisedHtml };
