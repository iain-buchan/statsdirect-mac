import React from 'react';
import {CompactSelection, type GridCell, type GridSelection, type Item} from '@glideapps/glide-data-grid';
import {frozenPositions} from './worksheet-freeze.mjs';
import {columnName} from './store.mjs';
import {fontFamily} from './worksheet-appearance.mjs';

type Props = {
  rows:number; cols:number; columns:{width:number}[]; width:number;
  markerWidth:number; headerHeight:number; rowHeight:number;
  viewport:{x:number;tx:number};
  physical:(xy:Item)=>number[];
  content:(xy:Item)=>GridCell;
  store:{formats:Map<string,any>; comments:Map<string,any>; settings:{fontName:string;fontSize:number;gridLines:boolean}};
  selection:GridSelection;
  select:(next:GridSelection)=>void;
  menu:(c:number,r:number,event:React.MouseEvent)=>void;
};

// Glide has fixed columns and bottom rows only. When the top scrolls out of
// view, paint just its visible cells. Hit targets carry their own coordinates
// so clicking cannot activate a scrolled cell underneath the frozen row.
export function FrozenRows({rows,cols,columns,width,markerWidth,headerHeight,rowHeight,
  viewport,physical,content,store,selection,select,menu}:Props) {
  const overlay=React.useRef<HTMLDivElement>(null);
  const [available,setAvailable]=React.useState(width);
  React.useLayoutEffect(()=>{
    const scroller=overlay.current?.parentElement?.querySelector('.dvn-scroller');
    if (!scroller) return;
    const measure=()=>setAvailable(scroller.clientWidth);
    measure();
    const observer=new ResizeObserver(measure);
    observer.observe(scroller);
    return ()=>observer.disconnect();
  },[]);
  const visibleWidth=Math.min(width,available);
  const positions=frozenPositions(columns,cols,viewport,visibleWidth,markerWidth);
  if (markerWidth) positions.unshift([-1,0,markerWidth]);
  const {settings}=store, active=selection.current;
  function choose(x:number,y:number,event:React.MouseEvent) {
    if (event.button!==0 || event.ctrlKey) return;
    event.preventDefault();
    const empty={columns:CompactSelection.empty(),rows:CompactSelection.empty()};
    if (x<0) {
      const start=event.shiftKey?selection.rows.first()??y:y;
      const base=event.metaKey ? selection : empty;
      select({...base,rows:base.rows.add([Math.min(start,y),Math.max(start,y)+1])});
    } else if (event.shiftKey && active) {
      const [a,b]=active.cell;
      select({...selection,current:{...active,range:{x:Math.min(a,x),y:Math.min(b,y),width:Math.abs(a-x)+1,height:Math.abs(b-y)+1}}});
    } else {
      const stack=event.metaKey && active ? [...active.rangeStack,active.range] : [];
      select({...event.metaKey ? selection : empty,current:{cell:[x,y],range:{x,y,width:1,height:1},rangeStack:stack}});
    }
  }
  const selectedAreas=active ? [...active.rangeStack,active.range] : [];
  return <div ref={overlay} className="frozen-rows" role="group" aria-label="Frozen rows" style={{top:headerHeight,height:rows*rowHeight,width:visibleWidth}}
    onWheel={event=>{
      const scroller=event.currentTarget.parentElement?.querySelector('.dvn-scroller');
      const unit=event.deltaMode===1?rowHeight:event.deltaMode===2?scroller?.clientHeight||rowHeight:1;
      scroller?.scrollBy(event.deltaX*unit,event.deltaY*unit);
    }}>
    {Array.from({length:rows},(_,y)=>positions.map(([x,left,width])=>{
      const marker=x<0;
      const [c,r]=physical([Math.max(0,x),y]);
      const key=c+','+r;
      const cell=marker ? undefined : content([x,y]);
      const format=marker ? undefined : store.formats.get(key);
      const label=marker ? String(r+1) : cell && 'displayData' in cell ? String(cell.displayData) : '';
      const selected=selection.rows.hasIndex(y) || selection.columns.hasIndex(x) ||
        selectedAreas.some(area=>x>=area.x && x<area.x+area.width && y>=area.y && y<area.y+area.height);
      return <button key={x+','+y} type="button" tabIndex={-1}
        aria-label={marker?'Row '+(r+1):columnName(c)+(r+1)+' '+label}
        className={(marker?'row-number':'frozen-value')+(!marker && store.comments.has(key)?' commented':'')}
        aria-pressed={selected}
        onMouseDown={e=>choose(x,y,e)}
        onClick={e=>{if (e.detail===0) choose(x,y,e);}}
        onDoubleClick={e=>{if (!marker && !e.ctrlKey) document.getElementById('cellValue')?.focus();}}
        onContextMenu={e=>menu(marker?-1:c,r,e)}
        style={{top:y*rowHeight,left,width,height:rowHeight,zIndex:x<cols?1:0,
          textAlign:marker?'center':cell?.contentAlign || 'left',
          ...(cell?.themeOverride?.cellHorizontalPadding===undefined ? {} : {padding:'0 '+cell.themeOverride.cellHorizontalPadding+'px'}),
          ...(marker ? {} : {
            color:format?.color, backgroundColor:selected?'#dbeae5':format?.background,
            fontFamily:fontFamily(format?.fontName || settings.fontName),fontSize:format?.fontSize || settings.fontSize,
            fontWeight:format?.bold?'bold':'normal', fontStyle:format?.italic?'italic':'normal',
            textDecoration:format?.underline?'underline':'none',
            borderColor:settings.gridLines?undefined:'transparent'
          })}}>{label}</button>;
    }))}
  </div>;
}
