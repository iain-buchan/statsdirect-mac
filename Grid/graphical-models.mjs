import {decodeDiagram,encodeDiagram} from './graphical-file.mjs';
import {blank, example, validate, analyse, cycle} from '../Content/GraphicalModels/model.mjs';
import {diagram, exportSVG, reportSVG, bounds, arrange} from './graphical-diagram.mjs';
import {linkKey as key, linkPlace, linkBook, gaveUp, relocate, answered} from './graphical-links.mjs';

const $ = id => document.getElementById(id);
const post = (action,fields={}) => window.webkit.messageHandlers.graphicalModels.postMessage({...fields,action});
const element = (type,text,cls) => {
  const e = document.createElement(type);
  if (text !== undefined) e.textContent = text;
  if (cls) e.className = cls;
  return e;
};
const icons = {
  how:'M9 8a3 3 0 1 1 5 2c-1 1-2 1-2 4M12 17v.3 M22 12a10 10 0 1 1-20 0 10 10 0 1 1 20 0',
  new:'M12 4v16M4 12h16',open:'M2 19V5h8l2 3h9v4M2 19l4-8h16l-4 8H2',
  save:'M4 3h13l3 3v15H4z M8 3v6h8V3M8 20v-7h8v7',svg:'M12 15V3m-5 5 5-5 5 5M5 12H3v9h18v-9h-2',
  connect:'M2 18a3 3 0 1 1 6 0 3 3 0 1 1-6 0M16 6a3 3 0 1 1 6 0 3 3 0 1 1-6 0M8 15l6-6m-5 0h5v5',
  groups:'M2 4h13v12H2zM9 8h13v12H9z',
  arrange:'M9 2h6v5H9zM2 16h6v5H2zM16 16h6v5h-6zM12 7v4M5 16v-5h14v5',
  undo:'M9 5l-6 6 6 6M3 11h12a6 6 0 0 1 6 6v2',redo:'M15 5l6 6-6 6m6-6H9a6 6 0 0 0-6 6v2',
  return:'M20 12H4m6-6-6 6 6 6',read:'M3 4h18v16H3zM3 10h18M9 10v10',refresh:'M20 4v6h-6M4 20v-6h6M4 10a8 8 0 0 1 15-2M20 14a8 8 0 0 1-15 2',
};
for (const [key,d] of Object.entries(icons)) {
  const icon=document.createElementNS('http://www.w3.org/2000/svg','svg');
  icon.setAttribute('viewBox','0 0 24 24');icon.setAttribute('aria-hidden','true');
  const path=document.createElementNS(icon.namespaceURI,'path');
  for(const [k,v] of Object.entries({d,stroke:'currentColor',fill:'none','stroke-width':1.8,'stroke-linecap':'round','stroke-linejoin':'round'})) path.setAttribute(k,v);
  icon.append(path);$(key).prepend(icon);
}

let model=blank(), result=analyse(model), saved=JSON.stringify(model);
let selected='', pending='', connecting=false, fileBusy=false, reporting=false;
// The diagram's own file, as the host's token for it and its name: the page never learns where the file is. `listed` says
// where the headings in the list came from: the worksheet selection or a confirmed row and columns.
let file=null, listed=null;
let history=[], future=[], entries=[], books=[], sheets=[], book=null, sheet=null, readStamp='', epoch=0;
let readGeneration=0, editGeneration=0;
// Where the column of each link is now, by link, as the app last answered (Windows 5.4.19): the app looks, and the user confirms
// nothing. Without an answer the page shows the column letter and says nothing.
let places=new Map(), asking=0, told='';
const place = n=>(n.link&&places.get(key(n)))||{state:gaveUp(n)?'changed':''};
const missing = n=>place(n).state==='changed';
const closed = n=>['closed','here'].includes(place(n).state);
// The variable that has a column: a column can be linked to one variable only.
const linkedAt = (l,except='')=>model.nodes.find(n=>n.id!==except&&n.link&&linkPlace(n.link)===linkPlace(l));
const find = id=>model.nodes.find(n=>n.id===id);
function caption(n) {
  const prefix=n.link?n.link.column+' · ':'';
  const duplicate=model.nodes.some(o=>o!==n && o.label===n.label && o.link?.column===n.link?.column);
  return prefix + n.label + (duplicate?' ('+(model.nodes.indexOf(n)+1)+')':'');
}
// The name without its column, for a sentence.
const plain=(n,graph=model)=>n.label+(graph.nodes.some(o=>o!==n&&o.label===n.label)?' ('+(graph.nodes.indexOf(n)+1)+')':'');
function clipName(s) {
  return s.slice(0,160).replace(/[\uD800-\uDBFF]$/,'').trim();
}
function notice(text, warn=false) {
  $('notice').classList.toggle('warn',warn); $('notice').textContent=text;
}
function fail(error) { notice(error.message || String(error),true); }
function run(fn) { return async event=>{ try { await fn(event); } catch(e) {fail(e);} }; }
function click(id,fn) { $(id).onclick=run(fn); }
function options(id,rows,value,empty) {
  const s=$(id), opts=rows.map(([v,name])=>new Option(name,v));
  if (empty !== undefined) opts.unshift(new Option(empty,''));
  s.replaceChildren(...opts);
  if (opts.some(o=>o.value===String(value))) s.value=String(value);
  s.disabled=!rows.length;
}
function dialog(title,lines,items) {
  if ($('dialog').open) return Promise.resolve('');
  $('question').textContent=title;
  $('detail').replaceChildren(...lines.map(s=>element('p',s)));
  const panel=$('dialog');panel.returnValue='';
  $('actions').replaceChildren();
  return new Promise(resolve=>{
    // WebKit queues the close event. Finish this choice before the next input
    // can arrive, including a keyboard selection immediately after Escape.
    const finish=value=>{panel.close(value);resolve(value);};
    panel.oncancel=event=>{event.preventDefault();finish('');};
    for(const [value,label,cls] of items) {
      const button=element('button',label,cls); button.value=value;
      button.onclick=()=>finish(value); $('actions').append(button);
    }
    panel.showModal();
  });
}
const confirmAction=async (title,lines,label,cls='primary')=>
  await dialog(title,lines,[['','Cancel'],['yes',label,cls]])==='yes';

