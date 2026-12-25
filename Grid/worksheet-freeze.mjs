// The saved split is physical. Restrict the displayed split to this viewport,
// leaving room for scrolling and Glide's add-row control. Resizing restores
// the original split without modifying the workbook.
export function freezeLayout(view,split,columns,size,markerWidth,headerHeight,rowHeight) {
  const across=Math.min(view.columns.count,view.columns.rank(split.col));
  const down=Math.min(view.rows.count,view.rows.rank(split.row));
  const maxWidth=size.width-markerWidth-96;
  let used=0, cols=0;
  while (cols<across && cols+1<view.columns.count && used+columns[cols].width<=maxWidth) {
    used+=columns[cols++].width;
  }
  const rows=Math.max(0,Math.min(down,view.rows.count-1,Math.floor((size.height-headerHeight)/rowHeight)-2));
  return {cols,rows,clamped:cols<across || rows<down};
}

// The first scrollable column returned by Glide may be partially visible.
// Draw the fixed cells above it, including the row number when present.
export function frozenPositions(columns,fixed,viewport,width,markerWidth) {
  const result=[];
  let left=markerWidth;
  function add(x) {
    result.push([x,left,columns[x].width]);
    left+=columns[x].width;
  }
  for (let x=0;x<fixed;x++) add(x);
  if (viewport.x>=fixed) left+=viewport.tx;
  for (let x=Math.max(fixed,viewport.x);x<columns.length && left<width;x++) add(x);
  return result;
}
