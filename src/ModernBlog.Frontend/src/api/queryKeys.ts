export const queryKeys = {
  me: ['me'] as const,
  posts: ['posts'] as const,
  post: (slug: string) => ['posts', slug] as const,
  drafts: ['drafts'] as const,
  preview: (markdown: string) => ['preview', markdown] as const,
};