function tell(dirty=false) {
  const text=JSON.stringify(model);
  post('state',{text,file:file?.token||'',dirty:dirty||saved!==text,drawn:model.nodes.length>0}).catch(fail);
  storage();
}
function track(dirty=false) {
  ++editGeneration;tell(dirty);
  if(model.nodes.some(n=>n.link&&!places.has(key(n))))checkLinks();
}
// A link that follows its column moves in the diagram, in what Undo and Redo hold, and in the state that counts as unchanged:
// it is no edit of the user's, and Undo passes over it.
function follow(moves) {
  const unchanged=saved?JSON.parse(saved):null;
  for(const graph of [model,...history,...future,...(unchanged?[unchanged]:[])])relocate(graph.nodes,moves);
  if(unchanged)saved=JSON.stringify(unchanged);
}
// A diagram inside the workbook: the workbook's own record says which of its links still have their column, whatever the heading says
// now. After a column was deleted, another one with its heading may hold something else, so only the user links it (as on Windows).
function recorded(n,answer) {
  const own=binding&&Object.hasOwn(binding.record.anchors,n.id)&&['same','changed'].includes(answer.state)
    ?binding.record.diagram.nodes.find(v=>v.id===n.id):null;
  if(!own||key(own)!==key(n))return answer;
  return binding.record.confirmed.includes(n.id)?{...n.link,state:'same'}:{state:'changed'};
}
// Asked when a link is new to the page, and after every look at the open workbooks.
async function checkLinks() {
  const mine=++asking, linked=[...new Map(model.nodes.filter(n=>n.link).map(n=>[key(n),n])).values()];
  if(!linked.length) {places.clear();told='';workbookLinks();return;}
  const found=await post('check',{links:linked.map(n=>({...n.link,workbook:linkBook(n)}))}).catch(()=>null);
  if(mine!==asking||!Array.isArray(found)||found.length!==linked.length)return;
  const now=answered(linked,found.map((a,i)=>recorded(linked[i],a)),places);
  places=now.places;
  if(now.moves.size) {follow(now.moves);captions();tell();}
  headings();linkProperties();draw();workbookLinks();
  // Said once, when it changes; Workbook links has the rest.
  const gone=model.nodes.filter(missing), lost=gone.length?JSON.stringify(gone.map(n=>[n.id,key(n)])):'';
  if(lost&&lost!==told)notice(gone.length+(gone.length===1?' linked column was':' linked columns were')+' not found. See Workbook links.',true);
  else if(now.moved)notice(now.moved===1?'1 linked column has moved in the worksheet. Its link follows it.'
    :now.moved+' linked columns have moved in the worksheet. Their links follow them.');
  else if(told&&!lost)notice(model.nodes.some(closed)?'The workbook of the linked columns is not open.':'Every linked column is found.');
  told=lost;
}
function record(old, next) {
  const clean=validate(next);
  if (JSON.stringify(clean)===JSON.stringify(old)) return false;
  history.push(old); if(history.length>80) history.shift();
  future=[];model=clean;pending='';result=analyse(model);
  track();return true;
}
function edit(fn, message='', refit=false) {
  const next=structuredClone(model);
  try {
    fn(next);
    if (record(model,next)) {
      notice(message || 'Diagram changed. Save to keep a local copy.');
      render(); if(refit) fit();
    }
  } catch(e) {render();fail(e);}
}
function restore(from,to) {
  if (!from.length) return;
  to.push(model);model=from.pop();pending='';result=analyse(model);
  render();track();notice('Diagram updated.');
}
function replace(next, clean, message, from=null) {
  const checked=validate(next); // Validate before dropping the current diagram, links or undo history.
  relocate(checked.nodes); // Earlier versions could link two variables to one column.
  binding=null;file=from;
  model=checked; saved=clean?JSON.stringify(model):''; places.clear();told='';
  $('manual').value='';$('latent').checked=false;
  $('cause').value='';$('effect').value='';
  history=[]; future=[];selected='';pending='';connecting=false;
  result=analyse(model); show('total');render();fit();track();
  notice(message);
}
// `report`: the diagram comes from a picture in the report of that name. It has no file, so Save asks for a name.
function openText(text, from=null, report='') {
  replace(decodeDiagram(text),true,report?'Opened the diagram in '+report+'. Add to report adds the changed diagram as a new item.'
    :from?'Opened '+from.name+'.':'Diagram opened.',from);
}
// Save diagram writes the editable diagram to a file of its own: it asks for a name the first time and then saves to the
// same file. Save As asks for another name. A picture is exported under a name asked for each time.
async function save(picture=false, another=false) {
  if (fileBusy) return;
  const current=validate(model);
  const text=picture? exportSVG(current):encodeDiagram(current);
  fileBusy=true;
  try {
    const written=JSON.stringify(current);
    const reply=await post(picture?'svg':'save',{text,title:current.title,file:picture?'':file?.token||'',another});
    if (!reply) return;
    if (picture) {notice('SVG picture exported. Save the diagram to keep an editable copy.');return true;}
    saved=written;file={token:reply.file,name:reply.name};track();
    notice('Saved '+reply.name+'.'+(hasChanges()?' Later edits are unsaved.':''));
    return true;
  } finally {fileBusy=false;}
}
function hasChanges() { return JSON.stringify(model)!==saved; }
// Another diagram takes the place of the one on screen: New, Example, Open diagram, a file from the File menu, or one of the
// diagrams in the workbook. Unsaved changes are asked about first.
async function canReplace(checkTarget) {
  if (!hasChanges()) return true;
  const before=editGeneration, versions=stamp();
  if(!await confirmAction('Discard unsaved changes?',['Save the diagram first if you want to keep your edits.'],'Discard','danger'))return false;
  if(before!==editGeneration||stamp()!==versions)throw Error('The workbook or diagram changed. Check it and try again.');
  checkTarget?.();
  return true;
}

