import {currentRange,segments,deletePiece,inWords,placeFor,lastInRow,edgeLines,dropEmpty,keepLine,lineOf,selectRange,entryRange,clampSelection} from './transfer.mjs';
import {region,entries,entryOf,entryById,entrySelector,field,elementOf,emptyNotice,protectedSelector} from './region.mjs';

let host,anchor=null;

// What is immediately next to a caret: a picture (`media`), a line break (`br`), a ruled line (`rule`), or any text or other content (`stop`;
// `kept` if it is protected). The walk crosses results: the report is one region, and a picture at the start of the next result is the next thing after the
// end of this one. It does not leave a cell. With `word` spaces are passed over. Null: there is nothing on that side.
function beside(range,backward,word=false) {
  const root=region();if(!root||!root.contains(range.startContainer))return {stop:true};
  let node=range.startContainer,offset=range.startOffset;
  // Source newlines between block elements have no rendered width. A real
  // space (including preformatted whitespace) still belongs to text editing.
  const shown=(n,from,to)=>{
    if(n.data.slice(from,to).trim())return true;if(word)return false;
    const text=document.createRange();text.setStart(n,from);text.setEnd(n,to);
    return [...text.getClientRects()].some(rect=>rect.width>0&&rect.height>0);
  };
  if(node.nodeType===Node.TEXT_NODE&&(backward?shown(node,0,offset):shown(node,offset,node.length)))return {stop:true};
  let candidate=node.nodeType===Node.ELEMENT_NODE?node.childNodes[backward?offset-1:offset]:null;
  function edge(n) {
    if(n.nodeType===Node.TEXT_NODE)return shown(n,0,n.length)?{stop:true}:null;
    if(n.nodeType!==Node.ELEMENT_NODE)return null;
    if(n.matches('.report-media'))return n.hidden?{stop:true,kept:true}:{media:n};
    if(n.matches('br[data-report-caret],.report-controls'))return null; // It holds the row of deleted text open and is not content.
    if(n.matches('br'))return {br:n};
    if(n.matches('.report-links,details,.report-import-warning,[contenteditable="false"]'))return {stop:true,kept:true};
    for(const child of backward?[...n.childNodes].reverse():n.childNodes){const found=edge(child);if(found)return found;}
    return n.matches('hr')?{rule:n}:n.matches('table,li')?{stop:true}:null; // An empty item has its bullet.
  }
  if(candidate){const found=edge(candidate);if(found)return found;node=candidate;}
  while(node!==root&&!node.matches?.('td,th')) {
    const sibling=backward?node.previousSibling:node.nextSibling;
    if(sibling){const found=edge(sibling);if(found)return found;node=sibling;}
    else node=node.parentNode;
  }
  return null;
}
// What Delete or Backspace takes away beside a picture: the picture as a unit. A line break between the caret and the picture goes first,
// and alone: with an empty line, the line. The browser took the picture with it and pulled up the line after the picture. Null leaves the
// key to the browser. The keys that delete a word go on over spaces, ruled lines and more than one break or empty line, and
// would take a word with the picture: they too take only the nearest (`word`).
function unitBeside(range,backward,word) {
  const beyond=document.createRange(),cell=node=>node.closest('td,th'),nearest=beside(range,backward,word)||{};
  const between=found=>found.br||word&&found.rule||null,line=between(nearest);if(!line)return nearest.media||null;
  let next=nearest;
  do {
    if(backward)beyond.setStartBefore(between(next));else beyond.setStartAfter(between(next));
    beyond.collapse(true);next=beside(beyond,backward,word)||{};
  } while(word&&between(next));
  if(!next.media||!word&&cell(next.media)!==cell(line))return null;
  let unit=line;
  const blank=n=>!n.textContent.trim()&&!n.matches?.('br,img,svg,table,hr')&&!n.querySelector?.('br,img,svg,table,hr');
  for(let at=line.parentElement;!at.matches(entrySelector+',td,th')&&[...at.childNodes].every(n=>n===unit||blank(n));at=at.parentElement)unit=at;
  return unit;
}
// With nothing before the caret Backspace has nothing to take away, and nor has either key at that end of a cell. Where the report has no other
// place for a caret, the browser emptied all of it then, charts and all. In an empty item Backspace still ends the list.
function nothingBeside(range,backward) {
  const found=beside(range,backward),item=backward&&elementOf(range.startContainer).closest('li');
  if(item&&!item.textContent.trim()&&!item.querySelector('.report-media,img,svg,table,hr,li'))return false;
  return !found||backward&&!!found.kept&&!editableText();
}
function editableText() {
  const walker=document.createTreeWalker(region(),NodeFilter.SHOW_TEXT);
  while(walker.nextNode())
    if(walker.currentNode.data.trim()&&!walker.currentNode.parentElement.closest(protectedSelector+',[contenteditable="false"],.report-controls'))return true;
  return false;
}
function wholeEntry({entry,range}) {
  const all=document.createRange();all.selectNodeContents(entry);
  return range.compareBoundaryPoints(Range.START_TO_START,all)<=0&&range.compareBoundaryPoints(Range.END_TO_END,all)>=0;
}
// With `line`, Return over whole results: they go in the same way, and an empty paragraph with the caret in it takes their place, at
// the end of the result before them, else at the start of the one after them. The browser's own command would leave that paragraph,
// and what is typed next, outside every result. A selection that begins inside a result is left to the browser.
function removeSelection(range,backward,{line=false,word=false}={}) {
  if(!range||line&&range.collapsed)return false;
  let stay=null; // The caret stays in its line when the break or the line next to it goes, or a picture beyond a space.
  const caretOnly=range.collapsed;
  if(range.collapsed) {
    const unit=unitBeside(range,backward,word);if(!unit)return false;
    const {startContainer:node,startOffset:offset}=range,spaces=word&&node.nodeType===Node.TEXT_NODE&&(backward?offset>0:offset<node.length);
    if(!unit.contains(node)&&(spaces||beside(range,backward)?.media!==unit))stay=range.cloneRange();
    range=document.createRange();range.selectNode(unit);
  }
  const pieces=segments(range);if(!pieces.length)return false;
  const removed=pieces.filter(wholeEntry),partial=pieces.filter(p=>!removed.includes(p));
  if(line&&removed[0]!==pieces[0])return false;
  const original=entries(),position=original.indexOf(pieces[0].entry);
  const neighbour=line?original[position-1]||original.find((entry,i)=>i>position&&!removed.some(p=>p.entry===entry)):null;
  const touched=[...new Set([...partial.map(p=>p.entry),...(neighbour?[neighbour]:[])])];
  const before=new Map([...pieces.map(p=>p.entry),...touched].map(entry=>[entry,host.serialize(entry)]));
  const encoder=new TextEncoder();
  // Keep this transaction within the same budget as rich cut/paste and undo.
  if([...before.values()].reduce((n,html)=>n+encoder.encode(html).length*2,0)>60_000_000) {
    host.post({action:'transferNotice',text:'This deletion is too large to keep in Undo. Select fewer report sections.'});return true;
  }
  // The caret stays where the selection began. If a whole result went there, it stays in the line of the next one in which the selection ended.
  const first=pieces[0],last=partial.at(-1),row=host.releaseRow(),end=lineOf(first.range.endContainer);
  const kept=!removed.includes(first)?first:!neighbour&&last?.entry.contains(lineOf(last.range.endContainer))?last:null;
  const caret=stay||caretOnly&&row||placeFor(first.range),words=!!row&&caretOnly||inWords((kept||first).range); // The row of deleted text stays open while the caret is in it.
  if(kept&&kept!==first){caret.setStart(kept.range.endContainer,kept.range.endOffset);caret.collapse(true);}
  const lines=edgeLines(partial);for(const piece of [...partial].reverse())deletePiece(piece);
  if(neighbour) {
    const paragraph=document.createElement('p');paragraph.append(document.createElement('br'));
    if(position>0)neighbour.append(paragraph);else neighbour.prepend(paragraph);
    caret.selectNodeContents(paragraph);caret.collapse(true);
  }
  else if(kept) {
    // A selection that began with a chart leaves the caret between two lines: it goes to the line where the selection ended.
    if(kept===first&&!first.entry.contains(lineOf(caret.startContainer))&&first.entry.contains(end)){caret.selectNodeContents(end);caret.collapse(true);}
    keepLine(kept.entry,caret,words);dropEmpty(lines,caret);selectRange(caret); // The line kept for the caret would go without it.
  }
  else dropEmpty(lines,caret);
  host.protect();
  const edits=touched.map(entry=>({entry,id:entry.dataset.resultId,html:host.serialize(entry)})).filter(e=>e.html!==before.get(e.entry)).map(({id,html})=>({id,html}));
  for(const {entry} of removed){host.detach(entry);entry.remove();}
  host.heard(touched,removed.map(p=>p.entry));
  if(edits.length||removed.length)host.post({action:'editBodies',edits,remove:removed.map(p=>p.entry.dataset.resultId)});
  const notice=emptyNotice();if(notice)notice.hidden=entries().length>0;
  if(neighbour||kept)selectRange(caret);
  else {
    const remaining=entries(),target=remaining[Math.min(position,remaining.length-1)];
    if(target){const next=document.createRange(),start=position<remaining.length;next.selectNodeContents(target);next.collapse(start);selectRange(next);host.meant(target,!start);}
    else region()?.focus({preventScroll:true});
  }
  host.remember();return true;
}
export const lineForResults=()=>removeSelection(clampSelection(currentRange()),false,{line:true});
export const takeOut=range=>removeSelection(range,false);
export function selectAllResults() {
  const list=entries();if(!list.length)return false;
  selectRange(entryRange(list[0],list.at(-1)));anchor=list[0].dataset.resultId;return true;
}
// A result selected as a unit, as a click on its heading selects it.
export function selectResult(id) {
  const entry=entryById(id);if(!entry)return false;
  selectRange(entryRange(entry,entry));anchor=id;return true;
}
// The last letter or word in a row beside a picture that has a span to itself, as a pasted one may have. The browser took the picture out too,
// and the rest of the line with it.
function removeLast(event) {
  const target=event.getTargetRanges?.()[0];if(!target)return false;
  const range=document.createRange();range.setStart(target.startContainer,target.startOffset);range.setEnd(target.endContainer,target.endOffset);
  return !range.collapsed&&lastInRow(range)&&removeSelection(range,false);
}
// Alt+Backspace is Undo on Windows, and deletes a word on Mac.
const undoKey=event=>event.altKey&&!window.webkit?.messageHandlers;
export function installDeletion(options) {
  host=options;
  document.addEventListener('click',event=>{
    if(!host.isEditing()||field(event.target)||event.target.closest('.report-controls,.report-media'))return;
    const heading=event.target.closest('h1,h2,h3,h4,h5,h6'),entry=entryOf(heading);
    if(!entry||heading!==entry.querySelector('h1,h2,h3,h4,h5,h6'))return;
    const list=entries(),start=event.shiftKey?list.find(e=>e.dataset.resultId===anchor):null;
    const ends=[start||entry,entry].sort((a,b)=>list.indexOf(a)-list.indexOf(b));
    selectRange(entryRange(ends[0],ends[1]));if(!start)anchor=entry.dataset.resultId;
  });
  // Select all, anywhere on the page but in a field, selects every result: a
  // selection that took the toolbar as well would be copied as raw markup.
  document.addEventListener('keydown',event=>{
    if(event.defaultPrevented||event.isComposing||!host.isEditing()||field(event.target))return;
    if((event.metaKey||event.ctrlKey)&&!event.altKey&&event.key.toLowerCase()==='a'){event.preventDefault();selectAllResults();}
  },true);
  document.addEventListener('keydown',event=>{
    if(event.defaultPrevented||event.isComposing||!host.isEditing()||field(event.target)||!region()?.contains(event.target))return;
    if(!['Backspace','Delete'].includes(event.key))return;
    const range=currentRange();
    const backward=event.key==='Backspace',only=!!range?.collapsed;
    // WebKit has no beforeinput for this.
    if(only&&nothingBeside(range,backward)&&!undoKey(event)){event.preventDefault();return;}
    if(only&&(event.metaKey||event.ctrlKey||event.altKey))return;
    if(removeSelection(range,backward))event.preventDefault();
  });
  // Also covers WebKit's contextual Delete, accessibility editing actions and Ctrl (Option on Mac) with either key, which delete a word.
  document.addEventListener('beforeinput',event=>{
    if(event.defaultPrevented||event.isComposing||!host.isEditing()||field(event.target)||!region()?.contains(event.target))return;
    const [,unit,side]=/^delete(\w+?)(Backward|Forward)$/.exec(event.inputType)||[],range=clampSelection(currentRange()),backward=side==='Backward';
    if(unit&&range?.collapsed&&nothingBeside(range,backward)||
       (['Content','Word'].includes(unit)||event.inputType==='deleteByCut')&&removeSelection(range,backward,{word:unit==='Word'})||
       unit&&range?.collapsed&&removeLast(event))event.preventDefault();
  });
}
