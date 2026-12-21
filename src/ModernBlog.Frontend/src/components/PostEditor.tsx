import { useState, type FormEvent, type ReactNode } from 'react';
import { ApiError } from '../api/client';
import { useMarkdownPreview } from '../api/hooks';
import { SLUG_PATTERN, slugify } from '../lib/format';
import { SafeHtml } from './SafeHtml';

export interface EditorValues {
  title: string;
  slug: string;
  markdown: string;
  excerpt: string;
  seoTitle: string;
  seoDescription: string;
}

type FieldName = keyof EditorValues;

interface PostEditorProps {
  mode: 'create' | 'edit';
  initial?: Partial<EditorValues>;
  heading: string;
  description: string;
  submitLabel: string;
  isSaving: boolean;
  /** Error from the last save attempt; server field errors are shown beside their fields. */
  error: unknown;
  onSubmit: (values: EditorValues, publishNow: boolean) => void;
  onCancel: () => void;
  /** Extra buttons (publish / return to draft / delete) shown with the form actions. */
  extraActions?: ReactNode;
}

const LIMITS = { title: 200, slug: 220, seoTitle: 70, seoDescription: 160 } as const;

// The server reports property names in PascalCase ("Slug"); map them onto form fields.
const toFieldName = (serverName: string): FieldName | null => {
  const key = serverName.charAt(0).toLowerCase() + serverName.slice(1);
  return ['title', 'slug', 'markdown', 'excerpt', 'seoTitle', 'seoDescription'].includes(key) ? (key as FieldName) : null;
};

function validate(values: EditorValues): Partial<Record<FieldName, string>> {
  const errors: Partial<Record<FieldName, string>> = {};
  if (!values.title.trim()) errors.title = 'Title is required.';
  else if (values.title.length > LIMITS.title) errors.title = `Title must be at most ${LIMITS.title} characters.`;

  if (!values.slug.trim()) errors.slug = 'Slug is required.';
  else if (!SLUG_PATTERN.test(values.slug.trim())) errors.slug = 'Use letters, digits and single hyphens only.';
  else if (values.slug.length > LIMITS.slug) errors.slug = `Slug must be at most ${LIMITS.slug} characters.`;

  if (!values.markdown.trim()) errors.markdown = 'Content is required.';
  if (values.seoTitle.length > LIMITS.seoTitle) errors.seoTitle = `At most ${LIMITS.seoTitle} characters.`;
  if (values.seoDescription.length > LIMITS.seoDescription) errors.seoDescription = `At most ${LIMITS.seoDescription} characters.`;
  return errors;
}

