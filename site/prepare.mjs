// Render the same manuals developers read on GitHub. The kit and the native
// application also ship the same example sources, without a second copy to edit.
import { cpSync, mkdirSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { posix } from 'node:path';
import { zipSync } from 'fflate';

const repo = 'https://github.com/MoaidHathot/OverShell';
const gen = 'public/generated';
const content = 'src/content/docs';
mkdirSync(gen, { recursive: true });
mkdirSync(`${content}/manual`, { recursive: true });
cpSync('../docs/images', `${gen}/images`, { recursive: true });
for (const file of readdirSync('../brand').filter(x => /\.(svg|png)$/.test(x))) cpSync(`../brand/${file}`, `${gen}/${file}`);
for (const font of ['manrope', 'jetbrains-mono']) {
  cpSync(`node_modules/@fontsource-variable/${font}/LICENSE`, `${gen}/${font}-license.txt`);
  cpSync(`node_modules/@fontsource-variable/${font}/files/${font}-latin-wght-normal.woff2`, `${gen}/${font}.woff2`);
}
for (const [name, directory, extensions] of [
  ['brewday', '../examples/brewday', /\.(mjs|md|html|lua|jsonc)$/],
  ['orbit', '../brand', /\.(png|svg|md)$/],
  ['modes', '../docs/blocks/modes', /\.(jsonc|lua)$/],
]) {
  const entries = Object.fromEntries(readdirSync(directory).filter(f => extensions.test(f))
    .map(file => [`${name}/${file}`, readFileSync(`${directory}/${file}`)]));
  writeFileSync(`${gen}/${name}.zip`, zipSync(entries));
}

const manuals = {
  COOKBOOK: 'Cookbook', BLOCKS: 'Apps, panes and panels', MODES: 'Programmable modes',
  LUA: 'Lua SDK', PLUGINS: 'Plugins', HISTORY: 'History and recovery', EXTENSIONS: 'Extensions',
  GUIDE: 'Complete user guide', CONPTY: 'Updating ConPTY',
};
for (const [slug, title] of Object.entries(manuals)) {
  const source = readFileSync(`../docs/${slug}.md`, 'utf8').replace(/^# .*\n/, '');
  const body = source.split(/^```/m).map((part, i) => i % 2 ? part : part.replace(/(\]\()([^\s)]+)(\))/g, (_, open, path, close) => {
    if (/^(?:#|[a-z]+:|\/)/i.test(path)) return _;
    const [file, anchor] = path.split('#');
    const name = file.replace(/\.md$/, '');
    let dest;
    if (file.startsWith('images/')) dest = `/OverShell/generated/${file}`;
    else if (Object.hasOwn(manuals, name) && !anchor) dest = `/OverShell/manual/${name.toLowerCase()}/`;
    else dest = `${repo}/blob/main/${posix.normalize('docs/' + path)}`;
    return open + dest + close;
  })).join('```');
  writeFileSync(`${content}/manual/${slug.toLowerCase()}.md`, `---\ntitle: ${title}\n---\n${body}`);
}

const versions = readdirSync('../docs').filter(name => /^RELEASE-[\d.]+\.md$/.test(name))
  .sort((a, b) => b.localeCompare(a, 'en', { numeric: true }));
const notes = versions.map(file => {
  const version = file.slice(8, -3);
  const intro = readFileSync(`../docs/${file}`, 'utf8').replace(/^# [^\n]*\n/, '').trim()
    .split(/\n\s*\n/)[0].replace(/^#+\s*/, '').replace(/\[([^\]]+)\]\([^)]+\)/g, '$1').replaceAll('\n', ' ')
    .replace(/\. [^.]+:$/, '.');
  return `## ${version}\n\n${intro}\n\n[Read the notes](${repo}/blob/main/docs/${file})\n`;
});
writeFileSync(`${content}/releases.md`, `---\ntitle: Release notes\n---\n\n[Signed downloads and checksums](${repo}/releases) · [Upgrade a workspace](/OverShell/multiplex/)\n\n${notes.join('\n')}`);
