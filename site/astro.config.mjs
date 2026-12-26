import { defineConfig } from 'astro/config';
import { imageMetadata } from 'astro/assets/utils';
import { unified } from '@astrojs/markdown-remark';
import starlight from '@astrojs/starlight';
import { readFile } from 'node:fs/promises';

// Public captures bypass Astro's asset pipeline. Reserve their space so links
// to sections below a lazy image still land on the intended heading.
function screenshots() {
  return async (tree) => {
    const pending = [];
    function visit(parent) {
      parent.children?.forEach((node, index) => {
        if (node.tagName !== 'img') return visit(node);
        const { src } = node.properties;
        if (!src?.startsWith('/OverShell/generated/images/')) return;
        const file = new URL('./public/' + src.slice('/OverShell/'.length), import.meta.url);
        pending.push(readFile(file).then(data => imageMetadata(data, src)).then(({ width, height }) => {
          Object.assign(node.properties, { width, height, loading: 'lazy', decoding: 'async' });
        }));
        if (parent.tagName !== 'a') {
          parent.children[index] = { type: 'element', tagName: 'a',
            properties: { href: src, title: 'Open full-size screenshot', className: ['capture'] }, children: [node] };
        }
      });
    }
    visit(tree);
    await Promise.all(pending);
  };
}

export default defineConfig({
  site: 'https://moaidhathot.github.io',
  base: '/OverShell',
  trailingSlash: 'always',
  markdown: { processor: unified({ rehypePlugins: [screenshots] }) },
  integrations: [starlight({
    title: 'OverShell',
    description: 'A terminal your AI knows how to use. Guides and examples for OverShell on Windows.',
    logo: { src: '../brand/orbit.svg' },
    favicon: '/generated/orbit.svg',
    social: [{ icon: 'github', label: 'GitHub', href: 'https://github.com/MoaidHathot/OverShell' }],
    customCss: ['./src/styles/guide.css'],
    head: [{ tag: 'meta', attrs: { property: 'og:image', content: 'https://moaidhathot.github.io/OverShell/generated/social.png' } }],
    sidebar: [
      { label: 'Getting started', items: ['start', 'download', 'manual/tutorial', 'brewday'] },
      { label: 'Working in OverShell', items: ['manual/output', 'multiplex', 'manual/history', 'manual/automation', 'manual/cookbook'] },
      { label: 'Customize and connect', items: ['customize', 'manual/plugins', 'mcp', 'integrations'] },
      { label: 'Reference', items: ['manual/guide', 'manual/blocks', 'manual/modes', 'manual/lua', 'manual/extensions', 'manual/reference'] },
      { label: 'Project', items: ['releases', 'manual/roadmap', 'manual/gallery', 'media', 'manual/conpty',
        { label: 'Contribute', link: 'https://github.com/MoaidHathot/OverShell/blob/main/CONTRIBUTING.md' }] },
    ],
  })],
});
