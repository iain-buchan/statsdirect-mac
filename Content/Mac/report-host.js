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
  // The click that ends a drag of a chart's marker is the marker's, wherever the pointer is by then. On macOS 15 WebKit sends it to the chart's frame when
  // the pointer has left the marker, and to the shared editor that is a click beside the chart, which lets go of it. Newer versions send it to the marker.
  let marker=false;
  window.addEventListener('pointerdown',event=>{marker=!!event.target.closest?.('.report-chart-resize');},true);
  window.addEventListener('click',event=>{if(marker&&event.detail&&!event.target.closest?.('.report-chart-resize'))event.stopImmediatePropagation();},true);
  const addRange=Selection.prototype.addRange;
  Selection.prototype.addRange=function(range) {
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
  let kept=null,dropped=false,edge=false;
  window.addEventListener('pointerdown',event=>{
    const selection=window.getSelection(),page=document.documentElement;dropped=false;
    edge=page.scrollHeight>page.clientHeight&&event.clientX>=page.clientWidth-20||page.scrollWidth>page.clientWidth&&event.clientY>=page.clientHeight-20;
    kept=(event.ctrlKey||edge)&&root.isContentEditable&&selection.rangeCount&&!selection.isCollapsed?selection.getRangeAt(0).cloneRange():null;
  },true);
  window.addEventListener('pointerdown',()=>{
    const selection=window.getSelection(),range=kept;kept=null;
    if(range&&!selection.rangeCount){selection.addRange(range);dropped=true;setTimeout(()=>{dropped=false;});}
  });
  document.addEventListener('selectstart',()=>{if(dropped){dropped=false;window.getSelection().removeAllRanges();}});
  // At a press on the page around the report the editor puts the caret at the nearest text, to select from there, and nothing tells any more whether
  // the press was one on such a bar. Near those edges the press is left to WebKit, which selects from there by itself.
  window.addEventListener('mousedown',event=>{
    if(edge&&event.detail<2&&event.target!==root&&event.target.contains(root))event.stopImmediatePropagation();
  },true);
  // A drag from the start of a line up to the chart above it selects nothing and shows a caret there, but WebKit has the selection begin in the frame
  // of the chart, and Backspace took every chart back to the nearest text. It is made the caret that it looks like.
  root.addEventListener('keydown',event=>{
    const selection=window.getSelection();
    if(!['Backspace','Delete'].includes(event.key)||!root.isContentEditable||selection.isCollapsed)return;
    const range=selection.getRangeAt(0),inside=range.cloneContents(),framed=node=>!!(node.nodeType===Node.ELEMENT_NODE?node:node.parentElement).closest('.report-controls');
    const begins=framed(range.startContainer);if(begins===framed(range.endContainer))return;
    for(const part of inside.querySelectorAll('.report-controls'))part.remove();
    if(inside.textContent||inside.querySelector('svg,img,br,table,hr'))return;
    if(begins)selection.collapse(range.endContainer,range.endOffset);else selection.collapse(range.startContainer,range.startOffset);
  },true);
  // As Backspace alone does it: the shared editor hears the key, and what it leaves alone WebKit deletes.
  function backspace(event) {
    event.preventDefault();
    if(root.dispatchEvent(new KeyboardEvent('keydown',{key:'Backspace',bubbles:true,cancelable:true})))document.execCommand('delete');
  }
  // In a report of charts alone, WebKit empties the whole report at Backspace with Option or Command, and sends no beforeinput for it. The key takes one
  // thing there, as Backspace does.
  root.addEventListener('keydown',event=>{
    if(event.key!=='Backspace'||!event.altKey&&!event.metaKey||event.defaultPrevented||!root.isContentEditable||!window.getSelection().isCollapsed)return;
    const words=document.createTreeWalker(root,NodeFilter.SHOW_TEXT,node=>/[^ \t\r\n\f]/.test(node.data)&&node.parentElement.isContentEditable&&!node.parentElement.closest('.report-media,.report-controls')?
      NodeFilter.FILTER_ACCEPT:NodeFilter.FILTER_SKIP);
    if(!words.nextNode())backspace(event);
  });
  // Command with Backspace deletes to the start of the line. At the start itself WebKit goes back to the nearest text and takes every chart in between,
  // and with a table all that is above it as well. There the key takes one thing, as Backspace does.
  root.addEventListener('beforeinput',event=>{
    const selection=window.getSelection();
    if(!/^delete(Hard|Soft)LineBackward$/.test(event.inputType)||event.defaultPrevented||!selection.isCollapsed)return;
    const caret=selection.getRangeAt(0),node=caret.startContainer,before=document.createRange();
    before.selectNodeContents((node.nodeType===Node.ELEMENT_NODE?node:node.parentElement).closest('p,h1,h2,h3,h4,h5,h6,pre,blockquote,div,li,td,th,.report-entry')??root);
    before.setEnd(node,caret.startOffset);
    const line=before.cloneContents(),last=[...line.querySelectorAll('br,hr,table,ul,ol,p,h1,h2,h3,h4,h5,h6,pre,blockquote,div,.report-media')].at(-1);
    if(last){before.setStartAfter(last);before.setEnd(line,line.childNodes.length);}
    if(!/[^ \t\r\n\f]/.test(last?before.toString():line.textContent))backspace(event); // Spaces that were typed are text (U+00A0).
  });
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
