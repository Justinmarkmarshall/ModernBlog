# Bearer rollout and identity resolution

The API validates interactive access tokens and provisions an internal author on the first
validated API request. ReportOnly also writes these records. Keep local development identities
isolated and use disposable data.

| Bearer__Mode | Where | Effect |
| --- | --- | --- |
| Disabled | Development only (local default) | Skip bearer checks |
| ReportOnly | Development or Testing with a provider | Resolve and enrich without assigning a principal or changing access |
| Enforced | All environments (default outside Development) | Require a valid token and resolved application user for authoring. Preserve ownership checks. |

Unrecognized or disallowed modes fail startup. Enforced without providers denies protected requests.
Public reads and /api/me stay accessible. In Enforced a missing or rejected token also suppresses the
development user on public routes so draft details cannot leak. Health probes do not authenticate.
The capability response describes the internal user. Signing out in ReportOnly leaves the development stand-in active.

## Manual Okta configuration

1. Under Applications create an OIDC Single-Page Application with Authorization Code and PKCE (S256).
   Use a public client without a secret. Disable implicit and client credentials grants.
   For reliable silent renewal, enable rotating refresh tokens for the SPA and include
   `offline_access` in the requested scopes if required by your provider.
   Assign only the test users or group. Copy the client ID.
2. Register exactly `http://localhost:5173/auth/callback` for sign-in and `http://localhost:5173/`
   for sign-out. Add the origin `http://localhost:5173` under Security → API → Trusted Origins
   for CORS and redirect as needed. For hosted builds use the corresponding HTTPS URLs and serve
   the SPA entry point on the callback path. Avoid logging callback query strings.
3. Under Security → API → Authorization Servers use a custom authorization server dedicated to this API.
   The org server issues tokens for Okta. A custom server may require API Access Management.
   Set audience `api://modernblog` (distinct from every OIDC client ID) and RS256 signing.
   Copy the exact issuer including /oauth2/{serverId}. Use /oauth2/default only if configured accordingly.
4. Add a scope named `modernblog.api`. Keep it exclusive to API access tokens. Do not map
   scp or scope into ID tokens. Create an access policy restricted to the SPA and an active rule
   for assigned interactive users, Authorization Code and the requested openid and modernblog.api
   scopes. Check rule priority and remove overlapping grants for this audience and scope.
   Use a short access-token lifetime. The API expects a nonblank sub and the scope in scp or scope.
   JWT headers alone cannot distinguish Okta ID tokens. Audience and access-only scope separation
   are essential. Keep machine grants disabled for this resource.
5. Confirm the issuer's /.well-known/openid-configuration and its HTTPS jwks_uri are reachable
   from the API. ASP.NET caches metadata and requests refresh on unknown keys. Allow overlap during rotation.

