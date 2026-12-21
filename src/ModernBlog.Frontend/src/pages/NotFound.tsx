import { Link } from 'react-router';

export function NotFound() {
  return (
    <div className="empty-state">
      <h1>Not found</h1>
      <p>Sorry, the content you are looking for does not exist.</p>
      <Link className="button button--primary" to="/posts">
        Back to posts
      </Link>
    </div>
  );
}
