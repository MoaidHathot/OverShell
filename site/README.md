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

Edit short guides in `src/content/docs/`. The app's **Help: Tutorial** opens
`start.md`, which links to the [long tutorial](../docs/TUTORIAL.md). Edit the
manuals, [slideshow](../docs/gallery.html) and release notes in the repository's
[docs directory](../docs/). `prepare.mjs` generates `src/content/docs/manual/`,
`releases.md` and `public/generated/`, including the [sample](../examples/brewday/)
and downloadable kits. Restart the dev command after editing imported sources.

For a new manual, add the source name to `manuals` in `prepare.mjs` and its
route to `astro.config.mjs`. Link to it from other manuals using relative
Markdown paths such as `OUTPUT.md#find-a-failed-command`. The build rewrites
these links to Pages routes and preserves the fragment. Markdown screenshots
link to the full-size original and load lazily with their measured dimensions.
`check.mjs` verifies
internal destinations, including absolute Pages URLs, fragments, gallery frames,
image alternatives, Pagefind, README and NuGet links and each example file.

The [website workflow](../.github/workflows/pages.yml) builds relevant pull
requests with read-only permissions. Only the default branch deploys, using the
GitHub Pages environment. Configure **Pages → Build and deployment → GitHub
Actions** once. Check desktop and mobile layouts in both themes, the chapter
selector, search and a full sample download before announcing a change.
