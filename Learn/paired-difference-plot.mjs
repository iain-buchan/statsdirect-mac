// The paired card receives either complete first-minus-second differences or counts in equal-width bins.
// Points that would overlap are stacked. A selection that needs more than twelve rows, such as many close
// differences and one far one, is counted in the bins the program uses above 100 pairs, so the plot stays short.
export const tallestStack = 12;
const left = 18, right = 282;

export function pairedDifferenceLayout(plot) {
  const { min, max } = plot;
  const span = max - min;
  // Halving first keeps a span beyond the largest double finite. The program bins with the same fraction.
  const fraction = value => Number.isFinite(span) ? (value - min) / span : (value / 2 - min / 2) / (max / 2 - min / 2);
  const position = value => min === max ? (left + right) / 2 : left + fraction(value) * (right - left);
  // A dashed line marks zero when the differences change sign. Near an end of the axis its label would
  // overlap the smallest or largest value there, so the label goes at the top of the line instead.
  const x = min < 0 && max > 0 ? position(0) : null;
  const zero = x == null ? null : { x, top: x - left <= 46 || right - x <= 46 };
  if (!plot.values) return { position, zero, bins: plot.bins };
  // Keep each x coordinate exact. Lift overlapping points, including ties, into the next free row.
  const sorted = [...plot.values].sort((a, b) => a - b);
  const lastX = [];
  const dots = sorted.map(value => {
    const x = position(value);
    let lane = lastX.findIndex(previous => x - previous >= 7);
    if (lane < 0) lane = lastX.length;
    lastX[lane] = x;
    return { x, lane, value };
  });
  if (lastX.length <= tallestStack) return { position, zero, sorted, dots, lanes: lastX.length };
  const bins = new Array(min === max ? 1 : 16).fill(0);
  for (const value of sorted) bins[min === max ? 0 : Math.min(Math.floor(fraction(value) * bins.length), bins.length - 1)]++;
  return { position, zero, bins };
}

export function pairedDifferencePlot(plot) {
  const figure = document.createElement('figure');
  figure.className = 'paired-difference-plot';
  const caption = document.createElement('figcaption');
  caption.textContent = `${plot.first} − ${plot.second} · ${plot.count} complete ${plot.count === 1 ? 'pair' : 'pairs'}`;
  figure.append(caption);

  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  svg.setAttribute('role', 'img');
  const add = (tag, attributes, text) => {
    const el = document.createElementNS(svg.namespaceURI, tag);
    for (const [key, value] of Object.entries(attributes)) el.setAttribute(key, String(value));
    if (text != null) el.textContent = text;
    svg.append(el);
    return el;
  };
  const { min, max } = plot;
  const width = right - left;
  const layout = pairedDifferenceLayout(plot);
  const { position } = layout;
  function compact(value) {
    const magnitude = Math.abs(value);
    const scientific = magnitude >= 1e7 || (magnitude > 0 && magnitude < .0001);
    return value.toLocaleString(undefined, { maximumSignificantDigits: 6, notation: scientific ? 'scientific' : 'standard' });
  }
  const format = min !== max && compact(min) === compact(max) ? String : compact;
  let baseline;
  let description;
  if (layout.dots) {
    baseline = Math.max(32, 12 + 7 * layout.lanes);
    for (const { x, lane, value } of layout.dots)
      add('circle', { cx: x, cy: baseline - 4 - 7 * lane, r: 2.9, 'data-value': value });
    description = 'Paired differences, in ascending order: ' + layout.sorted.map(format).join(', ') + '.';
  } else {
    const { bins } = layout;
    baseline = 86;
    const highest = Math.max(...bins);
    const binWidth = width / bins.length;
    bins.forEach((count, index) => {
      if (!count) return;
      // Every count stays visible, so a single far difference shows beside a tall bar.
      const height = Math.max(count / highest * 70, 3);
      add('rect', { x: bins.length === 1 ? position(min) - 4 : left + index * binWidth + 0.5,
        y: baseline - height, width: bins.length === 1 ? 8 : binWidth - 1, height, 'data-count': count });
    });
    description = `Histogram from ${format(min)} to ${format(max)}. Counts from left to right: ${bins.join(', ')}.`;
    // A zero label at the top right would overlap the highest count, which then moves to the left.
    const clear = layout.zero?.top && layout.zero.x > (left + right) / 2;
    add('text', clear ? { x: left, y: 10 } : { x: right, y: 10, 'text-anchor': 'end' }, `Highest count ${highest}`);
  }
  svg.setAttribute('viewBox', `0 0 300 ${baseline + 22}`);
  svg.setAttribute('aria-label', caption.textContent + '. ' + description);
  add('line', { x1: left, x2: right, y1: baseline, y2: baseline });
  if (layout.zero) {
    const { x, top } = layout.zero;
    add('line', { x1: x, x2: x, y1: 12, y2: baseline, 'stroke-dasharray': '2 3', opacity: 0.5 });
    add('text', { x, y: top ? 10 : baseline + 15, 'text-anchor': 'middle' }, '0');
  }
  if (min === max) add('text', { x: position(min), y: baseline + 15, 'text-anchor': 'middle' }, format(min));
  else {
    add('text', { x: left, y: baseline + 15 }, format(min));
    add('text', { x: right, y: baseline + 15, 'text-anchor': 'end' }, format(max));
  }
  figure.append(svg);
  return figure;
}
