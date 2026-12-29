import {explicitPictureWidth,wrapPicture,applyPictureWidth,fitPicture,pictureWidth,pictureAlignment,alignPicture,ensureHandle,installPictureSizing} from './chart-size.mjs';
import {installTransfer,transferring,prepareClipboard,cutPrepared,preparePaste,pastePrepared,selectRange,clampSelection,keepSpaces,openRow} from './transfer.mjs';
import {installDeletion,selectAllResults,selectResult,lineForResults,takeOut} from './deletion.mjs';
import {region,entries,entryOf,entryById,entrySelector,inRegion,elementOf,field,emptyNotice,protectedSelector,hollow} from './region.mjs';
import {exportableSvg} from './exportable.mjs';
import {diagramOf} from './diagram.mjs';
export {prepareClipboard,cutPrepared,preparePaste,pastePrepared,selectResult,explicitPictureWidth};
let contextPicture=null;   // the chart under the pointer at the last right-click, for Save chart as SVG or PNG
// The report is one editable region (see region.mjs). Results are blocks in it,
// identified by their result id, so that the host can replace a result, add the
// further output of a run to it, undo its edits and offer its help and R script.
// Nothing in the region is a control: help, chart sizing and the R script are
// offered by the host's toolbar and context menu.
let editing=false, savedRange=null, pendingSize=null, performing=false, context={};
let post=message=>{if(window.webkit?.messageHandlers?.statsDirectReport)window.webkit.messageHandlers.statsDirectReport.postMessage(message);else window.statsDirectReportHost?.post(message);};
const snapshots=new Map();   // result id -> the markup last reported to or received from the host
const fontSizes=[8,9,10,11,12,14,16,18,20,24,28,36,48,72];
const fonts=['Arial','Calibri','Cambria','Courier New','Georgia','Helvetica','Menlo','Times New Roman','Trebuchet MS','Verdana'];
const toggles=['bold','italic','underline','strikeThrough','subscript','superscript','insertUnorderedList','insertOrderedList','justifyLeft','justifyCenter','justifyRight','justifyFull'];
const pictureAlignments={justifyLeft:'left',justifyCenter:'center',justifyRight:'right'};
const allowed=new Set([...toggles,'fontName','fontSize','formatBlock','foreColor','hiliteColor','indent','outdent','lineSpacing','removeFormat','pictureWidth','pictureFit']);
const blockSelector='p,h1,h2,h3,h4,h5,h6,li,div,blockquote,td,th,pre';
const lineSelector='p,h1,h2,h3,h4,h5,h6,pre';
const inlineStyled='font,b,strong,i,em,u,s,strike,del,sub,sup,span,mark,code,small,big';
// What a caret can go into on its way to the edge of a text.
const textSelector='p,div,h1,h2,h3,h4,h5,h6,pre,blockquote,ul,ol,li,a,b,em,font,i,s,small,span,strong,u';
const mac=/Mac|iPhone|iPad/.test(navigator.platform);
const key=label=>mac?'⌘'+label:'Ctrl+'+label;
const shiftKey=label=>mac?'⇧⌘'+label:'Ctrl+Shift+'+label;
function remember() {
  if(document.activeElement?.closest('#report-toolbar'))return;
  const selection=window.getSelection();
  if(selection?.rangeCount&&inRegion(selection.anchorNode))savedRange=selection.getRangeAt(0).cloneRange();
}
function toolbar() {
  const bar=document.getElementById('report-toolbar'),tools=document.getElementById('report-format-tools');tools.replaceChildren();
  const top=document.createElement('div');top.className='report-format-row';tools.append(top);
  const more=document.createElement('div');more.id='report-more-tools';more.className='report-more-tools';more.hidden=true;more.setAttribute('role','group');more.setAttribute('aria-label','More report formatting');tools.append(more);
  const row=()=>{const div=document.createElement('div');div.className='report-more-row';more.append(div);return div;};
  const styles=row(),colours=row(),paragraph=row();
  const icons={
    undo:'<path d="M7 4 3 8l4 4M3 8h8a6 6 0 0 1 0 12"/>',
    redo:'<path d="m17 4 4 4-4 4m4-4h-8a6 6 0 0 0 0 12"/>',
    insertUnorderedList:'<path d="M9 6h12M9 12h12M9 18h12"/><circle cx="4" cy="6" r="1"/><circle cx="4" cy="12" r="1"/><circle cx="4" cy="18" r="1"/>',
    insertOrderedList:'<path d="M10 6h11M10 12h11M10 18h11M3 4h1v4M3 8h2M3 12c0-2 3-2 3 0l-3 4h3M3 19h3l-2 2h2"/>',
    justifyLeft:'<path d="M3 5h18M3 10h12M3 15h18M3 20h12"/>',
    justifyCenter:'<path d="M3 5h18M6 10h12M3 15h18M6 20h12"/>',
    justifyRight:'<path d="M3 5h18M9 10h12M3 15h18M9 20h12"/>',
    justifyFull:'<path d="M3 5h18M3 10h18M3 15h18M3 20h18"/>'
  };
  function button(parent,name,label,title=label) {
    const b=document.createElement('button');b.type='button';b.dataset.command=name;b.title=title;b.setAttribute('aria-label',title);
    if(icons[name]) {b.className='report-icon-button';b.innerHTML=`<svg viewBox="0 0 24 24" width="15" height="15" fill="none" stroke="currentColor" stroke-width="1.7" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${icons[name]}</svg>`;}
    else b.textContent=label;
    if(toggles.includes(name))b.setAttribute('aria-pressed','false');
    b.onclick=()=>command(name);parent.append(b);return b;
  }
  function select(parent,name,label,options) {
    const wrap=document.createElement('label');wrap.title=label;
    if(parent!==top)wrap.append(document.createTextNode(label+' '));
    const input=document.createElement('select');input.dataset.format=name;input.setAttribute('aria-label',label);
    input.append(new Option(label,''));for(const [value,text] of options)input.append(new Option(text,value));
    input.onchange=()=>{if(input.value)command(name,input.value);};wrap.append(input);parent.append(wrap);return input;
  }
  button(top,'undo','Undo','Undo ('+key('Z')+')');button(top,'redo','Redo','Redo ('+shiftKey('Z')+')');
  select(top,'formatBlock','Style',[['p','Normal'],['h1','Heading 1'],['h2','Heading 2'],['h3','Heading 3']]);
  select(top,'fontName','Font',fonts.map(f=>[f,f]));
  const label=document.createElement('label');label.title='Font size in points';
  const size=document.createElement('input');size.type='text';size.inputMode='decimal';size.pattern='[0-9]+([.][0-9]+)?';size.autocomplete='off';size.placeholder='Size';size.dataset.format='fontSize';size.setAttribute('aria-label','Font size in points');size.setAttribute('list','report-font-sizes');
  size.onchange=()=>{if(size.value&&size.checkValidity())command('fontSize',size.value);};
  size.onkeydown=e=>{if(e.key==='Enter'){e.preventDefault();size.onchange();}};
  const list=document.createElement('datalist');list.id='report-font-sizes';for(const n of fontSizes)list.append(new Option(String(n),String(n)));
  label.append(size,list);top.append(label);
  for(const [name,text,title] of [['bold','B','Bold ('+key('B')+')'],['italic','I','Italic ('+key('I')+')'],['underline','U','Underline ('+key('U')+')']])button(top,name,text,title).classList.add('report-icon-button');
  for(const [name,text] of [['insertUnorderedList','Bullets'],['insertOrderedList','Numbering'],['justifyLeft','Align left'],['justifyCenter','Centre'],['justifyRight','Align right'],['justifyFull','Justify']])button(top,name,text);
  const toggle=document.createElement('button');toggle.type='button';toggle.id='report-more-toggle';toggle.textContent='More ⋯';toggle.title='More formatting';toggle.setAttribute('aria-label','More formatting');toggle.setAttribute('aria-controls',more.id);toggle.setAttribute('aria-expanded','false');top.append(toggle);
  function showMore(value) {more.hidden=!value;toggle.setAttribute('aria-expanded',String(value));}
  toggle.onclick=()=>showMore(more.hidden);
  document.addEventListener('pointerdown',event=>{if(!bar.contains(event.target))showMore(false);});
  document.addEventListener('keydown',event=>{if(event.key==='Escape'&&!more.hidden){event.preventDefault();showMore(false);toggle.focus();}});
  for(const [name,text] of [['strikeThrough','Strikethrough'],['subscript','Subscript'],['superscript','Superscript']])button(styles,name,text);
  for(const [name,text,value] of [['foreColor','Text colour','#233748'],['hiliteColor','Highlight','#ffff00']]) {
    const wrap=document.createElement('label');wrap.textContent=text+' ';
    const input=document.createElement('input');input.type='color';input.value=value;input.dataset.format=name;input.setAttribute('aria-label',text);input.onchange=()=>command(name,input.value);wrap.append(input);colours.append(wrap);
  }
  for(const [name,text] of [['outdent','Decrease indent'],['indent','Increase indent']])button(paragraph,name,text);
  select(paragraph,'lineSpacing','Spacing',[['1','Single'],['1.15','1.15'],['1.5','1.5'],['2','Double']]);
  button(paragraph,'removeFormat','Clear formatting');
  // The selected chart or picture: its width in pixels, or the report's width. Shown while a picture is selected.
  const picture=document.createElement('span');picture.className='report-picture-tools';picture.hidden=true;top.append(picture);
  const widthLabel=document.createElement('label');widthLabel.append('Width ');
  const width=document.createElement('input');width.type='number';width.min='80';width.step='1';width.dataset.format='pictureWidth';width.setAttribute('aria-label','Chart width in pixels');width.title='Width of the selected chart or picture, in pixels';
  width.onchange=()=>{if(width.value)command('pictureWidth',width.value);};
  // Return gives the keyboard back to the report, as in the size box: the next keys, such as Undo, act on the chart, which is still selected.
  width.onkeydown=e=>{if(e.key==='Enter'){e.preventDefault();width.onchange();if(savedRange&&document.contains(savedRange.commonAncestorContainer))selectRange(savedRange);}};
  widthLabel.append(width,' px');picture.append(widthLabel);
  button(picture,'pictureFit','Fit','Fit the selected chart to the report width');
  const add=bar.querySelector('[data-command="addText"]');if(add){add.textContent='+ Text';add.title='Add a text section';add.setAttribute('aria-label','Add text');}
}
// The selected picture, when the selection is exactly one chart or picture.
export function selectedPicture() {
  const active=document.activeElement?.closest?.('.report-media');if(active&&inRegion(active))return active.querySelector('svg,img');
  const selection=window.getSelection();
  function fromRange(range) {
    if(!range||range.collapsed)return null;
    const inside=elementOf(range.startContainer)?.closest('.report-media');
    if(inside&&inside.contains(range.endContainer)&&inRegion(inside))return inside.querySelector('svg,img');
    if(range.startContainer!==range.endContainer||range.endOffset!==range.startOffset+1)return null;
    const node=range.startContainer.childNodes[range.startOffset];
    return node?.nodeType===1&&node.matches('.report-media')&&inRegion(node)?node.querySelector('svg,img'):null;
  }
  if(document.activeElement?.closest?.('#report-toolbar')&&savedRange&&document.contains(savedRange.commonAncestorContainer)) {
    return fromRange(savedRange);
  }
  if(!selection?.rangeCount)return null;
  return fromRange(selection.getRangeAt(0));
}
function sourceSpace(node) {
  // Bold and the like stays as an empty element when its picture is deleted. The place for the browser's caret is not content either.
  if(node?.nodeType===Node.ELEMENT_NODE)return node===servicePlace||
    node.matches('span,b,strong,i,em,u,s,sub,sup,font')&&[...node.childNodes].every(n=>!n.textContent&&(n.nodeType===Node.TEXT_NODE||sourceSpace(n)));
  if(node?.nodeType!==Node.TEXT_NODE||node.textContent.trim())return false;
  const text=document.createRange();text.selectNodeContents(node);
  return ![...text.getClientRects()].some(r=>r.width>0&&r.height>0);
}
// Protected pictures cannot be split by the browser's paragraph editing. Enter
// beside one supplies a normal text paragraph in the same result, including
// when the picture is its final block. Text carets keep the browser's behavior.
function edgePicture(node,last,tables=false) {
  while(sourceSpace(node))node=last?node.previousSibling:node.nextSibling;
  if(node?.nodeType!==Node.ELEMENT_NODE)return null;
  if(node.matches('.report-media'))return node.hidden?null:node;
  if(tables&&node.matches('table'))return node;
  if(node.matches('.report-links,details,.report-import-warning'))return null;
  return edgePicture(last?node.lastChild:node.firstChild,last,tables);
}
// The picture and the surrounding text must remain in their original result.
// Standalone pictures, including those wrapped in a paragraph, have their own path.
// `picture` is the outermost element with nothing but the picture in it, such as a span around it.
function selectedInlinePicture() {
  const media=selectedPicture()?.closest('.report-media');
  const line=media?.closest(lineSelector);
  if(!line||!entryOf(line))return;
  const picture=media.parentElement.closest('[contenteditable="false"]')||media;
  if(!line.contains(picture))return;
  for(let node=picture;node!==line;node=node.parentNode)
    if([...node.parentNode.childNodes].some(n=>n!==node&&!sourceSpace(n)))return {picture:node,line};
}
// What is typed with such a picture selected goes before the text that follows it in the line, also where bold text ends with the picture
// and the next word is outside it, or where another picture is between them. If no text follows, it goes after the text before the picture.
// A line of pictures alone has no place for letters.
function placeForText({picture,line}) {
  const media=picture.closest('.report-media')||picture.querySelector('.report-media'),after=beyondPictures(media,true),before=beyondPictures(media,false);
  const inLine=({next})=>next&&next!==line&&line.contains(next),words=side=>inLine(side)&&side.next.nodeName!=='BR',place=document.createRange();
  if(words(after)||!words(before)&&inLine(after))place.setStartAfter(after.block); // A line break that follows holds an empty row open.
  else if(inLine(before))place.setStartBefore(before.block);
  else return null;
  place.collapse(true);return place;
}
// Native Return replaces a selected inline picture. Start the next line at the
// far side of the picture, taking any following text and its formatting along.
// A paragraph goes on as it was (aligned, coloured), as does a heading with text to take along.
function breakAfterInlinePicture(soft) {
  const target=selectedInlinePicture();if(!target)return false;
  const {picture,line}=target;
  const tail=document.createRange();tail.selectNodeContents(line);tail.setStartAfter(picture);
  const rest=tail.extractContents(),next=soft?line:line.matches('p')||rest.textContent.trim()?line.cloneNode(false):document.createElement('p');
  if(soft)line.append(document.createElement('br'));
  else {next.removeAttribute('id');next.removeAttribute('data-report-caret');line.after(next);}
  const offset=next.childNodes.length;
  if(!rest.textContent&&!rest.querySelector('br,img,svg'))rest.append(document.createElement('br'));
  next.append(rest);
  const caret=document.createRange();caret.setStart(next,offset);caret.collapse(true);selectRange(caret);
  pendingSize=null;remember();changed(soft?'insertLineBreak':'insertParagraph');updateControls();return true;
}
// With no keydown, the text service calculates the next offset as if it had
// replaced the selected chart. Commit from the actual insertion point instead.
function commitAtSelectedPicture(event) {
  if(!event.cancelable||!event.data||/[\r\n]/.test(event.data)||document.activeElement?.closest('.report-controls'))return false;
  const target=selectedInlinePicture(),place=target&&placeForText(target);
  if(!place) {
    const media=selectedPicture()?.closest('.report-media');
    if(!media||!lineAtEdge(media,'end'))return false;
    // A text service can count from before the line was inserted. Place the
    // caret using the end of the committed string, including surrogate pairs.
    event.preventDefault();
    const text=document.createTextNode(event.data);edgeLine.replaceChildren(text);
    window.getSelection().collapse(text,text.length);
    remember();changed('insertText');updateControls();return true;
  }
  event.preventDefault();
  const text=document.createTextNode(event.data);place.insertNode(text);
  const caret=document.createRange();caret.setStart(text,text.length);caret.collapse(true);selectRange(caret);
  remember();changed('insertText');updateControls();return true;
}
function paragraphAfterPicture() {
  const selection=window.getSelection(),root=region();
  if(!root||!selection?.rangeCount)return false;
  const range=selection.getRangeAt(0);
  if(!inRegion(range.startContainer)||!inRegion(range.endContainer))return false;
  let media=selectedPicture()?.closest('.report-media');
  if(!media&&range.collapsed) {
    media=elementOf(range.startContainer)?.closest('.report-media');
    if(!media) {
      const node=range.startContainer;
      if(node.nodeType===Node.TEXT_NODE) {
        if(range.startOffset!==node.length||!sourceSpace(node))return false;
        media=edgePicture(node.previousSibling,true);
      } else media=edgePicture(node.childNodes[range.startOffset-1],true);
    }
  }
  return insertTextAfterPicture(media);
}
// A chart at the edge of a result has no editable place on its outer side.
// Establish the caret before the text service asks for the range. A dead key,
// a cancelled composition or a click alone must not add a line to the file.
// A table at the edge of a result is treated alike: what is typed beside it would lie outside every paragraph.
// `replacing`: a composition takes the place of selected text at once, so that text is gone even if the composition is then cancelled.
let edgeLine=null,keptLine=null,composing=false,replacing=false;
// Where no text is beside a selected picture, as with charts one after another, Chromium has no place for a caret: a text service (the emoji
// panel, dictation) cannot start, and when the window comes back to the front the browser lets go of the picture and puts its caret at the
// start of the report, where the next key would act. The same goes for a caret beside such a picture, as after Return or Delete. Keep a place
// there meanwhile. It is neither report content nor a print line. WebKit starts a text service without one: what it types there is taken to
// the line in beforeinput.
let servicePlace=null;
function releaseServicePlace() {servicePlace?.remove();servicePlace=null;}
function textBeside(media,step) {
  for(let node=media;node!==region();node=node.parentElement) {
    let next=node[step];while(sourceSpace(next))next=next[step];
    if(next)return !edgePicture(next,step==='previousSibling')&&(!!next.textContent.trim()||next.nodeName==='BR'||!!next.querySelector?.('br'));
  }
  return false;
}
function offerServicePlace() {
  releaseServicePlace();
  const root=region(),media=selectedPicture()?.closest('.report-media');
  if(!editing||window.webkit?.messageHandlers||!root||document.activeElement!==root)return;
  if(media?textBeside(media,'previousSibling')||textBeside(media,'nextSibling'):!bareCaret())return;
  servicePlace=document.createElement('span');
  servicePlace.className='report-controls';servicePlace.setAttribute('aria-hidden','true');
  servicePlace.style.cssText='display:block;position:absolute;inset:0 auto auto 0;width:1px;height:1px;margin:0;overflow:hidden;opacity:0;pointer-events:none';
  servicePlace.append(document.createElement('br'));
  if(media)media.after(servicePlace);else window.getSelection().getRangeAt(0).cloneRange().insertNode(servicePlace);
}
function finishEdgeLine(commit=false) {
  if(!edgeLine||composing)return;
  if(!edgeLine.isConnected){edgeLine=null;return;}
  if(edgeLine.nodeName==='BR') { // The row of a line, held open for the caret. Return makes it content.
    if(commit)edgeLine.removeAttribute('data-report-caret');
    else if(openRow(edgeLine))return;
    else edgeLine.remove();
  } else if(commit||edgeLine.textContent||edgeLine.querySelector('img,svg,table,hr')||edgeLine.querySelectorAll('br').length>1)
    {edgeLine.removeAttribute('data-report-caret');keptLine=edgeLine;}
  else if(!edgeLine.contains(window.getSelection()?.anchorNode))edgeLine.remove();
  else return;
  edgeLine=null;
}
// A line of the report that has lost its text or its only picture is such a line too: it goes when the caret leaves it. So does the line
// break that holds the row of deleted text open where something else is left in its line.
// One line at a time: one that was opened before and is still empty goes. It stayed in the report with its mark, and what was typed in it later
// was left out of every saved and exported report.
function emptyLine(line) {
  finishEdgeLine();
  if(edgeLine&&edgeLine!==line&&!edgeLine.contains(line))edgeLine.remove();
  edgeLine=line;edgeLine.dataset.reportCaret='';
}
// The place of such a row in which the caret is, now without its line break, for a deletion from there.
function releaseRow() {
  if(edgeLine?.nodeName!=='BR')return null;
  const place=edgeLine.isConnected&&openRow(edgeLine)?document.createRange():null;
  place?.setStartBefore(edgeLine);place?.collapse(true);edgeLine.remove();edgeLine=null;return place;
}
// Down at the last chart, or on the last line of text above it, has no editable row to move to. The chart may be in a paragraph or a result
// of its own, and several may follow each other. Leave other lines and extended selections alone.
function downToLastPicture() {
  const entry=region()?.lastElementChild;
  if(!entry?.matches(entrySelector))return false;
  const picture=edgePicture(entry.lastChild,true);
  if(!picture)return false;
  const selected=selectedPicture()?.closest('.report-media');
  if(selected)return selected===picture&&insertTextAfterPicture(picture,'end');
  const sel=window.getSelection();
  if(!sel.rangeCount||!sel.isCollapsed||!inRegion(sel.anchorNode))return false;
  const line=elementOf(sel.anchorNode)?.closest(lineSelector);
  if(!line)return false;
  for(let at=entry,block=pictureBlock(picture,at);;) {
    let above=block.previousSibling;while(sourceSpace(above))above=above.previousSibling;
    if(!above) {
      if(block.parentElement!==at||!at.previousElementSibling?.matches(entrySelector))return false;
      at=at.previousElementSibling;above=at.lastChild;while(sourceSpace(above))above=above.previousSibling;
    }
    if(above===line)break;
    const other=edgePicture(above,true);
    if(!other||pictureBlock(other,at)!==above)return false;
    block=above;
  }
  // An empty line has no box for its caret.
  const caret=sel.getRangeAt(0).getBoundingClientRect();
  if(caret.height?caret.bottom+caret.height/2<line.getBoundingClientRect().bottom:line.textContent.trim()||line.querySelectorAll('br').length>1)return false;
  return insertTextAfterPicture(picture,'end');
}
function placeBeside(entry,end) {
  const media=edgePicture(end?entry.lastChild:entry.firstChild,end,true);
  return !!media&&insertTextAfterPicture(media,end?'end':'start');
}
// A caret directly between two pictures, or at the edge of a line that begins or ends with one, as after Return or Backspace on a picture
// there: `media` is the picture beside it. A paragraph whose only picture was deleted (`empty`) has no row for letters either.
function bareCaret() {
  const selection=window.getSelection(),range=selection?.rangeCount?selection.getRangeAt(0):null,node=range?.startContainer;
  const entry=node&&inRegion(node)?entryOf(node):null;
  if(!entry||!range.collapsed||node.nodeType!==Node.ELEMENT_NODE||node.closest('.report-media,.report-controls'))return null;
  let place=node,left=node.childNodes[range.startOffset-1],right=node.childNodes[range.startOffset];
  for(;;) {
    while(sourceSpace(left)||hollow(left))left=left.previousSibling;while(sourceSpace(right)||hollow(right))right=right.nextSibling;
    if(left||right||!sourceSpace(place))break;
    left=place.previousSibling;right=place.nextSibling;place=place.parentElement;
  }
  const last=edgePicture(left,true),first=edgePicture(right,false);
  if(last&&(first||!right))return {media:last,after:true};
  if(first&&!left)return {media:first,after:false};
  return !left&&!right&&place!==entry&&place.matches(blockSelector)?{empty:place}:null;
}
// What is typed over a selection takes its place. The browser does not manage that everywhere, so what is selected is taken out first, as at
// Delete, where the selection
// - begins or ends in a picture, as after a drag that ended on one: the letters were lost. A picture whose drawing is not in the selection
//   is not highlighted, and stays;
// - begins or ends with a whole picture: the picture stayed;
// - goes from one line to another and a picture is in one of the two: the browser joins them, and could lose the picture or reverse the letters;
// - goes from one line to another and an input method composes the letters: it could type the first one twice;
// - goes beyond a cell: the letters could land below the table.
// Whole results are left to the browser.
function clearSelection() {
  const selection=window.getSelection(),range=selection?.rangeCount&&!selection.isCollapsed?selection.getRangeAt(0).cloneRange():null;
  if(!range||!inRegion(range.startContainer)||!inRegion(range.endContainer)||selectedPicture())return;
  const {startContainer:start,startOffset:from,endContainer:end,endOffset:to}=range,ends=selector=>[start,end].map(node=>elementOf(node).closest(selector));
  if(start.matches?.(entrySelector)&&!from&&end.matches?.(entrySelector)&&to===end.childNodes.length)return;
  const [first,last]=ends('.report-media'),[cell,other]=ends('td,th'),lines=[start,end].map(node=>{const line=elementOf(node).closest(blockSelector);return entryOf(line)?line:entryOf(node);});
  const whole=!first&&edgePicture(start.childNodes[from],false)||!last&&edgePicture(end.childNodes[to-1],true);
  const joined=lines[0]!==lines[1]&&(composing||lines.some(line=>line?.querySelector('.report-media')));
  if(first&&first===last||!first&&!last&&!whole&&!joined&&cell===other)return;
  const drawn=media=>range.intersectsNode(media.querySelector('svg,img')||media),[takeFirst,takeLast]=[first&&drawn(first),last&&drawn(last)];
  if(first)takeFirst?range.setStartBefore(first):range.setStartAfter(first);
  if(last)takeLast?range.setEndAfter(last):range.setEndBefore(last);
  if(range.collapsed)selectRange(range);else takeOut(range);
}
// Letters typed with a picture selected go below it too, as after Return: the browser put them into the text beside it, or dropped them,
// or took the picture out. Backspace, Delete and a paste (`letters` is false) still act on the picture itself.
// A chart's own button takes no letters.
function lineBesidePicture(letters=true) {
  if(letters&&document.activeElement?.closest('.report-controls'))return;
  const picture=letters&&selectedPicture()?.closest('.report-media');
  if(picture) {
    const target=selectedInlinePicture(),place=target&&placeForText(target);
    if(place)selectRange(place);else lineAtEdge(picture,'end');
    return;
  }
  if(letters){clearSelection();if(letters!==' ')keepSpaces();}
  const selection=window.getSelection(),range=selection?.rangeCount?selection.getRangeAt(0):null,node=range?.startContainer;
  const entry=node&&inRegion(node)?entryOf(node):null;
  if(!entry||!range.collapsed||node.nodeType!==Node.ELEMENT_NODE||node.closest('.report-media'))return;
  for(const tables of [true,false]) { // a table first: a picture may also be in one of its cells
    const before=edgePicture(node.childNodes[range.startOffset-1],true,tables),after=edgePicture(node.childNodes[range.startOffset],false,tables);
    if(before&&before===edgePicture(entry.lastChild,true,tables)){lineAtEdge(before,'end');return;}
    if(after&&after===edgePicture(entry.firstChild,false,tables)){lineAtEdge(after,'start');return;}
  }
  let bare=letters&&bareCaret();
  if(bare?.media){caretBeside(bare.media,bare.after);bare=bareCaret();} // The line beyond the picture may have no row either.
  if(bare?.empty) {
    const row=document.createRange();
    bare.empty.replaceChildren(document.createElement('br'));row.setStart(bare.empty,0);row.collapse(true);selectRange(row);
    if(!bare.empty.closest('li,td,th'))emptyLine(bare.empty);
  }
}
// A click beside a picture, in its frame or in the margin of the page. The caret goes to the text that follows the picture, for a click
// right of its middle or below it, or to the text before it. Where the result has no text there, a line is opened.
function besidePicture(media,event) {
  const box=media.querySelector('svg,img').getBoundingClientRect(),y=event.clientY;
  caretBeside(media,y>=box.bottom||y>=box.top&&event.clientX>=box.left+box.width/2);
}
// What is beside a picture on one side. In a line of text that may be beyond another picture, or outside the bold words that end with the
// picture. At the edge of the line the browser has no place for letters: it puts them at the other end of the line, or drops them. `next`
// is then what is beside the whole line, and `block` the line.
function beyondPictures(media,after) {
  const entry=entryOf(media),line=media.closest(lineSelector),step=after?'nextSibling':'previousSibling';
  for(let block=pictureBlock(media,entry);;) {
    let next=block[step];while(sourceSpace(next))next=next[step];
    const other=line?.contains(next)&&edgePicture(next,!after);
    if(other)block=pictureBlock(other,entry);
    else if(!next&&line?.contains(block.parentElement))block=block.parentElement;
    else return {block,next};
  }
}
function caretBeside(media,after) {
  let {block,next}=beyondPictures(media,after);
  const words=next?.nodeType===Node.TEXT_NODE;
  if(!words&&(!next?.matches?.(textSelector)||next.contentEditable==='false'||edgePicture(next,!after,true))) {
    if(openLine(block,after?'end':'start'))return;
    next=null; // A line break in the line of text, which holds an empty row open.
  }
  const caret=document.createRange();
  if(words)caret.setStart(next,after?0:next.length);else if(after)caret.setStartAfter(block);else caret.setStartBefore(block);
  caret.collapse(true);selectRange(caret);
  if(next&&!words){caretAtEdge(next,!after);remember();}
}
// The place for a caret nearest to a point on the page: above the report its start, below it its end, and never inside a picture.
function nearestPlace(x,y) {
  const box=region().getBoundingClientRect(),within=(value,low,high)=>Math.max(low+1,Math.min(value,high-1));
  const range=document.caretRangeFromPoint(within(y<box.top?box.left:y>=box.bottom?box.right:x,box.left,box.right),
    within(y,Math.max(box.top,0),Math.min(box.bottom,window.innerHeight)));
  if(!range||!inRegion(range.startContainer))return null;
  const media=elementOf(range.startContainer).closest('.report-media'),picture=media?.querySelector('svg,img')?.getBoundingClientRect();
  if(picture){if(y<box.bottom&&x<picture.left+picture.width/2)range.setStartBefore(media);else range.setStartAfter(media);range.collapse(true);}
  return range;
}
// Two clicks at the end of a line, or three in it, select up to the next place in the report. In a picture the browser takes a place inside it,
// where it loses what is typed over the selection. In the next result it takes the start: typing would move that result's first line into this
// one. The selection then ends with the line.
function endWithLine() {
  const selection=window.getSelection(),range=selection.rangeCount&&!selection.isCollapsed?selection.getRangeAt(0).cloneRange():null;
  const entry=range&&inRegion(range.startContainer)&&inRegion(range.endContainer)?entryOf(range.startContainer):null;
  const media=entry&&elementOf(range.endContainer).closest('.report-media'),line=entry&&elementOf(range.startContainer).closest(blockSelector);
  if(!entry||(media?media.contains(range.startContainer):entry.contains(range.endContainer)))return;
  if(line&&entry.contains(line)&&!line.contains(range.endContainer))range.setEnd(line,line.childNodes.length);
  else if(media)range.setEndBefore(media);
  else range.setEnd(entry,entry.childNodes.length);
  if(!range.toString().trim()&&!range.cloneContents().querySelector('.report-media'))range.collapse(true);
  selectRange(range);
}
// The picture with its protected container and the wrappers, such as a paragraph, that hold nothing else.
function pictureBlock(media,entry) {
  let block=media;
  const protectedParent=media.parentElement.closest('[contenteditable="false"]');
  if(protectedParent&&entry.contains(protectedParent))block=protectedParent;
  while(block.parentElement!==entry&&!block.parentElement.matches('td,th,li')&&
        [...block.parentNode.childNodes].every(n=>n===block||sourceSpace(n)))block=block.parentElement;
  return block;
}
export function insertTextAfterPicture(media,edge='') {
  const entry=entryOf(media);
  if(!editing||!media?.matches('.report-media,table')||media.hidden||!entry||!inRegion(entry))return false;
  return openLine(pictureBlock(media,entry),edge);
}
// The same at the edge of a result, whose first or last line of text may begin or end with the picture: the line opens beside that line.
function lineAtEdge(media,edge) {
  const line=media.closest(lineSelector);
  return insertTextAfterPicture(media,edge)||!!line&&inRegion(line)&&openLine(line,edge);
}
function openLine(block,edge) {
  if(block.parentElement.closest(lineSelector))return false;
  const paragraph=document.createElement('p');paragraph.append(document.createElement('br'));
  if(edge==='start')block.before(paragraph);else block.after(paragraph);
  const caret=document.createRange();caret.selectNodeContents(paragraph);caret.collapse(true);selectRange(caret);
  if(edge){emptyLine(paragraph);return true;}
  pendingSize=null;remember();changed('insertParagraph');updateControls();return true;
}
function updateControls() {
  if(!editing)return;
  // The picture tools follow the selected picture, or the one whose wrapper or corner marker has the focus,
  // whatever the text selection is doing. The field keeps its focus (and its value) while it is being typed in.
  const picture=selectedPicture(),width=document.querySelector('[data-format="pictureWidth"]'),fit=document.querySelector('[data-command="pictureFit"]'),tools=document.querySelector('.report-picture-tools');
  if(width&&tools&&document.activeElement!==width&&document.activeElement!==fit){tools.hidden=!picture;width.disabled=!picture;fit.disabled=!picture;width.value=picture?String(pictureWidth(picture)):'';}
  document.querySelector('[data-command="justifyFull"]').disabled=!!picture;
  if(picture)document.querySelector('[data-command="justifyFull"]').setAttribute('aria-pressed','false');
  if(picture)for(const [name,alignment] of Object.entries(pictureAlignments))document.querySelector(`[data-command="${name}"]`)?.setAttribute('aria-pressed',String(pictureAlignment(picture)===alignment));
  if(document.activeElement?.closest('#report-format-tools'))return;
  const selection=window.getSelection(),root=region();if(!root||!selection?.rangeCount||!inRegion(selection.anchorNode))return;
  for(const name of toggles)if(!picture||!name.startsWith('justify'))document.querySelector(`[data-command="${name}"]`)?.setAttribute('aria-pressed',String(document.queryCommandState(name)));
  const range=selection.getRangeAt(0),nodes=[];
  if(range.collapsed)nodes.push(elementOf(selection.anchorNode));
  else {const walker=document.createTreeWalker(root,NodeFilter.SHOW_TEXT);let node;while((node=walker.nextNode()))if(node.textContent.trim()&&range.intersectsNode(node)&&!(range.startContainer===node&&range.startOffset===node.length)&&!(range.endContainer===node&&range.endOffset===0)&&!node.parentElement.closest('[contenteditable="false"]'))nodes.push(node.parentElement);}
  const common=property=>{const values=new Set(nodes.map(n=>getComputedStyle(n)[property]));return values.size===1?[...values][0]:'';};
  const family=common('fontFamily').split(',')[0].replace(/["']/g,'').trim();
  const font=document.querySelector('[data-format="fontName"]');if(family&&![...font.options].some(o=>o.value===family))font.append(new Option(family,family));font.value=family;
  const size=common('fontSize');document.querySelector('[data-format="fontSize"]').value=pendingSize??(size?Math.round(parseFloat(size)*.75*100)/100:'');
  const block=document.querySelector('[data-format="formatBlock"]');block.value=document.queryCommandValue('formatBlock').toLowerCase().replace(/[<>]/g,'');
  const spacing=common('lineHeight'),base=common('fontSize');document.querySelector('[data-format="lineSpacing"]').value=spacing&&base?String(Math.round(parseFloat(spacing)/parseFloat(base)*100)/100):'';
}
// WebKit's fontSize command uses HTML sizes 1–7. Convert its temporary size 7
// immediately to an exact point size; the pending value also covers new typing.
function exactSizes(root,size=pendingSize) {
  for(const font of root.querySelectorAll('font[size]')) {
    font.style.fontSize=Number(font.getAttribute('size'))===7&&size?`${size}pt`:`${[0,8,10,12,14,18,24,36][Number(font.getAttribute('size'))]||12}pt`;
    font.removeAttribute('size');
    if(font.face){font.style.fontFamily=font.face;font.removeAttribute('face');}
    if(font.color){font.style.color=font.color;font.removeAttribute('color');}
  }
}
// The innermost blocks the range touches, anywhere in the region, leaving out protected content.
function selectedBlocks(range) {
  const root=region();
  if(range.collapsed){const block=elementOf(range.startContainer)?.closest(blockSelector);return block&&root.contains(block)&&!block.matches(entrySelector)&&block!==root?[block]:[];}
  return [...root.querySelectorAll(blockSelector)].filter(el=>range.intersectsNode(el)&&!el.closest('[contenteditable="false"]')&&!el.matches(entrySelector)&&![...el.querySelectorAll(blockSelector)].some(child=>range.intersectsNode(child)));
}
const INDENT_STEP=40;
function indentBlock(block,inward) {
  const current=parseFloat(block.style.marginLeft)||0;
  if(inward)block.style.marginLeft=(current+INDENT_STEP)+'px';
  else if(current>0)block.style.marginLeft=current>INDENT_STEP?(current-INDENT_STEP)+'px':'';
  else if(block.parentElement?.matches('blockquote')&&inRegion(block.parentElement)&&!block.parentElement.matches(entrySelector)) {
    // A quotation from an earlier editor or a pasted document is the indentation it stands for.
    const quote=block.parentElement;quote.replaceWith(...quote.childNodes);
  }
  if(!block.getAttribute('style'))block.removeAttribute('style');
}
const textProperties=['font-family','font-size','font-weight','font-style','text-decoration','text-decoration-line','text-decoration-color','text-decoration-style','color','background-color','vertical-align','letter-spacing','text-transform','text-shadow'];
const blockProperties=[...textProperties,'line-height','text-align','text-indent','margin-left','margin-right','padding-left'];
// Clear formatting as a word processor does: with a caret the paragraph at the
// caret, with a selection every block the selection touches. Inline formatting
// elements are unwrapped and inline text styles removed; block styles too. The
// headings and lists of a result are its structure and stay. Protected content
// (a chart, the inputs record) is passed over, never a reason to stop.
function clearFormatting(range) {
  const blocks=selectedBlocks(range);
  const whole=block=>range.collapsed||(range.compareBoundaryPoints(Range.START_TO_START,fullRange(block))<=0&&range.compareBoundaryPoints(Range.END_TO_END,fullRange(block))>=0);
  const fullRange=node=>{const r=document.createRange();r.selectNode(node);return r;};
  const touched=blocks.filter(block=>!block.closest('[contenteditable="false"]'));
  if(!range.collapsed&&touched.some(block=>!whole(block))) {
    // Partial blocks: the browser's own command clears the selected run of text.
    document.execCommand('styleWithCSS',false,true);document.execCommand('removeFormat',false,null);
  }
  for(const block of touched) {
    if(whole(block)) {
      for(const el of [...block.querySelectorAll(inlineStyled)].reverse())if(!el.closest('[contenteditable="false"]')&&!el.closest('svg')) {
        if(el.matches('span,font,mark,small,big')||el.matches('b,strong,i,em,u,s,strike,del,sub,sup,code'))el.replaceWith(...el.childNodes);
      }
      for(const el of block.querySelectorAll('[style]'))if(!el.closest('[contenteditable="false"]')&&!el.closest('svg'))for(const property of textProperties)el.style.removeProperty(property);
    }
    for(const property of blockProperties)block.style.removeProperty(property);
    if(!block.getAttribute('style'))block.removeAttribute('style');
    block.normalize();
  }
  return touched.length>0;
}
// Every piece of a result remembers its result. WebKit's block commands (a heading,
// a list, an alignment, an indent) can lift a piece out of its result's block or
// split the block in two; the pieces go back to their result, in order, and split
// halves become one block again. Content that lands between results with no
// known owner (new nodes) joins the result the selection is in, or its neighbour.
const owners=new WeakMap();
function tagOwners() {
  for(const entry of entries())for(const child of entry.children)owners.set(child,entry.dataset.resultId);
}
function ownerOf(node) {
  if(node.nodeType!==Node.ELEMENT_NODE)return null;
  if(owners.has(node))return owners.get(node);
  for(const el of node.querySelectorAll('*'))if(owners.has(el))return owners.get(el);
  return null;
}
function absorbStrays(root) {
  const selection=window.getSelection(),focused=selection?.rangeCount?entryOf(selection.anchorNode):null;
  // Moving a node takes the caret out of it, so the caret is put back afterwards; a space typed there is text, not source space.
  const caret=selection?.rangeCount?[selection.anchorNode,selection.anchorOffset,selection.focusNode,selection.focusOffset]:null;
  const starts=new Map();let moved=false,line=null;
  for(const node of [...root.childNodes]) {
    if(node.nodeType===Node.ELEMENT_NODE&&node.matches(entrySelector)){line=null;continue;}
    const held=!!caret&&caret[0]!==root&&node.contains(caret[0]);
    if(node.nodeType===Node.TEXT_NODE&&!node.textContent.trim()&&!held){node.remove();continue;}
    const owner=ownerOf(node),known=owner?entryById(owner):null;
    let target=known&&known.parentElement===root?known:focused&&focused.parentElement===root?focused:null;
    if(!target) {
      let previous=node.previousSibling;while(previous&&!(previous.nodeType===1&&previous.matches(entrySelector)))previous=previous.previousSibling;
      let next=node.nextSibling;while(next&&!(next.nodeType===1&&next.matches(entrySelector)))next=next.nextSibling;
      target=previous||next;
    }
    if(!target){node.remove();continue;}
    moved=moved||held;
    // Loose text becomes a paragraph. Pieces before their result keep their order at its start.
    let piece=node;
    if(node.nodeType===Node.TEXT_NODE||node.matches('a,b,br,code,em,font,i,s,small,span,strong,sub,sup,u')) {
      if(line?.target===target){line.paragraph.append(node);continue;}
      piece=document.createElement('p');node.before(piece);piece.append(node);line={target,paragraph:piece};
    } else line=null;
    if(piece.compareDocumentPosition(target)&Node.DOCUMENT_POSITION_FOLLOWING) {
      if(!starts.has(target))starts.set(target,target.firstChild);
      target.insertBefore(piece,starts.get(target));
    } else target.append(piece);
  }
  if(moved&&caret[0].isConnected&&caret[2].isConnected)selection.setBaseAndExtent(...caret);
  // A result block inside another (pasted, or cloned by the browser's block editing) is its content: one level of results only.
  for(const nested of [...root.querySelectorAll('article')].reverse())if(nested.parentElement!==root)nested.replaceWith(...nested.childNodes);
  // Split halves are one result again, in order.
  let previous=null;
  for(const entry of [...root.children]) {
    if(!entry.matches(entrySelector)){previous=null;continue;}
    if(previous&&previous.dataset.resultId===entry.dataset.resultId){previous.append(...entry.childNodes);entry.remove();continue;}
    previous=entry;
  }
  tagOwners();
}
// Between the results the caret is in none of them, as after a result was taken out or drawn again, and what is typed there would
// lie outside every result. It goes to the end of the result before it, else to the start of the one after it.
function settleCaret() {
  const root=region(),selection=window.getSelection();
  if(!editing||!root||!selection?.rangeCount||!selection.isCollapsed)return;
  // Voice typing and the emoji panel count the caret's place from before the line below a selected chart was opened, which is then
  // in the chart: what they insert next would be lost.
  const within=elementOf(selection.anchorNode)?.closest('.report-media');
  if(within&&keptLine?.previousElementSibling===within){selection.collapse(keptLine,keptLine.childNodes.length);return;}
  if(selection.anchorNode!==root)return;
  const nodes=[...root.childNodes],isEntry=node=>node.nodeType===Node.ELEMENT_NODE&&node.matches(entrySelector);
  const before=nodes.slice(0,selection.anchorOffset).reverse().find(isEntry),target=before||nodes.slice(selection.anchorOffset).find(isEntry);
  if(target)caretAtEdge(target,!!before);
}
// The caret at the end of a result, in its last line of text, or at its start.
function caretAtEdge(entry,end) {
  let node=entry;
  let child;
  for(;;) {
    child=end?node.lastChild:node.firstChild;
    while(child&&sourceSpace(child))child=end?child.previousSibling:child.nextSibling;
    if(child?.nodeType!==Node.ELEMENT_NODE||!child.matches(textSelector)||child.contentEditable==='false')break;
    node=child;
  }
  // Before the line break that ends or holds open the line: a paste after it would start another line.
  window.getSelection().collapse(node,!end?0:child?.nodeName==='BR'?[...node.childNodes].indexOf(child):node.childNodes.length);
}
function protect() {
  finishEdgeLine();
  const root=region();if(!root)return;
  for(const mark of root.querySelectorAll('[data-report-caret]'))if(mark!==edgeLine){if(mark.nodeName==='BR')mark.remove();else mark.removeAttribute('data-report-caret');}
  absorbStrays(root);
  for(const entry of entries()) {
    if(!entry.hasChildNodes()) {
      const selection=window.getSelection(),held=!!selection?.isCollapsed&&selection.anchorNode===entry;
      entry.innerHTML='<p><br></p>';if(held)selection.collapse(entry.firstChild,0);
    }
    exactSizes(entry);
    [...entry.querySelectorAll('svg')].filter(svg=>!svg.parentElement.closest('svg')).forEach((svg,index)=>{
      if(svg.closest('.report-media'))return;
      svg.dataset.reportChartIndex=String(Number(svg.dataset.reportChartIndex??index));
      wrapPicture(svg);
    });
    for(const img of entry.querySelectorAll('img'))if(!img.closest('.report-media,svg,.report-links'))wrapPicture(img);
    for(const media of entry.querySelectorAll('.report-media'))ensureHandle(media);
    entry.querySelectorAll(protectedSelector).forEach(el=>{el.contentEditable='false';});
  }
  const notice=emptyNotice();if(notice)notice.hidden=entries().length>0;
}
export function serialize(entry) {
  // Serialization runs for every entry on a keystroke. Only one can hold the temporary caret.
  const held=edgeLine&&entry.contains(edgeLine)?[...entry.querySelectorAll('[data-report-caret]')].indexOf(edgeLine):-1,clone=entry.cloneNode(true);
  if(held>=0)clone.querySelectorAll('[data-report-caret]')[held].remove();
  clone.querySelectorAll('.report-controls').forEach(el=>el.remove());
  clone.querySelectorAll('.report-media,.report-chart').forEach(el=>el.replaceWith(...el.childNodes));
  clone.querySelectorAll('[contenteditable],[tabindex],[draggable]').forEach(el=>{el.removeAttribute('contenteditable');el.removeAttribute('tabindex');el.removeAttribute('draggable');});
  clone.querySelectorAll('.report-media-selected').forEach(el=>el.classList.remove('report-media-selected'));
  return clone.innerHTML;
}
function remeasure(entry){snapshots.set(entry.dataset.resultId,serialize(entry));}
// What changed since the host last heard: the results whose markup differs,
// those that are gone (deleted as a whole or emptied by editing), as one message.
function changed(inputType='') {
  const root=region();if(!root)return;
  protect();
  const present=new Map(entries().map(entry=>[entry.dataset.resultId,entry]));
  const remove=[];
  // A space or a new line that has just been typed is content: only taking text away empties a result.
  const typedIn=inputType.startsWith('insert')?entryOf(window.getSelection()?.anchorNode):null;
  for(const [id,entry] of present)if(entry!==typedIn&&!entry.textContent.trim()&&!entry.querySelector('svg,img,table,hr')){entry.remove();present.delete(id);remove.push(id);}
  settleCaret();
  for(const id of snapshots.keys())if(!present.has(id)&&!remove.includes(id))remove.push(id);
  const edits=[];
  for(const [id,entry] of present){const html=serialize(entry);if(html!==snapshots.get(id)){edits.push({id,html});snapshots.set(id,html);}}
  for(const id of remove)snapshots.delete(id);
  const notice=emptyNotice();if(notice)notice.hidden=present.size>0;
  if(!edits.length&&!remove.length)return;
  const typing=inputType==='insertText'||inputType==='deleteContentBackward'||inputType==='deleteContentForward';
  if(edits.length===1&&!remove.length)post({action:'editBody',resultID:edits[0].id,html:edits[0].html,typing});
  else post({action:'editBodies',edits,remove});
}
export function history(undo,redo) {
  document.querySelector('[data-command="undo"]').disabled=!undo;
  document.querySelector('[data-command="redo"]').disabled=!redo;
}
export function setEditing(value,notify=true) {
  releaseServicePlace();
  editing=value;
  document.body.classList.toggle('report-editing',value);
  // autocorrect: macOS marks a misspelt word but does not change it; a change also took the click that ended the word, on Save for instance.
  const root=region();if(root){root.contentEditable=String(value);root.setAttribute('autocorrect','off');protect();}
  const toggle=document.getElementById('report-edit-toggle');
  if(toggle){toggle.textContent=value?'Done':'Edit report';toggle.title=value?'Done editing':'Edit report';toggle.setAttribute('aria-label',toggle.title);toggle.setAttribute('aria-pressed',String(value));}
  const tools=document.getElementById('report-format-tools');if(tools)tools.hidden=!value;
  if(!value){savedRange=null;pendingSize=null;const more=document.getElementById('report-more-tools');if(more)more.hidden=true;document.getElementById('report-more-toggle')?.setAttribute('aria-expanded','false');}
  if(notify)post({action:'editing',value});
  updateControls();
}
// A result's markup from the host: the whole block (an article with its result id).
function parse(html) {
  const template=document.createElement('template');template.innerHTML=html;
  const block=template.content.firstElementChild;
  if(!block||!block.matches(entrySelector))throw new Error('A report result must be a block with its result id.');
  return block;
}
export function replace(id,html) {
  const old=entryById(id);if(!old)return;
  const replacement=parse(html);
  const hadFocus=old.contains(document.activeElement)||(inRegion(document.activeElement)&&old.contains(window.getSelection()?.anchorNode)),scroll=window.scrollY;
  old.replaceWith(replacement);protect();remeasure(replacement);savedRange=null;
  if(editing&&hadFocus){const range=document.createRange();range.selectNodeContents(replacement);range.collapse(false);selectRange(range);window.scrollTo(0,scroll);}
}
// The first result at or (with self false) after a node among the region's children.
function nextEntry(node,self=false){if(node&&!self)node=node.nextElementSibling;while(node&&!node.matches(entrySelector))node=node.nextElementSibling;return node;}
export function replaceEntries(list,order=null) {
  const scroll=window.scrollY,root=region();
  const focused=entryOf(document.activeElement)||entryOf(window.getSelection()?.anchorNode),index=focused?entries().indexOf(focused):0;
  const refocus=document.activeElement===root||!!focused;
  if(order){
    const wanted=new Set(order);
    for(const entry of entries())if(!wanted.has(entry.dataset.resultId))entry.remove();
    for(const id of [...snapshots.keys()])if(!wanted.has(id))snapshots.delete(id);
  }
  // A whole report (opened, or drawn again into an empty region) is added in one step, protected once, and each result is then
  // measured once. Protecting the whole region after every result made a report of thousands of results take minutes to open.
  const added=new Map();
  if(!entries().length){
    const fragment=document.createDocumentFragment();
    for(const {id,html} of list){const block=parse(html),earlier=added.get(id);if(earlier)earlier.replaceWith(block);else fragment.append(block);added.set(id,block);}
    root.append(fragment);
  }
  else for(const {id,html} of list) {
    if(entryById(id))replace(id,html);
    else {const block=parse(html);root.append(block);protect();remeasure(block);}
  }
  // In one pass: each result in the given order goes before the first result not yet in its place.
  if(order){
    let next=nextEntry(root.firstElementChild,true);
    for(const id of order){const entry=entryById(id);if(!entry)continue;if(entry===next){next=nextEntry(entry);continue;}root.insertBefore(entry,next);}
  }
  protect();
  for(const block of added.values())remeasure(block);
  if(refocus&&!inRegion(document.activeElement)&&!inRegion(window.getSelection()?.anchorNode)) {
    const current=entries(),target=current[Math.min(index,current.length-1)];
    if(target){const range=document.createRange();range.selectNodeContents(target);range.collapse(true);selectRange(range);}
    else root.focus({preventScroll:true});
  }
  settleCaret();
  savedRange=null;
  // A background result can leave the existing selection in place. Save only the
  // live selection in this report, after the old nodes have gone.
  if(editing&&document.activeElement===root)remember();
  window.scrollTo(0,scroll);
}
// More of a result into its block (a chart after its analysis): added by the host, not an edit.
export function extend(id,html) {
  const entry=entryById(id);if(!entry)return false;
  const template=document.createElement('template');template.innerHTML=html;
  entry.append(template.content);protect();remeasure(entry);return true;
}
// A result scrolled so that its top is just below the toolbar; a result near
// the end of the report gets the room below it to reach there.
export function reveal(id) {
  const entry=entryById(id),root=region();if(!entry||!root)return false;
  const bar=document.getElementById('report-toolbar'),gap=(bar?bar.getBoundingClientRect().height:0)+8;
  // A report that fits the window stays at the top: with the window at the top and the result wholly in view below
  // the toolbar, nothing moves. Anywhere else the result's top goes just below the toolbar, as a result just run or
  // just given more output is what the user wants to see, and the page gets the room below it that this needs.
  const box=entry.getBoundingClientRect();
  if(window.scrollY===0&&box.top>=gap&&box.bottom<=window.innerHeight){root.style.setProperty('--reveal-room','0px');return true;}
  root.style.setProperty('--reveal-room','0px');
  const top=entry.getBoundingClientRect().top+window.scrollY;
  const below=document.documentElement.scrollHeight-(top+box.height);
  const room=Math.max(0,window.innerHeight-gap-box.height-below);
  if(room>0)root.style.setProperty('--reveal-room',room+'px');
  window.scrollTo({top:Math.max(0,top-gap),behavior:'auto'});
  return true;
}
// A new result that takes the keyboard. A key can come before the page hears of the new selection: until then the earlier one, perhaps a
// chart, would be put back for it.
export function focusResult(id) {
  const entry=entryById(id);if(!entry)return;
  const range=document.createRange();range.selectNodeContents(entry);range.collapse(true);selectRange(range);
}
export function selectAll(){return selectAllResults();}
// What a right-click is on, for the host's context menu: the result, its help
// and R, whether text is selected, whether a chart is there and the place is editable.
export function contextTarget(){return context;}
function describe(node) {
  const entry=entryOf(node),selection=window.getSelection(),picture=elementOf(node)?.closest('.report-media')?.querySelector('svg,img')||null;
  contextPicture=picture;
  return {resultId:entry?.dataset.resultId??null,help:entry?.dataset.help||null,r:entry?.dataset.r||null,title:entry?.getAttribute('aria-label')||null,
    hasSelection:!!selection&&!selection.isCollapsed&&inRegion(selection.anchorNode),editable:editing&&inRegion(node)&&!elementOf(node)?.closest('[contenteditable="false"]'),
    picture:!!picture,pictureWidth:picture?pictureWidth(picture):null,chartKind:picture?(picture.localName==='img'?'png':'svg'):null,diagram:!!diagramOf(picture),inReport:inRegion(node)};
}
// The diagram that the picture under the pointer carries (diagram.mjs), for the host's Edit diagram.
export function contextDiagram() {
  const diagram=contextPicture?.isConnected?diagramOf(contextPicture):null;
  if(!diagram)throw new Error('No diagram is under the pointer.');
  return diagram;
}
// The chart under the pointer as a file, for the host's Save chart as SVG or PNG: its own markup for an SVG file (the xmlns
// ensured), or a PNG drawn from it on a canvas at the given scale of its size on the page, on white. A raster picture gives
// its own data as it is, and no SVG.
// A chart as other programs read it: exportable.mjs, shared with the clipboard copy.
export {exportableSvg};
export async function chartImage(format,scale=1) {
  const el=contextPicture;if(!el||!el.isConnected)throw new Error('No chart is under the pointer.');
  if(el.localName==='img'){if(format==='svg')throw new Error('This picture is not a vector chart.');return el.src;}
  const svg=exportableSvg(el);
  if(format==='svg')return new XMLSerializer().serializeToString(svg);
  const box=el.getBoundingClientRect(),w=Math.max(1,Math.round(box.width)),h=Math.max(1,Math.round(box.height));
  svg.setAttribute('width',w);svg.setAttribute('height',h);
  const img=new Image();
  img.src='data:image/svg+xml;charset=utf-8,'+encodeURIComponent(new XMLSerializer().serializeToString(svg));
  // A load event alone does not establish decoded pixels for drawImage.
  await img.decode().catch(()=>{throw new Error('The chart could not be drawn.');});
  const k=Math.max(1,Number(scale)||1),canvas=document.createElement('canvas');canvas.width=w*k;canvas.height=h*k;
  // This canvas is immediately read back for PNG, not displayed. WebKit's
  // accelerated canvas path can return transparent pixels even after decode.
  const ctx=canvas.getContext('2d',{willReadFrequently:true});ctx.fillStyle='white';ctx.fillRect(0,0,canvas.width,canvas.height);ctx.scale(k,k);ctx.drawImage(img,0,0,w,h);
  return canvas.toDataURL('image/png');
}
export function command(name,value=null) {
  if(name==='toggle'){setEditing(!editing);return;}
  if(name==='addText'){post({action:'addText'});return;}
  if(name==='undo'||name==='redo'){pendingSize=null;post({action:name==='undo'?'undoText':'redoText'});return;}
  if(name==='selectAll'){selectAllResults();return;}
  if(!editing||!allowed.has(name))return;
  if(name==='fontSize'&&(!Number.isFinite(Number(value))||Number(value)<6||Number(value)>96))return;
  if(name==='lineSpacing'&&!['1','1.15','1.5','2'].includes(String(value)))return;
  if(name==='formatBlock'&&!['p','h1','h2','h3'].includes(value))return;
  if(name.startsWith('justify')) {
    const picture=selectedPicture();
    if(picture){if(alignPicture(picture,pictureAlignments[name]))changed();updateControls();return;}
  }
  if(name==='pictureWidth'||name==='pictureFit') {
    const picture=selectedPicture();if(!picture)return;
    const did=name==='pictureFit'?fitPicture(picture):applyPictureWidth(picture,Number(value));
    if(did)changed();updateControls();return;
  }
  // Controls can own focus while the report selection remains visible in WebKit.
  if(!document.activeElement?.closest('#report-toolbar'))remember();
  const selection=window.getSelection(),root=region();
  if(savedRange&&document.contains(savedRange.commonAncestorContainer)){selection.removeAllRanges();selection.addRange(savedRange);}
  if(!root||!selection.rangeCount)return;
  const range=selection.getRangeAt(0);
  if(!inRegion(range.startContainer)||!inRegion(range.endContainer)||elementOf(range.startContainer)?.closest('[contenteditable="false"]'))return;
  root.focus({preventScroll:true});releaseServicePlace();performing=true;
  try {
    if(name==='fontSize') {
      exactSizes(root);pendingSize=Number(value);
      document.execCommand('styleWithCSS',false,false);document.execCommand('fontSize',false,'7');exactSizes(root,pendingSize);if(!range.collapsed)pendingSize=null;
    } else if(name==='lineSpacing') {
      let blocks=selectedBlocks(range);
      if(!blocks.length){document.execCommand('formatBlock',false,'p');blocks=selectedBlocks(selection.getRangeAt(0));}
      for(const block of blocks)block.style.lineHeight=value;
    } else if(name==='removeFormat') {
      pendingSize=null;clearFormatting(range);
    } else if(name==='indent'||name==='outdent') {
      let blocks=selectedBlocks(range);
      if(!blocks.length){document.execCommand('formatBlock',false,'p');blocks=selectedBlocks(selection.getRangeAt(0));}
      const items=blocks.filter(block=>block.matches('li'));
      // List items nest within their list through the browser; every other block moves its left margin,
      // as the browser's command would split the result's block to wrap the paragraph in a quotation.
      if(items.length&&items.length===blocks.length){document.execCommand('styleWithCSS',false,true);document.execCommand(name,false,null);}
      else for(const block of blocks)indentBlock(block,name==='indent');
    } else {
      document.execCommand('styleWithCSS',false,true);document.execCommand(name,false,value);
    }
    remember();changed();updateControls();
  } finally {performing=false;}
}
export function menuCommand(name,value=null) {
  if(!editing)return false;
  if(pictureAlignments[name]&&selectedPicture()){command(name,value);return true;}
  if(['undo','redo','selectAll'].includes(name)) {
    if(field(document.activeElement))return false;
    if(!document.activeElement?.closest('#report-results,#results,#report-toolbar'))return false;
    if(name==='selectAll')selectAllResults();else command(name);return true;
  }
  if(!inRegion(window.getSelection()?.anchorNode)&&!(savedRange&&document.contains(savedRange.commonAncestorContainer)))return false;
  command(name,value);return true;
}
export function start({editing:initial=false,undo=false,redo=false,post:bridge=null}={}) {
  if(bridge)post=bridge;
  toolbar();
  setEditing(initial,false);history(undo,redo);
  // Once the page has put its own marks on the charts: taken before that, the first letter typed anywhere sent every result with a chart as changed.
  for(const entry of entries())remeasure(entry);
  const hooks={isEditing:()=>editing,serialize,protect,lineBesidePicture:()=>lineBesidePicture(false),detach:()=>{},post:m=>post(m),remember,
    // The host has heard of these results as they are now, and of those taken out.
    heard:(kept,gone)=>{kept.forEach(remeasure);for(const entry of gone)snapshots.delete(entry.dataset.resultId);},
    meant:placeBeside,besidePicture,releaseServicePlace,emptyLine,releaseRow};
  // In a report without any text there is no place for a caret, and Chromium lets go of a selected chart there at every key, before
  // the page hears of it: Copy, Cut, Delete and typing had nothing to act on. The selection is put back first.
  for(const kind of ['keydown','keyup'])window.addEventListener(kind,event=>{
    // Tabbing to a picture or its resize button gives it keyboard focus but can
    // leave a different picture or text selected. Never edit the previous target.
    const media=kind==='keydown'&&editing&&inRegion(event.target)&&event.target.closest?.('.report-media');
    if(media&&!event.isComposing&&(['Backspace','Delete','Enter'].includes(event.key)||
        (event.ctrlKey||event.metaKey)&&!event.altKey&&['c','x','v'].includes(event.key.toLowerCase()))){
      if(event.target.closest('.report-controls')){event.preventDefault();return;}
      const range=document.createRange();range.selectNode(media);selectRange(range);
      return;
    }
    const selection=window.getSelection();
    if(editing&&!selection.rangeCount&&savedRange&&document.activeElement===region()&&document.contains(savedRange.commonAncestorContainer))selection.addRange(savedRange);
  },true);
  installTransfer(hooks);
  installDeletion(hooks);
  installPictureSizing({isEditing:()=>editing,changed:()=>{changed();updateControls();},select:media=>{const range=document.createRange();range.selectNode(media);selectRange(range);updateControls();}});
  document.getElementById('report-toolbar').addEventListener('mousedown',event=>{remember();if(event.target.closest('button'))event.preventDefault();});
  // Nor is a line printed that is still empty.
  window.addEventListener('beforeprint',()=>{finishEdgeLine();if(edgeLine&&!edgeLine.textContent)edgeLine.hidden=true;});
  window.addEventListener('afterprint',()=>{if(edgeLine)edgeLine.hidden=false;});
  for(const type of ['pointerdown','keydown','beforeinput','compositionstart','beforeprint','blur'])
    window.addEventListener(type,event=>{if(!['Control','Shift','Alt','AltGraph','Meta'].includes(event.key))releaseServicePlace();},true);
  document.addEventListener('selectionchange',offerServicePlace);
  for(const type of ['focus','keyup'])window.addEventListener(type,offerServicePlace,true);
  document.addEventListener('selectionchange',()=>{settleCaret();finishEdgeLine();remember();updateControls();});
  document.addEventListener('pointerdown',event=>{
    keptLine=null;if(inRegion(event.target))pendingSize=null;
    // The browser takes a selected chart for a caret at the end of the text nearest to it. A press just there changed nothing, and the
    // chart stayed selected. So a press that is not on the selection lets go of one without text. The scroll bars are not the page.
    const selection=window.getSelection(),page=document.documentElement;
    if(editing&&!event.defaultPrevented&&!event.button&&!event.shiftKey&&!event.target.closest('.report-controls,#report-toolbar')&&
       event.clientX<page.clientWidth&&event.clientY<page.clientHeight&&!selection.isCollapsed&&
       (selectedPicture()||!selection.toString().trim()))selection.removeAllRanges();
  });
  // The whole page is the report's: a click puts the caret at the nearest place for typing. The browser does so only within the region,
  // which ends part of the way down the page, and has no place below a result that ends with a picture or a table, nor above one that
  // begins with it: a line is opened there.
  // At a second click the browser selects a word. Where there is none, as beside a picture or in the margin of the page, it selects up to some
  // other place, and what is typed then is lost. So the caret stays where the first click put it.
  let placed=false,outside=null;
  document.addEventListener('mousedown',event=>{
    const root=region(),page=document.documentElement;outside=null;
    if(event.detail>1){if(editing&&placed&&!event.button)event.preventDefault();return;}
    placed=false;
    // From a press on the page around the report the browser selected nothing in it. A drag from there now begins at the nearest text.
    if(!editing||event.button||event.shiftKey||event.ctrlKey||event.target===root||!event.target.contains(root)||
       event.clientX>=page.clientWidth||event.clientY>=page.clientHeight)return;
    const from=nearestPlace(event.clientX,event.clientY);if(!from)return;
    event.preventDefault();root.focus({preventScroll:true});selectRange(from);outside={from,x:event.clientX,y:event.clientY,moved:false};
  });
  document.addEventListener('mousemove',event=>{
    if(!outside||!(event.buttons&1))return;
    outside.moved||=Math.hypot(event.clientX-outside.x,event.clientY-outside.y)>=4;
    const {from,moved}=outside,to=moved&&nearestPlace(event.clientX,event.clientY);
    if(to)window.getSelection().setBaseAndExtent(from.startContainer,from.startOffset,to.startContainer,to.startOffset);
  });
  document.addEventListener('mouseup',()=>{outside=null;});
  document.addEventListener('click',event=>{
    const root=region(),list=entries(),own=list.find(entry=>entry===event.target),y0=event.clientY,selection=window.getSelection();
    if(!editing||!list.length||event.button)return;
    if(event.detail>1)endWithLine();
    if(!selection.isCollapsed)return;
    // The browser has no place for letters beside some pictures, as on the bullet of one in a list: it puts its caret into a picture, between
    // two of them, into another item or out of the report. So such a click counts for the picture nearest to it, if that is at the height of
    // the click or the caret has no other place. A caret in text at that height is where it was meant; for a click on the result itself, beside
    // what it holds, so is one in an item, cell or paragraph at that height.
    const off=item=>{const box=item.getBoundingClientRect();return Math.max(box.top-y0,y0-box.bottom,0);};
    const aside=item=>{const box=item.getBoundingClientRect();return Math.max(box.left-event.clientX,event.clientX-box.right,0);};
    // Beside a table the click counts for the cell at its edge, not for a picture in a cell behind that one.
    const behind=media=>{const cell=media.closest('td,th'),box=cell?.getBoundingClientRect();
      return !!box&&!!(event.clientX>=box.right?cell.nextElementSibling:event.clientX<box.left&&cell.previousElementSibling);};
    const nearest=(place,all=false)=>[...place.querySelectorAll('.report-media:not([hidden])')].filter(media=>all||!behind(media))
      .sort((a,b)=>off(a)-off(b)||aside(a)-aside(b))[0];
    const pictureAt=(at,caret)=>{
      const node=caret?.startContainer,within=inRegion(node),inside=within&&!!elementOf(node).closest('.report-media');
      if(within&&!inside&&node.nodeType===Node.TEXT_NODE&&!off(caret))return null;
      const entry=entryOf(at),near=entry&&(at.closest('.report-media')||nearest(at)),level=near&&!off(near);
      const home=within&&(elementOf(node).closest('li,td,th')||elementOf(node).closest(blockSelector));
      if(near&&(near.contains(at)||(at===entry?level&&(!home||off(home)):level||!within)))return near;
      const other=inside?nearest(entryOf(node),true):within&&node.nodeType===Node.ELEMENT_NODE&&nearest(node);
      return other&&(inside||!off(other))?other:null;
    };
    const beside=entryOf(event.target)&&!event.target.closest('.report-media,.report-controls')&&
      pictureAt(event.target,selection.rangeCount?selection.getRangeAt(0):null);
    if(beside){besidePicture(beside,event);placed=true;return;}
    if(!own&&!event.target.contains(root))return;
    placed=!own&&event.target!==root;
    // The result at the height of the click (it may be in the margin beside it), else the one above.
    const at=own||list.find(entry=>{const box=entry.getBoundingClientRect();return box.top<=y0&&y0<box.bottom;});
    const above=at?null:list.filter(entry=>entry.getBoundingClientRect().bottom<=y0).at(-1);
    const end=above&&edgePicture(above.lastChild,true,true),start=above?null:edgePicture((at||list[0]).firstChild,false,true);
    if(end&&lineAtEdge(end,'end')||start&&y0<start.getBoundingClientRect().top&&lineAtEdge(start,'start')){placed=true;return;}
    // Below everything the report goes on at its end, not in the middle of its last line.
    if(above&&above===list.at(-1)){root.focus({preventScroll:true});caretAtEdge(above,true);placed=true;return;}
    if(own||event.target===root) { // At a second click there the browser can put its caret into a picture.
      const media=inRegion(selection.anchorNode)&&elementOf(selection.anchorNode).closest('.report-media');
      if(media)besidePicture(media,event);
      return;
    }
    const box=root.getBoundingClientRect(),near=(place,low,high)=>Math.max(low+1,Math.min(place,high-1));
    const x=near(event.clientX,box.left,box.right),y=near(y0,box.top,box.bottom);
    const range=document.caretRangeFromPoint(x,y),media=pictureAt(document.elementFromPoint(x,y),range);
    if(media)besidePicture(media,event);
    else if(range&&inRegion(range.startContainer))selectRange(range);
  });
  document.addEventListener('compositionstart',event=>{
    if(!editing||!inRegion(event.target)||field(event.target)||event.target.closest('.report-controls'))return;
    composing=true;lineBesidePicture();replacing=!window.getSelection().isCollapsed;
  });
  document.addEventListener('compositionend',event=>{
    if(!composing)return;
    composing=false;
    if(event.data||replacing){changed('insertCompositionText');updateControls();}
    else finishEdgeLine();
  });
  document.addEventListener('input',event=>{if(editing&&!composing&&inRegion(event.target)&&!performing&&!transferring()&&!field(event.target)){changed(event.inputType);updateControls();}});
  document.addEventListener('contextmenu',event=>{context=describe(event.target);post({action:'context',...context});});
  // A double-click on a diagram opens it in the Graphical Model Designer. On any other picture it does what it always did.
  // The pointer capture of a picture's drag retargets the event to the region, so the picture is found by its place.
  document.addEventListener('dblclick',event=>{
    const at=document.elementFromPoint(event.clientX,event.clientY),diagram=at&&inRegion(at)?diagramOf(at.closest('.report-media svg')):null;
    if(diagram){event.preventDefault();post({action:'editDiagram',diagram});}
  });
  // For text without a key WebKit sends only this older event where the caret stands directly beside a picture with no text next to it, and
  // then drops the letters. Shift-Return sends it too, with a line end.
  if(window.webkit?.messageHandlers)document.addEventListener('textInput',event=>{
    if(editing&&!composing&&event.data&&event.data!=='\n'&&inRegion(event.target)&&!field(event.target)&&!event.target.closest('.report-controls'))
      lineBesidePicture(event.data);
  },true);
  document.addEventListener('beforeinput',event=>{
    if(event.defaultPrevented||event.isComposing||!editing||field(event.target)||!inRegion(event.target))return;
    // A composition has no end event if its text was taken out under it (an Undo from the toolbar): here and at a key it is over.
    if(!event.inputType.includes('Composition'))composing=false;
    if((event.inputType==='insertParagraph'||event.inputType==='insertLineBreak')&&breakAfterInlinePicture(event.inputType==='insertLineBreak')){
      event.preventDefault();return;
    }
    if(event.inputType==='insertText'&&commitAtSelectedPicture(event))return;
    if(event.inputType==='insertText'||event.inputType==='insertLineBreak') {
      const caret=()=>{const {anchorNode,anchorOffset,isCollapsed}=window.getSelection();return [edgeLine,anchorNode,anchorOffset,isCollapsed];};
      const before=caret();lineBesidePicture(event.data||' ');
      // WebKit has settled where the text goes before this event. What comes without a key (the emoji panel, dictation) is typed at the caret's
      // new place.
      if(window.webkit?.messageHandlers&&event.inputType==='insertText'&&event.data&&caret().some((part,i)=>part!==before[i])) {
        event.preventDefault();document.execCommand('insertText',false,event.data);return;
      }
    }
    if(event.inputType==='insertParagraph'||event.inputType==='insertLineBreak')finishEdgeLine(true);
    if(event.inputType==='insertParagraph'&&paragraphAfterPicture()||
       (event.inputType==='insertParagraph'||event.inputType==='insertLineBreak')&&lineForResults())event.preventDefault();
  });
  document.addEventListener('keydown',event=>{
    if(event.defaultPrevented||event.isComposing||!editing||field(event.target)||!event.target.closest('#report-results,#results,#report-toolbar'))return;
    composing=false;
    if(event.key==='Enter'&&!event.metaKey&&!event.ctrlKey&&!event.altKey&&inRegion(event.target)&&!event.target.closest('.report-controls')) {
      clearSelection();
      if(breakAfterInlinePicture(event.shiftKey)||!event.shiftKey&&paragraphAfterPicture()){event.preventDefault();return;}
    }
    if(['ArrowLeft','ArrowRight','ArrowUp','ArrowDown','Home','End'].includes(event.key))pendingSize=null;
    if(event.key==='ArrowDown'&&!event.shiftKey&&!event.altKey&&!event.ctrlKey&&!event.metaKey&&inRegion(event.target)&&downToLastPicture()){
      event.preventDefault();edgeLine.scrollIntoView({block:'nearest'});return;
    }
    // Chromium cannot take the caret to the end of a report that ends with a chart, nor to the start of one that begins with it. WebKit
    // can (Command-Down and Command-Up), but there is no line there.
    const far=event.shiftKey||event.altKey||event.ctrlKey===event.metaKey?'':(event.metaKey?{ArrowUp:'start',ArrowDown:'end'}:{Home:'start',End:'end'})[event.key];
    if(far&&inRegion(event.target)) {
      const end=far==='end',entry=entries().at(end?-1:0);
      if(entry&&placeBeside(entry,end)){event.preventDefault();edgeLine.scrollIntoView({block:'nearest'});return;}
    }
    // An accent comes before its key. Where there is no place for text WebKit has refused it: the app sends the key once more, for the line.
    const accent=event.key==='Dead'&&!!window.webkit?.messageHandlers,before=edgeLine;
    if(!event.metaKey&&(!event.ctrlKey||event.altKey)&&(event.key.length===1||event.key==='Process'||accent)&&inRegion(event.target))lineBesidePicture(event.key);
    if(accent&&edgeLine!==before)post({action:'repeatAccent'});
    if(event.ctrlKey&&event.altKey)return;
    if(!event.metaKey&&!event.ctrlKey)return;
    if(event.key.toLowerCase()==='z'){event.preventDefault();command(event.shiftKey?'redo':'undo');}
    if(event.key.toLowerCase()==='y'&&!event.shiftKey){event.preventDefault();command('redo');}
    if(event.target.closest('.report-controls'))return;
    if(['b','i','u'].includes(event.key.toLowerCase())){event.preventDefault();command({b:'bold',i:'italic',u:'underline'}[event.key.toLowerCase()]);}
  });
}
