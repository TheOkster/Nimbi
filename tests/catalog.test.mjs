import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import test from 'node:test';

test('default platforms include PC', async () => {
  const contents = await readFile(new URL('../src/Nimbi.Api/Data/catalogs.defaults.json', import.meta.url), 'utf8');
  const catalog = JSON.parse(contents);

  assert.ok(catalog.platforms.some(platform => platform.id === 'pc' && platform.label === 'PC'));
});
