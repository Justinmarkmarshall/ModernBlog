import { useState } from 'react';
import { useNavigate, useParams } from 'react-router';
import { ApiError } from '../api/client';
import { useDeletePost, usePost, usePublishPost, useUnpublishPost, useUpdatePost } from '../api/hooks';
import { ConfirmDialog } from '../components/ConfirmDialog';
import { PostEditor } from '../components/PostEditor';
import { ErrorState, LoadingState } from '../components/StateViews';
import { NotFound } from './NotFound';

export function EditPost() {
  const { slug = '' } = useParams();
  const post = usePost(slug);

  if (post.isPending) return <LoadingState label="Loading post…" />;
  if (post.isError) {
    return post.error instanceof ApiError && post.error.isNotFound ? (
      <NotFound />
    ) : (
      <ErrorState error={post.error} title="Could not load this post" onRetry={() => void post.refetch()} />
    );
  }

  // Convenience only: the API enforces authorship on every write regardless of what is shown here.
  if (!post.data.canEdit) {
    return (
      <div className="empty-state">
        <h1>You can’t edit this post</h1>
        <p>Only the author of a post can edit it.</p>
      </div>
    );
  }

  return <EditForm key={post.data.id} slug={slug} post={post.data} />;
}

function EditForm({ slug, post }: { slug: string; post: NonNullable<ReturnType<typeof usePost>['data']> }) {
  const navigate = useNavigate();
  const update = useUpdatePost(slug);
  const publish = usePublishPost();
  const unpublish = useUnpublishPost();
  const remove = useDeletePost();
  const [confirming, setConfirming] = useState(false);

  const isPublished = post.status === 'Published';
  const actionError = publish.error ?? unpublish.error ?? remove.error;
  const busy = publish.isPending || unpublish.isPending || remove.isPending;

  return (
    <>
      {actionError && (
        <div className="alert alert--error" role="alert">
          {actionError instanceof ApiError ? actionError.userMessage : 'The action could not be completed.'}
        </div>
      )}
      <PostEditor
        mode="edit"
        heading="Edit post"
        description={isPublished ? 'This post is published. Saved changes go live immediately.' : 'This post is a draft and only visible to you.'}
        submitLabel="Save changes"
        isSaving={update.isPending}
        error={update.error}
        initial={{
          title: post.title,
          slug: post.slug,
          markdown: post.markdown,
          excerpt: post.excerpt ?? '',
          seoTitle: post.seoTitle ?? '',
          seoDescription: post.seoDescription ?? '',
        }}
        onCancel={() => void navigate(isPublished ? `/posts/${encodeURIComponent(post.slug)}` : '/posts/drafts')}
        onSubmit={(values) =>
          update.mutate(
            {
              title: values.title.trim(),
              slug: values.slug,
              markdown: values.markdown,
              excerpt: values.excerpt.trim() || null,
              seoTitle: values.seoTitle.trim() || null,
              seoDescription: values.seoDescription.trim() || null,
            },
            { onSuccess: (saved) => void navigate(`/posts/${encodeURIComponent(saved.slug)}`) },
          )
        }
        extraActions={
          <>
            {isPublished ? (
              <button type="button" className="button button--ghost" disabled={busy} onClick={() => unpublish.mutate(post.slug, { onSuccess: () => void navigate('/posts/drafts') })}>
                Return to draft
              </button>
            ) : (
              <button type="button" className="button button--ghost" disabled={busy} onClick={() => publish.mutate(post.slug, { onSuccess: (saved) => void navigate(`/posts/${encodeURIComponent(saved.slug)}`) })}>
                Publish
              </button>
            )}
            <button type="button" className="button button--danger" disabled={busy} onClick={() => setConfirming(true)}>
              Delete
            </button>
          </>
        }
      />
      {confirming && (
        <ConfirmDialog
          title="Delete this post?"
          message={`“${post.title}” will be permanently deleted. This cannot be undone.`}
          confirmLabel="Delete post"
          busy={remove.isPending}
          onCancel={() => setConfirming(false)}
          onConfirm={() =>
            remove.mutate(post.slug, {
              onSuccess: () => void navigate('/posts', { replace: true }),
              onSettled: () => setConfirming(false),
            })
          }
        />
      )}
    </>
  );
}
