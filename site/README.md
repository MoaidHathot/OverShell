# OverShell website

The Astro homepage and the Starlight field guide share a palette, local fonts,
examples and the Orbit media kit. Pagefind builds a local search index. GitHub
Pages serves the static output at `/OverShell/`.

With Node 24, from `site/`:

```sh
npm ci --ignore-scripts
npm run dev
npm run build
npm run preview
```

Edit short guides in `src/content/docs/`. Edit the long manuals and release
notes in the repository's [docs directory](../docs/). `prepare.mjs` imports
those documents, bundles the [sample](../examples/brewday/) and generates
downloadable kits. Restart the dev command after changing an imported source.
`check.mjs` checks generated links, assets, image alternatives, Pagefind,
package documentation links and the bytes of every example file.

The [website workflow](../.github/workflows/pages.yml) builds relevant pull
requests with read-only permissions. Only the default branch deploys, using the
GitHub Pages environment. Configure **Pages → Build and deployment → GitHub
Actions** once. Check desktop and mobile layouts in both themes, the chapter
selector, search and a full sample download before announcing a change.
