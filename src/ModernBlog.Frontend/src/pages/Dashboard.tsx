import { Link } from 'react-router';
import { useDrafts, usePosts } from '../api/hooks';
import { AdminPostList } from '../components/AdminPostList';
import { EmptyState, ErrorState, LoadingState } from '../components/StateViews';
import { usePostActions } from './usePostActions';

export function Dashboard() {
  const drafts = useDrafts();
  const published = usePosts();
  const actions = usePostActions();

  return (
    <>
      <section className="editor-header">
        <p className="eyebrow">Administration</p>
        <h1>Dashboard</h1>
        <p>Manage your posts. Every action is checked by the server.</p>
      </section>

      <div className="admin-stats">
        <div className="admin-stat">
          <strong data-testid="stat-drafts">{drafts.isSuccess ? drafts.data.length : '–'}</strong>
          <span>Drafts</span>
        </div>
        <div className="admin-stat">
          <strong data-testid="stat-published">{published.isSuccess ? published.data.length : '–'}</strong>
          <span>Published</span>
        </div>
      </div>

      {actions.errorMessage && (
        <div className="alert alert--error" role="alert">
          {actions.errorMessage}
        </div>
      )}

      <section className="admin-section" aria-labelledby="drafts-heading">
        <div className="admin-section__header">
          <h2 id="drafts-heading">Drafts</h2>
          <Link className="button button--primary button--small" to="/posts/new">
            New post
          </Link>
        </div>
        {drafts.isPending && <LoadingState label="Loading drafts…" />}
        {drafts.isError && <ErrorState error={drafts.error} title="Could not load drafts" onRetry={() => void drafts.refetch()} />}
        {drafts.isSuccess && drafts.data.length === 0 && <EmptyState title="No drafts">Start a new post to see it here.</EmptyState>}
        {drafts.isSuccess && drafts.data.length > 0 && (
          <AdminPostList
            label="Drafts"
            posts={drafts.data}
            actions={(post) => (
              <>
                <Link className="button button--ghost button--small" to={`/posts/${encodeURIComponent(post.slug)}/edit`}>
                  Edit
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
      </section>

      <section className="admin-section" aria-labelledby="published-heading">
        <div className="admin-section__header">
          <h2 id="published-heading">Published</h2>
        </div>
        {published.isPending && <LoadingState label="Loading posts…" />}
        {published.isError && <ErrorState error={published.error} title="Could not load posts" onRetry={() => void published.refetch()} />}
        {published.isSuccess && published.data.length === 0 && <EmptyState title="Nothing published yet">Published posts will appear here.</EmptyState>}
        {published.isSuccess && published.data.length > 0 && (
          <AdminPostList
            label="Published posts"
            posts={published.data}
            actions={(post) =>
              // Only offer actions on posts the server says the caller authored; the server still enforces it.
              post.canEdit ? (
                <>
                  <Link className="button button--ghost button--small" to={`/posts/${encodeURIComponent(post.slug)}/edit`}>
                    Edit
                  </Link>
                  <button type="button" className="button button--ghost button--small" disabled={actions.busySlug === post.slug} onClick={() => actions.unpublish(post.slug)}>
                    Unpublish
                  </button>
                  <button type="button" className="button button--danger button--small" disabled={actions.busySlug === post.slug} onClick={() => actions.askDelete(post)}>
                    Delete
                  </button>
                </>
              ) : (
                <Link className="button button--ghost button--small" to={`/posts/${encodeURIComponent(post.slug)}`}>
                  View
                </Link>
              )
            }
          />
        )}
      </section>
      {actions.dialog}
    </>
  );
}
