import { parse } from 'parse5';
import { readFileSync, readdirSync } from 'node:fs';
import { unzipSync } from 'fflate';
import assert from 'node:assert/strict';

const base = 'https://moaidhathot.github.io/OverShell/';
const files = new Set(readdirSync('dist', { recursive: true, withFileTypes: true })
  .filter(f => f.isFile()).map(f => `${f.parentPath}/${f.name}`.replaceAll('\\', '/').replace(/^dist\//, '')));
const pages = new Map();
const links = [];
function visit(node, file, ids) {
  const attrs = Object.fromEntries((node.attrs || []).map(a => [a.name, a.value]));
  if (attrs.id) ids.add(attrs.id);
  if (node.tagName === 'img') assert.ok('alt' in attrs, `${file}: missing alt text`);
  for (const key of ['src', 'href', 'poster']) {
    if (!(key in attrs) || /^(data:|mailto:|https?:|overshell:)/.test(attrs[key])) continue;
    links.push([file, attrs[key]]);
  }
  for (const child of node.childNodes || []) visit(child, file, ids);
}
for (const file of files) {
  if (!file.endsWith('.html')) continue;
  const ids = new Set();
  pages.set(file, ids);
  visit(parse(readFileSync(`dist/${file}`, 'utf8')), file, ids);
}
assert.ok(pages.has('index.html') && pages.has('manual/guide/index.html') && files.has('pagefind/pagefind.js'));
const broken = new Set();
for (const [file, href] of links) {
  const url = new URL(href, base + file);
  const dest = decodeURIComponent(url.pathname.replace(/^\/OverShell\//, '')) + (url.pathname.endsWith('/') ? 'index.html' : '');
  if (!href || !files.has(dest) || (url.hash && pages.has(dest) && !pages.get(dest).has(decodeURIComponent(url.hash.slice(1))))) {
    broken.add(`${file} → ${href}`);
  }
}
for (const link of broken) console.error(link);
assert.equal(broken.size, 0, 'Broken site links');
const example = unzipSync(readFileSync('dist/generated/brewday.zip'));
for (const file of readdirSync('../examples/brewday')) {
  assert.deepEqual(Buffer.from(example[`brewday/${file}`]), readFileSync(`../examples/brewday/${file}`));
}
const nuget = readFileSync('../build/nuget/README.md', 'utf8');
for (const [, url] of nuget.matchAll(/\]\(([^)]*)\)/g)) {
  assert.ok(url.startsWith('https://'), `NuGet removes relative URLs: ${url}`);
  if (url.startsWith(base)) {
    const [path, anchor] = url.slice(base.length).split('#');
    const page = pages.get(`${path}index.html`);
    assert.ok(page && (!anchor || page.has(anchor)), `Unknown NuGet destination: ${url}`);
  }
}
console.log(`${pages.size} pages, ${links.length} internal references, Pagefind, NuGet links and downloadable sample verified.`);
