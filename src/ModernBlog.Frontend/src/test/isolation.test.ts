import { createServer } from 'node:http';
import type { AddressInfo } from 'node:net';
import { describe, expect, it } from 'vitest';

describe('test isolation', () => {
  it('blocks any request that has no explicit mock instead of letting it reach a real server', async () => {
    let hits = 0;
    const realServer = createServer((_req, res) => {
      hits += 1;
      res.end('real server was reached');
    });
    await new Promise<void>((resolve) => realServer.listen(0, '127.0.0.1', resolve));
    const { port } = realServer.address() as AddressInfo;

    try {
      // No handler is registered for this URL. With the "bypass"/"warn" strategies it would be forwarded to the
      // real server above; the suite is configured with onUnhandledFrame: 'error', so it must be blocked.
      await fetch(`http://127.0.0.1:${port}/api/posts`).catch(() => undefined);
    } finally {
      await new Promise((resolve) => realServer.close(resolve));
    }

    expect(hits).toBe(0);
  });
});
