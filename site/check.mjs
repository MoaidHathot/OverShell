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
  if (node.tagName === 'img' && file !== 'index.html' && attrs.src?.startsWith('/OverShell/generated/images/')) {
    assert.ok(attrs.width > 0 && attrs.height > 0 && attrs.loading === 'lazy', `${file}: missing screenshot dimensions or lazy loading: ${attrs.src}`);
    assert.ok(node.parentNode.tagName === 'a', `${file}: screenshot should link to a full-size view: ${attrs.src}`);
  }
  if (file === 'index.html' && 'data-screen' in attrs) screenshots.push(attrs);
  if (file === 'index.html' && 'data-time' in attrs) chapters.push(Number(attrs['data-time']));
  if (node.tagName === 'video' && ['index.html', 'brewday/index.html'].includes(file)) posters.push(attrs.poster);
  for (const key of ['src', 'href', 'poster']) {
    const href = attrs[key];
    if (href == null || /^(data:|mailto:|overshell:)/.test(href)) continue;
    // Starlight emits a /404/ canonical for GitHub Pages' special 404.html file.
    if (file === '404.html' && attrs.rel === 'canonical' && href === base + '404/') continue;
    if (/^https?:/.test(href) && !href.startsWith(base)) continue;
    links.push([file, href]);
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
// These links and the slideshow thumbnails are created outside Astro's Markdown pipeline.
const gallery = 'generated/gallery.html';
const frames = [...readFileSync(`dist/${gallery}`, 'utf8').matchAll(/^\s*\['[^']+','([^']+)',/gm)].map(m => m[1]);
assert.equal(frames[0], 'brewday/00-prompt', 'The gallery starts at the prompt');
assert.equal(new Set(frames).size, frames.length, 'Gallery fragment IDs must be unique');
for (const frame of frames) {
  pages.get(gallery).add(frame);
  links.push([gallery, `images/${frame}.png`]);
}
links.push([gallery, 'images/agent-indicators.gif']);
for (const file of ['README.md', 'build/nuget/README.md']) {
  for (const [, href] of readFileSync(`../${file}`, 'utf8').matchAll(/(?:\]\(|href="|src="|srcset=")([^\s")]+)/g)) {
    if (file.startsWith('build/')) assert.ok(href.startsWith('https://'), `NuGet removes relative URLs: ${href}`);
    if (href.startsWith(base)) links.push([file, href]);
    const image = href.replace('https://raw.githubusercontent.com/MoaidHathot/OverShell/main/', '');
    if (image.startsWith('docs/images/')) links.push([file, '/OverShell/generated/' + image.slice('docs/'.length)]);
  }
}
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
console.log(`${pages.size} pages, ${links.length} internal references, ${frames.length} gallery captures, Pagefind, README and NuGet links and downloadable sample verified.`);
