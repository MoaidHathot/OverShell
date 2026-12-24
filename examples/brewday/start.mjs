// A separate settings root, state root and host. Launch from the checkout or
// unpack the example next to any OverShell 0.13.1+ installation.
import { spawn } from 'node:child_process';
import { copyFileSync, mkdirSync, mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

export function prepare(root, exe) {
  const config = join(root, 'config');
  const state = join(root, 'state');
  const profiles = join(root, 'profiles.json');
  const store = join(root, 'Brewday');
  mkdirSync(join(config, 'modes'), { recursive: true });
  mkdirSync(store, { recursive: true });
  for (const name of ['receipt.lua', 'policy.jsonc'])
    copyFileSync(new URL(name, import.meta.url), join(config, 'modes', name));
  for (const name of ['Shipping.md', 'checkout.html', 'flow.mjs', 'pricing.mjs'])
    copyFileSync(new URL(name, import.meta.url), join(store, name));
  const json = (file, value) => writeFileSync(file, JSON.stringify(value, null, 2) + '\n');
  json(join(config, 'settings.jsonc'), {
    protocol: { register: false }, session: { onWindowClose: 'terminate' },
    extensions: { summon: { enabled: false } }, window: { terminalOpacity: 1 },
  });
  json(profiles, { defaultProfile: 'Brewday', profiles: { list: [{
    guid: '477fd476-f443-4fce-80a0-a2afa2d7762f', name: 'Brewday', startingDirectory: store,
    commandline: `"${process.execPath}" "${join(store, 'flow.mjs')}" "${exe}"`,
    font: { face: 'Consolas', size: 13 }, background: '#161627', foreground: '#f2efff',
  }] } });
  return { OVERSHELL_CONFIG_DIR: config, OVERSHELL_STATE_DIR: state, OVERSHELL_WT_SETTINGS: profiles };
}

if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const exe = process.argv[2] ? resolve(process.argv[2]) : 'overshell.exe';
  const root = mkdtempSync(join(tmpdir(), 'OverShell-Brewday-'));
  const env = Object.fromEntries(Object.entries(process.env).filter(([key]) => !key.toUpperCase().startsWith('OVERSHELL_')));
  Object.assign(env, prepare(root, exe));
  console.log(`Brewday · sample files: ${root}`);
  const child = spawn(exe, ['--no-detach', '--instance', 'main', '--host', 'brewday'], {
    cwd: join(root, 'Brewday'), env, stdio: 'ignore', windowsHide: false,
  });
  child.on('error', error => { console.error('Pass the path to OverShell.exe:', error.message); process.exitCode = 1; });
  child.on('exit', code => { process.exitCode = code ?? 1; });
}
