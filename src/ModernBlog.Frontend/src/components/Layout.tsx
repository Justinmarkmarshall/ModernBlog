import { Link, NavLink, Outlet } from 'react-router';
import { useCapabilities } from '../auth/capabilities';
import { SessionButton } from '../auth/SessionButton';

export function Layout() {
  const { canAuthor } = useCapabilities();

  return (
    <div className="site-shell">
      <header className="site-header">
        <div className="site-header__inner">
          <Link className="site-brand" to="/">
            <span className="site-brand__mark">JM</span>
            <span className="site-brand__text">
              <strong>Justin Marshall</strong>
              <small>Software Developer</small>
            </span>
          </Link>

          <nav className="site-nav" aria-label="Primary">
            <NavLink to="/posts" end>
              Posts
            </NavLink>
            <NavLink to="/about">About</NavLink>
            {canAuthor && (
              <>
                <NavLink to="/posts/drafts">Drafts</NavLink>
                <NavLink to="/admin">Dashboard</NavLink>
              </>
            )}
          </nav>

          <div className="site-actions">
            <SessionButton />
            {canAuthor && (
              <>
                <span className="badge badge--dev" title="Authoring is only available in a Development environment">
                  Development
                </span>
                <Link className="button button--primary" to="/posts/new">
                  New post
                </Link>
              </>
            )}
          </div>
        </div>
      </header>

      <main className="site-main">
        <Outlet />
      </main>

      <footer className="site-footer">
        <div className="site-footer__inner">
          <span>© {new Date().getFullYear()} Justin Marshall</span>
          <span>Built with React and ASP.NET Core</span>
        </div>
      </footer>
    </div>
  );
}
