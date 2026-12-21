const dateFormat = new Intl.DateTimeFormat('en-GB', { day: 'numeric', month: 'long', year: 'numeric' });

/** "21 December 2026", matching the Blazor UI's `d MMMM yyyy`. */
export function formatDate(iso: string): string {
  return dateFormat.format(new Date(iso));
}

/** The date readers see: publication date, or creation date for drafts. */
export function displayDate(post: { publishedAtUtc: string | null; createdAtUtc: string }): string {
  return formatDate(post.publishedAtUtc ?? post.createdAtUtc);
}

export function slugify(title: string): string {
  return title
    .normalize('NFKD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '-')
    .replace(/^-+|-+$/g, '')
    .slice(0, 100);
}

/** Mirrors the server's slug rule; the server remains authoritative. */
export const SLUG_PATTERN = /^[A-Za-z0-9]+(?:-[A-Za-z0-9]+)*$/;
