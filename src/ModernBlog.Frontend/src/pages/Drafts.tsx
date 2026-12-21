import { Link } from 'react-router';
import { useDrafts } from '../api/hooks';
import { AdminPostList } from '../components/AdminPostList';
import { EmptyState, ErrorState, LoadingState } from '../components/StateViews';
import { usePostActions } from './usePostActions';

export function Drafts() {
  const drafts = useDrafts();
  const actions = usePostActions();

  return (
    <>
      <section className="editor-header">
        <p className="eyebrow">Administration</p>
        <h1>Your drafts</h1>
        <p>Unpublished posts that only you can see.</p>
      </section>

      {actions.errorMessage && (
        <div className="alert alert--error" role="alert">
          {actions.errorMessage}
        </div>
      )}

      {drafts.isPending && <LoadingState label="Loading drafts…" />}
      {drafts.isError && <ErrorState error={drafts.error} title="Could not load drafts" onRetry={() => void drafts.refetch()} />}
      {drafts.isSuccess && drafts.data.length === 0 && (
        <EmptyState
          title="No drafts found"
          action={
            <Link className="button button--primary" to="/posts/new">
              Create a new post
            </Link>
          }
        />
      )}
      {drafts.isSuccess && drafts.data.length > 0 && (
        <AdminPostList
          label="Drafts"
          posts={drafts.data}
          actions={(post) => (
            <>
              <Link className="button button--ghost button--small" to={`/posts/${encodeURIComponent(post.slug)}/edit`}>
                Edit
              </Link>
              <Link className="button button--ghost button--small" to={`/posts/${encodeURIComponent(post.slug)}`}>
                Preview
              </Link>
              <button type="button" className="button button--primary button--small" disabled={actions.busySlug === post.slug} onClick={() => actions.publish(post.slug)}>
                Publish
              </button>
              <button type="button" className="button button--danger button--small" disabled={actions.busySlug === post.slug} onClick={() => actions.askDelete(post)}>
                Delete
              </button>
            </>
          )}
        />
      )}
      {actions.dialog}
    </>
  );
}
