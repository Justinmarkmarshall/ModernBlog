import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

const chart = fileURLToPath(new URL('../helm', import.meta.url));
const settings = { authority: 'https://issuer.example', clientId: 'app' };

function render(oidc, ...overrides) {
  const result = spawnSync('helm', ['template', 'verify', chart, '-f', '-', ...overrides], {
    input: JSON.stringify({ oidc }), encoding: 'utf8',
  });
  if (result.error) throw result.error;
  return result;
}

for (const scope of ['modernblog.api', 'openid modernblog-api', 'openid profile modernblog-api']) {
  const { status, stdout, stderr } = render(settings, '--set-string', 'oidc.scope=' + scope);
  assert.equal(status, 0, stderr);
  // Helm quotes the serialized JSON as a YAML string.
  const value = stdout.match(/^[ ]+runtime-config\.json: (.+)$/m)?.[1];
  assert.ok(value, 'Missing runtime-config.json');
  assert.deepEqual(JSON.parse(JSON.parse(value)), { ...settings, scope });
}

const invalid = ['', ' ', ' openid', 'openid ', 'openid  api', 'openid\tapi', 'openid\napi',
  'openid\n', 'openid\u00a0api', 'bad"scope', 'bad\\scope'];
for (const oidc of [settings, { ...settings, scope: 'api', extra: true },
  ...invalid.map(scope => ({ ...settings, scope }))]) {
  const { status, stderr } = render(oidc);
  assert.notEqual(status, 0, JSON.stringify(oidc));
  assert.match(stderr, /oidc/i);
}
