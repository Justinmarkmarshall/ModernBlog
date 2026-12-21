import { useCallback, useState, type ReactNode } from 'react';
import { ApiError } from '../api/client';
import { useDeletePost, usePublishPost, useUnpublishPost } from '../api/hooks';
import type { PostSummary } from '../api/types';
import { ConfirmDialog } from '../components/ConfirmDialog';

/**
 * Publish / unpublish / delete handling shared by the drafts page and the dashboard.
 * Buttons are shown optimistically; the API decides whether each request is allowed and any
 * rejection (401/403/404) is surfaced in `errorMessage`.
 */
export function usePostActions() {
  const publish = usePublishPost();
  const unpublish = useUnpublishPost();
  const remove = useDeletePost();
  const [pendingDelete, setPendingDelete] = useState<PostSummary | null>(null);

  const error = publish.error ?? unpublish.error ?? remove.error;
  const errorMessage = error ? (error instanceof ApiError ? error.userMessage : 'The action could not be completed.') : null;
  const busySlug = publish.isPending ? publish.variables : unpublish.isPending ? unpublish.variables : remove.isPending ? remove.variables : null;

  const cancel = useCallback(() => setPendingDelete(null), []);

  const dialog: ReactNode = pendingDelete && (
    <ConfirmDialog
      title="Delete this post?"
      message={`“${pendingDelete.title}” will be permanently deleted. This cannot be undone.`}
      confirmLabel="Delete post"
      busy={remove.isPending}
      onCancel={cancel}
      onConfirm={() => remove.mutate(pendingDelete.slug, { onSettled: () => setPendingDelete(null) })}
    />
  );

  return {
    publish: (slug: string) => publish.mutate(slug),
    unpublish: (slug: string) => unpublish.mutate(slug),
    askDelete: (post: PostSummary) => {
      remove.reset();
      setPendingDelete(post);
    },
    busySlug,
    errorMessage,
    dialog,
  };
}
