import { Link } from 'react-router';

/** Shown instead of authoring screens when the server reports the caller cannot author. */
export function AuthoringUnavailable() {
  return (
    <div className="empty-state" data-testid="authoring-unavailable">
      <h1>Authoring is not available</h1>
      <p>
        Administrative features are only enabled in a Development environment until authentication is implemented.
        Published posts can still be read as normal.
      </p>
      <Link className="button button--primary" to="/posts">
        Back to posts
      </Link>
    </div>
  );
}
