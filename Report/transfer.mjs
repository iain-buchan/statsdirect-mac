import {cleanFragment,inlinePresentation} from './fragment.mjs';
import {clipboardText} from './clipboard.mjs';
import {region,entries,entryOf,entrySelector,elementOf as element,field,hollow} from './region.mjs';

let host,source=null,destination=null,drag=null,busy=false;
export const transferring=()=>busy;
const uid=()=>crypto.randomUUID();
const selection=()=>window.getSelection();
const blocked=node=>element(node)?.closest('.report-controls,.report-links,details,.report-import-warning');
function message(text){host.post({action:'transferNotice',text});}
export function currentRange() {
  if(field(document.activeElement))return null;
  const sel=selection();return sel?.rangeCount?sel.getRangeAt(0).cloneRange():null;
}
// The results from one to another as a range, for selecting a result or all of them.
export function entryRange(from,to) {
  const range=document.createRange();range.setStart(from,0);range.setEnd(to,to.childNodes.length);return range;
}
// A selection that spills outside the results (select all on the page takes the
// toolbar too) would be copied by the browser as raw markup: it becomes the
// selection of every result. Returns the range in force.
export function clampSelection(range=currentRange()) {
  const root=region();
  if(!range||range.collapsed||!root||(root.contains(range.startContainer)&&root.contains(range.endContainer)))return range;
  const list=entries();if(!list.length)return range;
  const all=entryRange(list[0],list.at(-1));selectRange(all);return all;
}
function fullRange(node){const range=document.createRange();range.selectNode(node);return range;}
function contains(range,node) {
  const other=fullRange(node);
  return range.compareBoundaryPoints(Range.START_TO_START,other)<=0&&range.compareBoundaryPoints(Range.END_TO_END,other)>=0;
}
function exactly(range,node) {
  const other=fullRange(node);
  return !range.compareBoundaryPoints(Range.START_TO_START,other)&&!range.compareBoundaryPoints(Range.END_TO_END,other);
}
function intersects(range,node) {
  const other=fullRange(node);
  return range.compareBoundaryPoints(Range.END_TO_START,other)<0&&range.compareBoundaryPoints(Range.START_TO_END,other)>0;
}
export function segments(range,{caret=false}={}) {
  if(!range||(!caret&&range.collapsed)||blocked(range.startContainer)||blocked(range.endContainer))return [];
  const result=[];
  for(const entry of entries()) {
    const piece=document.createRange();piece.selectNodeContents(entry);
    if(range.collapsed) {
      if(entry.contains(range.startContainer))result.push({entry,range:range.cloneRange()});
      continue;
    }
    if(!intersects(range,entry))continue;
    if(range.compareBoundaryPoints(Range.START_TO_START,piece)>0)piece.setStart(range.startContainer,range.startOffset);
    if(range.compareBoundaryPoints(Range.END_TO_END,piece)<0)piece.setEnd(range.endContainer,range.endOffset);
    // Chart labels are not independently editable: moving any part of a chart
    // moves the whole vector/picture, including its selected width.
    for(const edge of ['start','end']) {
      const media=element(piece[edge+'Container'])?.closest('.report-media');
      if(media&&entry.contains(media))edge==='start'?piece.setStartBefore(media):piece.setEndAfter(media);
    }
    if(!piece.collapsed)result.push({entry,range:piece});
  }
  return result;
}
function path(node,root){const parts=[];while(node!==root){parts.unshift([...node.parentNode.childNodes].indexOf(node));node=node.parentNode;}return parts;}
const atPath=(root,parts)=>parts.reduce((node,index)=>node.childNodes[index],root);
function copySegment({entry,range}) {
  const clone=entry.cloneNode(true),originals=[entry,...entry.querySelectorAll('*')],copies=[clone,...clone.querySelectorAll('*')];
  originals.forEach((node,index)=>inlinePresentation(node,copies[index]));
  const copy=document.createRange();copy.setStart(atPath(clone,path(range.startContainer,entry)),range.startOffset);copy.setEnd(atPath(clone,path(range.endContainer,entry)),range.endOffset);
  let fragment=copy.cloneContents(),ancestor=element(copy.commonAncestorContainer);
  const common=element(range.commonAncestorContainer),block=common?.closest('p,h1,h2,h3,h4,h5,h6,li,td,th');
  // A few words within a paragraph/cell should remain inline at their new
  // destination. Whole paragraphs and table selections retain their structure.
  if(block&&entry.contains(block)&&!contains(range,block)&&!fragment.querySelector?.('table,svg,img,.report-media')) {
    const span=document.createElement('span');inlinePresentation(common,span);span.append(fragment);fragment=span;
  } else {
    while(ancestor&&ancestor!==clone) {
      const wrapper=ancestor.cloneNode(false);wrapper.append(fragment);fragment=wrapper;ancestor=ancestor.parentElement;
    }
  }
  const holder=document.createElement('div');holder.append(fragment);return holder.innerHTML;
}
function capture(pieces) {
  if(!pieces.length)return null;
  const html=cleanFragment(pieces.map(copySegment).join(''),{freshIDs:false});
  const holder=document.createElement('div');holder.innerHTML=html;
  if(!holder.textContent.trim()&&!holder.querySelector('svg,img,table,hr'))return null;
  return {token:uid(),pieces,html,text:clipboardText(holder),before:new Map(pieces.map(p=>[p.entry,host.serialize(p.entry)]))};
}
const unchanged=record=>record&&[...record.before].every(([entry,html])=>entry.isConnected&&host.serialize(entry)===html);
export function prepareClipboard(cut=false) {
  const range=clampSelection(),pieces=segments(range);
  if(!pieces.length)return null;
  if(cut&&!host.isEditing())return {handled:true};
  source=capture(pieces);
  return source?{token:source.token,html:source.html,text:source.text}:null;
}
export function preparePaste() {
  if(host.isEditing())host.lineBesidePicture?.();
  const pieces=segments(currentRange(),{caret:true});
  if(!pieces.length)return null;
  if(!host.isEditing())return {handled:true};
  destination={token:uid(),pieces,before:new Map(pieces.map(p=>[p.entry,host.serialize(p.entry)]))};
  return {token:destination.token};
}