function show(which) {
  for(const name of ['total','variable']) {
    $(name).setAttribute('aria-pressed',String(name===which));$(name+'Body').hidden=name!==which;
  }
}
const measured = () => model.nodes.filter(n=>!n.hidden);
function results() {
  const choices = measured().map(n=>[n.id,caption(n)]);
  for (const role of ['exposure','outcome']) options(role,choices,model[role],'Choose a variable');
  $('sets').replaceChildren(element('p',result.message,result.status==='time'?'note warn':''));
  if (result.status==='time') for(const text of result.timeWarnings.slice(1,5)) $('sets').append(element('p',text,'hint'));
  $('proposal').hidden=$('pathPanel').hidden=result.status!=='ready';
  if (result.status!=='ready') return;
  for (const set of result.sets) {
    const choice=element('button',set.map(id=>caption(find(id))).join(' + ')||'No adjustment needed');
    choice.onclick=()=>edit(m=>{m.adjust=[...set];},'Proposed adjustment updated.');
    $('sets').append(choice);
  }
  const checks=$('checks');checks.replaceChildren();
  for (const n of measured().filter(n=>n.id!==model.exposure && n.id!==model.outcome)) {
    const label=element('label',undefined,'check'), input=element('input');
    input.type='checkbox';input.value=n.id;input.checked=model.adjust.includes(n.id);
    input.onchange=()=>{
      edit(m=>{m.adjust=input.checked?[...m.adjust,n.id]:m.adjust.filter(id=>id!==n.id);},'Checked your proposed adjustment.');
      [...checks.querySelectorAll('input')].find(box=>box.value===n.id)?.focus({preventScroll:true});
    };
    label.append(input,document.createTextNode(caption(n)));checks.append(label);
  }
  $('verdict').textContent=result.proposedMessage;
  $('verdict').classList.toggle('warn',!result.valid);
  $('paths').replaceChildren();
  for(const p of result.paths) {
    const row=element('details');row.open=result.paths.length<=4;
    row.append(element('summary',p.route),element('p',(p.open?'Open. ':'Blocked. ')+p.description));
    $('paths').append(row);
  }
  if (!result.paths.length) $('paths').append(element('p','No path connects these variables.'));
  if (result.pathsTruncated) $('paths').append(element('p','Only a sample of paths is shown. The adjustment test uses the full graph.','hint'));
  $('paths').append(element('p','These conclusions depend on the arrows you draw. They do not estimate the effect.','hint'));
}
function properties() {
  $('selected').value=selected;
  const n=find(selected);
  $('prop').hidden=$('links').hidden=!n;$('delete').disabled=!n;
  if(!n)return;
  $('label').value=n.label; $('group').value=n.group; $('pin').checked=n.pin; $('time').value=n.time??'';
  $('role').value=n.hidden?'hidden':n.id===model.exposure?'exposure':n.id===model.outcome?'outcome':'measured';
  linkProperties();
}
// A worksheet refresh may arrive while a label, group or time edit is pending.
// Only update source controls, never re-populate the editor's text fields.
function linkProperties() {
  const n=find(selected);
  if(!n)return;
  const l=n.link;
  $('linkInfo').textContent=l
    ?(missing(n)?'Not found · ':'')+linkBook(n)+' / '+l.sheet+' / '+l.column+(l.row||'')+' · '+(l.heading||'Column letter')+
      (missing(n)?'. The heading is gone, is there more than once, or is linked to another variable. Link this variable to its column.':closed(n)?'. This workbook is not open.'
        :place(n).state==='same'&&place(n).twin?'. Another column in this row has the same heading. Check that column '+l.column+' is the one you want.':'')
    :n.hidden?'Unmeasured variables cannot be linked.':'Read headings, then choose a column or drop it on the variable.';
  $('linkInfo').className=l&&missing(n)?'note warn':'hint';
  options('column',entries.filter(e=>!e.skipped).map(e=>[e.column,e.column+' · '+(e.heading||'Column letter')]),l?.column);
  $('link').disabled=n.hidden||$('column').disabled;$('unlink').disabled=!l;
}
function render() {
  if (!find(selected)) selected='';
  $('title').value=model.title;
  $('undo').disabled=!history.length;$('redo').disabled=!future.length;
  $('connect').setAttribute('aria-pressed',String(connecting));$('groups').setAttribute('aria-pressed',String(model.groups));
  $('canvas').classList.toggle('connecting',connecting);
  $('count').textContent=model.nodes.length+' variables · '+model.edges.length+' arrows';
  captions();properties();headings();draw();workbookLinks();updateLibrary();
}
// The lists that name the variables, with their column letters. No text field of the editor is among them.
function captions() {
  const choices=model.nodes.map(n=>[n.id,caption(n)]);
  options('selected',choices,selected,'Select a variable');
  options('cause',choices,$('cause').value || selected,'Choose…');
  options('effect',choices,$('effect').value,'Choose…');edgeButtons();
  results();
}
function edgeButtons() {
  const a=$('cause').value,b=$('effect').value;
  const exists=model.edges.some(([x,y])=>x===a&&y===b);
  $('addEdge').disabled=!a||!b||exists;$('removeEdge').disabled=!exists;
}
function addArrow(a,b) {
  pending='';
  if (model.edges.some(e=>e[0]===a && e[1]===b)) {notice('This arrow is already present.');draw();return;}
  const edges=[...model.edges,[a,b]],loop=cycle({...model,edges});
  if (loop.length) {
    const route=loop.slice(0,-1), start=route.indexOf(a);
    notice('Arrow refused. Loop through '+[...route.slice(start),...route.slice(0,start),a].map(id=>caption(find(id))).join(' → ')+'.',true);
    draw();return;
  }
  edit(m=>m.edges.push([a,b]),'Arrow added.');
}
function choose(id) {
  if (connecting && id) {
    if (pending) {addArrow(pending,id);return;}
    pending=id;notice('Choose the effect of '+caption(find(id))+'.');
  }
  selected=id;
  if (id) {$('cause').value=id;$('effect').value='';edgeButtons();}
  properties();draw();
}
function assign(m,role,id) {
  if (id) {
    const other=role==='exposure'?'outcome':'exposure';
    if(m[other]===id) m[other]='';
    m.adjust=m.adjust.filter(v=>v!==id);
  }
  m[role]=id;
}
function variableEdit(fn) {
  edit(m=>fn(m.nodes.find(n=>n.id===selected),m));
}
function node(label,hidden=false,link=null,point=null) {
  if (!label.trim()) throw new Error('Enter a variable name.');
  const id='v'+[...crypto.getRandomValues(new Uint32Array(3))].map(n=>n.toString(16).padStart(8,'0')).join('');
  let x=110,y=86;
  if (point) ({x,y}=point);
  else while(model.nodes.some(n=>Math.abs(n.x-x)<166&&Math.abs(n.y-y)<80)) {
    x+=194;if(x>670){x=110;y+=110;}
  }
  return {id,label:label.trim(),x,y,group:'',time:null,pin:false,hidden,link};
}
function add(n) {
  if(model.nodes.length>=80) return notice('A diagram can have up to 80 variables.',true);
  selected=n.id;edit(m=>m.nodes.push(n),'Variable added.',true);
}

