import js from '@eslint/js';
import react from 'eslint-plugin-react';
import reactHooks from 'eslint-plugin-react-hooks';
import globals from 'globals';
import tseslint from 'typescript-eslint';

export default tseslint.config(
  { ignores: ['dist', 'playwright-report', 'test-results', 'coverage', 'src/api/schema.d.ts'] },
  js.configs.recommended,
  ...tseslint.configs.recommended,
  {
    files: ['**/*.{ts,tsx}'],
    plugins: { react, 'react-hooks': reactHooks },
    languageOptions: { globals: globals.browser },
    settings: { react: { version: 'detect' } },
    rules: {
      'react-hooks/rules-of-hooks': 'error',
      'react-hooks/exhaustive-deps': 'warn',
      'react/jsx-no-target-blank': 'error',
      // Server-sanitised HTML is the only thing that may be injected, and only through <SafeHtml>.
      'react/no-danger': 'error',
      'react/no-danger-with-children': 'error',
      'no-restricted-properties': [
        'error',
        { property: 'innerHTML', message: 'Render HTML only through <SafeHtml>.' },
        { property: 'outerHTML', message: 'Render HTML only through <SafeHtml>.' },
        { property: 'insertAdjacentHTML', message: 'Render HTML only through <SafeHtml>.' },
      ],
      'no-restricted-globals': [
        'error',
        { name: 'localStorage', message: 'Never persist capabilities or identity on the client.' },
        { name: 'sessionStorage', message: 'Never persist capabilities or identity on the client.' },
      ],
    },
  },
  // The single, reviewed place where sanitised API HTML is rendered.
  { files: ['src/components/SafeHtml.tsx'], rules: { 'react/no-danger': 'off' } },
  {
    files: ['e2e/**', 'scripts/**', 'playwright.config.ts', 'vite.config.ts'],
    languageOptions: { globals: globals.node },
  },
);
