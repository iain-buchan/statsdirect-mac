import React,{useLayoutEffect,useRef,useState} from 'react';
import {columnName} from './store.mjs';
import {formats} from './worksheet-appearance.mjs';

const titles = {
  formatCells:'Format Cells', defaultFont:'Default Font', sheetSettings:'Sheet Settings',
  insertComment:'Insert Comment', editComment:'Edit Comment', autoFilter:'AutoFilter', sort:'Sort'
};
export type DialogRequest = {
  command:keyof typeof titles; token:string; address:string; sheet:string;
  settings:{fontName:string;fontSize:number;headings:boolean;gridLines:boolean};
  format:Record<string,any>; comment:string; columns:{index:number;label:string}[]; column?:number; headerRow:boolean; hidden:boolean;
  sortScope?:{manual:number;withHeader:number;hiddenColumns:number;hiddenBeside:string[];filtered:number};
};
// Hidden columns that hold data in the rows of a sort block but are not part of it.
function besideNote(letters:string[]) {
  if (!letters.length) return '';
  const names=letters.length>3 ? [...letters.slice(0,3),(letters.length-3)+' more'] : letters;
  return names.length===1
    ? ` Column ${names[0]} is hidden and outside this block, so its values will not move with the rows. To include it, cancel, unhide it, and select it with the others.`
    : ` Columns ${names.slice(0,-1).join(', ')} and ${names.at(-1)} are hidden and outside this block, so their values will not move with the rows. To include them, cancel, unhide them, and select them with the others.`;
}
export function needsWorksheetDialog(command:string, options:object) {
  return Object.hasOwn(titles,command) && !Object.keys(options).length;
}