// Keep the layout of partially selected tables: clear exactly the highlighted
// cell contents, leaving unselected cells and merged-cell boundaries intact.
// A completely selected table is removed as a unit.
export function deletePiece({entry,range}) {
  const actions=[];
  function visit(node) {
    if(!intersects(range,node))return;
    if(node.nodeType===Node.TEXT_NODE) {
      const start=range.startContainer===node?range.startOffset:0,end=range.endContainer===node?range.endOffset:node.length;
      if(end>start)actions.push(()=>node.deleteData(start,end-start));return;
    }
    if(node.nodeType!==Node.ELEMENT_NODE)return;
    const table=node.closest('table'),keepShell=table&&!contains(range,table)&&/^(TABLE|THEAD|TBODY|TFOOT|TR|TD|TH|COLGROUP|COL)$/.test(node.tagName);
    if(contains(range,node)&&!keepShell){actions.push(()=>node.remove());return;}
    for(const child of node.childNodes)visit(child);
  }
  for(const child of entry.childNodes)visit(child);
  actions.reverse().forEach(action=>action());range.collapse(true);
}
// What ends a row of text: a picture, a line break, a table or the edge of a block.
const rowEnd='br,.report-media,svg,img,table,hr,.report-entry,p,h1,h2,h3,h4,h5,h6,pre,blockquote,div,ul,ol,li,td,th';
// What is in the row on one side of a place in a text node, or of a line break: its text, the nearest character and what ends the row there.
function besideCaret(node,offset,after) {
  const block=at=>at.closest(rowEnd),home=block(node.parentElement),data=node.data||'';
  const walker=document.createTreeWalker(home,NodeFilter.SHOW_ELEMENT|NodeFilter.SHOW_TEXT);walker.currentNode=node;
  let text=after?data.slice(offset):data.slice(0,offset),near=text?{node,at:after?offset:offset-1}:null,end=null;
  for(let next;!end&&(next=after?walker.nextNode():walker.previousNode());) {
    const words=next.nodeType===Node.TEXT_NODE,at=block(words?next.parentElement:next);
    if(at!==home)for(end=at;block(end.parentElement)!==home;)end=block(end.parentElement);
    else if(words&&next.length){near||={node:next,at:after?0:next.length-1};text=after?text+next.data:next.data+text;}
  }
  return {text,near,end};
}
const blank=sides=>!/[^ \t\r\n]/.test(sides[0].text+sides[1].text);
// Whether the row that such a line break holds open is still empty and has the caret in it.
export function openRow(br) {
  const sides=[false,true].map(side=>besideCaret(br,0,side)),{anchorNode:node,anchorOffset:offset}=selection();
  if(!node||!blank(sides))return false;
  const [before,after]=sides,home=br.parentElement.closest(rowEnd),row=document.createRange();row.selectNodeContents(home);
  if(before.end)row.setStartAfter(before.end);if(after.end)row.setEndBefore(after.end);
  return row.isPointInRange(node,offset);
}
// Whether these words are all the text in their row, beside a picture that has a span, bold text or a link to itself.
export function lastInRow(range) {
  const {startContainer:start,startOffset:from,endContainer:end,endOffset:to}=range;
  if(start.nodeType!==Node.TEXT_NODE||end.nodeType!==Node.TEXT_NODE)return false;
  const sides=[besideCaret(start,from,false),besideCaret(end,to,true)];
  return blank(sides)&&sides.some(side=>side.end?.matches('.report-media')&&side.end.parentElement!==lineOf(side.end.parentElement));
}
// Where the caret goes when a selection is deleted: to its start, but to its end if it began directly behind a picture. That picture stays, there
// is no place for letters behind it, and the line of the deleted words would be left without a row.
export function placeFor(range) {
  const {startContainer:node,startOffset:offset}=range,place=range.cloneRange();let side=null;
  if(node.nodeType===Node.ELEMENT_NODE) {
    const probe=document.createTextNode('');node.insertBefore(probe,node.childNodes[offset]||null);side=besideCaret(probe,0,false);probe.remove();
  } else if(!/[^ \t\r\n]/.test(node.data))side=besideCaret(node,offset,false);
  place.collapse(!side||/[^ \t\r\n]/.test(side.text)||!side.end?.matches('.report-media'));return place;
}
// Whether what is deleted begins or ends in text, and is not just a picture.
export const inWords=range=>[range.startContainer,range.endContainer].some(node=>node.nodeType===Node.TEXT_NODE);
// A line keeps its place when all of its text is deleted or cut: the caret stays in it. Without a row of its own the browser put the next
// letters into the line after it, or into the next result. In a list or a table the row stays; any other line without text goes again when
// the caret leaves it. Where a picture, or a list in an item, is left in the line, the row of the text is kept in the same way (`row`): a
// line break holds it open until text stands there or the caret leaves it. Where a picture or a break was deleted and no text is left in the
// row, the caret goes beside what is there: in the empty text it would be lost to the next letter.
export const lineOf=node=>element(node)?.closest('p,h1,h2,h3,h4,h5,h6,pre,blockquote,div,li,td,th');
export function keepLine(entry,caret,row) {
  let text=caret.startContainer.childNodes[caret.startOffset];
  while(text?.firstChild&&!text.matches('.report-media,svg,table'))text=text.firstChild;
  if(text?.nodeType===Node.TEXT_NODE||row&&caret.startContainer.nodeType!==Node.TEXT_NODE&&entry.contains(lineOf(caret.startContainer))) {
    if(text?.nodeType!==Node.TEXT_NODE)caret.insertNode(text=document.createTextNode(''));
    caret.setStart(text,0);caret.collapse(true);
  }
  const node=caret.startContainer,offset=caret.startOffset,holder=element(node),line=lineOf(holder),br=document.createElement('br');
  gap=[node,offset];
  if(line&&entry.contains(line)&&!line.textContent.trim()&&!line.querySelector('img,svg,table,hr,br,li')) {
    holder.replaceChildren(br);caret.setStart(holder,0);caret.collapse(true);
    if(!line.closest('li,td,th'))host.emptyLine?.(line);
  } else if(node.nodeType===Node.TEXT_NODE) {
    const sides=[false,true].map(side=>besideCaret(node,offset,side));
    if(!blank(sides)||sides[1].end?.nodeName==='BR')return;
    if(row){caret.insertNode(br);caret.setStartBefore(br);caret.collapse(true);host.emptyLine?.(br);}
    else{caret.setStartBefore(node);caret.collapse(true);if(!node.length)node.remove();}
  }
}
// The lines in which a deletion begins and ends. When there is nothing left in one of them it has no row, and no place for letters: it goes,
// unless the caret is in it.
export const edgeLines=pieces=>pieces.flatMap(({entry,range})=>[range.startContainer,range.endContainer].map(lineOf).filter(line=>line&&entry.contains(line)));
export function dropEmpty(lines,caret) {
  const gone=line=>hollow(line)&&!line.contains(caret.startContainer);
  for(let line of lines) {
    if(!line.isConnected||!gone(line))continue;
    while(gone(line.parentElement))line=line.parentElement;
    if([...line.parentElement.childNodes].some(node=>node!==line&&(node.nodeType===Node.ELEMENT_NODE||/[^ \t\r\n]/.test(node.data||''))))line.remove();
  }
}
// Where text was deleted or cut, the spaces on both sides meet, or one is left at the edge of the line. Such a space is not shown, and the
// browser dropped it with the next letter: "alpha bravo charlie" without "bravo" became "alpha xcharlie". That letter now keeps it, as after
// the browser's own deletions.
let gap=null;
export function keepSpaces() {
  const selection=window.getSelection(),{anchorNode:node,anchorOffset:offset}=selection,here=selection.isCollapsed&&gap?.[0]===node&&gap[1]===offset;
  gap=null;
  if(!here||node.nodeType!==Node.TEXT_NODE)return;
  const [before,after]=[false,true].map(side=>besideCaret(node,offset,side).near),space=c=>!!c&&/[ \t\r\n]/.test(c.node.data[c.at]);
  const lost=space(before)&&(!after||space(after))?before:!before&&space(after)?after:null;if(!lost)return;
  lost.node.replaceData(lost.at,1,'\u00a0');
  const caret=document.createRange();caret.setStart(node,offset);selectRange(caret);
}
function transaction(list,work) {
  host.releaseServicePlace?.();
  const unique=[...new Set(list)],before=new Map(unique.map(entry=>[entry,host.serialize(entry)]));
  busy=true;
  try {
    if(work()===false)throw new Error('The content could not be inserted here. Choose a position in the report text.');
    host.protect();
    const edits=[];
    for(const entry of unique) {
      const html=host.serialize(entry);
      if(new TextEncoder().encode(html).length>30_000_000)throw new Error('This report section is too large. Paste a smaller selection.');
      if(html!==before.get(entry))edits.push({id:entry.dataset.resultId,html});
    }
    const encoder=new TextEncoder();
    if(edits.reduce((bytes,edit)=>bytes+encoder.encode(edit.html).length+encoder.encode(before.get(unique.find(entry=>entry.dataset.resultId===edit.id))).length,0)>60_000_000)throw new Error('This move is too large to keep in Undo. Select content in fewer report sections.');
    if(edits.length){host.heard?.(unique,[]);host.post({action:'editBodies',edits});}
    host.remember();return true;
  } catch(error) {
    source=null;destination=null;drag=null;
    for(const [entry,html] of before){host.detach(entry);entry.innerHTML=html;}
    host.protect();
    message(error.message);return false;
  } finally {busy=false;}
}
export function cutPrepared(token) {
  if(!host.isEditing()||source?.token!==token||!unchanged(source)){message('The selection changed before it could be cut. Copy or cut it again.');return false;}
  const pending=source;source=null;
  return transaction(pending.pieces.map(p=>p.entry),()=>{
    const {entry,range}=pending.pieces[0],words=inWords(range),caret=placeFor(range),lines=edgeLines(pending.pieces);host.releaseRow?.();
    [...pending.pieces].reverse().forEach(deletePiece);keepLine(entry,caret,words);dropEmpty(lines,caret);selectRange(caret);
  });
}
// The region takes the focus (so that keys reach the editor) and the range becomes the selection.
export function selectRange(range){
  region()?.focus({preventScroll:true});
  const sel=selection();sel.removeAllRanges();sel.addRange(range);
  // selectionchange is asynchronous. A key can arrive first and need this exact range.
  host?.remember?.();
}
function insertion(html,entry) {
  const holder=document.createElement('div');holder.innerHTML=html;
  let next=Math.max(-1,...[...entry.querySelectorAll('svg[data-report-chart-index]')].map(el=>Number(el.dataset.reportChartIndex)))+1;
  for(const svg of holder.querySelectorAll('svg'))if(!svg.parentElement.closest('svg'))svg.dataset.reportChartIndex=String(next++);
  return holder.innerHTML;
}
function insertFragment(entry,caret,fragment) {
  const last=fragment.lastChild;if(!last)return false;
  const blocks=fragment.querySelector('p,div,section,article,h1,h2,h3,h4,h5,h6,table,ul,ol,li,blockquote,hr,svg,img');
  const paragraph=element(caret.startContainer)?.closest('p,h1,h2,h3,h4,h5,h6,pre');
  if(blocks&&paragraph&&entry.contains(paragraph)) {
    // Split a paragraph around block content instead of placing a table/SVG
    // inside <p>. All nodes are inserted intact: WebKit's insertHTML editing
    // command may normalize away SVG definitions or surrounding whitespace.
    const tail=document.createRange();tail.selectNodeContents(paragraph);tail.setStart(caret.startContainer,caret.startOffset);
    const after=paragraph.cloneNode(false);after.removeAttribute('id');after.append(tail.extractContents());
    paragraph.after(fragment);last.after(after);
    if(!after.textContent&&!after.querySelector('img,svg,br'))after.remove();
    if(!paragraph.textContent&&!paragraph.querySelector('img,svg,br'))paragraph.remove();
  } else if(!blocks&&caret.startContainer===entry) {
    // Words pasted over a whole chart or table have a paragraph of their own.
    const own=document.createElement('p');own.append(fragment);caret.insertNode(own);
  } else caret.insertNode(fragment);
  caret.setStartAfter(last);caret.collapse(true);selectRange(caret);return true;
}
function insert(pieces,payload,{remove=[]}={}) {
  let html;
  try {html=payload.html?cleanFragment(payload.html):null;} catch(error){message(error.message);return false;}
  if(!html&&!payload.text)return false;
  const first=pieces[0],caret=first.range.cloneRange();caret.collapse(true);
  return transaction([...pieces,...remove].map(p=>p.entry),()=>{
    // The live caret follows removal even when content moves forward in the
    // same paragraph. No source deletion occurs until sanitization succeeds.
    [...remove,...pieces.filter(p=>!p.range.collapsed)].reverse().forEach(deletePiece);
    selectRange(caret);
    const template=document.createElement('template');
    if(html)template.innerHTML=insertion(html,first.entry);
    else payload.text.replace(/\r\n?/g,'\n').split('\n').forEach((line,index)=>{if(index)template.content.append(document.createElement('br'));template.content.append(document.createTextNode(line));});
    return insertFragment(first.entry,caret,template.content);
  });
}
export function pastePrepared(token,payload) {
  if(!host.isEditing()||destination?.token!==token||!unchanged(destination)){message('The insertion point changed before pasting. Choose it again and paste.');return false;}
  const pending=destination;destination=null;return insert(pending.pieces,payload);
}

