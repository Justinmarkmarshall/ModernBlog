import { useEffect, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router';
import { useDeletePost, usePost } from '../api/hooks';
import { ApiError } from '../api/client';
import { ConfirmDialog } from '../components/ConfirmDialog';
import { SafeHtml } from '../components/SafeHtml';
import { ErrorState, LoadingState } from '../components/StateViews';
import { displayDate } from '../lib/format';
import { NotFound } from './NotFound';

export function PostView() {
  const { slug = '' } = useParams();
  const navigate = useNavigate();
  const post = usePost(slug);
  const remove = useDeletePost();
  const [confirming, setConfirming] = useState(false);

  useEffect(() => {
    if (post.data) document.title = `${post.data.title} · Justin Marshall`;
    return () => {
      document.title = 'Justin Marshall';
    };
  }, [post.data]);

  if (post.isPending) return <LoadingState label="Loading post…" />;
  if (post.isError) {
    return post.error instanceof ApiError && post.error.isNotFound ? (
      <NotFound />
    ) : (
      <ErrorState error={post.error} title="Could not load this post" onRetry={() => void post.refetch()} />
    );
  }

  const { data } = post;
  const editHref = `/posts/${encodeURIComponent(data.slug)}/edit`;

  return (
    <article>
      <div className="post-view__header">
        <div>
          <h1>{data.title}</h1>
          <p>
            <small>
              <time dateTime={data.publishedAtUtc ?? data.createdAtUtc}>{displayDate(data)}</time>
              {data.status === 'Draft' && (
                <>
                  {' '}
                  <span className="badge">Draft preview</span>
                </>
              )}
            </small>
          </p>
        </div>
        {/* Convenience only: the API rejects edits and deletes from anyone who is not the author. */}
        {data.canEdit && (
          <div className="post-view__actions">
            <Link className="button button--ghost button--small" to={editHref}>
              Edit
            </Link>
            <button type="button" className="button button--danger button--small" onClick={() => setConfirming(true)}>
              Delete
            </button>
          </div>
        )}
      </div>

      {remove.isError && (
        <div className="alert alert--error" role="alert">
          {remove.error instanceof ApiError ? remove.error.userMessage : 'Could not delete the post.'}
        </div>
      )}

      <SafeHtml className="post-view__body" html={data.html} />

      {confirming && (
        <ConfirmDialog
          title="Delete this post?"
          message={`“${data.title}” will be permanently deleted. This cannot be undone.`}
          confirmLabel="Delete post"
          busy={remove.isPending}
          onCancel={() => setConfirming(false)}
          onConfirm={() =>
            remove.mutate(data.slug, {
              onSuccess: () => void navigate('/posts', { replace: true }),
              onSettled: () => setConfirming(false),
            })
          }
        />
      )}
    </article>
  );
}