export function PostEditor({ mode, initial, heading, description, submitLabel, isSaving, error, onSubmit, onCancel, extraActions }: PostEditorProps) {
  const [values, setValues] = useState<EditorValues>({
    title: initial?.title ?? '',
    slug: initial?.slug ?? '',
    markdown: initial?.markdown ?? '',
    excerpt: initial?.excerpt ?? '',
    seoTitle: initial?.seoTitle ?? '',
    seoDescription: initial?.seoDescription ?? '',
  });
  const [slugTouched, setSlugTouched] = useState(mode === 'edit');
  const [publishNow, setPublishNow] = useState(false);
  const [clientErrors, setClientErrors] = useState<Partial<Record<FieldName, string>>>({});
  const preview = useMarkdownPreview(values.markdown);

  const serverErrors: Partial<Record<FieldName, string>> = {};
  if (error instanceof ApiError) {
    for (const [name, messages] of Object.entries(error.fieldErrors)) {
      const field = toFieldName(name);
      if (field && messages[0]) serverErrors[field] = messages[0];
    }
  }
  const errors = { ...serverErrors, ...clientErrors };
  // Errors that map onto a field are shown beside it; anything else is shown above the form.
  const formLevelError = error && Object.keys(serverErrors).length === 0 ? error : null;

  const set = (field: FieldName, value: string) => {
    setValues((current) => {
      const next = { ...current, [field]: value };
      if (field === 'title' && !slugTouched) next.slug = slugify(value);
      return next;
    });
    setClientErrors((current) => ({ ...current, [field]: undefined }));
  };

  const handleSubmit = (event: FormEvent) => {
    event.preventDefault();
    const found = validate(values);
    setClientErrors(found);
    if (Object.keys(found).length > 0) return;
    onSubmit({ ...values, slug: values.slug.trim() }, publishNow);
  };

  const fieldProps = (field: FieldName) => ({
    id: field,
    className: 'form-control',
    value: values[field],
    'aria-invalid': errors[field] ? (true as const) : undefined,
    'aria-describedby': errors[field] ? `${field}-error` : undefined,
  });
  const fieldError = (field: FieldName) =>
    errors[field] ? (
      <span id={`${field}-error`} className="field-error" role="alert">
        {errors[field]}
      </span>
    ) : null;

  return (
    <div className="post-editor-page">
      <section className="editor-header">
        <div>
          <p className="eyebrow">Administration</p>
          <h1>{heading}</h1>
          <p>{description}</p>
        </div>
      </section>

      <div className="editor-card">
        <form onSubmit={handleSubmit} noValidate>
          {formLevelError && (
            <div className="alert alert--error" role="alert">
              {formLevelError instanceof ApiError ? formLevelError.userMessage : 'Could not save the post.'}
            </div>
          )}

          <div className="form-field">
            <label htmlFor="title">Title</label>
            <input {...fieldProps('title')} onChange={(e) => set('title', e.target.value)} />
            {fieldError('title')}
          </div>

          <div className="form-field">
            <label htmlFor="slug">Slug</label>
            <input
              {...fieldProps('slug')}
              onChange={(e) => {
                setSlugTouched(true);
                set('slug', e.target.value);
              }}
            />
            <span className="field-hint">/posts/{values.slug}</span>
            {fieldError('slug')}
          </div>

          <div className="markdown-workspace">
            <div className="markdown-pane">
              <label className="form-label" htmlFor="markdown">
                Content
              </label>
              <textarea {...fieldProps('markdown')} className="form-control markdown-editor" rows={12} onChange={(e) => set('markdown', e.target.value)} />
              {fieldError('markdown')}
            </div>

            <div className="markdown-pane">
              <span className="form-label" id="preview-label">
                Preview
              </span>
              {preview.data ? (
                <SafeHtml className="markdown-preview" html={preview.data.html} />
              ) : (
                <div className="markdown-preview" role="region" aria-labelledby="preview-label">
                  {values.markdown.trim() ? 'Rendering preview…' : 'Start writing to see a preview.'}
                </div>
              )}
              <p className="preview-status" role="status">
                {preview.isError ? 'Preview unavailable right now.' : preview.isStale || preview.isFetching ? 'Updating preview…' : ''}
              </p>
            </div>
          </div>

          <details className="editor-extras">
            <summary>Summary and search details</summary>
            <div className="form-field">
              <label htmlFor="excerpt">Excerpt</label>
              <textarea {...fieldProps('excerpt')} rows={3} onChange={(e) => set('excerpt', e.target.value)} />
            </div>
            <div className="form-field">
              <label htmlFor="seoTitle">SEO title</label>
              <input {...fieldProps('seoTitle')} onChange={(e) => set('seoTitle', e.target.value)} />
              {fieldError('seoTitle')}
            </div>
            <div className="form-field">
              <label htmlFor="seoDescription">SEO description</label>
              <textarea {...fieldProps('seoDescription')} rows={3} onChange={(e) => set('seoDescription', e.target.value)} />
              {fieldError('seoDescription')}
            </div>
          </details>

          <div className="editor-actions">
            {mode === 'create' ? (
              <label className="publish-option">
                <input type="checkbox" checked={publishNow} onChange={(e) => setPublishNow(e.target.checked)} /> Publish immediately
              </label>
            ) : (
              <div className="editor-actions__group">{extraActions}</div>
            )}

            <div className="editor-actions__group">
              <button type="button" className="button button--ghost" onClick={onCancel}>
                Cancel
              </button>
              <button type="submit" className="button button--primary" disabled={isSaving}>
                {isSaving ? 'Saving…' : submitLabel}
              </button>
            </div>
          </div>
        </form>
      </div>
    </div>
  );
}