const nfc = s=>s.normalize('NFC');
function stamp() { return JSON.stringify([book?.id,book?.revision,book?.name,sheet?.index,sheet?.name,sheet?.version,sheet?.revision]); }
function invalidate() {++readGeneration;entries=[];readStamp='';}
function clearEntries() { ++readGeneration;entries=[];readStamp='';headings();linkProperties(); }
function sourceControls() {
  for(const id of ['row','from','to','read']) $(id).disabled=!sheet;
  $('rowHint').textContent=sheet?.lettersOnly?'The import contains values only. Use row 0 for column letters.':'Use row 0 for letters only.';
}
function sourceChanged() {
  sourceControls();
  if(sheet?.lettersOnly) $('row').value=0;
  clearEntries();draw();
}
const letter = number => number<=0 ? '' : letter(Math.floor((number-1)/26))+String.fromCharCode(65+(number-1)%26);
async function catalog(preferred='', force=false) {
  const generation=++epoch;
  $('refresh').disabled=true;
  $('read').disabled=true;
  $('diagrams').disabled=true;
  try {
    await updateCatalog(generation,preferred,force);
    if(generation===epoch) await fetchLibrary(generation,book);
    if(generation===epoch) await checkLinks();
  } catch(e) {
    if(generation===epoch){ library=null;libraryDoc=''; }
    throw e;
  } finally {
    if(generation===epoch) {
      $('refresh').disabled=false;
      $('read').disabled=!sheet;
      updateLibrary();
    }
  }
}
async function updateCatalog(generation, preferred, force) {
  const list=await post('catalog');
  if(generation!==epoch) return;
  const old=stamp(), last=books.find(b=>b.active)?.id;
  const active=list.find(b=>b.active)?.id;
  const wanted=preferred||(last!==active && active?active:book?.id)||active;
  books=list;
  const candidates=books.filter(b=>b.available);
  book=candidates.find(b=>b.id===wanted) || candidates.find(b=>b.active) || candidates[0];
  options('book',candidates.map(b=>[b.id,b.name+(b.active?' · current':'')]),book?.id,
    book?undefined:'No workbook available');
  const same=old===stamp();
  // A report or script in front is no other workbook: the editor keeps its worksheet and its headings.
  if (!same || (last && active && last!==active)) invalidate();
  if(!book) {
    sheets=[];sheet=null;options('sheet',[],null,'No worksheet');sourceChanged();return;
  }
  const target=book;
  let current=[];
  try { current=await post('sheets',target); }
  catch(e) {
    if(generation!==epoch)return;
    invalidate();sheets=[];sheet=null;options('sheet',[],null,'Refresh to retry');sourceChanged();throw e;
  }
  if(generation!==epoch) return;
  sheets=current.filter(s=>!s.hidden);
  sheet=(same&&sheets.find(s=>s.index===sheet?.index&&s.name===sheet.name))||sheets.find(s=>s.active)||sheets[0];
  options('sheet',sheets.map(s=>[s.index,s.name]),sheet?.index,sheet?undefined:'No visible worksheet');
  if(old!==stamp()||!same||force||!sheet) {
    if(old!==stamp()) invalidate();
    if(!same && sheet) { $('from').value='A';$('to').value=letter(Math.min(5,sheet.columns)); }
    sourceChanged();
  } else {headings();linkProperties();draw();}
}
function matched(n,e) {
  const l=n.link;
  return l && e && !e.skipped && l.column===e.column && l.row===e.row && nfc(l.workbook)===nfc(e.workbook)
    && nfc(l.sheet)===nfc(e.sheet) && l.heading===e.heading;
}
function linkOf({workbook,sheet,row,column,heading}) {return {workbook,sheet,row,column,heading};}
function available() {
  return entries.filter(e=>!e.skipped&&!linkedAt(e));
}
function headings() {
  const list=$('headings'); list.replaceChildren();
  $('remaining').disabled=available().length===0;
  const usable=entries.filter(e=>!e.skipped).length, skipped=entries.length-usable;
  $('scope').hidden=!entries.length||!listed;
  if(entries.length&&listed) $('scope').textContent=usable+(usable===1?' column':' columns')+(listed.selection?' from your worksheet selection':'')+
    (skipped?' · '+skipped+' skipped':'')+(listed.limited?' · first 256 only':'')+' · '+(listed.row?'Only row '+listed.row:'Letters only');
  if(!entries.length) list.append(element('p',book?'Confirm the row and columns to list available headings.':'Open a workbook or add variables by name.'));
  for(const e of entries) {
    const button=element('button'),linked=linkedAt(e);
    const name=e.skipped||e.heading.trim()||e.column;
    button.append(element('b',e.column),element('span',name));
    button.title=e.skipped||('Add '+name+' or drag it onto a variable to link');
    button.disabled=!!e.skipped;
    if(linked) {button.title='Select '+caption(linked);button.append(element('small',missing(linked)?'!':'✓'));}
    button.dataset.column=e.column;button.draggable=!e.skipped;
    button.onclick=run(()=>{if(linked) { choose(linked.id);show('variable'); } else addEntry(e);});
    button.ondragstart=event=>{
      if(e.skipped) {event.preventDefault();return;}
      event.dataTransfer.setData('text/plain','Column '+e.column);
      dragging=e;
    };
    button.ondragend=()=>{dragging=null;clearDrop();};
    list.append(button);
  }
}
function numberOfColumn(value) {
  if(!/^[A-Z]{1,3}$/.test(value)) return NaN;
  return [...value].reduce((a,ch)=>a*26+ch.charCodeAt(0)-64,0);
}
async function readHeadings() {
  if(!book||!sheet) return;
  const row=$('row').valueAsNumber, from=$('from').value.trim().toUpperCase(), to=$('to').value.trim().toUpperCase();
  const a=numberOfColumn(from), b=numberOfColumn(to);
  if(!Number.isInteger(row)||row<0||row>Math.min(1048576,sheet.rows)) throw Error('Enter a valid heading row, or 0 for letters only.');
  if(row && sheet.lettersOnly) throw Error('Use row 0 for letters. This import contains values only.');
  if(!(a>=1 && b>=a && b<=Math.min(16384,sheet.columns))) throw Error('Choose columns from left to right within this worksheet.');
  if(b-a>=256) throw Error('Choose up to 256 columns for one read.');
  const requested=stamp();
  const source=book.name+' · '+sheet.name+' · '+from+':'+to;
  if(!await confirmAction(row?'Read row '+row+' as headings?':'Use column letters only?',
    [source,row?'Only these cells in row '+row+' will be read. Confirm that this row contains headings.':'Row 0 uses letters without reading any cell values.',
     'Links keep the workbook name, worksheet and heading in the saved diagram. Nothing is sent online.'],row?'Read headings':'Use letters')) return;
  if(requested!==stamp()) throw Error('The workbook changed. Check your choice again.');
  clearEntries();
  const generation=readGeneration;
  const response=await post('headings',{...book,sheet,row,from,to});
  if (generation!==readGeneration) return;
  if(requested!==stamp() || response.index!==sheet.index || response.sheet!==sheet.name ||
     response.revision!==sheet.revision || response.version!==sheet.version) throw Error('The worksheet changed. Refresh and try again.');
  readStamp=requested;listed={selection:false,limited:false,row};
  entries=response.entries.map(e=>({...e,row,workbook:book.name,sheet:sheet.name}));
  const skipped=entries.filter(e=>e.skipped).length, usable=entries.length-skipped;
  notice(usable+' available'+(skipped?', '+skipped+' skipped. See the reason beside each column.':'. Select or drag a heading to add a variable.'),skipped>0);
  headings();linkProperties();
}
// Windows 5.4.17: the columns that are selected in the worksheet are listed as headings when Graphical Model Designer is chosen from
// the Graphics menu, and at Refresh. The grid reads row 1 of those columns, or the selected cells when they lie in one row,
// and nothing else. One selected cell lists nothing, and the list stays as it is. Nothing is added to the diagram.
async function selectedHeadings() {
  if(!book||!sheets.length||$('dialog').open)return;
  const target=book, version=()=>JSON.stringify([book?.id,book?.revision,book?.name]), requested=version();
  const found=await post('selected',target).catch(()=>null);
  if(!found||version()!==requested||$('dialog').open)return;
  const place=sheets.find(s=>s.index===found.index);
  if(!place||place.name!==found.sheet||place.revision!==found.revision||place.version!==found.version)return;
  sheet=place;$('sheet').value=String(place.index);sourceControls();
  $('row').value=found.row;
  ++readGeneration;readStamp=stamp();listed={selection:true,limited:!!found.limited,row:found.row};
  entries=found.entries.map(e=>({...e,row:found.row,workbook:book.name,sheet:sheet.name}));
  const usable=entries.some(e=>!e.skipped);
  notice(usable?'The columns you selected are listed under Column headings. Click one to add it, or choose Add remaining.':
    'No usable headings in the columns you selected. Check hidden, merged or formula headings, or choose the row and columns and Read headings.',!usable);
  headings();linkProperties();draw();
}
// The Graphical Model Designer command was chosen with this workbook in front.
async function chosen(id) {
  try { await settledCatalog(id||'');await selectedHeadings(); } catch(e) {fail(e);}
}
function ensureEntry(e) {
  if (!e||e.skipped||!entries.includes(e)||!readStamp||readStamp!==stamp()) throw Error('Read the headings again before linking.');
}
function addEntry(e,point) {
  ensureEntry(e);
  add(node(clipName(e.heading)||e.column,false,linkOf(e),point));
}
async function linkEntry(id,e) {
  ensureEntry(e);
  const n=find(id);
  if(!n||n.hidden) throw Error('Choose a measured variable.');
  const used=linkedAt(e,id);
  if(used) throw Error('This column is already linked to '+plain(used)+'. Unlink it there first.');
  if(!await confirmAction('Link '+caption(n)+'?', [e.workbook+' · '+e.sheet+' · '+e.column+(e.row||'')+' · '+(e.heading||'Column letter'),
    'The display name, arrows and adjustment choices will stay the same.'],'Confirm link')) return;
  ensureEntry(e);
  if(n!==find(id)) throw Error('Check the variable and try again.');
  edit(m=>{m.nodes.find(v=>v.id===id).link=linkOf(e);});
  if(matched(find(id),e)) notice('Linked to '+e.column+(e.row||'')+'.');
}
// Under Total effect: the columns that were not found, and a workbook that is not open. Nothing else is worth a word.
const elsewhere=()=>model.nodes.filter(n=>place(n).state==='here');
const address=({sheet,column,row})=>sheet+'!'+column+(row||'');
function workbookLinks() {
  const gone=model.nodes.filter(missing), away=model.nodes.filter(closed), here=elsewhere(), area=$('review');
  const name=n=>plain(n)+' ('+address(n.link)+')', front=here.length?place(here[0]).workbook:'';
  $('bookLinks').hidden=!gone.length&&!away.length;
  $('relink').hidden=!here.length;$('relink').textContent=here.length?'Link to '+front:'';
  area.replaceChildren();
  if(gone.length)area.append(element('p',(gone.length===1?'The linked column of '+name(gone[0])+' was not found.':'These linked columns were not found: '+gone.map(name).join(', ')+'.')+
    ' To link again, choose Read headings and drag the right heading onto the variable.','note warn'));
  if(away.length) {
    const names=[...new Set(away.map(linkBook))];
    area.append(element('p','The linked columns are in '+names.join(', ')+', which '+(names.length===1?'is':'are')+' not open.'+
      (here.length?' '+front+' has '+(here.length===away.length?'the same columns.':here.length+' of these '+away.length+' columns.'):'')));
  }
}
function relink() {
  const to=new Map(elsewhere().map(n=>{const {workbook,sheet,column}=place(n);return [n.id,{...n.link,workbook,sheet,column}];}).filter(([id,l])=>!linkedAt(l,id)));
  if(!to.size)return;
  edit(m=>m.nodes.forEach(n=>{if(to.has(n.id))n.link=to.get(n.id);}),'Linked to '+[...to.values()][0].workbook+'.');
}

