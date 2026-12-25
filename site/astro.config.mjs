import { defineConfig } from 'astro/config';
import starlight from '@astrojs/starlight';

export default defineConfig({
  site: 'https://moaidhathot.github.io',
  base: '/OverShell',
  trailingSlash: 'always',
  integrations: [starlight({
    title: 'OverShell',
    description: 'A terminal your AI knows how to use. Guides and examples for OverShell on Windows.',
    logo: { src: '../brand/orbit.svg' },
    favicon: '/generated/orbit.svg',
    social: [{ icon: 'github', label: 'GitHub', href: 'https://github.com/MoaidHathot/OverShell' }],
    customCss: ['./src/styles/guide.css'],
    head: [{ tag: 'meta', attrs: { property: 'og:image', content: 'https://moaidhathot.github.io/OverShell/generated/social.png' } }],
    sidebar: [
      { label: 'Getting started', items: ['start', 'download', 'brewday'] },
      { label: 'Working in OverShell', items: ['multiplex', 'customize', 'manual/plugins', 'mcp', 'integrations', 'manual/cookbook'] },
      { label: 'Reference', items: ['manual/blocks', 'manual/modes', 'manual/lua', 'manual/history', 'manual/extensions', 'manual/guide'] },
      { label: 'Project', items: ['releases', 'media', 'manual/conpty',
        { label: 'Contribute', link: 'https://github.com/MoaidHathot/OverShell/blob/main/CONTRIBUTING.md' }] },
    ],
  })],
});
