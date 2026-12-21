import type { ServerSanitisedHtml } from '../api/types';

/**
 * The only component allowed to inject HTML (enforced by an ESLint `react/no-danger` override).
 *
 * It accepts exclusively `ServerSanitisedHtml`, i.e. the `html` field returned by ModernBlog.Api, which
 * the server has already sanitised with an allow-list. Do not add a client-side "sanitiser" or widen the
 * prop type: to render anything else (user input, the raw `markdown` field) use normal JSX text, which
 * React escapes.
 */
export function SafeHtml({ html, className }: { html: ServerSanitisedHtml; className?: string }) {
  return <div className={className} dangerouslySetInnerHTML={{ __html: html }} />;
}
