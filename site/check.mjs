import { parse } from 'parse5';
import { readFileSync, readdirSync } from 'node:fs';
import { unzipSync } from 'fflate';
import assert from 'node:assert/strict';

const base = 'https://moaidhathot.github.io/OverShell/';
const files = new Set(readdirSync('dist', { recursive: true, withFileTypes: true })
  .filter(f => f.isFile()).map(f => `${f.parentPath}/${f.name}`.replaceAll('\\', '/').replace(/^dist\//, '')));
const pages = new Map();
const links = [];
const screenshots = [];
const chapters = [];
const posters = [];
function visit(node, file, ids) {
  const attrs = Object.fromEntries((node.attrs || []).map(a => [a.name, a.value]));
  if (attrs.id) ids.add(attrs.id);
  if (node.tagName === 'img') assert.ok('alt' in attrs, `${file}: missing alt text`);
  if (file === 'index.html' && 'data-screen' in attrs) screenshots.push(attrs);
  if (file === 'index.html' && 'data-time' in attrs) chapters.push(Number(attrs['data-time']));
  if (node.tagName === 'video' && ['index.html', 'brewday/index.html'].includes(file)) posters.push(attrs.poster);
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
// The stills, chapter jumps and captions must tell the same story, including
// the waiting shell before the command that opens the sample workspace.
const cues = [...readFileSync('dist/brewday.vtt', 'utf8').matchAll(/^(\d+):(\d+):(\d+)\.000 -->/gm)]
  .map(([, hours, minutes, seconds]) => Number(hours) * 3600 + Number(minutes) * 60 + Number(seconds));
assert.deepEqual(chapters, cues, 'Chapter buttons must seek to the caption cue times');
assert.equal(screenshots.length, chapters.length);
assert.deepEqual(screenshots.filter(x => !('hidden' in x)).map(x => x.href), ['/OverShell/generated/images/brewday/00-prompt.png']);
assert.ok(screenshots[1].href.endsWith('/00-demo.png') && screenshots[2].href.endsWith('/01-checkout.png'));
assert.deepEqual(posters, [screenshots[0].href, screenshots[0].href]);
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
