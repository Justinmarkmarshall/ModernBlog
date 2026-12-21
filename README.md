# ModernBlog

A personal blog built with ASP.NET Core (.NET 10), EF Core and SQLite.

The solution is being split into a decoupled **backend API** and **frontend**. Phase 1 (current) adds the API
alongside the existing Blazor Server app, which keeps working unchanged until its replacement is ready.

## Solution structure

| Project | Purpose |
|---|---|
| `src/ModernBlog.Core` | Domain and persistence shared by both apps: `Post`, `BlogDbContext`, its migrations, and the Markdown renderer (which sanitises its HTML output). |
| `src/ModernBlog.Api` | **New.** REST API for all blog functionality (controllers, `PostService`, DTOs, error handling, health checks, OpenAPI). |
| `src/ModernBlog.Web` | Existing Blazor Server app (Identity UI + blog pages). Temporary: still talks to the database directly. |
| `tests/ModernBlog.UnitTests` | Unit tests: domain, Markdown sanitisation, `PostService`, DTO validation, error handling. |
| `tests/ModernBlog.IntegrationTests` | Integration tests: the API hosted with `WebApplicationFactory` on a real SQLite file, plus the Identity tests for the Web app. |

There are two DbContexts: `ApplicationDbContext` (Identity, in `Web`) and `BlogDbContext` (posts, in `Core`).
Both use `ConnectionStrings:DefaultConnection`, i.e. **one SQLite file** shared by the Web app and the API. The
database schema and migrations were not changed by the API work.

Blog workflow: an author creates a draft, publishes it, and it is served at `/posts/{slug}` (Blazor) or
`GET /api/posts/{slug}` (API). Markdown is rendered to sanitised HTML.

## API

Run it (from the repo root):

```powershell
dotnet run --project src/ModernBlog.Api --launch-profile http   # http://localhost:5280
```