See Okta's [PKCE guide](https://developer.okta.com/docs/guides/implement-grant-type/authcodepkce/main/),
[authorization server setup](https://developer.okta.com/docs/guides/customize-authz-server/main/)
and [access token validation](https://developer.okta.com/docs/guides/validate-access-tokens/dotnet/main/).

## Local smoke test

In a PowerShell session from the repo root, substitute the issuer and run the API.

```powershell
$env:Bearer__Mode = 'ReportOnly'
$env:Bearer__Providers__okta__Issuer = 'https://YOUR_DOMAIN/oauth2/default'
$env:Bearer__Providers__okta__Audience = 'api://modernblog'
$env:Bearer__Providers__okta__Scope = 'modernblog.api'
dotnet run --project src/ModernBlog.Api --launch-profile http
```

In a second session substitute the same issuer and the public client ID.

```powershell
$env:VITE_OIDC_AUTHORITY = 'https://YOUR_DOMAIN/oauth2/default'
$env:VITE_OIDC_CLIENT_ID = 'YOUR_SPA_CLIENT_ID'
$env:VITE_OIDC_SCOPE = 'modernblog.api'
npm --prefix src/ModernBlog.Frontend run dev
```

The Vite development server reads these variables on startup. Production uses [runtime JSON](../README.md#runtime-settings). Never use a client secret. Sign in at
http://localhost:5173 and open Drafts. Only redirect transaction state uses session storage.
Tokens live in memory. The SPA renews the access token one minute before expiry.
Without a refresh token it tries the same callback in a hidden frame, which requires
the provider to allow framing and the browser to send the provider session cookie.
A reload or expiry after failed renewal requires signing in again. Sign out redirects to the provider.

Observe meter `ModernBlog.Authentication`, counter `modernblog.authentication.attempts`
with mode, result and reason tags using a .NET metrics listener. Failures also log Mode and Reason.
Check missing_token before login on /api/drafts, success after login, then sign out and repeat.
Restart with Enforced to verify 401 before login and normal ownership checks after login.
Missing credentials on public endpoints are not failures. Never collect Authorization headers or token payloads.

To add another issuer use a new provider key with its own issuer, audience and access-only scope.
For Keycloak configure a dedicated audience mapper, standard flow only, access-token-only scope,
and disable service accounts. Each scheme uses independent discovery and exact issuer comparison.
Machine identities remain outside this rollout.

## Phase 3B identity resolution

For legacy ownership, follow the [offline linking procedure](legacy-author.md) before first sign-in.

Apply the `AddExternalIdentities` migration to the API's SQLite database before rollout.
The API HTTP launch profile already enables `Database:MigrateOnStartup`. For other environments
apply the Core migrations once in a controlled startup with that setting enabled, then return
it to false. Ensure only one instance migrates the database and back it up first.

A validated request in ReportOnly or Enforced looks up the exact case-sensitive `(iss, sub)`
pair in `external_identities`. The first request creates an `application_users` row and its
external identity in one SQLite write transaction. A unique index protects the external key.
Repeat requests update both UTC last-seen timestamps, including on cache hits. Existing posts,
Blazor accounts and development author IDs remain unchanged. No email matching or manual
`Bearer:Mappings` configuration is used. Remove any provisional mapping settings.

- Disabled skips bearer validation, provisioning and enrichment.
- ReportOnly preserves the development author and existing permissions, even when provisioning
  fails. A valid token by itself cannot enable authoring in this mode.
- Enforced uses only the resolved application ID. A missing or invalid token returns 401 on
  protected endpoints. If persistence fails after validation, protected endpoints return 503
  and public requests continue anonymously. A new external author will not see dev-user drafts.

A missing email, verification status or display name triggers optional enrichment. The API uses
the validated scheme's discovered UserInfo endpoint and requires the exact authenticated subject.
It keeps token attributes when available, trims strings, falls back from name to preferred_username
and only applies verification to the corresponding email. Failure leaves the token profile intact.
The profile stays out of the identity tables and public API responses.

Valkey is optional. Cache values contain only the normalized email, verification flag and display
name. Protect the cache as personal data. Versioned keys hash issuer, subject and sorted claims,
including audience, scopes, client and session context, excluding exp, iat, nbf and jti. Cache
failures fall back to UserInfo. The default absolute TTL is 300 seconds. An absent Valkey
connection or nonpositive TTL disables caching. UserInfo defaults to three seconds (range 1–10).
Never collect authorization headers, raw tokens, profile bodies or personal claims in logs.

### Manual Keycloak setup

1. In the modernblog realm, give a disposable test user an email, verification status and name.
   Keep the Phase 3A SPA client, standard flow with PKCE, audience `modernblog-api` and
   access-only scope `modernblog.api`. Keep service accounts disabled.
2. Under **Clients → your SPA → Client scopes**, inspect the assigned email and profile scopes.
   Record existing assignments. Avoid editing shared realm mappers. Create a client scope named
   `modernblog-userinfo` using OpenID Connect and assign it to this SPA as **Default**.
3. In the new scope's **Mappers** tab, copy the built-in email and email verified mappers or
   create the equivalents below. Turn **Add to access token** off and **Add to userinfo** on.
   Keep ID token settings as required by the SPA.

   | Mapper | User property | Claim | JSON type |
   | --- | --- | --- | --- |
   | User Property | email | email | String |
   | User Property | emailVerified | email_verified | boolean |
   | Full name (optional) | — | name | String |

4. Unassign the shared email scope from this SPA if its mappers still emit email in the
   access token. Check other assigned scopes and dedicated mappers for duplicate claims.
   Preserve the subject, API scope and audience mappers. If testing display name fallback,
   also ensure name and preferred_username are absent from the access token.
5. Under **Client scopes → Evaluate**, select the test user and inspect the generated access token
   and UserInfo. Confirm email is absent from the access token, present in UserInfo and the two
   subjects match. Sign out and back in to obtain fresh credentials. The existing SPA requests
   openid, so the default client scope needs no React changes.

See the [Keycloak client scope guide](https://www.keycloak.org/docs/latest/server_admin/index.html#_client_scopes).

### Local acceptance

Start a disposable cache in one PowerShell window.

```powershell
docker run --rm --name modernblog-valkey -p 127.0.0.1:6379:6379 valkey/valkey:8-alpine
```

In another window, run from the repository root. The following settings are local to the session.

```powershell
$env:Bearer__Mode = 'ReportOnly'
$env:Bearer__Providers__Keycloak__Issuer = 'http://localhost:8080/realms/modernblog'
$env:Bearer__Providers__Keycloak__Audience = 'modernblog-api'
$env:Bearer__Providers__Keycloak__Scope = 'modernblog.api'
$env:Bearer__Providers__Keycloak__AllowInsecureLocalhost = 'true'
$env:ConnectionStrings__Valkey = '127.0.0.1:6379'
$env:Bearer__ProfileTtlSeconds = '15'
$env:Development__EnableCurrentUser = 'false'
dotnet run --project src/ModernBlog.Api --launch-profile http
```

For structured debug outcomes set `Logging:LogLevel:ModernBlog.Api.Infrastructure` to `Debug`
in the local API development settings. Restart after changes. Use the existing Phase 3A SPA
with the Keycloak authority and client ID. If Drafts is hidden, inspect authenticated requests to
`/api/me` for resolution outcomes and exercise `GET /api/drafts` with a local API client.

1. In ReportOnly, drafts return 401 with the development user off and 200 with it on, regardless
   of a missing, invalid or valid token. A first validated request produces created, a cache miss
   and UserInfo success. Repeat requests produce resolved and a hit. Confirm last-seen advances.
2. Wait past the TTL and retry. Expect a miss. Stop Valkey and retry. Expect an unavailable
   warning and a UserInfo request with the same access outcome.
3. Change only `$env:Bearer__Mode` to `Enforced` and restart. The same user keeps the internal ID.
   Drafts return 200 with a valid token and 401 with missing, expired or invalid credentials.
   Create a draft and check a second test user cannot see it, even if both share an email.
4. Return to ReportOnly. Use the automated fake issuer for mismatch, timeout, malformed responses,
   database failures and concurrent provisioning. No live provider is required for automated tests.

```powershell
# With a disposable cache running, include the real Valkey test.
$env:MODERNBLOG_TEST_VALKEY = '127.0.0.1:6379'
dotnet test ModernBlog.slnx
```

Without that variable the real Valkey test skips. The in-process cache tests still run.

### Observability

The `ModernBlog.Authentication` meter emits counters with mode and outcome tags. Structured
logs use the same outcomes at Debug for normal operations and Warning for failures.

| Counter | Outcomes |
| --- | --- |
| modernblog.identity.resolution | created, resolved, database_unavailable, persistence_failed, resolution_failed |
| modernblog.identity.userinfo | success, subject_mismatch, missing_subject, malformed_response, timeout, `http_<status>`, discovery_error, transport_error, endpoint_unavailable, untrusted_endpoint, request_failed, enrichment_failed |
| modernblog.identity.profile_cache | disabled, hit, miss, invalid_entry, unavailable, write_failed |

The resolution and userinfo counters have corresponding `.duration` histograms in milliseconds.
