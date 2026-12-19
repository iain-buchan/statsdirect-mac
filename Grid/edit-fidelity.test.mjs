import { test } from 'node:test';
import assert from 'node:assert/strict';
import { GridStore, parseDelimited, delimitedText } from './store.mjs';
import { cellKind } from './workbook.mjs';

// Reliability audit of 19 December 2026: what an edit, a paste and Copy keep (A6, A8) and the undo budget (A10).

test('A6: long whole numbers typed or pasted keep their digits as text; ordinary numbers stay numbers', () => {
  const texts = ['1000000000000000128', '1000000000000000100', '+9007199254740992', '1000000000000000000000', '9007199254740992',
    '9007199254740993', '-9007199254740993', '12345678901234567890'];
  const numbers = ['9007199254740991', '-9007199254740991', '+5', '1e20', '1.5', '1000000000000000128.0', '0', '-12'];
  const all = [...texts, ...numbers];
  for (const route of ['typed', 'pasted']) {
    const s = new GridStore();
    if (route === 'typed') s.apply(all.map((t, r) => [0, r, t])); else s.paste(0, 0, all.join('\n'));
    texts.forEach((t, r) => assert.deepEqual([s.get(0, r), cellKind(s, 0, r)], [t, 'text'], `${route} ${t}`));
    numbers.forEach((t, i) => assert.equal(cellKind(s, 0, texts.length + i), 'number', `${route} ${t}`));
  }
});

test('A8: a quote inside a field is text, and Copy ends an empty last row so that a paste clears it', () => {
  assert.deepEqual(parseDelimited('Group "A"\t2\n"x\ty"\t"say ""hi"""\nB "2" C\t'), [['Group "A"', '2'], ['x\ty', 'say "hi"'], ['B "2" C', '']]);
  const source = new GridStore();
  source.apply([[0, 0, '1'], [0, 1, 'Group "A"']]);
  const text = delimitedText(source, [0, 1, 2], [0]);
  assert.equal(text, '1\n"Group ""A"""\n\n');
  const target = new GridStore();
  target.apply([[0, 0, 'old'], [0, 1, 'old'], [0, 2, 'old'], [0, 3, 'kept']]);
  target.paste(0, 0, text);
  assert.deepEqual([0, 1, 2, 3].map(r => target.get(0, r)), ['1', 'Group "A"', '', 'kept']);
  // Two columns: an empty last row already shows as a tab, and pastes as two blanks.
  assert.equal(delimitedText(source, [0, 1, 2], [0, 1]), '1\t\n"Group ""A"""\t\n\t');
});

test('A10: a new edit takes the discarded redo steps out of the undo budget', () => {
  const s = new GridStore();
  for (let i = 0; i < 4; i++) s.apply([[0, i, 'x'.repeat(1000)]]);
  s.undo(); s.undo();
  const held = () => [...s.undoStack, ...s.redoStack].reduce((n, step) => n + step.bytes, 0);
  assert.equal(s.undoBytes, held());
  s.apply([[1, 0, 'y']]);
  assert.equal(s.redoStack.length, 0);
  assert.equal(s.undoBytes, held());
  s.undo(); s.redo();
  assert.equal(s.undoBytes, held());
});