The `http` launch profile uses the API's **own** database (`src/ModernBlog.Api/Data/api-dev.db`, git-ignored),
applies migrations on startup and sets `Development:UserId` (see [Authentication](#authentication-phase-1)). It deliberately does
not touch the Web app's `app.db`; to share data on purpose, set `ConnectionStrings__DefaultConnection` yourself.
In Development, the OpenAPI document is served at `/openapi/v1.json`.

| Method | Route | Auth | Description |
|---|---|---|---|
| `GET` | `/api/posts` | public | Published posts, newest first (summaries). |
| `GET` | `/api/posts/{slug}` | public / author | A post with Markdown and sanitised `html`. Drafts are returned only to their author, otherwise `404`. |
| `GET` | `/api/drafts` | required | The current user's drafts. |
| `POST` | `/api/posts` | required | Create a post (draft unless `publish: true`). `201` + `Location`. |
| `PUT` | `/api/posts/{slug}` | required, author | Replace content; the slug may change. |
| `POST` | `/api/posts/{slug}/publish` | required, author | Publish (idempotent). |
| `POST` | `/api/posts/{slug}/unpublish` | required, author | Return to draft. |
| `DELETE` | `/api/posts/{slug}` | required, author | Delete. `204`. |
| `POST` | `/api/markdown/preview` | required | Render Markdown to sanitised HTML for the editor. |
| `GET` | `/health` | public | Liveness. No dependency checks, so a locked DB never triggers a restart. |
| `GET` | `/health/ready` | public | Readiness. Checks the database connection. |

Conventions:

- **Errors** are RFC 9457 `application/problem+json` with a `traceId`: `400` validation (field errors), `401`
  authentication required, `403` not the author of a published post, `404` not found (also used to hide other
  users' drafts), `409` slug already in use (`slug` extension member), `500` without internal details.
- **Slugs** are letters, digits and single hyphens, stored lowercase, and unique (case-insensitive). Conflicts return
  `409` both from a pre-check and when a concurrent request loses the race on the unique index.
- **Responses** never contain author identifiers. `canEdit` tells the caller whether they own the post.
- **Logging** uses `ILogger` message templates; the console logger writes JSON with scopes (trace/span id, request
  path) by default. The `http` launch profile switches to the readable `simple` formatter.

### Authentication (Phase 1)

Authentication is **not implemented yet**. Identity is resolved through the scoped `ICurrentUser` abstraction
(`src/ModernBlog.Api/Infrastructure/CurrentUser.cs`), whose `UserId` is the internal id stored in `Post.AuthorId`:

- **Development**: `DevelopmentCurrentUser` acts as the user in configuration `Development:UserId`. Set it to the Identity
  user id of an existing author (e.g. `dotnet user-secrets` or `Development__UserId`) to manage their posts.
- **Every other environment**: `AnonymousCurrentUser`. Authoring endpoints (`[RequireCurrentUser]`) return `401`
  and drafts are never returned: the API **fails closed**. Only reading published posts works.

The client never states who it is (no `authorId` in any request). A later phase will add a JWT-bearer implementation that
maps the token's issuer/subject to the internal user id; controllers and `PostService` will not change.

### Configuration

| Key | Default | Notes |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | `Data Source=Data/app.db` | Relative to the working directory. Point it at the Web app's SQLite file to share data. |
| `Database:MigrateOnStartup` | `false` | Applies `BlogDbContext` migrations on start. Off by default so the API does not race the Web app for the migration lock; enabled by the dev launch profile and in tests. |
| `Development:UserId` | unset | Development only; see above. |

## Tests

```powershell
dotnet test ModernBlog.slnx
```

**Tests never use a developer database.** API integration tests build their host with a unique database file in the OS temp
directory, injected as the highest-precedence configuration source (so an ambient `ConnectionStrings__DefaultConnection` cannot
redirect them), and the host refuses to start if the resolved path is outside the temp directory. Unit tests use in-memory SQLite.

For an end-to-end check of a running API, use the smoke script. It builds the API, runs it on a throw-away temp database with the
launch profile bypassed, exercises the main flows and cleans up:

```powershell
./scripts/smoke-api.ps1
```

## Outstanding technical debt

- **No authentication or authorisation yet.** Outside Development all authoring is disabled. The API is not wired into
  Docker, Helm or CI deployment; do not expose it publicly until the JWT phase lands.
- **Author display names.** Posts store only an internal user id and the API deliberately does not expose it (the Blazor
  UI showed `UserName`, which is often an email). A public author projection (display name) is needed before the new
  frontend can show bylines.
- **Sanitiser side effects.** HTML is now sanitised in `ModernBlog.Core`, so the Blazor pages also benefit. This
  strips scripts, event handlers, unsafe URL schemes, forms and `name`/non-Markdown `class`/`style` attributes, and removes raw
  `<iframe>`/embed HTML from old posts. Heading and footnote anchors work, but every `id` is namespaced with `md-` (e.g.
  `#md-my-heading`) to prevent DOM clobbering, and in-page `#links` are rewritten to match. Links to ids outside the post
  content (e.g. `#top`) no longer work.
- **Schema/connection oddities left untouched** (to preserve data): posts share `app.db` with Identity, and
  `ConnectionStrings:BlogConnection` (Helm, docker-compose) is never read. This README previously said PostgreSQL, but
  the app runs on SQLite.
- **Dependency hygiene.** `dotnet list package --vulnerable --include-transitive` is clean. ASP.NET Core/EF packages are on 10.0.16
  (fixes GHSA-47j5-f64q-w7xc), the native SQLite engine is pinned to `SQLitePCLRaw.lib.e_sqlite3` 2.1.14 (CVE-2025-6965; a test asserts
  SQLite >= 3.50.2), and `Microsoft.OpenApi` comes in at the patched 2.13.0. The Docker/CI runtime must also be 10.0.16 or later.
- **SQLite limits.** One writer, a single replica, and migrations on startup by whichever app starts first.
  `DateTimeOffset` ordering is done in memory. The list endpoint has no paging.
- **No CORS policy yet.** Add one when the separate frontend is introduced.
- **Blazor still accesses the database directly** and contains duplicated logic. It will be replaced by a frontend that
  calls this API.
- **Container/Helm for the API** (image, chart, probes at `/health` and `/health/ready`) is not created.
- `tests/ModernBlog.UnitTests` previously referenced non-existent `Domain`/`Application` projects; it now references
  `Core` and `Api`.

## Deployment

Rancher Desktop Envoy gateway

helm install modernblog .\helm\modernblog --values .\helm\modernblog\values-dev.yaml -n mb

add modernblog.local to hosts file