function dropRange(event) {
  const target=document.elementFromPoint(event.clientX,event.clientY),entry=target?.closest(entrySelector);
  if(!entry||blocked(target)||target?.closest('.report-media'))return null;
  const caret=document.caretRangeFromPoint(event.clientX,event.clientY);
  if(!caret||!entry.contains(caret.startContainer)||blocked(caret.startContainer)||element(caret.startContainer)?.closest('.report-media'))return null;
  return {entry,range:caret};
}
let indicator;
function clearDrop(){indicator?.remove();indicator=null;}
function showDrop(target) {
  clearDrop();if(!target)return;
  const rect=target.range.getClientRects()[0]||target.range.startContainer.parentElement?.getBoundingClientRect();
  if(!rect)return;
  indicator=document.createElement('div');indicator.className='report-controls report-drop-caret';indicator.style.cssText=`left:${rect.left+window.scrollX}px;top:${rect.top+window.scrollY}px;height:${Math.max(16,rect.height)}px`;document.body.append(indicator);
}
function moveSelection(record,target,copy=false) {
  if(!host.isEditing()||!target)return false;
  if(!unchanged(record)){message('The dragged content changed. Select it again.');return false;}
  if(record.pieces.some(p=>p.range.isPointInRange(target.range.startContainer,target.range.startOffset)))return false;
  return insert([target],record,{remove:copy?[]:record.pieces});
}

