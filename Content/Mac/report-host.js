// Mac shell integration. Windows does not load this file. The Report sources
// are based on its released editor pin (4e9f9d1), with local chart-alignment
// changes documented in Docs/mac-unified-toolbars-2026-10-12.md.
(() => {
  const root = document.getElementById('report-results');
  const row = document.querySelector('.report-format-row');
  let active = null;
  const buttons = new Map();
  let contextPicture = null;
  document.addEventListener('contextmenu', event => {
    contextPicture = event.target?.closest?.('.report-media')?.querySelector('svg,img') ?? null;
  }, true);
  // Capture the exact right-clicked picture without changing the user's
  // selection. The private fragment keeps report sizing/alignment on paste;
  // the public SVG is prepared by the existing chart export routine.
  window.StatsDirectMacReportChart = {
    insertTextAfter() {
      const wrapper = contextPicture?.closest('.report-media');
      return !!wrapper && StatsDirectReportEditor.insertTextAfterPicture(wrapper);
    },
    async image(format, scale) {
      const picture = contextPicture, wrapper = picture?.closest('.report-media');
      if (!wrapper?.isConnected || !root.contains(wrapper)) throw new Error('This chart is no longer available.');
      const selection = getSelection(), before = selection?.rangeCount ? selection.getRangeAt(0).cloneRange() : null;
      const focused = document.activeElement;
      let fragment;
      try {
        wrapper.focus({preventScroll:true});
        const range = document.createRange(); range.selectNode(wrapper);
        selection.removeAllRanges(); selection.addRange(range);
        fragment = StatsDirectReportEditor.prepareClipboard(false)?.html;
      } finally {
        if (focused?.isConnected) focused.focus({preventScroll:true});
        selection.removeAllRanges();
        if (before && document.contains(before.commonAncestorContainer)) selection.addRange(before);
      }
      const image = await StatsDirectReportEditor.chartImage(format, scale);
      const png = format === 'svg' ? await StatsDirectReportEditor.chartImage('png', scale) : image;
      if (contextPicture !== picture || !picture.isConnected) throw new Error('The chart context has changed. Right-click the chart again.');
      return {image, png, fragment};
    }
  };
  const post = body => window.webkit.messageHandlers.statsDirectReport.postMessage(body);
  const {icon, overflow} = window.StatsDirectToolbar;
  function control(command, title, glyph, action) {
    const b=document.createElement('button');b.type='button';b.className='report-icon-button sd-icon';b.dataset.command=command;
    b.title=title;b.setAttribute('aria-label',title);b.innerHTML=icon(glyph);b.onclick=action;return b;
  }
  // The native bridge preserves Office formats, charts and the single undo history.
  row.prepend(control('save','Save report (⌘S)','save',()=>post({action:'save'})));
  const clipboard=document.createDocumentFragment();
  for(const [command,key] of [['cut','X'],['copy','C'],['paste','V']])
    clipboard.append(control(command,`${command[0].toUpperCase()+command.slice(1)} (⌘${key})`,command,()=>post({action:'clipboard',command})));
  clipboard.append(control('find','Find (⌘F)','find',()=>post({action:'find'})));
  row.querySelector('[data-command=redo]').after(clipboard);
  function current() {
    return active?.isConnected ? active : root.querySelector('.report-entry:last-child');
  }
  // The R button's result, as the Windows toolbar's R button picks it (host.js 'currentTarget'): the result the selection or focus is
  // in now, whether or not it has a record of its run (one without disables the button rather than another result's script being
  // opened); else the latest result that has a record; none in a report with neither.
  function entryAt(node) {
    const element = node?.nodeType === 1 ? node : node?.parentElement;
    const entry = element?.closest('.report-entry');
    return entry && root.contains(entry) ? entry : null;
  }
  function rTarget() {
    const selection = window.getSelection();
    const at = entryAt(selection?.rangeCount ? selection.anchorNode : null) ?? entryAt(document.activeElement);
    if (at) return {entry: at, how: 'selection'};
    const latest = [...root.querySelectorAll('.report-entry[data-r]')].pop();
    return latest ? {entry: latest, how: 'latest'} : {entry: null, how: 'none'};
  }
  function update() {
    for (const [action, button] of buttons) {
      if (action === 'ai') {
        button.disabled=false;button.title='AI assistance: interpret results and learn about methods';button.setAttribute('aria-label','AI assistance');continue;
      }
      if (action === 'continueInR') {
        // Disabled when the selection is a note without a record, or the report has no recorded result (Iain, 12 October 2026: a
        // toolbar button is scanned, so its state carries the information), with the reason in the tooltip; the latest result with a
        // record is still taken when the cursor is in no result.
        const {entry, how} = rTarget(); const usable = !!entry?.dataset.r;
        button.disabled = !usable; button.dataset.how = how; button.dataset.target = entry?.dataset.resultId ?? '';
        const label = entry?.dataset.r === 'data' ? 'Open Data and Settings in R' : 'Continue in R';
        const title = usable ? label + ': the result the cursor is in, or the latest result, as an R script'
          : how === 'selection' ? 'Continue in R: put the cursor in a result; this text has no record of a run'
          : 'Continue in R: run an analysis into this report first';
        button.title = title; button.setAttribute('aria-label', title);
        continue;
      }
      const entry = current();
      button.disabled = !entry?.dataset.help;
      button.title = 'Method Help'; button.setAttribute('aria-label', 'Method Help');
    }
  }
  function invoke(action) {
    if (action === 'ai') { post({action,resultID:current()?.dataset.resultId ?? null});return; }
    if (action === 'continueInR') { const {entry, how} = rTarget(); post({action, resultID: entry?.dataset.resultId ?? null, how}); return; }
    const entry = current();
    if (entry) post({action, resultID:entry.dataset.resultId});
  }
  for (const [action,glyph] of [['methodHelp','help'],['ai','ai'],['continueInR','r']]) {
    const b=control(action,'',glyph,()=>invoke(action));buttons.set(action,b);row.append(b);
  }
  for(const b of row.querySelectorAll('button[data-command]')) {
    const glyph=icon(b.dataset.command);
    if(glyph){b.innerHTML=glyph;b.classList.add('sd-icon');}
    b.dataset.priority=({save:0,undo:10,redo:10,cut:10,copy:10,paste:10,find:20,bold:30,italic:35,underline:40,methodHelp:25,ai:25,continueInR:25})[b.dataset.command]??70;
  }
  for(const name of ['undo','cut','find','bold','methodHelp'])row.querySelector(`[data-command=${name}]`).dataset.groupStart='';
  for(const label of row.querySelectorAll(':scope > label')) {
    const format=label.querySelector('[data-format]')?.dataset.format;
    label.dataset.priority=({fontName:45,fontSize:30,formatBlock:65})[format]??60;
  }
  const picture=row.querySelector('.report-picture-tools');picture.dataset.priority='35';
  const toggle=document.getElementById('report-more-toggle');row.append(toggle);
  overflow(row,toggle,document.getElementById('report-more-tools'),document.getElementById('report-toolbar'));
  function remember(node) {
    const element = node?.nodeType === 1 ? node : node?.parentElement;
    const entry = element?.closest('.report-entry');
    if (entry && root.contains(entry)) active=entry;
    update();
  }
  document.addEventListener('selectionchange',()=>remember(window.getSelection()?.anchorNode));
  // WebKit sends no selectionchange where the report has no place for text, as when it has only charts: a clicked chart had no frame, and the toolbar
  // no width for it. A selection that the page makes is told here, if WebKit has not done so a moment later.
  let told=[];
  function selected() {
    const selection=window.getSelection(),range=selection.rangeCount?selection.getRangeAt(0):null;
    return range?[range.startContainer,range.startOffset,range.endContainer,range.endOffset]:[];
  }
  document.addEventListener('selectionchange',()=>{told=selected();});
  // Beside a chart that begins or ends a line of text there is no place for typing: WebKit drops the letters. The shared editor puts the caret there after
  // a click beside such a chart (besidePicture). After a click it goes to the text of that line instead, as do letters typed with the chart selected.
  function besideText(range) {
    const at=range.startContainer,line=range.collapsed&&at.nodeType===1&&root.contains(at)&&!at.closest('.report-media')&&at.closest('p,h1,h2,h3,h4,h5,h6,pre');
    if(!line||!line.querySelector('.report-media'))return range;
    const chart=node=>node.nodeType===1&&node.matches('.report-media'),before=[],after=[];
    const walker=document.createTreeWalker(line,NodeFilter.SHOW_ELEMENT|NodeFilter.SHOW_TEXT,node=>node.parentElement.closest('.report-media')?NodeFilter.FILTER_REJECT:
      (node.nodeType===3?/[^ \t\r\n\f]/.test(node.data):node.matches('.report-media,br,img,svg'))?NodeFilter.FILTER_ACCEPT:NodeFilter.FILTER_SKIP);
    while(walker.nextNode())range.comparePoint(walker.currentNode,0)<0?before.unshift(walker.currentNode):after.push(walker.currentNode);
    if([before,after].some(side=>side.length&&!chart(side[0])))return range;
    for(const side of [before,after]) {
      const text=side.findIndex(node=>!chart(node));
      if(text<0)continue;
      const place=document.createRange();if(side===before)place.setStartBefore(side[text-1]);else place.setStartAfter(side[text-1]);
      place.collapse(true);return place;
    }
    return range;
  }
  // The click that ends a drag of a chart's marker is the marker's, wherever the pointer is by then. On macOS 15 WebKit sends it to the chart's frame when
  // the pointer has left the marker, and to the shared editor that is a click beside the chart, which lets go of it. Newer versions send it to the marker.
  let marker=false;
  window.addEventListener('pointerdown',event=>{marker=!!event.target.closest?.('.report-chart-resize');},true);
  window.addEventListener('click',event=>{if(marker&&event.detail&&!event.target.closest?.('.report-chart-resize'))event.stopImmediatePropagation();},true);
  // In the first heading of a result the shared editor has two rules for that click: besidePicture puts the caret beside the chart, and then the rule for
  // headings (installDeletion, Report/deletion.mjs) selects the whole result, which the next letter would replace. The caret stays.
  let clicked=null;
  window.addEventListener('click',event=>{
    if(event.target.closest?.('.report-controls,#report-toolbar'))return;
    clicked={chart:event.target.closest?.('.report-media'),caret:null};
    setTimeout(()=>{
      const selection=window.getSelection(),range=root.isContentEditable&&selection.rangeCount?selection.getRangeAt(0):null,place=range&&besideText(range);
      clicked=null;if(place!==range){selection.removeAllRanges();selection.addRange(place);} // WebKit had put it there
    });
  },true);
  const addRange=Selection.prototype.addRange;
  Selection.prototype.addRange=function(range) {
    if(clicked) {
      range=clicked.caret&&!range.collapsed?clicked.caret:besideText(range);
      if(clicked.chart&&range.collapsed)clicked.caret=range.cloneRange();
    }
    addRange.call(this,range);
    setTimeout(()=>{const now=selected();if(now.some((part,index)=>part!==told[index]))document.dispatchEvent(new Event('selectionchange'));});
  };
  root.addEventListener('pointerdown',event=>remember(event.target));
  // To WebKit a selected chart is a caret at the nearest text, and a press just there changes nothing: the chart stayed selected and took what was
  // typed. Let go of first, it leaves the press to put the caret where it was made. WebKit sends selectstart for a press that is about to do so, not
  // for one on the scroll bar. (A press that starts a drag has no mousedown: transfer.mjs.)
  let pressed=false;
  document.addEventListener('mousedown',event=>{
    pressed=!event.button&&!event.shiftKey&&!event.ctrlKey&&!event.target.closest('.report-controls,.report-media');
    setTimeout(()=>{pressed=false;});
  });
  document.addEventListener('selectstart',()=>{
    const selection=window.getSelection();
    if(!pressed||!root.isContentEditable||selection.isCollapsed)return;
    if([...root.querySelectorAll('.report-media')].some(media=>selection.containsNode(media)))selection.removeAllRanges();
  });
  // The shared editor lets go of a selected chart at every press outside its toolbar (start, Report/editor.mjs). Two presses on a Mac leave the
  // selection as it is: one with the Control key, which opens the shortcut menu with its Copy and Cut, and one on a scroll bar that lies on the page.
  // For them what was selected is put back at once. Near an edge where such a bar can lie, selectstart tells that WebKit is about to place the caret:
  // the press is one on the page, and the chart is let go of after all.
  let kept=null,dropped=false;
  window.addEventListener('pointerdown',event=>{
    const selection=window.getSelection(),page=document.documentElement;dropped=false;
    const edge=event.clientX>=page.clientWidth-20||event.clientY>=page.clientHeight-20;
    kept=(event.ctrlKey||edge)&&root.isContentEditable&&selection.rangeCount&&!selection.isCollapsed?selection.getRangeAt(0).cloneRange():null;
  },true);
  window.addEventListener('pointerdown',()=>{
    const selection=window.getSelection(),range=kept;kept=null;
    if(range&&!selection.rangeCount){selection.addRange(range);dropped=true;setTimeout(()=>{dropped=false;});}
  });
  document.addEventListener('selectstart',()=>{if(dropped){dropped=false;window.getSelection().removeAllRanges();}});
  // F1 never reaches this page: the app takes the key, and asks here for the result that the toolbar's Method Help would explain.
  // WebKit lets go of the selection when another document or pane takes the keyboard, and has the caret at the start of the report when the
  // report gets it back. The page does not hear of all this, or late, so the app says when the keyboard goes and when it is back
  // (ReportWebView, Sources/main.swift). What Find has selected in the meantime stays.
  let left=null;
  function letGo(selection) {
    if(!selection.rangeCount)return true;
    if(!selection.isCollapsed||!root.contains(selection.anchorNode))return false;
    const before=document.createRange();before.setStart(root,0);before.setEnd(selection.anchorNode,selection.anchorOffset);
    return !before.toString().trim()&&!before.cloneContents().querySelector('.report-media,svg,img,table,hr');
  }
  function keyboard(here) {
    const selection=window.getSelection();
    if(!here) {
      if(selection.rangeCount&&root.contains(selection.anchorNode))left=selection.getRangeAt(0).cloneRange();
      return;
    }
    const range=left;left=null;
    if(!range||!root.isContentEditable||document.activeElement!==root||!root.contains(range.commonAncestorContainer)||!letGo(selection))return;
    selection.removeAllRanges();selection.addRange(range);
  }
  window.StatsDirectMacReport={currentResult:()=>current()?.dataset.resultId ?? null,keyboard};
  // An empty report still accepts typing and paste. The native model records
  // this draft only upon an actual edit, preserving clean state and undo.
  function ensureDraft() {
    if(!root.querySelector('.report-entry')) {
      const id=root.dataset.draftId;
      StatsDirectReportEditor.replaceEntries([{id,html:`<article class="report-entry" id="result-${id}" data-result-id="${id}" aria-label="Text"><p><br></p></article>`}],[id]);
    }
    if (!root.textContent.trim() && !root.querySelector('table,svg,img,hr')) document.getElementById('report-empty').hidden=false;
    update();
  }
  new MutationObserver(ensureDraft).observe(root,{childList:true});
  ensureDraft();
  // "Type here" stands above the place where typing goes: an empty report has its caret there from the start, and a press on those words puts it there.
  function caretInDraft() {
    const line=root.querySelector('.report-entry p');
    if(!root.isContentEditable||!line)return false;
    root.focus({preventScroll:true});window.getSelection().collapse(line,0);return true;
  }
  const notice=document.getElementById('report-empty');
  notice.addEventListener('mousedown',event=>{if(event.button===0&&caretInDraft())event.preventDefault();});
  if(!notice.hidden)caretInDraft();
})();