let scale=1, dx=0, dy=0, dragging=null, gesture=null;
const canvas=$('canvas'), dark=matchMedia('(prefers-color-scheme: dark)');
function transform() {
  canvas.firstElementChild?.setAttribute('transform','translate('+dx+' '+dy+') scale('+scale+')');
  $('scale').textContent=Math.round(scale*1000)/10+'%';
}
function draw() {
  const picture=diagram(model,{selected,pending,missing,dark:dark.matches});
  canvas.replaceChildren(picture);transform();
  $('empty').hidden=model.nodes.length>0;
}
function fit() {
  const b=bounds(model.nodes);
  scale=Math.min(1.5,(canvas.clientWidth-12)/b.width,(canvas.clientHeight-52)/b.height);
  scale=Math.max(0.001,scale);
  dx=canvas.clientWidth/2-scale*(b.left+b.width/2);
  dy=(canvas.clientHeight-40)/2-scale*(b.top+b.height/2);
  transform();
}
function zoom(factor,x=canvas.clientWidth/2,y=canvas.clientHeight/2) {
  const z=Math.min(4,Math.max(0.001,scale*factor));
  dx=x-(x-dx)*z/scale;dy=y-(y-dy)*z/scale;scale=z;transform();
}
function point(e) {
  const rect=canvas.getBoundingClientRect();
  return {x:(e.clientX-rect.left-dx)/scale,y:(e.clientY-rect.top-dy)/scale};
}
function position(n,x,y) {
  const limit=v=>Math.round(Math.max(-50000,Math.min(50000,v)));
  n.x=limit(x);n.y=limit(y);
}
function clearDrop() {canvas.querySelectorAll('.drop').forEach(n=>n.classList.remove('drop'));}
canvas.ondragover=e=>{
  if (!dragging) return;
  e.preventDefault();clearDrop();e.target.closest('.node')?.classList.add('drop');
};
canvas.ondrop=run(e=>{
  e.preventDefault();clearDrop();
  const entry=dragging;dragging=null;
  if(!entry) return;
  const id=e.target.closest('.node')?.dataset.node;
  if(id) return linkEntry(id,entry);
  addEntry(entry,point(e));
});
canvas.onpointerdown=e=>{
  if(e.button!==0||gesture) return;
  const id=e.target.closest('.node')?.dataset.node, edge=e.target.dataset.edge;
  if(edge!==undefined) {
    [$('cause').value,$('effect').value]=model.edges[Number(edge)];
    edgeButtons();notice('Arrow selected. Choose Remove arrow to delete it.');return;
  }
  const n=find(id);
  gesture={id,x:e.clientX,y:e.clientY,dx,dy,ox:n?.x,oy:n?.y,before:model,pointer:e.pointerId};
  canvas.setPointerCapture(e.pointerId);
};
canvas.onpointermove=e=>{
  const g=gesture;
  if(!g||g.pointer!==e.pointerId)return;
  const x=e.clientX-g.x,y=e.clientY-g.y;
  if(!g.moved&&Math.hypot(x,y)<4)return;
  g.moved=true;
  if(!g.id){dx=g.dx+x;dy=g.dy+y;transform();}
  else if(!connecting&&!find(g.id)?.pin){
    const preview=structuredClone(g.before);
    position(preview.nodes.find(n=>n.id===g.id),g.ox+x/scale,g.oy+y/scale);
    g.preview=preview;canvas.replaceChildren(diagram(preview,{selected:g.id,missing,dark:dark.matches}));transform();
  }
};
canvas.onpointercancel=()=>{gesture=null;draw();};
canvas.onpointerup=e=>{
  const g=gesture;
  if(!g||g.pointer!==e.pointerId)return;
  gesture=null;
  if(g.before!==model){draw();return;}
  if(g.preview) {selected=g.id;record(model,g.preview);render();}
  else if(!g.moved) {
    if(!g.id)pending='';
    choose(g.id||'');
    if(g.id&&!connecting)show('variable');
  } else if(g.id&&connecting) {
    const target=document.elementFromPoint(e.clientX,e.clientY)?.closest('.node')?.dataset.node;
    if(target)addArrow(g.id,target);
  } else if(g.id) notice('Unpin this variable before moving it.');
};
canvas.addEventListener('wheel',e=>{
  e.preventDefault();
  if(e.metaKey||e.ctrlKey){const r=canvas.getBoundingClientRect();zoom(Math.exp(-e.deltaY*.015),e.clientX-r.left,e.clientY-r.top);}
  else {dx-=e.deltaX;dy-=e.deltaY;transform();}
},{passive:false});
function focusNode(id){[...canvas.querySelectorAll('.node')].find(n=>n.dataset.node===id)?.focus();}
canvas.onkeydown=e=>{
  const id=e.target.closest('.node')?.dataset.node;
  const direction={ArrowLeft:[-1,0],ArrowRight:[1,0],ArrowUp:[0,-1],ArrowDown:[0,1]}[e.key];
  if(direction) {
    e.preventDefault();
    const [x,y]=direction,step=e.shiftKey?30:6;
    if(id&&!e.altKey) {
      selected=id;
      if(find(id).pin) return notice('Unpin this variable before moving it.');
      variableEdit(n=>position(n,n.x+x*step,n.y+y*step));focusNode(id);
    } else {dx+=x*step;dy+=y*step;transform();}
  }
  if((e.key==='Enter'||e.key===' ')&&id) {e.preventDefault();choose(id);if(!connecting)show('variable');focusNode(id);}
};
dark.onchange=draw;
new ResizeObserver(fit).observe(canvas);


