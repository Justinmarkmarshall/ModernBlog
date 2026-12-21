# ModernBlog.Frontend

React + TypeScript single-page app for ModernBlog, replacing the Blazor UI (`../ModernBlog.Web`, retained for now).
It only talks to `ModernBlog.Api` over `/api`.

**Stack:** Vite · React 19 · TypeScript (strict) · React Router · TanStack Query · Vitest + React Testing Library + MSW · Playwright

## Run it

```powershell
# from the repo root: VS Code → Run and Debug → "Full stack: API + React"   (API :5280 + Vite :5173 + Chrome)

# or by hand, in two terminals
dotnet run --project src/ModernBlog.Api --launch-profile http
cd src/ModernBlog.Frontend; npm install; npm run dev        # http://localhost:5173
```

Vite proxies `/api` to the API (`API_PROXY_TARGET`, default `http://localhost:5280`), so there is no CORS to configure in development.
The local API launch profile explicitly enables a Development-only stand-in identity (`Development__EnableCurrentUser=true`
and `Development__UserId`), which unlocks the authoring UI. Without the opt-in or outside Development, authoring is disabled.

## Scripts

| Script | What it does |
|---|---|
| `npm run dev` / `build` / `preview` | Vite |
| `npm run lint` / `typecheck` | ESLint (incl. `react/no-danger`) / `tsc --noEmit` |
| `npm test` | Vitest unit tests. Every request must be mocked: unmatched requests are blocked, so they can never reach a real API or database |
| `npm run api:types` | Regenerate `src/api/schema.d.ts` from `openapi/openapi.json` |
| `npm run api:check` | Fail if `schema.d.ts` is out of date with the snapshot |
| `npm run e2e` | Playwright against an isolated temp-directory database (see below). Needs Chrome, or `npm run e2e:install` for bundled Chromium |

## API contract

`openapi/openapi.json` is a committed snapshot of the API's OpenAPI document; the TypeScript types are generated from it.
Two checks keep the chain honest: the .NET test `OpenApiContractTests` fails if the live API document differs from the snapshot,
and `npm run api:check` fails if `schema.d.ts` differs from the snapshot. After an intentional API change:

```powershell
$env:UPDATE_OPENAPI_SNAPSHOT=1; dotnet test --filter OpenApiContractTests   # from the repo root
cd src/ModernBlog.Frontend; npm run api:types
```

## Security model (read before changing anything auth-related)

- **The API is the only authority.** Route guards (`AuthoringGate`) and `GET /api/me` capabilities only decide what is *shown*. They are
  re-checked on every mount and focus, never persisted, and any `401` re-validates them. Authoring requests are never pre-empted by the client.
- **No identity from the browser:** no author/user ids and no identity headers. `api/client.ts` can attach `Authorization: Bearer …`
  when a token provider is registered via `setAccessTokenProvider`; nothing registers one yet.
- **HTML:** the only HTML sink is `components/SafeHtml.tsx`, which accepts only the branded `ServerSanitisedHtml` type that comes from the
  API's `html` fields (sanitised server-side). ESLint and a unit test forbid injecting HTML anywhere else. Never render `markdown` as HTML.
- **No browser storage** of identity or capabilities (ESLint + unit test).

## End-to-end tests

`npm run e2e` builds the API, creates a unique directory under the OS temp folder, starts a Development API (`:5290`), a Production-mode
API (`:5291`) and two Vite servers (`:5174`, `:5175`) against that one throw-away SQLite file, runs the specs, then deletes the directory.
`playwright.config.ts` refuses to run outside the temp folder and never reuses an already-running server.

- `*.dev.spec.ts`: the full authoring workflow in a Development environment.
- `*.prod.spec.ts`: public browsing, and proof that authoring is unreachable (UI and API) outside Development.
