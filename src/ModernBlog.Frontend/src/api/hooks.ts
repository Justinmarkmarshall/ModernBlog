import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useEffect, useState } from 'react';
import { api } from './endpoints';
import { queryKeys } from './queryKeys';
import type { CreatePostRequest, UpdatePostRequest } from './types';

export const useMe = () =>
  useQuery({
    queryKey: queryKeys.me,
    queryFn: ({ signal }) => api.me(signal),
    // Never trust a cached answer: always re-check on mount and focus. Still advisory only.
    staleTime: 0,
    refetchOnMount: 'always',
    refetchOnWindowFocus: true,
    retry: false,
  });

export const usePosts = () => useQuery({ queryKey: queryKeys.posts, queryFn: ({ signal }) => api.listPosts(signal) });

export const usePost = (slug: string) =>
  useQuery({ queryKey: queryKeys.post(slug), queryFn: ({ signal }) => api.getPost(slug, signal) });

export const useDrafts = (enabled = true) =>
  useQuery({ queryKey: queryKeys.drafts, queryFn: ({ signal }) => api.listDrafts(signal), enabled });

/** Debounces a fast-changing value (the editor text) before it drives a network request. */
export function useDebouncedValue<T>(value: T, delayMs: number): T {
  const [debounced, setDebounced] = useState(value);
  useEffect(() => {
    const timer = setTimeout(() => setDebounced(value), delayMs);
    return () => clearTimeout(timer);
  }, [value, delayMs]);
  return debounced;
}

/** Server-rendered, server-sanitised Markdown preview. */
export function useMarkdownPreview(markdown: string, delayMs = 300) {
  const debounced = useDebouncedValue(markdown, delayMs);
  const query = useQuery({
    queryKey: queryKeys.preview(debounced),
    queryFn: ({ signal }) => api.previewMarkdown(debounced, signal),
    enabled: debounced.trim().length > 0,
    placeholderData: keepPreviousData,
    staleTime: Infinity,
    retry: false,
  });
  return { ...query, isStale: debounced !== markdown };
}

function useInvalidateContent() {
  const queryClient = useQueryClient();
  return () =>
    Promise.all([
      queryClient.invalidateQueries({ queryKey: queryKeys.posts }),
      queryClient.invalidateQueries({ queryKey: queryKeys.drafts }),
    ]);
}

export function useCreatePost() {
  const invalidate = useInvalidateContent();
  return useMutation({ mutationFn: (body: CreatePostRequest) => api.createPost(body), onSuccess: invalidate });
}

export function useUpdatePost(slug: string) {
  const invalidate = useInvalidateContent();
  return useMutation({ mutationFn: (body: UpdatePostRequest) => api.updatePost(slug, body), onSuccess: invalidate });
}

export function useDeletePost() {
  const invalidate = useInvalidateContent();
  return useMutation({ mutationFn: (slug: string) => api.deletePost(slug), onSuccess: invalidate });
}

export function usePublishPost() {
  const invalidate = useInvalidateContent();
  return useMutation({ mutationFn: (slug: string) => api.publishPost(slug), onSuccess: invalidate });
}

export function useUnpublishPost() {
  const invalidate = useInvalidateContent();
  return useMutation({ mutationFn: (slug: string) => api.unpublishPost(slug), onSuccess: invalidate });
}
