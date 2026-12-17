import test from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import {marked} from 'marked';

// The report editor has its own copy of marked, for the text cells of an imported notebook (import.mjs). It must keep
// the whole of a code block under a numbered step: marked 18.4.2 ended the block at a line nearer the margin, so R code
// was cut short. These are the shared Learning package's examples of that; its own test covers the AI conversations' copy.
const names = [
  'a short line in a block under a numbered step',
  'a short line in a block under a numbered step, after a blank line',
  "a line of = at the left margin in a fence on a numbered step's own line"
];
const {cases} = JSON.parse(fs.readFileSync(new URL('../Learn/Upstream/Learning/code-block-examples.json', import.meta.url), 'utf8'));
const unescape = s => s.replace(/&lt;/g, '<').replace(/&gt;/g, '>').replace(/&quot;/g, '"').replace(/&#39;/g, "'").replace(/&amp;/g, '&');

test('an imported notebook keeps the whole of a code block under a numbered step', () => {
  for (const name of names) {
    const example = cases.find(c => c.name === name);
    assert.ok(example, name);
    const shown = [...marked.parse(example.markdown).matchAll(/<pre><code[^>]*>([\s\S]*?)<\/code><\/pre>/g)].map(m => unescape(m[1]).replace(/\n$/, ''));
    assert.deepEqual(shown, (example.page ?? example.blocks).map(b => b.shown), name);
  }
});
