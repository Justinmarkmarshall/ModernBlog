import { useNavigate } from 'react-router';
import { useCreatePost } from '../api/hooks';
import { PostEditor } from '../components/PostEditor';

export function NewPost() {
  const navigate = useNavigate();
  const create = useCreatePost();

  return (
    <PostEditor
      mode="create"
      heading="Create a new post"
      description="Write, review and publish a new article."
      submitLabel="Save post"
      isSaving={create.isPending}
      error={create.error}
      onCancel={() => void navigate(-1)}
      onSubmit={(values, publish) =>
        create.mutate(
          {
            title: values.title.trim(),
            slug: values.slug,
            markdown: values.markdown,
            excerpt: values.excerpt.trim() || null,
            seoTitle: values.seoTitle.trim() || null,
            seoDescription: values.seoDescription.trim() || null,
            publish,
          },
          { onSuccess: (post) => void navigate(`/posts/${encodeURIComponent(post.slug)}`) },
        )
      }
    />
  );
}
