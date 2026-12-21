import { Link } from 'react-router';
import { usePosts } from '../api/hooks';
import { useCapabilities } from '../auth/capabilities';
import { PostCard } from '../components/PostCard';
import { EmptyState, ErrorState, LoadingState } from '../components/StateViews';

export function PostsList() {
  const posts = usePosts();
  const { canAuthor } = useCapabilities();

  return (
    <>
      <section className="hero">
        <p className="eyebrow">ModernBlog</p>
        <h1>Latest writing</h1>
        <p className="hero__description">
          Thoughts on software development, .NET, cloud architecture and the craft of building reliable systems.
        </p>
      </section>

      {posts.isPending && <LoadingState label="Loading posts…" />}
      {posts.isError && <ErrorState error={posts.error} title="Could not load posts" onRetry={() => void posts.refetch()} />}
      {posts.isSuccess && posts.data.length === 0 && (
        <EmptyState
          title="No posts yet"
          action={
            canAuthor ? (
              <Link className="button button--primary" to="/posts/new">
                Write the first post
              </Link>
            ) : undefined
          }
        >
          Your published articles will appear here.
        </EmptyState>
      )}
      {posts.isSuccess && posts.data.length > 0 && (
        <section className="post-list">
          {posts.data.map((post) => (
            <PostCard key={post.id} post={post} />
          ))}
        </section>
      )}
    </>
  );
}
