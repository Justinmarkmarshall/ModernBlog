import { Link } from 'react-router';
import type { PostSummary } from '../api/types';
import { displayDate } from '../lib/format';

export function PostCard({ post }: { post: PostSummary }) {
  const href = `/posts/${encodeURIComponent(post.slug)}`;
  const date = displayDate(post);

  return (
    <article className="post-card">
      <div className="post-card__content">
        <p className="post-card__category">Software development</p>
        <h2>
          <Link to={href}>{post.title}</Link>
        </h2>
        {post.excerpt?.trim() && <p className="post-card__excerpt">{post.excerpt}</p>}
        <div className="post-meta">
          <time dateTime={post.publishedAtUtc ?? post.createdAtUtc}>{date}</time>
        </div>
        <Link className="post-card__link" to={href}>
          Read article <span aria-hidden="true">→</span>
        </Link>
      </div>
    </article>
  );
}