async function sample(linked) {
  if (!await canReplace()) return;
  const next=example();
  if (!linked) {replace(next,false,'Coaching study. Inspect the paths or test an adjustment.');return;}
  const startingEdit=editGeneration;
  const id=await post('sample');
  // The native host created this exact synthetic workbook from constants. No open workbook
  // is matched by display name, and there is no automatic read from a user file.
  for(let i=0;i<60;i++) {
    if ((await post('catalog')).some(b=>b.id===id && b.available)) break;
    await new Promise(resolve=>setTimeout(resolve,75));
  }
  await catalog(id,true);
  if(book?.id!==id||book.revision!==0||sheet?.name!=='Study') throw Error('The example workbook is unavailable. Refresh and try again.');
  $('row').value=1;$('from').value='A';$('to').value='E';
  const info=await post('headings',{...book,sheet,row:1,from:'A',to:'E'});
  if(book?.id!==id||book.revision!==0||info.entries.length!==5||
     info.entries.some((e,i)=>e.skipped||e.heading!==next.nodes[i].label)) throw Error('The example headings have changed.');
  if (startingEdit!==editGeneration) throw Error('Your diagram changed while the example opened. Your edits have been kept.');
  readStamp=stamp();listed={selection:false,limited:false,row:1};
  entries=info.entries.map(e=>({...e,workbook:book.name,sheet:sheet.name,row:1}));
  next.nodes.forEach((n,i)=>n.link=linkOf(entries[i]));
  replace(next,false,'Coaching study linked to a new sample workbook. No observations were read.');
}
function applyRole(value) {
  variableEdit((n,m)=>{
    if(value==='hidden'&&n.link) throw Error('Unlink this variable before marking it unmeasured.');
    if(m.exposure===n.id)m.exposure='';
    if(m.outcome===n.id)m.outcome='';
    n.hidden=value==='hidden';
    if(n.hidden)m.adjust=m.adjust.filter(v=>v!==n.id);
    if(value==='exposure'||value==='outcome')assign(m,value,n.id);
  });
}
click('help',()=>post('help'));
click('how',()=>dialog('How to draw a causal diagram',[
  'Choose an exposure and an outcome to ask about a total effect. Try the example, or build a diagram from variable names.',
  'For worksheet links, confirm a row of headings or use row 0 for letters only. Drag a column onto the canvas to add it, or onto a variable to link it. A link finds its column by the heading, also when the column has moved. If a column is not found, choose Read headings and drag the right heading onto the variable.',
  'Choose Connect, then select a cause followed by its effect. You can also use the Cause and Effect menus. Select any arrow to remove it.',
  'Drag variables to move them. Drag the background to pan. Tab to a variable, press Return to select it, then use the arrow keys to move it. Option and an arrow key pan the view.',
  'Under Total effect, choose a suggested set or tick variables under Adjust for to check a set of your own. Open Paths for explanations. The diagram represents assumptions, not estimates.',
  'To list columns without typing a range, select them in the worksheet, then choose Graphics, Graphical Model Designer, or Refresh here: the headings in row 1 of those columns are listed under Column headings. A selection within one row lists those cells.',
  'Save diagram keeps the editable diagram, with its heading details, as a file of its own: it asks for a name the first time and then saves to the same file. File, Save As saves under another name. Open diagram opens a diagram file.',
  'Add to report puts the picture, the minimal adjustment sets, your adjustment test and the variables with their worksheet columns into the report that receives results. To change it later, double-click the diagram in the report, or right-click it and choose Edit Diagram: it opens here again, and Add to report adds the changed diagram as a new item. Use Save diagram to keep the diagram as a file of its own too.',
  'Earlier versions could save diagrams inside an Excel workbook. Such a workbook still opens its diagram and lists its diagrams under Workbook. Changes to one are not written to the workbook: choose Save diagram to keep it as a file.',
  'Export SVG makes a picture for other programs. Links store source names and saved headings. Neither a picture nor a diagram file holds worksheet observations.',
  'Graphical Model Designer is a tab beside your workbooks and reports. File, Save and Save As do what Save diagram does, File, Open opens a diagram file, and File, Print prints the diagram alone under its name. Closing the tab closes the diagram, and StatsDirect asks first when it has unsaved changes. Help opens the full Help page.'
],[['','Done','primary']]));
click('new',async()=>{if(await canReplace())replace(blank(),true,'New diagram.');});
click('start',()=>sample(false));
click('example',async()=>{
  const what=await dialog('Coaching study',['See how prior score, coaching and practice relate to exam score. Open the diagram on its own or with a new sample workbook containing five headings.'],
    [['','Cancel'],['diagram','Diagram only'],['sample','With sample workbook','primary']]);
  if(what)await sample(what==='sample');
});
click('open',async()=>{
  if(fileBusy||!await canReplace()) return;
  const startingEdit=editGeneration;
  fileBusy=true;
  try {
    const got=await post('open');
    if(got) {
      if(startingEdit!==editGeneration)throw Error('Your diagram changed. Your edits have been kept.');
      openText(got.text,{token:got.file,name:got.name});
    }
  } finally {fileBusy=false;}
});
click('save',()=>save());click('svg',()=>save(true));
click('return',()=>post('return',{id:book?.id||''}));
click('refresh',async()=>{await settledCatalog('',true);await selectedHeadings();});
$('book').onchange=run(async()=>{
  const next=$('book').value;
  if(next!==book?.id)await catalog(next,true);
});
$('sheet').onchange=()=>{sheet=sheets.find(s=>s.index===Number($('sheet').value));sourceChanged();};
for(const id of ['row','from','to']) $(id).oninput=clearEntries;
click('read',readHeadings);click('relink',relink);
click('remaining',()=>{
  const rest=available();
  if(!rest.length)return;
  if(model.nodes.length+rest.length>80)throw Error('There is room for '+(80-model.nodes.length)+' more variables. Choose individual headings.');
  const nodes=rest.map(e=>{ensureEntry(e);return node(clipName(e.heading)||e.column,false,linkOf(e));});
  edit(m=>{m.nodes.push(...nodes);arrange(m);},'Remaining variables added.',true);
});
click('add',()=>{
  const n=node($('manual').value,$('latent').checked);
  add(n);if(find(n.id)){$('manual').value='';$('manual').focus();}
});
$('manual').onkeydown=e=>{if(e.key==='Enter')$('add').click();};
click('total',()=>show('total'));
click('variable',()=>{if(!selected)selected=model.nodes[0]?.id||'';properties();draw();show('variable');});
click('connect',()=>{connecting=!connecting;pending='';render();notice(connecting?'Select the cause, then its effect. Escape ends Connect.':'Drag variables to move them.');});
click('arrange',()=>{edit(arrange,'Unpinned variables arranged.');fit();});
click('groups',()=>edit(m=>m.groups=!m.groups));
click('undo',()=>restore(history,future));click('redo',()=>restore(future,history));
click('in',()=>zoom(1.2));click('out',()=>zoom(1/1.2));click('fit',fit);
$('cause').onchange=$('effect').onchange=edgeButtons;
click('addEdge',()=>addArrow($('cause').value,$('effect').value));
click('removeEdge',()=>edit(m=>m.edges=m.edges.filter(([a,b])=>a!==$('cause').value||b!==$('effect').value),'Arrow removed.'));
for(const name of ['exposure','outcome']) $(name).onchange=()=>edit(m=>assign(m,name,$(name).value));
$('selected').onchange=()=>{pending='';selected=$('selected').value;properties();draw();};
$('role').onchange=run(async()=>{
  const n=find(selected);
  if($('role').value==='hidden'&&n?.link) {
    if(!await confirmAction('Make this variable unmeasured?', ['This will remove its worksheet link and any assigned role.'],'Make unmeasured')) {properties();return;}
    variableEdit((v,m)=>{v.link=null;v.hidden=true;m.adjust=m.adjust.filter(id=>id!==v.id);
      if(v.id===m.exposure)m.exposure='';if(v.id===m.outcome)m.outcome='';});
  } else applyRole($('role').value);
});
$('pin').onchange=()=>variableEdit(n=>n.pin=$('pin').checked);
$('time').onchange=()=>variableEdit(n=>n.time=$('time').value===''?null:$('time').valueAsNumber);
$('title').onchange=()=>edit(m=>m.title=$('title').value.trim()||'Untitled');
for (const id of ['label','group']) $(id).onchange=()=>variableEdit(n=>n[id]=$(id).value.trim());
for (const id of ['label','group','time','title']) $(id).oninput=()=>track(true);
click('link',()=>linkEntry(selected,entries.find(e=>e.column===$('column').value)));
click('unlink',()=>variableEdit(n=>n.link=null));
click('delete',async()=>{
  const n=find(selected);
  if(n&&await confirmAction('Remove '+caption(n)+'?', ['All arrows connected to this variable will also be removed.'],'Remove','danger')) {
    edit(m=>{m.nodes=m.nodes.filter(v=>v.id!==n.id);m.edges=m.edges.filter(e=>!e.includes(n.id));
      m.adjust=m.adjust.filter(id=>id!==n.id);
      if(m.exposure===n.id)m.exposure='';if(m.outcome===n.id)m.outcome='';},'Variable removed.');
  }
});

