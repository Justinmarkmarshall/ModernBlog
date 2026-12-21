# Blazor → React feature parity

The Blazor app (`src/ModernBlog.Web`) is **retained** until parity is demonstrated and removal is approved.
The React app (`src/ModernBlog.Frontend`) keeps the same URLs. Identity pages stay in Blazor until the authentication phase.

| Blazor route / feature | React route | Status | Verified by |
|---|---|---|---|
| `/` home (about) | `/` and `/about` (Blazor's `/about` nav link was a 404) | ✅ | e2e `public.prod` |
| `/posts` public listing | `/posts` | ✅ loading / empty / error states | unit `public.test`, e2e |
| `/posts/{slug}` post view | `/posts/:slug` | ✅ server-sanitised HTML; drafts visible to author only | unit, e2e |
| Author byline on cards and posts | – | ⏸ **Deferred by decision**: bylines will use a public author profile, not Identity usernames/emails | – |
| `/posts/new` create (+ publish immediately) | `/posts/new` | ✅ validation, server errors, slug auto-fill | unit `authoring.test`, e2e `authoring.dev` |
| `/posts/{slug}/edit` edit (+ publish toggle) | `/posts/:slug/edit` | ✅ Save / Publish / Return to draft / Delete. Excerpt and SEO fields round-trip so saving never wipes them (the old page dropped them) | unit, e2e |
| Markdown live preview (edit page) | editor right-hand pane | ✅ rendered by the API, debounced | unit, e2e |
| `/posts/drafts` drafts list + delete | `/posts/drafts` | ✅ also Edit / Preview / Publish. (Blazor's "Preview" link 404'd for drafts; it works now) | unit, e2e |
| Delete post (post page) | post page | ✅ accessible confirmation dialog | unit, e2e |
| – | `/admin` dashboard | ➕ new: counts, drafts, published; publish / unpublish / delete | unit, e2e |
| `/not-found` | `*` and `/not-found` | ✅ | unit, e2e |
| Header, brand, footer, responsive layout | `Layout` | ✅ `app.css` ported verbatim; verified at phone width | e2e |
| Login / Register / Logout / Manage account | stays in Blazor | ⏳ authentication phase | – |
| `/admin/account-requests` (administrator approvals) | stays in Blazor | ⏳ authentication phase | – |
| Counter, Weather, Auth demo pages | not migrated | – template leftovers | – |

## Behaviour that intentionally differs

- **Authoring availability** is decided by the server (`GET /api/me`). Outside Development the API has no identity, so the React
  UI hides authoring and the API returns `401` for every authoring request. Blazor's cookie login is not used by the React app.
- **No identity from the browser.** The client sends no user or author ids; the API decides who the caller is.
- **Anchors** in post content are namespaced `md-…` (see the README's technical debt notes).
- **Reserved slugs** `new` and `drafts` cannot be used for new posts or slug changes. Existing posts stored under those slugs are
  unchanged but unreachable at `/posts/:slug`, exactly as in Blazor.

## Removing Blazor

Not started. Suggested checklist once approved: React deployed behind the same gateway (same-origin `/api`), authentication
implemented, bylines delivered, then remove `ModernBlog.Web` and its tests and update Docker/Helm/CI.
