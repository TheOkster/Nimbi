import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdtemp, rm } from 'node:fs/promises';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import test from 'node:test';

async function withApi(run) {
  const directory = await mkdtemp(path.join(os.tmpdir(), 'nimbi-test-'));
  const server = net.createServer();
  await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
  const port = server.address().port;
  await new Promise(resolve => server.close(resolve));
  const base = `http://127.0.0.1:${port}`;
  const app = spawn('dotnet', ['run', '--project', 'src/Nimbi.Api', '--no-launch-profile'], {
    env: { ...process.env, NIMBI_DATA_DIR: directory, ASPNETCORE_URLS: base, ASPNETCORE_ENVIRONMENT: 'Development' },
    stdio: 'ignore',
  });
  let exited = false;
  app.once('exit', () => { exited = true; });
  try {
    let response;
    for (let attempt = 0; attempt < 200; attempt++) {
      if (exited) throw new Error('API exited before it became ready');
      try { response = await fetch(`${base}/api/games`); break; } catch { await delay(200); }
    }
    assert.ok(response, 'API did not become ready');
    assert.equal(response.status, 200);
    await run(base, await response.json());
  } finally {
    if (!exited) {
      app.kill();
      await new Promise(resolve => app.once('exit', resolve));
    }
    await rm(directory, { recursive: true, force: true });
  }
}

test('Newly created library starts with no games', { timeout: 60000 }, async () => {
  await withApi(async (_base, library) => {
    assert.equal(library.total, 0);
    assert.deepEqual(library.games, []);
  });
});

test('Manual import saves games and rejects an invalid batch', { timeout: 60000 }, async () => {
  await withApi(async base => {
    const game = { title: 'Game, One', platformId: 'pc', storefrontId: 'unknown-storefront', format: null };
    const importGames = rows => fetch(`${base}/api/games/manual-import`, {
      method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(rows),
    });
    const imported = await importGames([game]);
    assert.equal(imported.status, 200);
    assert.equal((await imported.json()).added, 1);
    const invalid = await importGames([{ ...game, title: 'Should roll back' }, { ...game, title: ' ' }]);
    assert.equal(invalid.status, 400);
    const saved = await (await fetch(`${base}/api/games`)).json();
    assert.equal(saved.total, 1);
    assert.equal(saved.games[0].title, 'Game, One');
    assert.equal(saved.games[0].copies[0].source.id, 'manual');
  });
});