// The diagrams that StatsDirect 1.2.9 for Mac, and 5.4.14 to 5.4.16 for Windows, saved inside a workbook. The Grid owns that
// library: the editor shows a detached working copy of one, and never writes to the workbook (Windows 5.4.17).
let library=null, libraryDoc='', binding=null, switching=false;
const boundHere=()=>binding && book?.id===binding.source;
// What is on screen and where it is kept, under the toolbar.
function storage() {
  const note=hasChanges()?'Unsaved changes':file?'Saved':binding?'From the workbook':model.nodes.length?'Not saved as a file':'Causal diagram';
  const where=file?file.name:binding?binding.workbook:'';
  $('subtitle').textContent=where?note+' · '+where:note;
  $('subtitle').title=$('subtitle').textContent;
}
function updateLibrary() {
  const records=libraryDoc===book?.id ? library?.models||[] : [];
  const chosen=boundHere() && records.find(r=>r.id===binding.record.id);
  const selector=$('diagrams');
  $('modelList').hidden=$('modelNote').hidden=!records.length;
  options('diagrams',records.map((r,i)=>[r.id,(i+1)+'. '+(r.diagram.title||'Untitled')]),chosen?.id||'',chosen?undefined:'Choose a diagram…');
  if(!chosen)selector.options[0].disabled=true;
  selector.disabled=reporting||$('refresh').disabled||!records.length;
  // One thing at a time: while a report item is on its way, the action that would cross it waits.
  $('report').disabled=reporting||!model.nodes.length;
  storage();
}
function loadRecord(record) {
  if(!record||libraryDoc!==book?.id)throw Error('Choose an available workbook diagram.');
  const next=validate(record.diagram);
  replace(next,true,'');
  binding={source:book.id,record,workbook:book.name};
  track();render();fit();
  notice('Opened from '+book.name+'. Changes are not written to the workbook: Save diagram keeps the diagram as a file.');
}
// A refresh that starts while the catalogue is being read replaces that read: the tab coming to the front asks for one, and
// so does a change in the open workbooks. Whoever goes on to open the workbook's diagram reads again until its own read is
// the one that finished, so the diagram still opens.
async function settledCatalog(preferred='', force=false) {
  for(let attempt=0;attempt<4;attempt++) {
    const mine=epoch+1;
    await catalog(preferred,force);
    if(epoch===mine)return;
  }
}
async function fetchLibrary(generation, target) {
  const next=target?.hasModels ? await post('bookModels',target) : null;
  if(epoch!==generation||target?.id!==book?.id)return;
  library=next;libraryDoc=target?.id||'';
  const fresh=boundHere()&&library?.models.find(r=>r.id===binding.record.id);
  if(fresh) {
    fresh.diagram=validate(fresh.diagram);
    // A diagram from the workbook follows its columns through a renamed sheet or an inserted column. A link that is still
    // as the workbook last recorded it moves to where the workbook has it now. The user's edits stay, and so does the
    // diagram's own file.
    const {diagram:before,anchors}=binding.record, now=new Map(fresh.diagram.nodes.map(n=>[n.id,n.link]));
    follow(new Map(before.nodes.filter(n=>n.link&&Object.hasOwn(anchors,n.id)&&now.get(n.id)).map(n=>[key(n),now.get(n.id)])));
    binding.record=fresh;binding.workbook=book.name;
    captions();headings();linkProperties();draw();storage();
  }
}
// A workbook that holds diagrams has opened. Its diagram is shown when nothing is lost by that: the diagram on screen has no
// unsaved changes and no file of its own, and either came from a workbook or is a new one that nothing was done to.
async function openWorkbook(id) {
  try {
    const untouched=!model.nodes.length&&!hasChanges();
    if(fileBusy||switching||$('dialog').open||hasChanges()||file||!(binding||untouched)) {
      const kept=hasChanges()?'Your edits have been kept.':'The diagram on screen has been kept.';
      await catalog(id,true);
      notice(kept+' Choose a diagram under Diagrams in this workbook to open it.');return;
    }
    const before=editGeneration;
    await settledCatalog(id,true);
    if(before!==editGeneration||book?.id!==id||libraryDoc!==id||!library)return;
    loadRecord(library.models.find(r=>r.id===library.active));
  } catch(e) {fail(e);}
}
// A diagram file opened from the File menu, or the diagram that a picture in the report `name` carries: taken as Open diagram takes
// one, after the question about unsaved changes. The report keeps its picture (Windows 5.4.19).
async function offer(text,name,token,report=false) {
  try {
    const what=report?'the diagram in '+name:name;
    if(fileBusy||switching||reporting||$('dialog').open) {notice('Finish what is on screen, then open '+what+' again.',true);return false;}
    let next;
    try {next=decodeDiagram(text);}
    catch(e) {throw report?Error('The diagram in '+name+' cannot be edited, because the copy of it in the picture is damaged. '+
      "Open the diagram's own file if you saved one, or draw it again."):e;}
    // The diagram on screen is the one in the report: it stays, with its undo, its file and its checked links.
    if(report&&JSON.stringify(next)===JSON.stringify(model)) {notice('This is the diagram in '+name+'.');return true;}
    const startingEdit=editGeneration;
    if(!await canReplace())return false;
    if(startingEdit!==editGeneration)throw Error('Your diagram changed. Your edits have been kept.');
    openText(text,report?null:{token,name},report?name:'');
    return true;
  } catch(e) {fail(e);return false;}
}
// One report item, as Windows has it: the picture with the diagram that it carries, what the Total effect tab states, and the
// variables with their worksheet columns. The host checks every part and writes the item itself: nothing from here reaches a report as markup.
function reportItem() {
  const current=validate(model), found=analyse(current);
  const by=id=>plain(current.nodes.find(n=>n.id===id),current);
  const role=n=>n.hidden?'Unmeasured':n.id===current.exposure?'Exposure':n.id===current.outcome?'Outcome':
    current.adjust.includes(n.id)?'Adjusted':'Measured';
  const pair=!!current.exposure&&!!current.outcome&&current.exposure!==current.outcome;
  const title=current.title.trim();
  const item={title:title&&title!==blank().title?title:'Untitled diagram',svg:reportSVG(current),diagram:encodeDiagram(current),
    exposure:pair?by(current.exposure):'',outcome:pair?by(current.outcome):'',sets:[],own:null,notes:[],
    unmeasured:current.nodes.filter(n=>n.hidden).map(n=>by(n.id)),
    variables:current.nodes.map(n=>({name:by(n.id),role:role(n),column:n.link?address(n.link):'',
      heading:n.link?n.link.heading:'',workbook:n.link?linkBook(n):'',missing:missing(n)}))};
  if(found.status==='ready') {
    item.sets=found.sets.slice(0,12).map(set=>set.map(by));
    if(!found.sets.length||found.truncated)item.notes.push(found.message);
    if(found.sets.length>12)item.notes.push('Showing 12 of '+found.sets.length+' sets.');
    item.notes.push('These conclusions depend on the arrows you draw. They do not estimate the effect.');
    if(current.adjust.length)item.own={names:current.adjust.map(by),verdict:found.proposedMessage};
  } else if(found.status==='incomplete')
    item.notes.push('Adjustment was not checked: the diagram needs two different measured variables as exposure and outcome.');
  else item.notes.push('Adjustment was not checked. '+found.message);
  const gone=item.variables.filter(v=>v.missing).map(v=>v.name), away=[...new Set(current.nodes.filter(closed).map(linkBook))];
  if(gone.length)item.notes.push('Linked columns not found in the worksheet: '+gone.join(', ')+'.');
  if(away.length)item.notes.push('The linked columns were not compared with '+away.join(', ')+', which '+(away.length===1?'was':'were')+' not open.');
  return item;
}
click('report',async()=>{
  if(reporting||fileBusy||switching||$('dialog').open||!model.nodes.length)return;
  if(document.activeElement?.tagName==='INPUT')document.activeElement.blur();
  let item;
  try {item=reportItem();}
  catch {throw Error('Cannot add this diagram to a report. Check variable names and positions.');}
  reporting=true;updateLibrary();
  notice('Adding the diagram to a report…');
  try {notice('Added to '+await post('report',{item})+'. Double-click the diagram there to edit it.');}
  finally {reporting=false;updateLibrary();}
});
$('diagrams').onchange=run(async()=>{
  const selector=$('diagrams'), id=selector.value, source=book?.id;
  // The selector shows the diagram on screen until another one is in its place.
  selector.value=boundHere()?binding.record.id:'';
  if(!id||id===selector.value||selector.disabled||switching||fileBusy||$('dialog').open)return;
  const target=()=>{
    const record=book?.id===source && libraryDoc===source && library?.models.find(r=>r.id===id);
    if(!record)throw Error('The workbook changed. Choose the diagram again.');
    return record;
  };
  switching=true;
  try {
    if(document.activeElement?.tagName==='INPUT')document.activeElement.blur();
    if(!await canReplace(target))return;
    loadRecord(target());
  } finally {
    switching=false;
    updateLibrary();
    if(document.activeElement===document.body)selector.focus({preventScroll:true});
  }
});


