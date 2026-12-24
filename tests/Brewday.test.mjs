import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { order, testReport } from '../examples/brewday/pricing.mjs';
import { prepare } from '../examples/brewday/start.mjs';

test('the same basket and the exact boundary exercise different delivery rules', () => {
  assert.deepEqual(order(4200, 4000), { delivery: 0, total: 4200 });
  assert.deepEqual(order(4200, 5000), { delivery: 400, total: 4600 });
  for (const threshold of [4000, 5000]) {
    assert.equal(order(threshold, threshold).delivery, 0);
    assert.equal(order(threshold - 1, threshold).delivery, 400);
    assert.equal(testReport(threshold).match(/<testcase /g).length, 3);
  }
});

test('a fresh sample has a dedicated profile, state and editable modes even with spaces in the path', () => {
  const dir = mkdtempSync(join(tmpdir(), 'Brewday sample '));
  try {
    const exe = join(dir, 'App folder', 'OverShell.exe');
    const env = prepare(dir, exe);
    const read = f => readFileSync(f, 'utf8');
    assert.equal(env.OVERSHELL_STATE_DIR, join(dir, 'state'));
    const profile = JSON.parse(read(env.OVERSHELL_WT_SETTINGS)).profiles.list[0];
    assert.equal(profile.startingDirectory, join(dir, 'Brewday'));
    assert.ok(profile.commandline.endsWith(`"${exe}"`));
    const config = env.OVERSHELL_CONFIG_DIR;
    assert.equal(JSON.parse(read(join(config, 'settings.jsonc'))).protocol.register, false);
    for (const name of ['policy.jsonc', 'receipt.lua']) {
      assert.equal(read(join(config, 'modes', name)), read(new URL(`../examples/brewday/${name}`, import.meta.url)));
    }
  } finally { rmSync(dir, { recursive: true, force: true }); }
});
