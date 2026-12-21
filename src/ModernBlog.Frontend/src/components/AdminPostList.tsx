import type { ReactNode } from 'react';
import { Link } from 'react-router';
import type { PostSummary } from '../api/types';
import { displayDate } from '../lib/format';

/** A compact, action-oriented list of posts for the drafts page and admin dashboard. */
export function AdminPostList({ posts, label, actions }: { posts: PostSummary[]; label: string; actions: (post: PostSummary) => ReactNode }) {
  return (
    <ul className="admin-list" aria-label={label}>
      {posts.map((post) => (
        <li className="admin-list__item" key={post.id}>
          <div>
            <Link className="admin-list__title" to={`/posts/${encodeURIComponent(post.slug)}`}>
              {post.title}
            </Link>{' '}
            <span className={post.status === 'Published' ? 'badge badge--live' : 'badge'}>{post.status}</span>
            <div className="admin-list__meta">
              {post.status === 'Published' ? 'Published' : 'Created'} {displayDate(post)}
            </div>
          </div>
          <div className="admin-list__actions">{actions(post)}</div>
        </li>
      ))}
    </ul>
  );
}