// WebKit otherwise treats a quick drag inside selected text as a new selection,
// and SVG children are not reliably native drag sources. Handle an existing
// selection directly, leaving ordinary unselected text gestures to WebKit.
function pointerTransfers() {
  let pending=null,frame=0,skipClick=false;
  function clear() {
    const previous=pending;pending=null;cancelAnimationFrame(frame);frame=0;clearDrop();
    if(previous?.body.hasPointerCapture(previous.pointer))previous.body.releasePointerCapture(previous.pointer);
    return previous;
  }
  function track() {
    if(!pending?.moving)return;
    const bar=document.getElementById('report-toolbar').getBoundingClientRect(),top=Math.max(0,bar.bottom)+20;
    const speed=pending.y<top?-12:pending.y>window.innerHeight-28?12:0;
    if(speed)window.scrollBy(0,speed);
    showDrop(dropRange({clientX:pending.x,clientY:pending.y}));frame=requestAnimationFrame(track);
  }
  document.addEventListener('pointerdown',event=>{
    skipClick=false;
    if(pending||!host.isEditing()||event.button!==0||event.ctrlKey||event.metaKey||event.shiftKey||blocked(event.target))return;
    const entry=entryOf(event.target);if(!entry)return;
    // The frame of a picture goes across the page. Beside the picture it is the page: a press there leaves the picture alone, and the
    // click puts the caret beside it (besidePicture in editor.mjs). Only a larger selection is dragged from there.
    const media=element(event.target)?.closest('.report-media'),beside=!!media&&event.target===media;
    const selected=currentRange(),range=media&&!(selected&&!selected.collapsed&&contains(selected,media))?fullRange(media):selected;
    if(!range||range.collapsed)return;
    if(beside&&exactly(range,media)){event.preventDefault();return;}
    if(!media) {
      const point=document.caretRangeFromPoint(event.clientX,event.clientY);
      if(!point||!range.isPointInRange(point.startContainer,point.startOffset)||![...range.getClientRects()].some(rect=>event.clientX>=rect.left&&event.clientX<=rect.right&&event.clientY>=rect.top&&event.clientY<=rect.bottom))return;
    }
    const record=capture(segments(range));if(!record)return;
    event.preventDefault();selectRange(range);
    const root=region();
    pending={record,media,beside,body:root,pointer:event.pointerId,startX:event.clientX,startY:event.clientY,x:event.clientX,y:event.clientY,moving:false};
    try{root.setPointerCapture(event.pointerId);}catch{} // Synthetic native regression events.
  });
  document.addEventListener('pointermove',event=>{
    if(event.pointerId!==pending?.pointer)return;
    event.preventDefault();pending.x=event.clientX;pending.y=event.clientY;
    if(!pending.moving&&Math.hypot(pending.x-pending.startX,pending.y-pending.startY)>=4){pending.moving=true;track();}
    else if(pending.moving)showDrop(dropRange(event));
  },{passive:false});
  document.addEventListener('pointerup',event=>{
    if(event.pointerId!==pending?.pointer)return;
    event.preventDefault();const previous=clear();
    if(previous.moving){skipClick=true;moveSelection(previous.record,dropRange(event),event.altKey);}
    else if(previous.media?.isConnected&&entryOf(previous.media)) {
      // Pointer capture retargets the ensuing click to the editable region.
      // Its default action can clear the protected picture selection, so finish
      // a plain picture click here and leave text-caret clicks to their path.
      if(previous.beside)host.besidePicture(previous.media,event);else selectRange(fullRange(previous.media));
      skipClick=true;
    } else {const target=dropRange(event);if(target)selectRange(target.range);}
  });
  document.addEventListener('pointercancel',clear);
  document.addEventListener('lostpointercapture',event=>{if(event.pointerId===pending?.pointer)clear();});
  window.addEventListener('blur',clear);
  document.addEventListener('keydown',event=>{if(event.key==='Escape'&&pending){event.preventDefault();skipClick=true;clear();}},true);
  document.addEventListener('click',event=>{if(skipClick){skipClick=false;event.preventDefault();event.stopImmediatePropagation();}},true);
}
export function installTransfer(options) {
  host=options;
  pointerTransfers();
  document.addEventListener('copy',event=>{
    if(!segments(clampSelection()).length)return;
    event.preventDefault();host.post({action:'clipboard',command:'copy'});
  });
  document.addEventListener('cut',event=>{
    if(!segments(clampSelection()).length)return;
    event.preventDefault();if(host.isEditing())host.post({action:'clipboard',command:'cut'});
  });
  document.addEventListener('paste',event=>{
    if(!segments(currentRange(),{caret:true}).length)return;
    event.preventDefault();if(host.isEditing())host.post({action:'clipboard',command:'paste'});
  });
  document.addEventListener('click',event=>{
    if(!host.isEditing()||event.target.closest('.report-controls'))return;
    const media=event.target.closest('.report-media');
    if(!media||media.hidden||!entryOf(media))return;
    // Assistive technology clicks the frame when it means the picture: such a click has no count.
    if(event.target===media&&event.detail)host.besidePicture(media,event);else selectRange(fullRange(media));
  });
  document.addEventListener('selectionchange',()=>{
    const range=currentRange();
    document.querySelectorAll('.report-media').forEach(media=>{
      const selected=host.isEditing()&&range&&!range.collapsed&&contains(range,media);
      media.classList.toggle('report-media-selected',!!selected);media.draggable=!!selected;
      media.querySelectorAll('svg,img').forEach(picture=>picture.draggable=false);
    });
  });
  document.addEventListener('dragstart',event=>{
    if(!host.isEditing()||blocked(event.target)||!entryOf(event.target))return;
    const pieces=segments(currentRange());drag=capture(pieces);
    if(!drag){event.preventDefault();return;}
    event.dataTransfer.setData('text/html',drag.html);event.dataTransfer.setData('text/plain',drag.text);
    event.dataTransfer.setData('application/x-statsdirect-report-move',drag.token);event.dataTransfer.effectAllowed='copyMove';
  });
  document.addEventListener('dragover',event=>{
    if(!host.isEditing())return;
    const target=dropRange(event);clearDrop();
    if(target){event.preventDefault();event.dataTransfer.dropEffect=drag&&!event.altKey?'move':'copy';showDrop(target);}
  });
  document.addEventListener('drop',event=>{
    clearDrop();
    if(!entryOf(event.target))return;
    event.preventDefault();if(!host.isEditing())return;
    const target=dropRange(event);if(!target)return;
    const local=drag&&event.dataTransfer.getData('application/x-statsdirect-report-move')===drag.token?drag:null;
    if(local)moveSelection(local,target,event.altKey);
    else insert([target],{html:event.dataTransfer.getData('text/html'),text:event.dataTransfer.getData('text/plain')});
    drag=null;
  });
  document.addEventListener('dragend',()=>{drag=null;clearDrop();});
  document.addEventListener('dragleave',event=>{if(!event.relatedTarget)clearDrop();});
  document.addEventListener('keydown',event=>{if(event.key==='Escape'){drag=null;clearDrop();}});
}