// A native HTML modal keeps the underlying editor inert. OK revalidates the
// worksheet and selection against the token that opened the form.
export function WorksheetDialog({request,finish}:{
  request:DialogRequest;
  finish:(options?:object)=>string;
}) {
  const {command,settings,format,columns} = request;
  const dialog = useRef<HTMLDialogElement>(null);
  const [error,setError] = useState('');
  const [mode,setMode] = useState('equals');
  const [header,setHeader] = useState(request.headerRow);
  const [confirmed,setConfirmed] = useState(false);
  const hiddenRows=(header?request.sortScope?.withHeader:request.sortScope?.manual)??0;
  const [keys,setKeys] = useState([{key:columns[0]?.index,descending:false}]);
  // The add button disappears after adding the last available key.
  // Move focus to the affected key only after React has rendered it.
  const focusKey=useRef<number | null>(null);
  useLayoutEffect(()=>{
    if (focusKey.current!==null) {
      dialog.current?.querySelector<HTMLSelectElement>(`[data-sort-key="${focusKey.current}"] select`)?.focus();
      focusKey.current=null;
    }
  },[keys.length]);
  const addKey=()=>{
    const first=columns.find(col=>!keys.some(k=>k.key===col.index));
    if (first) {
      focusKey.current=keys.length+1;
      setKeys([...keys,{key:first.index,descending:false}]);
    }
  };
  const fields = useRef(new Set<string>());
  const style = command === 'formatCells';
  const note = command === 'insertComment' || command === 'editComment';
  useLayoutEffect(()=>{
    const el = dialog.current!;
    el.showModal();
    el.querySelector<HTMLElement>('textarea, input, select')?.focus();
    return ()=>el.close();
  },[]);
  const submit = (event:React.FormEvent<HTMLFormElement>)=>{
    event.preventDefault();
    const data=new FormData(event.currentTarget);
    const text=(name:string)=>String(data.get(name)??'');
    let options:object;
    if (note) options={text:text('comment')};
    else if (command==='sheetSettings') options={gridLines:data.has('gridLines'),headings:data.has('headings')};
    else if (command==='sort') {
      if (hiddenRows && !confirmed) return;
      options=hiddenRows?{keys,header,confirmed:true}:{keys,header};
    }
    else if (command==='autoFilter') options={column:Number(data.get('column')),mode,query:text('query'),header:data.has('header')};
    else {
      const font={fontName:text('fontName').trim(),fontSize:Number(data.get('fontSize'))};
      if (style) {
        const values:Record<string,any> = {
          ...font,numberFormat:text('numberFormat'),color:text('color'),background:text('background'),align:text('align'),
          bold:data.has('bold'),italic:data.has('italic'),underline:data.has('underline')
        };
        if (!fields.current.size) { finish(); return; }
        options={format:Object.fromEntries([...fields.current].map(name=>[name,values[name]]))};
      } else options=font;
    }
    setError(finish(options));
  };
  return <dialog ref={dialog} className="worksheet-dialog" aria-labelledby="worksheet-dialog-title"
    aria-describedby={['sort','defaultFont','autoFilter'].includes(command)?'worksheet-scope worksheet-explanation':'worksheet-scope'}
    onCancel={event=>{event.preventDefault();finish();}}>
    <form onSubmit={submit} onChange={event=>{const name=(event.target as HTMLInputElement).name;if(name)fields.current.add(name);}}>
      <header>
        <h2 id="worksheet-dialog-title">{titles[command]}</h2>
        <p id="worksheet-scope">{request.sheet}{(note || style || command==='autoFilter' || command==='sort') && request.address ? ' · '+request.address : ''}</p>
      </header>
      {note && <label>Comment<textarea name="comment" defaultValue={request.comment} maxLength={32767} required rows={5}/></label>}
      {command==='sheetSettings' && <fieldset>
        <legend>Show on this worksheet</legend>
        <label><input type="checkbox" name="gridLines" defaultChecked={settings.gridLines}/>Gridlines</label>
        <label><input type="checkbox" name="headings" defaultChecked={settings.headings}/>Row and column headings</label>
      </fieldset>}
      {command==='sort' && <>
        <label><input type="checkbox" name="header" checked={header} onChange={e=>{setHeader(e.currentTarget.checked);setConfirmed(false);}}/>First selected row has column names</label>
        {keys.map(({key,descending},i)=><div className="sort-key" key={i} role="group" data-sort-key={i+1} aria-label={'Sort key '+(i+1)}>
          <label>{i===0?'Sort by':'Then by'}<select value={key} onChange={e=>{
            const next=Number(e.currentTarget.value);
            setKeys(keys.map((k,j)=>j===i?{...k,key:next}:k.key===next?{...k,key}:k));
          }}>{columns.map(({index,label})=><option key={index} value={index}>{header?label:columnName(index)}</option>)}</select></label>
          <label>Order<select value={descending?'descending':'ascending'} onChange={e=>{
            const next=e.currentTarget.value==='descending';
            setKeys(keys.map((k,j)=>j===i?{...k,descending:next}:k));
          }}><option value="ascending">Low to high</option><option value="descending">High to low</option></select></label>
          {keys.length>1 && <button type="button" aria-label={'Remove sort key '+(i+1)}
            onClick={()=>{
              focusKey.current=Math.min(i+1,keys.length-1);
              setKeys(keys.filter((_,j)=>i!==j));
            }}>Remove</button>}
        </div>)}
        {columns.length>keys.length && <button className="add-key" type="button" onClick={addKey}>Add sort key</button>}
        <p id="worksheet-explanation" aria-live="polite">Sort the selected cells in place. Columns outside this block stay in their current order.
          {request.sortScope?.hiddenColumns?' Hidden columns in this block move with their rows.':''}
          {besideNote(request.sortScope?.hiddenBeside ?? [])}
          {request.sortScope?.filtered?' Filtered rows stay in place.':''}
          {hiddenRows?` The sort includes ${hiddenRows} hidden row${hiddenRows===1?'':'s'}. The same row positions stay hidden, so previously hidden values may become visible.`:''}
        </p>
        {hiddenRows>0 && <label><input type="checkbox" name="confirmHidden" checked={confirmed}
          onChange={e=>setConfirmed(e.currentTarget.checked)}/>Include rows hidden by hand</label>}
      </>}
      {command==='autoFilter' && <>
        <label>Column<select name="column" defaultValue={request.column}>{columns.map(({index,label})=><option key={index} value={index}>{label}</option>)}</select></label>
        <label>Show rows where the value<select name="mode" value={mode} onChange={event=>setMode(event.target.value)}>
          <option value="equals">Equals</option><option value="contains">Contains</option>
          <option value="blank">Is blank</option><option value="nonblank">Is not blank</option>
        </select></label>
        {(mode==='equals' || mode==='contains') && <label>Value<input name="query" required/></label>}
        <label><input type="checkbox" name="header" defaultChecked={request.headerRow}/>First selected row has column names</label>
        <p id="worksheet-explanation">Choose AutoFilter again to remove this filter. To save it in Excel, include a visible header row and keep the criterion within 255 characters. Otherwise remove the filter before saving.</p>
      </>}
      {command==='defaultFont' && <p id="worksheet-explanation">Applies to every worksheet in this workbook.</p>}
      {style && <label>Number format<select name="numberFormat" defaultValue={format.numberFormat||'General'}>
        {formats.map(label=><option key={label}>{label}</option>)}
      </select></label>}
      {(style || command==='defaultFont') && <div className="worksheet-font">
        <label>Font<input name="fontName" list="worksheet-fonts" maxLength={63} placeholder="System font"
          defaultValue={(style && format.fontName)||settings.fontName}/></label>
        <datalist id="worksheet-fonts">{['Arial','Aptos','Calibri','Courier New','Georgia','Helvetica Neue','Menlo','Times New Roman'].map(f=><option key={f}>{f}</option>)}</datalist>
        <label>Size<input name="fontSize" type="number" min={8} max={72} step={1} required defaultValue={(style && format.fontSize)||settings.fontSize}/></label>
      </div>}
      {style && <>
        <fieldset>
          <legend>Text</legend>
          <label><input type="checkbox" name="bold" defaultChecked={!!format.bold}/>Bold</label>
          <label><input type="checkbox" name="italic" defaultChecked={!!format.italic}/>Italic</label>
          <label><input type="checkbox" name="underline" defaultChecked={!!format.underline}/>Underline</label>
        </fieldset>
        <div className="worksheet-colors">
          <label>Alignment<select name="align" defaultValue={format.align||'general'}>
            <option value="general">General</option><option value="left">Left</option><option value="center">Centre</option><option value="right">Right</option>
          </select></label>
          <label>Text colour<input type="color" name="color" defaultValue={format.color||'#1b2c35'}/></label>
          <label>Fill colour<input type="color" name="background" defaultValue={format.background||'#ffffff'}/></label>
        </div>
      </>}
      {error && <p role="alert">{error}</p>}
      <div className="dialog-actions">
        <button type="button" onClick={()=>finish()}>Cancel</button>
        <button type="submit" disabled={hiddenRows>0 && !confirmed}>{command==='autoFilter'?'Filter':command==='sort'?'Sort':'OK'}</button>
      </div>
    </form>
  </dialog>;
}
