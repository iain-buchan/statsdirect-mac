import test from 'node:test';
import assert from 'node:assert/strict';
import { pairedDifferenceLayout, tallestStack } from './paired-difference-plot.mjs';

const layout = values => pairedDifferenceLayout({ values, min: Math.min(...values), max: Math.max(...values) });
const sum = bins => bins.reduce((a, b) => a + b, 0);

test('the public five-pair example keeps every point and stacks its tie', () => {
  const plot = layout([12, 41, 108, 76, 76]);
  assert.deepEqual(plot.dots.map(dot => dot.value), [12, 41, 76, 76, 108]);
  assert.equal(plot.lanes, 2);
  assert.equal(plot.dots[2].x, plot.dots[3].x);
  assert.notEqual(plot.dots[2].lane, plot.dots[3].lane);
});

test('the dots stop at the tallest stack; one more overlapping point is counted in a bin instead', () => {
  const highest = layout(Array(tallestStack).fill(3));
  assert.equal(highest.lanes, tallestStack);
  const over = layout(Array(tallestStack + 1).fill(3));
  assert.equal(over.dots, undefined);
  assert.deepEqual(over.bins, [tallestStack + 1]);
});

test('100 close differences and one far one give a short histogram with every pair', () => {
  const values = [...Array.from({ length: 99 }, (_, i) => 10 + i / 10), 400];
  const plot = layout(values);
  assert.equal(plot.dots, undefined);
  assert.equal(plot.bins.length, 16);
  assert.equal(sum(plot.bins), 100);
  assert.equal(plot.bins[0], 99);
  assert.equal(plot.bins[15], 1);
});

test('a span beyond the largest double bins as the program does and keeps both extremes', () => {
  const plot = layout([-1e308, ...Array(tallestStack + 1).fill(0), 1e308]);
  assert.equal(sum(plot.bins), tallestStack + 3);
  assert.equal(plot.bins[0], 1);
  assert.equal(plot.bins[8], tallestStack + 1);
  assert.equal(plot.bins[15], 1);
});

test('bins sent for more than 100 pairs are drawn as sent', () => {
  const bins = [1, 0, 99, 1];
  assert.equal(pairedDifferenceLayout({ bins, min: 0, max: 4 }).bins, bins);
});

test('zero is labelled at the top of its line beside an end of the axis, and on the axis elsewhere', () => {
  assert.equal(layout([12, 41, 108, 76, 76]).zero, null);
  assert.equal(layout([12, 41, 108, 76, 76, -2, 63, 72, 59]).zero.top, true);
  assert.equal(layout([-5, -1, 0, 1, 5]).zero.top, false);
  assert.equal(layout([-108, -76, 2]).zero.top, true);
  assert.equal(pairedDifferenceLayout({ bins: [1, 99], min: -1, max: 100 }).zero.top, true);
});