function command(name) {
  if(name==='catalog') {catalog().catch(fail);return;}
  if($('dialog').open||fileBusy||switching) return;
  if((name==='undo'||name==='redo') && document.activeElement?.tagName==='INPUT') {
    document.execCommand(name);return;
  }
  if(document.activeElement?.tagName==='INPUT')document.activeElement.blur();
  if(name==='saveAs') { save(false,true).catch(fail);return; }
  if(['undo','redo','open','save'].includes(name))$(name).click();
}
window.onkeydown=e=>{
  if(e.key==='Escape'&&connecting&&!$('dialog').open)$('connect').click();
  // F1 opens the short guide; the Help button opens the full Help page.
  if(e.key==='F1') {e.preventDefault();if(!$('dialog').open)$('how').click();}
};

// Only the bundled page has the native message channel. Expose the same import/export
// functions to the native integration driver, without granting any filesystem access.
window.statsDirectDAG=Object.freeze({command,openText,openWorkbook,offer,selected:chosen,encode:()=>encodeDiagram(model),
  stored:()=>!!(boundHere()&&libraryDoc===book.id&&library?.models.some(r=>r.id===binding.record.id)),reportItem,
  kept:()=>({file:file?.name||'',changed:hasChanges(),workbook:binding?.workbook||''}),
  // File, Print: the diagram alone under its name, as StatsDirect for Windows prints it. The picture is that of Export SVG.
  printHTML:()=>element('h1',model.title).outerHTML+'<figure class="diagram">'+exportSVG(model)+'</figure>',
  svg:()=>exportSVG(model),place:id=>{const n=find(id);return n?place(n).state:'';}});
async function start() {
  const state=await post('ready');
  if(state.recovery) replace(decodeDiagram(state.recovery),!state.dirty,'Restored this diagram.',
    state.file?{token:state.file,name:state.fileName}:null);
  else {render();fit();track();}
  await settledCatalog();
  // A diagram file that the File menu opened while the page was loading comes before the workbook's own diagram.
  if(state.offered) await offer(state.offered.text,state.offered.name,state.offered.file,state.offered.report);
  else if(!state.recovery && library?.active && !model.nodes.length && saved===JSON.stringify(model)) {
    loadRecord(library.models.find(r=>r.id===library.active));
  }
  if(state.selected) await selectedHeadings();
}
start().catch(fail);
