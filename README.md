# ModernBlog

A personal blog built with ASP.NET Core (.NET 10), EF Core and SQLite.

The React frontend and .NET API deploy independently behind one Gateway. The existing Blazor site
remains active pending an approved cutover. Start with [source development](#source-development),
[container builds](#independent-builds), [Rancher Desktop](#rancher-desktop-acceptance) or
[private deployment](#release-and-private-rke2-prerequisites).

## Solution structure

| Project | Purpose |
|---|---|
| `src/ModernBlog.Core` | Domain and persistence shared by both apps: `Post`, `BlogDbContext`, its migrations, and the Markdown renderer (which sanitises its HTML output). |
| `src/ModernBlog.Api` | REST API for all blog functionality (controllers, `PostService`, DTOs, error handling, health checks, OpenAPI). |
| `src/ModernBlog.Frontend` | React + TypeScript SPA (Vite, React Router, TanStack Query). Talks only to the API. See its [README](src/ModernBlog.Frontend/README.md). |
| `src/ModernBlog.Web` | Existing Blazor Server app (Identity UI + blog pages). Temporary: still talks to the database directly. |
| `tests/ModernBlog.UnitTests` | Unit tests: domain, Markdown sanitisation, `PostService`, DTO validation, error handling. |
| `tests/ModernBlog.IntegrationTests` | Integration tests: the API hosted with `WebApplicationFactory` on a real SQLite file, an OpenAPI contract-drift test, plus the Identity tests for the Web app. |
| `src/ModernBlog.Frontend` tests | Vitest + React Testing Library unit tests and Playwright end-to-end tests (see [Tests](#tests)). |

Each deployable modern project owns its Dockerfile and helm/ chart. Core owns the posts and
external identity schema. Web owns ASP.NET Identity. The contexts can share a SQLite schema
during migration. Use separate databases for independent deployments. ModernBlog.slnx keeps
the .NET projects and root tests together for builds, CI and IDE navigation. Shared deployment
examples live in deploy/, operational guides in docs/ and pipelines in .github/workflows/.

## Source development

Use .NET 10 and Node 22. Run the API command below and start the SPA in another terminal.

```powershell
npm --prefix src/ModernBlog.Frontend ci
npm --prefix src/ModernBlog.Frontend run dev
```

Open http://localhost:5173. Vite proxies /api to port 5280. The VS Code full-stack launch
profile also supports this workflow. For optional sign-in set VITE_OIDC_AUTHORITY,
VITE_OIDC_CLIENT_ID and VITE_OIDC_SCOPE in the ignored frontend .env.development.local.
Use the callback http://localhost:5173/auth/callback. See [authentication](docs/bearer.md).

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

## Deployment

The React SPA and API ship as two independent releases. Browser requests use one origin.
Two Gateway API v1 HTTPRoutes share a hostname and listener. The more specific `/api`
PathPrefix goes to the API unchanged. The root prefix serves the SPA, including direct
navigation to `/posts/...` and `/auth/callback`. Kubernetes probes reach the containers
directly on port 8080. No CORS or browser-facing backend URL is required.

The root [Dockerfile](Dockerfile), [Blazor chart](helm/modernblog) and
[legacy workflow](.github/workflows/build-push-fixed.yml) remain responsible for the
current site. Keep its namespace, routes, database and image separate until an approved
cutover. No modern release deploys automatically.

### Independent builds

Use Docker BuildKit, Helm 3.18+ or 4, .NET 10 and Node 22. Run each block from the indicated
directory. The API uses the repository root as context to include its Core reference via
a Dockerfile-specific allowlist. The frontend context is local and excludes environment files.
Both final images run as non-root, listen on 8080 and contain no SDK or test runtime.

From **src/ModernBlog.Api**

```powershell
docker build -f Dockerfile -t modernblog-api:phase3d ../..
helm lint helm
helm template modernblog-api helm -f ../../deploy/local/api.yaml
helm package helm --destination $env:TEMP --version 0.1.0-local --app-version phase3d
```

From **src/ModernBlog.Frontend**

```powershell
docker build -t modernblog-frontend:phase3d .
helm lint helm
helm template modernblog-frontend helm -f ../../deploy/local/frontend.yaml
helm package helm --destination $env:TEMP --version 0.1.0-local --app-version phase3d
```

For subsequent builds use a fresh tag and override `image.tag` during upgrades. Local
overlays use `Never` to avoid accidental registry pulls. With Rancher Desktop Moby, use
the same Docker engine as the Kubernetes node. Check `docker context show`, `docker image ls`
and `kubectl --context rancher-desktop get nodes -o wide`. With containerd, build directly
with `nerdctl --namespace k8s.io build` using the same arguments or transfer each image
using `docker save -o image.tar IMAGE` and `nerdctl --namespace k8s.io load -i image.tar`.

### Runtime settings

See [API values](src/ModernBlog.Api/helm/values.yaml), [frontend values](src/ModernBlog.Frontend/helm/values.yaml)
and the [OIDC guide](docs/bearer.md). Both charts accept image repository, tag, digest,
pull policy, pull secrets, resources, Service type/port and optional Gateway name, namespace,
listener and hostname. A digest takes precedence over the tag. Set the same route parameters
on both charts. Give each release a distinct DNS-compatible name. The API has one replica,
Recreate updates and a persistent writable /app/Data directory. The SPA can scale independently.

| Helm setting | Behaviour |
|---|---|
| API `environment`, `bearer.mode` | Production defaults to Enforced. Testing permits ReportOnly with an enabled provider or Enforced. No Development, Disabled or impersonation settings in the charts. Disabled remains available in local Development source runs. |
| `bearer.providers.<name>` | Set enabled, exact HTTPS issuer, audience and required scope. These become `Bearer__Providers__<name>__*`. Empty defaults deny protected access. Use different names for independent OIDC providers. |
| `bearer.userInfoTimeoutSeconds`, `bearer.profileTtlSeconds` | Optional profile lookup timeout and absolute cache TTL. Neither controls bearer validation. |
| `valkey.secretName`, `valkey.secretKey` | Existing namespace Secret for `ConnectionStrings__Valkey`. Omit for no cache. Use TLS and credentials in private environments. |
| `database.file`, `database.storageClass`, `database.size`, `database.existingClaim` | SQLite basename in /app/Data becomes `ConnectionStrings__DefaultConnection`. A supplied claim replaces automatic PVC creation. Backing storage must support SQLite locks, fsGroup 1654 and RWO. |
| `database.migrateOnStartup` | Maps to `Database__MigrateOnStartup`, off by default. Enable once on a fresh PVC. Follow the offline procedure for a legacy database. |
| `logging.default`, `logging.identity` | Set the default and ModernBlog.Api.Infrastructure log levels. Debug shows sanitized identity outcomes. Never capture tokens, callback queries or personal claims. |
| `trustedCAConfigMap` | Optional public PEM trust bundle in ca.crt for the API. Include all required roots. Provide the same trust separately to browsers. Restart the API on trust or Secret changes. |
| Frontend `oidc` | Empty object for anonymous browsing or exactly `authority`, `clientId` and `scope`. Public values only. Never add client secrets or tokens. |

Production loads `/runtime-config.json` from the chart ConfigMap before initializing the OIDC
session. NGINX sends no-store and a checksum rolls the pods on upgrades. Reload the page
to use new settings. The built-in file is `{}`. Unreadable or malformed configuration disables
sign-in with a generic warning and public browsing remains available. Deployed builds ignore
Vite OIDC settings. Vite development uses only local variables. The client adds openid once
and retains PKCE and memory-only tokens. Build arguments and per-environment bundles require
image rebuilds. Startup templating adds a writable generation step. The mounted JSON approach
keeps a single immutable image and permits a read-only root filesystem.

### Rancher Desktop acceptance

Use a dedicated namespace in an isolated local cluster. The examples assume the installed
Traefik Gateway `kube-system/traefik-gateway` has a `web` HTTP listener accepting routes
from the new namespace on host port 80. Check `kubectl --context rancher-desktop get gateway -A`
and adjust both local gateway entries if needed. Chrome treats *.localhost as loopback.
The application origin is `http://modernblog.localhost`. For ordinary DNS names use HTTPS.
The legacy site keeps its existing hostname.

Build both components as above. From the repository root, with OpenSSL 3, PowerShell,
Chrome, kubectl and the frontend npm dependencies installed, create the disposable fixture.
It creates random test credentials in Kubernetes Secrets, a seven-day TLS certificate,
a Keycloak realm with writer and reader users and a separate password-protected Valkey.
These services are test infrastructure outside the application charts. Never use these
settings for a real site. Use a fresh namespace for a new run.

```powershell
kubectl --context rancher-desktop create namespace modernblog-3d
$k = @('--context','rancher-desktop','-n','modernblog-3d')
$h = @('--kube-context','rancher-desktop','-n','modernblog-3d')
./deploy/local/setup.ps1
kubectl @k rollout status deploy/test-keycloak --timeout=5m
kubectl @k rollout status deploy/test-valkey
kubectl @k port-forward service/test-keycloak 18443:18443
```

Leave that process running. In a second shell at the repo root, set the following variables.
The local testing-only host alias resolves the same issuer DNS name to the Keycloak Service
inside the pod. Chrome reaches it through the loopback tunnel. The test browser pins only
the generated certificate's public key. For manual use trust that certificate in a disposable
browser profile. Do not bypass API certificate checks. Recompute the alias if the Service
is recreated and restart port-forward after Keycloak replacement.

```powershell
$k = @('--context','rancher-desktop','-n','modernblog-3d')
$h = @('--kube-context','rancher-desktop','-n','modernblog-3d')
$ip = kubectl @k get svc test-keycloak -o jsonpath='{.spec.clusterIP}'
$aliasValue = "testingHostAliases[0].ip=$ip,testingHostAliases[0].hostnames[0]=id.localhost"
$api = @('upgrade','--install','modernblog-api','src/ModernBlog.Api/helm') + $h + @('-f','deploy/local/api.yaml','--set-string',$aliasValue,'--wait','--timeout','5m')
helm @api --set database.migrateOnStartup=true
# After successful initialization, turn automatic migration back off
helm @api
helm upgrade --install modernblog-frontend src/ModernBlog.Frontend/helm @h -f deploy/local/frontend.yaml --wait
kubectl @k get pods,pvc,httproute
node deploy/local/acceptance.mjs report
kubectl @k logs deploy/modernblog-api | Select-String 'modernblog.identity'
helm @api -f deploy/local/enforced.yaml
node deploy/local/acceptance.mjs enforced
```

ReportOnly should return 401 for drafts even after successful login. Check created/resolved,
UserInfo success, cache miss then hit. Enforced should permit the owner to create and publish,
hide drafts from the other account, allow anonymous reads and reject missing, invalid and
expired tokens. The script waits through expiry and clock skew (about two minutes). Keep the
printed `fixture-...` slug. A changed session may intentionally miss the cache.

```powershell
kubectl @k rollout restart deploy/modernblog-api
kubectl @k rollout status deploy/modernblog-api
$slug = Read-Host 'Published fixture slug'
node deploy/local/acceptance.mjs persisted $slug
kubectl @k scale deploy/test-valkey --replicas=0
kubectl @k wait --for=delete pod -l app=test-valkey --timeout=90s
try { node deploy/local/acceptance.mjs outage } finally { kubectl @k scale deploy/test-valkey --replicas=1 }
kubectl @k logs deploy/modernblog-api | Select-String 'unavailable|write_failed|userinfo'
```

Confirm public read and author unpublish/republish after restart, plus successful authoring
during cache failure. To test configuration rotation, upgrade the frontend with another
registered public client ID using `--set oidc.clientId=...`. Check runtime-config.json and the
unchanged image digest, then restore the original values. To retire the sandbox, stop the tunnel,
back up any data to keep and delete only the disposable modernblog-3d namespace. Namespace
deletion destroys the fixture, Secrets and local PVC even with Helm's keep annotation.

### Release and private RKE2 prerequisites

[CI](.github/workflows/frontend-ci.yml) tests source, builds both linux/amd64 images, checks
chart schemas, renders local and production values, and packages both charts. PR jobs upload
two loadable image archives and two Helm packages to GitHub Actions. Use `docker load -i`
on each extracted tar. The PR version identifies the tested merge ref. PR jobs never push
to GHCR. On master the matrix publishes ghcr.io/justinmarkmarshall/modernblog-api and
modernblog-frontend and matching OCI charts under ghcr.io/justinmarkmarshall/charts.
The chart version, appVersion and image tag are `0.1.0-commit-<full Git SHA>`. Mutable aliases
are for discovery only. Use the exact version or an image digest and verify the source revision.
The separate Blazor workflow continues unchanged. No job runs helm upgrade.

Before any approved cutover, adapt [API](deploy/production/api.yaml) and
[SPA](deploy/production/frontend.yaml) examples. Replace placeholder DNS, verify GHCR access
and pull Secrets, an Envoy Gateway HTTPS listener with matching namespace permissions, DNS
and trusted certificates, a separate migrated claim, backups and optional Valkey Secret.
Configure a public Authorization Code client with PKCE S256, exact redirect
`https://<blog-host>/auth/callback`, logout `https://<blog-host>/` and exact web origin.
Configure the API audience, scope, subject and UserInfo mappers per [the provider guide](docs/bearer.md).
The issuer must match discovery and token iss exactly. Confirm discovery, JWKS and UserInfo
are reachable from the pod, and browser access to the issuer uses that same URL. Internal
service DNS over HTTP is unsupported. Production cannot use ReportOnly. Stage on Testing first.

Before opening production traffic, compare the rendered frontend authority and API issuer with
the exact discovery issuer and validated token issuer. Open the HTTPS discovery URL in a
browser and fetch it again from the API pod's network with the production trust bundle.
Verify certificate chain, hostname and DNS on both paths, without certificate overrides.
Check JWKS retrieval and complete a real PKCE login that requires UserInfo. Confirm the
API logs show successful resolution and enrichment. Local certificate pins, test aliases
and port forwarding are excluded from the production procedure.

### Storage, troubleshooting and rollback

- Follow [the offline migration and rollback runbook](docs/legacy-author.md) for a consistent
  SQLite backup, AddExternalIdentities migration, dry run, conflict handling and approved
  association of the legacy author. Never point the test release at Blazor storage.
- Check `kubectl describe httproute` for Accepted and ResolvedRefs, matching listeners and
  namespaces. HTML on API calls indicates misrouting. 503 can mean missing ready endpoints
  or failed identity persistence. Check PVC events, mount permissions and migration logs.
  API probes use /health and /health/ready. Frontend probes check index and runtime settings.
- If login fails, check the issuer, registered callback, audience, scope and sub, then inspect
  sanitized API outcomes. A Valkey outage should degrade enrichment performance only.
- Use `helm history` and `helm rollback RELEASE REVISION --wait` with explicit context and
  namespace for compatible revisions. The API must retain its original PVC. A kept claim can
  be attached with database.existingClaim after uninstall. Keep writers stopped for schema
  rollback and restore the verified snapshot. Never delete a live migration lock.
