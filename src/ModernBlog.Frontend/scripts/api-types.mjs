/**
 * Generates src/api/schema.d.ts from openapi/openapi.json (the committed snapshot of the API contract).
 *
 *   node scripts/api-types.mjs          write src/api/schema.d.ts
 *   node scripts/api-types.mjs --check  fail if the committed schema.d.ts is out of date
 *
 * The snapshot itself is guarded by a .NET test (OpenApiContractTests) that fails when the live API
 * document drifts from it, so the chain backend -> snapshot -> TypeScript types cannot silently diverge.
 */
import { readFile, writeFile } from 'node:fs/promises';
import openapiTS, { astToString } from 'openapi-typescript';

const source = new URL('../openapi/openapi.json', import.meta.url);
const target = new URL('../src/api/schema.d.ts', import.meta.url);
const banner = `/**
 * GENERATED FILE - DO NOT EDIT.
 * Source: openapi/openapi.json. Regenerate with \`npm run api:types\`.
 */

`;

const normalise = (text) => text.replaceAll('\r\n', '\n');
const generated = normalise(banner + astToString(await openapiTS(source)));

if (process.argv.includes('--check')) {
  let current = '';
  try {
    current = normalise(await readFile(target, 'utf8'));
  } catch {
    // fall through: a missing file is out of date
  }

  if (current !== generated) {
    console.error('src/api/schema.d.ts is out of date with openapi/openapi.json. Run `npm run api:types`.');
    process.exit(1);
  }

  console.log('API types are up to date.');
} else {
  await writeFile(target, generated);
  console.log('Wrote src/api/schema.d.ts');
}
