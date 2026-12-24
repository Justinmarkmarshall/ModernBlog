/**
 * Runs the Playwright end-to-end suite against an isolated temp-directory database.
 *
 *   npm run e2e                      everything
 *   npm run e2e -- --project=production
 *
 * Creates a unique directory under the OS temp folder, passes it to playwright.config.ts as E2E_RUN_DIR,
 * and deletes it (including the SQLite files) once Playwright and its servers have exited.
 */
import { spawn, spawnSync } from 'node:child_process';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';

// Build once up front: the two API instances are started with --no-build so they cannot race on the build output.
const apiProject = path.resolve(import.meta.dirname, '../../ModernBlog.Api/ModernBlog.Api.csproj');
console.log('[e2e] building ModernBlog.Api...');
const build = spawnSync('dotnet', ['build', apiProject, '-c', 'Release', '--nologo', '-v', 'quiet'], { stdio: 'inherit', shell: true });
if (build.status !== 0) process.exit(build.status ?? 1);

const runDir = mkdtempSync(path.join(tmpdir(), 'modernblog-e2e-'));
console.log(`[e2e] isolated database directory: ${runDir}`);

const child = spawn('npx', ['playwright', 'test', ...process.argv.slice(2)], {
  stdio: 'inherit',
  shell: true,
  env: { ...process.env, E2E_RUN_DIR: runDir },
});

child.on('exit', (code) => {
  try {
    // The servers may still be releasing their file handles for a moment on Windows.
    rmSync(runDir, { recursive: true, force: true, maxRetries: 20, retryDelay: 500 });
  } catch (error) {
    console.warn(`[e2e] could not remove ${runDir}: ${error instanceof Error ? error.message : error}`);
  }
  process.exit(code ?? 1);
});
