import { build } from 'esbuild';
import { mkdir, writeFile, readFile, readdir } from 'node:fs/promises';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
process.chdir(fileURLToPath(new URL('.', import.meta.url)));
const out = new URL('../Content/Grid/', import.meta.url);
await mkdir(out, {
  recursive: true
});
// Glide opens a cell for a typed character only where it is one of ASCII's: the £ of £5 and the É of Émile were lost as the first key. Here any
// visible character opens it. An accent that is typed before its letter (Option-E, then E) opens it as Return does, with its text selected, on
// a page that defines statsDirectAccent: WebKit has refused the accent, as nothing was open, and the page asks the app for it once more. A Glide
// that decides in other words stops the build, so that this is looked at again.
// Glide also fetches the editor of a cell when the first one opens. It is in the bundle anyway, and a second key that came before the editor was
// there took the place of the first: here the editor is there from the start.
const firstKey = {name: 'first-key', setup(bundle) {
  let changed = 0;
  bundle.onLoad({filter: /[\\/]glide-data-grid[\\/]dist[\\/]esm[\\/]data-editor[\\/]data-editor\.js$/}, async file => {
    let source = await readFile(file.path, 'utf8');
    for (const [glide, here] of [
      [/event\.key\.length === 1 &&\s+\/\[ -~\]\/g\.test\(event\.key\)/g,
        String.raw`(/^(?: |[^\p{C}\p{Z}])$/u.test(event.key) || event.key === "Dead" && globalThis.statsDirectAccent !== undefined)`],
      [/reselect\(event\.bounds, true, event\.key\)/g, 'reselect(event.bounds, true, event.key === "Dead" ? globalThis.statsDirectAccent() : event.key)'],
      // The focus that a click asks for comes a frame later. By then a key may have opened the cell, and the rest of the entry was lost.
      [/window\.requestAnimationFrame\(\(\) => \{\s+gridRef\.current\?\.focus\(\);\s+\}\);/g,
        'window.requestAnimationFrame(() => { if (!document.getElementById("portal")?.firstElementChild) gridRef.current?.focus(); });'],
      [/const DataGridOverlayEditor = React\.lazy\(async \(\) => await import\(("[^"]+data-grid-overlay-editor\.js")\)\);/g, 'import DataGridOverlayEditor from "../internal/data-grid-overlay-editor/data-grid-overlay-editor.js";']
    ]) {
      if (source.match(glide)?.length !== 1) throw new Error('Glide has changed how a key opens a cell: see firstKey in Grid/build.mjs.');
      source = source.replace(glide, () => here);
    }
    changed++;
    return {contents: source, loader: 'js'};
  });
  bundle.onEnd(() => { if (!changed) throw new Error('Glide has moved the file that firstKey in Grid/build.mjs changes.'); });
}};
const result = await build({
  plugins: [firstKey],
  absWorkingDir: fileURLToPath(new URL('.', import.meta.url)),
  metafile: true,
  entryPoints: {grid: 'main.tsx', 'chi-square': 'chi-square.tsx', operation: 'operation.tsx'},
  bundle: true,
  minify: true,
  format: 'iife',
  target: 'safari17',
  outdir: fileURLToPath(out),
  define: {
    'process.env.NODE_ENV': '"production"'
  },
  legalComments: 'linked'
});
// What people type here is data: with checking on, macOS changes a word as it ends ("bmi2" to "Bmi2", "a--b" to "a—b") and the click that
// ended it is lost.
await writeFile(new URL('index.html', out), `<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>StatsDirect data grid</title><link rel="stylesheet" href="grid.css"></head><body spellcheck="false"><div id="root"></div><div id="portal"></div><script src="grid.js"></script></body></html>`);
await writeFile(new URL('chi-square.html', out), `<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>Chi-square r × c</title><link rel="stylesheet" href="chi-square.css"></head><body spellcheck="false"><div id="root"></div><div id="portal"></div><script src="chi-square.js"></script></body></html>`);
await writeFile(new URL('operation.html', out), `<!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>StatsDirect analysis</title><link rel="stylesheet" href="operation.css"></head><body spellcheck="false"><div id="root"></div><div id="portal"></div><script src="operation.js"></script></body></html>`);
// Include license files for every package whose source reaches the runtime bundle.
const roots = new Set();
for (const input of Object.keys(result.metafile.inputs)) {
  const absolute = path.resolve(input),
    marker = absolute.lastIndexOf('/node_modules/');
  if (marker < 0) continue;
  const tail = absolute.slice(marker + 14).split('/');
  roots.add(absolute.slice(0, marker + 14) + tail.slice(0, tail[0].startsWith('@') ? 2 : 1).join('/'));
}
const notices = [];
for (const root of [...roots].sort()) {
  const pkg = JSON.parse(await readFile(path.join(root, 'package.json'), 'utf8'));
  notices.push(`\n${pkg.name} ${pkg.version} — ${pkg.license ?? 'see license below'}\n`);
  for (const file of await readdir(root)) if (/^(licen[cs]e|copying|notice)(\.|$)/i.test(file)) {
    try {
      notices.push(await readFile(path.join(root, file), 'utf8'));
    } catch {}
  }
}
await writeFile(new URL('THIRD-PARTY-LICENSES.txt', out), notices.join('\n'));

// Independent local editor. It has no worksheet, tutor or network client code.
await build({
  absWorkingDir: fileURLToPath(new URL('.',import.meta.url)),
  entryPoints:['graphical-models.mjs'], bundle:true, minify:true, format:'iife', target:'safari17',
  outfile:fileURLToPath(new URL('../Content/GraphicalModels/editor.js',import.meta.url))
});
