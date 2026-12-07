import test from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';

// A form's data reader must be in place as soon as the form is drawn. Registered in a passive effect it arrives after
// the paint, and a Run pressed in between reads the owner's placeholder, which throws "Choose the paired measurements."
// or "Enter or select data." (seen in CI on 29 November 2026: two alerts on the paired t form for the column names
// alone). These are the three places a reader is handed to its owner.
test('form readers are registered in layout effects', () => {
  const source = readFileSync(new URL('./operation.tsx', import.meta.url), 'utf8');
  const handovers = [
    /use(Layout)?Effect\(\(\)=>\{\s*onChange\(\(\)=>\{\s*if\(!useSheet\)return table\.input/,
    /use(Layout)?Effect\(\(\)=>\{register\?\.\(\(\)=>p\.kind==='grid'\?gridValue\.current\(\):value\);\}/,
    /use(Layout)?Effect\(\(\)=>\{register\?\.\(\(\)=>read\(\)\);\}\)/,
  ];
  for (const pattern of handovers) {
    const found = source.match(pattern);
    assert.ok(found, `reader hand-over not found: ${pattern}`);
    assert.equal(found[1], 'Layout', `a reader is handed over in a passive effect: ${found[0]}`);
  }
});
