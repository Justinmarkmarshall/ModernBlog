# ModernBlog

A personal blog built with ASP.NET Core (.NET 10), EF Core and SQLite.

The solution is being split into a decoupled **backend API** and **frontend**. Phase 1 added the API alongside the
existing Blazor Server app. Phase 2 (current) adds a **React + TypeScript** frontend that consumes the API. The Blazor app is
**retained** until functional parity is demonstrated and its removal is approved (see [docs/FRONTEND_PARITY.md](docs/FRONTEND_PARITY.md)).

## Solution structure

| Project | Purpose |
|---|---|
| `src/ModernBlog.Core` | Domain and persistence shared by both apps: `Post`, `BlogDbContext`, its migrations, and the Markdown renderer (which sanitises its HTML output). |
| `src/ModernBlog.Api` | **New.** REST API for all blog functionality (controllers, `PostService`, DTOs, error handling, health checks, OpenAPI). |
| `src/ModernBlog.Frontend` | **New.** React + TypeScript SPA (Vite, React Router, TanStack Query). Talks only to the API. See its [README](src/ModernBlog.Frontend/README.md). |
| `src/ModernBlog.Web` | Existing Blazor Server app (Identity UI + blog pages). Temporary: still talks to the database directly. |
| `tests/ModernBlog.UnitTests` | Unit tests: domain, Markdown sanitisation, `PostService`, DTO validation, error handling. |
| `tests/ModernBlog.IntegrationTests` | Integration tests: the API hosted with `WebApplicationFactory` on a real SQLite file, an OpenAPI contract-drift test, plus the Identity tests for the Web app. |
| `src/ModernBlog.Frontend` tests | Vitest + React Testing Library unit tests and Playwright end-to-end tests (see [Tests](#tests)). |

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
applies migrations on startup, enables OpenAPI, and sets `Development:UserId`
(see [Authentication](#authentication)). It deliberately does
not touch the Web app's `app.db`; to share data on purpose, set `ConnectionStrings__DefaultConnection` yourself.
With the Development environment and `Development:EnableOpenApi=true`, the OpenAPI document is served at `/openapi/v1.json`.

| Method | Route | Auth | Description |
|---|---|---|---|
| `GET` | `/api/me` | public | `{ isAuthenticated, canAuthor }` and nothing else (no identity); never cached. Lets clients decide what to *show*. The server still enforces access on every request. |
| `GET` | `/api/posts` | public | Published posts, newest first (summaries, with `canEdit` for the caller). |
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
- **Reserved slugs** `new` and `drafts` (they collide with client routes) are rejected with `400` for new posts and slug changes.
  Posts already stored under them are not modified and stay readable and editable.
- **Responses** never contain author identifiers. `canEdit` (on posts and summaries) tells the caller whether they own the post.
- **Logging** uses `ILogger` message templates; the console logger writes JSON with scopes (trace/span id, request
  path) by default. The `http` launch profile switches to the readable `simple` formatter.

### Authentication

The bearer gate validates API access tokens. Internal identity is resolved through the scoped `ICurrentUser` abstraction
(`src/ModernBlog.Api/Infrastructure/CurrentUser.cs`), whose `UserId` is the internal id stored in `Post.AuthorId`:

- **Development in Disabled or ReportOnly mode, explicitly opted in**: `Development:EnableCurrentUser=true` enables `DevelopmentCurrentUser`,
  which acts as the configured `Development:UserId`. Set it to an existing author's Identity user id
  (e.g. `dotnet user-secrets` or `Development__UserId`) to manage their posts.
- **Enforced** uses the [persisted application identity](docs/bearer.md#phase-3b-identity-resolution) for the validated issuer and subject. Only this identity can author in Enforced mode.
- **Without an eligible user** the caller is anonymous. Authoring endpoints (`[RequireCurrentUser]`) return `401`
  and drafts are never returned: the API **fails closed**. Only reading published posts works.

The HTTP and VS Code profiles supply a user ID. Set `Development:EnableCurrentUser` in `src/ModernBlog.Api/appsettings.Development.json` and restart the API. With `false`, `GET /api/drafts` returns `401` in Disabled and ReportOnly.
The existing Blazor Helm chart sets `ASPNETCORE_ENVIRONMENT=Development`; do not reuse that setting for an API deployment.
The opt-ins reduce accidental exposure but are not authentication, and a Development environment is not production-safe.

The client never supplies an author ID. See [bearer authentication and identity resolution](docs/bearer.md)
for Keycloak and Okta setup, rollout modes, migration and acceptance checks. ReportOnly writes real identity records but leaves permissions unchanged.

### Configuration

| Key | Default | Notes |
|---|---|---|
| `ConnectionStrings:DefaultConnection` | `Data Source=Data/app.db` | Relative to the working directory. Point it at the Web app's SQLite file to share data. |
| `Database:MigrateOnStartup` | `false` | Applies `BlogDbContext` migrations on start. Off by default so the API does not race the Web app for the migration lock; enabled by the dev launch profile and in tests. |
| `Development:EnableCurrentUser` | `false` | Explicitly enables the stand-in identity, only in Development. |
| `Bearer:ProfileTtlSeconds` | 300 | Absolute Valkey TTL. Zero disables caching. |
| `Bearer:UserInfoTimeoutSeconds` | 3 | UserInfo timeout in seconds, limited to 1–10. |
| `ConnectionStrings:Valkey` | unset | Optional profile cache connection. |
| `Development:EnableOpenApi` | `false` | Exposes OpenAPI, only in Development. |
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

**Frontend tests** (from `src/ModernBlog.Frontend`): `npm test` (Vitest, React Testing Library, MSW), `npm run lint`, `npm run typecheck`,
`npm run api:check` and `npm run e2e` (Playwright). Unit tests block every unmocked request, so they cannot reach a real API or database; the
end-to-end runner builds the API, creates a unique temp-directory SQLite database, uses ports different from the everyday dev ports,
never reuses a running server, and deletes everything afterwards. A separate Production-mode API instance proves that authoring is
unreachable (in the UI and directly against the API) outside Development. See the [frontend README](src/ModernBlog.Frontend/README.md).

**API contract:** `src/ModernBlog.Frontend/openapi/openapi.json` is a committed snapshot of the API's OpenAPI document. The .NET test
`OpenApiContractTests` fails if the live API drifts from it, and `npm run api:check` fails if the generated TypeScript types drift from it.
Regenerate after an intentional change: `UPDATE_OPENAPI_SNAPSHOT=1` with that test, then `npm run api:types`.

## Outstanding technical debt

- **Deployment configuration.** Apply the identity migration before rollout. The API is not wired into
  Docker, Helm or CI deployment. Keep the development profile isolated.
- **Author bylines deferred.** Posts store only an internal user id and the API deliberately does not expose it (the Blazor
  UI showed `UserName`, which is often an email). The React UI therefore shows no author. A public author projection (display name)
  is needed first.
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
- **Blazor passkey limit.** Phase 1 reduced the maximum passkeys per account from 100 to 10, following
  [Microsoft's security advisory](https://github.com/advisories/GHSA-47j5-f64q-w7xc). This
  affects the existing Blazor app in production: accounts at or above the limit cannot add another passkey until below it;
  existing passkeys are not deleted.
- **SQLite limits.** One writer, a single replica, and migrations on startup by whichever app starts first.
  `DateTimeOffset` ordering is done in memory. The list endpoint has no paging.
- **Serving the React app is not set up.** In development Vite proxies `/api` (same origin, no CORS). A deployment needs the SPA and API
  behind one origin (e.g. the gateway) or an explicit CORS policy; there is no Docker/Helm/CI-deploy work for either yet.
- **Blazor is retained** and still accesses the database directly. Remove it only after parity is signed off (see
  [docs/FRONTEND_PARITY.md](docs/FRONTEND_PARITY.md)), authentication exists and the deployment is switched over.
- **Frontend tooling pins.** ESLint is on 9.x (`eslint-plugin-react` does not support 10 yet; npm marks 9.39 as no longer supported), TypeScript
  on 5.9 (`typescript-eslint` and `openapi-typescript` do not support 6/7 yet), and the e2e Vite servers use `--bypass-lock` because Vite 8
  refuses two dev servers for one project. Revisit when the ecosystem catches up.
- **Reserved slugs.** Existing posts stored under `new` or `drafts` are unreachable at `/posts/:slug` in both UIs; they were left untouched.
- **Capabilities are advisory.** `GET /api/me` and the React route guards only decide what to show; the API enforces access per request.
- **Container/Helm for the API and the SPA** (images, chart, probes at `/health` and `/health/ready`) are not created; the existing
  Helm chart still deploys only the Blazor app.
- `tests/ModernBlog.UnitTests` previously referenced non-existent `Domain`/`Application` projects; it now references
  `Core` and `Api`.

## Deployment

Rancher Desktop Envoy gateway

helm install modernblog .\helm\modernblog --values .\helm\modernblog\values-dev.yaml -n mb

add modernblog.local to hosts file

### Upgrading an existing deployment

```
helm upgrade modernblog .\helm\modernblog -n mb
```

`image.tag` is `latest` with `pullPolicy: Always`, but the pull only happens when a pod is **created**. `helm upgrade` only recreates the pod when the rendered Deployment changes; if nothing in the chart changed, the existing pod keeps running the old image. Force a new pod (and a fresh pull) with:

```
kubectl rollout restart deployment/modernblog -n mb
kubectl rollout status deployment/modernblog -n mb
```

The Deployment uses the `Recreate` strategy, so the old pod stops before the new one starts (SQLite on a shared PVC). Expect a short outage during a rollout.

### Manual deployment checks

1. **Get the digest from the build.** The `Build and Push` GitHub Actions run (build-and-push stage) prints the digest of the image it pushed to `ghcr.io/justinmarkmarshall/modernblog`. Use that digest, not one from a local build or an older run. For example:

   ```
   sha256:d88f9ad45f7a452e958eb400334a6e8cc17850fcf156c7612db234aabe213ac5
   ```

2. **Compare it with the running pod.**

   ```
   kubectl get pods -n mb -l app.kubernetes.io/name=modernblog
   kubectl get pod <pod-name> -n mb -o jsonpath='{.status.containerStatuses[*].imageID}{"\n"}'
   ```

   The `imageID` should end with the digest from step 1. If it doesn't, the pod is still running an older image. Check the pod's age (`kubectl get pod`) to confirm it was recreated after the build finished, then run `kubectl rollout restart deployment/modernblog -n mb` and check again.

3. **Check the rollout and probes.**

   ```
   kubectl get deployment modernblog -n mb -o jsonpath='{.spec.strategy.type}'   # Recreate
   kubectl describe pod -n mb -l app.kubernetes.io/name=modernblog                # Startup/Liveness/Readiness -> /health
   kubectl get pods -n mb                                                         # 0 restarts
   ```

4. **Check the app.** `/health` should return `200 OK`.

If a pod is stuck on a stale EF Core `__EFMigrationsLock` row, delete that row from the SQLite database on the `modernblog-data` PVC before restarting.
