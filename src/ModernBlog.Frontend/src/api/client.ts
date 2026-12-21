/**
 * The single place the browser talks HTTP to ModernBlog.Api.
 *
 * Identity: this client deliberately sends no identity of its own - no user id, no author id and no
 * custom identity headers. Who the caller is is decided entirely by the server (today a development-only
 * stand-in; later a bearer token). To prepare for that, `setAccessTokenProvider` lets a future
 * authentication layer supply a token that is sent as `Authorization: Bearer <token>`. Nothing registers
 * a provider yet, so no Authorization header is sent.
 */

export type AccessTokenProvider = () => string | null | Promise<string | null>;

let accessTokenProvider: AccessTokenProvider = () => null;

export function setAccessTokenProvider(provider: AccessTokenProvider): void {
  accessTokenProvider = provider;
}

const API_BASE = '/api';

interface ProblemBody {
  title?: string;
  detail?: string;
  status?: number;
  traceId?: string;
  errors?: Record<string, string[]>;
  [extension: string]: unknown;
}

/** An error response from the API (RFC 9457 problem details), or a transport failure (`status` 0). */
export class ApiError extends Error {
  readonly status: number;
  readonly title: string;
  readonly detail: string | undefined;
  readonly traceId: string | undefined;
  /** Field-level validation messages, keyed by property name as the server reports them (e.g. "Slug"). */
  readonly fieldErrors: Record<string, string[]>;
  readonly extensions: Record<string, unknown>;

  constructor(status: number, title: string, detail?: string, problem?: ProblemBody) {
    super(detail ?? title);
    this.name = 'ApiError';
    this.status = status;
    this.title = title;
    this.detail = detail;
    this.traceId = problem?.traceId;
    this.fieldErrors = problem?.errors ?? {};
    this.extensions = problem ?? {};
  }

  get isUnauthorized(): boolean {
    return this.status === 401;
  }

  get isNotFound(): boolean {
    return this.status === 404;
  }

  /** A message suitable for showing to a user. */
  get userMessage(): string {
    if (this.status === 0) return 'Could not reach the server. Check your connection and try again.';
    if (this.status >= 500) return 'The server hit an unexpected error. Please try again.';
    return this.detail ?? this.title;
  }
}

export interface RequestOptions {
  body?: unknown;
  signal?: AbortSignal;
}

export async function request<T>(method: 'GET' | 'POST' | 'PUT' | 'DELETE', path: string, options: RequestOptions = {}): Promise<T> {
  const headers: Record<string, string> = { Accept: 'application/json' };

  if (options.body !== undefined) {
    headers['Content-Type'] = 'application/json';
  }

  const token = await accessTokenProvider();
  if (token) {
    headers.Authorization = `Bearer ${token}`;
  }

  let response: Response;
  try {
    response = await fetch(new URL(`${API_BASE}${path}`, window.location.origin), {
      method,
      headers,
      body: options.body === undefined ? undefined : JSON.stringify(options.body),
      signal: options.signal ?? null,
    });
  } catch (error) {
    // Checked by name so it works across realms (browsers, jsdom, Node).
    if (error instanceof Error && error.name === 'AbortError') throw error;
    throw new ApiError(0, 'Network error');
  }

  if (!response.ok) {
    throw await toApiError(response);
  }

  if (response.status === 204) {
    return undefined as T;
  }

  return (await response.json()) as T;
}

async function toApiError(response: Response): Promise<ApiError> {
  let problem: ProblemBody | undefined;
  try {
    if ((response.headers.get('content-type') ?? '').includes('json')) {
      problem = (await response.json()) as ProblemBody;
    }
  } catch {
    // Not a parseable problem document; fall back to the status text below.
  }

  return new ApiError(
    response.status,
    problem?.title ?? (response.statusText || `HTTP ${response.status}`),
    problem?.detail,
    problem,
  );
}

/** Path segment for a slug. */
export const slugPath = (slug: string): string => encodeURIComponent(slug);
