/* Shared console presentation only. R executes in the native host's separate process. */
(function (global) {
  'use strict';
  const VERSION = 1;
  const text = value => typeof value === 'string' ? value : '';
  const safePreview = value => typeof value === 'string' && value.length <= 12 * 1024 * 1024 && /^data:image\/(?:png|jpeg|gif|webp|svg\+xml);base64,[a-z0-9+/=\r\n]+$/i.test(value) ? value : null;
  class ConsoleModel {
    constructor(options = {}) {
      this.textBudget = options.textBudget || 200000;
      this.entryBudget = options.entryBudget || 500;
      this.mediaBudget = options.mediaBudget || 24 * 1024 * 1024;
      this.sessionId = null; this.generation = -1; this.seq = -1;
      this.state = 'starting'; this.prompt = '> '; this.requestId = null; this.requestKind = null;
      this.script = ''; this.scriptSeeded = false; this.mode = 'console'; this.entries = []; this.history = [];
      this.historyIndex = null; this.historyDraft = ''; this.trimmed = false;
      this.capabilities = {}; this.plotKeys = new Set(); this.restarting = false; this.questionSerial = 0;
      this.reportRuns = new Map(); this.omittedReportRuns = new Set(); this.addingReportOutput = false;
    }
    envelope(action, fields = {}) { return {protocolVersion: VERSION, action, sessionId: this.sessionId, generation: Math.max(0, this.generation), ...fields}; }
    // The user's edit of the Script view, an empty one included.
    edit(text) { this.script = text; this.scriptSeeded = true; }
    // The script for the host, or null until the host's copy has arrived or the user has typed: an editor not yet filled
    // must not replace the host's script (reliability audit R1).
    currentScript() { return this.scriptSeeded ? this.script : null; }
    acceptsInput() { return ['ready', 'continuation'].includes(this.state) || this.state === 'input' && !!this.requestId; }
    receive(event) {
      if (!event || event.protocolVersion !== VERSION || typeof event.sessionId !== 'string' || !event.sessionId || !Number.isInteger(event.generation) || !Number.isInteger(event.seq)) return false;
      if (event.type === 'session') {
        if (event.generation < 0 || event.seq < 0 || this.sessionId !== null && event.generation <= this.generation) return false;
        this.sessionId = event.sessionId; this.generation = event.generation; this.seq = event.seq;
        this.state = 'starting'; this.prompt = '> '; this.requestId = null; this.requestKind = null; this.entries = []; this.plotKeys.clear(); this.trimmed = false; this.restarting = false;
        this.historyIndex = null; this.historyDraft = ''; this.questionSerial = 0; this.capabilities = event.capabilities && typeof event.capabilities === 'object' ? {...event.capabilities} : {};
        this.reportRuns.clear();
        // The host is still adding an earlier request: a reloaded or restarted console stays dimmed until it finishes.
        this.addingReportOutput = event.addingOutput === true;
        for (const run of Array.isArray(event.reportRuns) ? event.reportRuns : []) this.rememberReportRun(run);
        this.omittedReportRuns.clear();
        // A replayed clear resets model omissions. The host's omitted-run seed
        // accounts only for trimmed events after the last clear.
        if (Array.isArray(event.events)) for (const item of event.events) this.receive(item);
        for (const id of Array.isArray(event.omittedReportRuns) ? event.omittedReportRuns : []) this.markReportOmitted(id);
        // A host replay already includes console commands in its saved script.
        if (typeof event.script === 'string') { this.script = event.script; this.scriptSeeded = true; }
        // Native recall survives output clearing and bounded transcript replay.
        // Older hosts omit this seed and retain the echo-derived history above.
        if (Array.isArray(event.commandHistory)) {
          this.history = []; this.historyIndex = null; this.historyDraft = '';
          for (const source of event.commandHistory) if (typeof source === 'string' && source.trim()) this.remember(source);
        }
        return true;
      }
      if (this.restarting || event.sessionId !== this.sessionId || event.generation !== this.generation || event.seq <= this.seq) return false;
      if (event.type === 'inputRequested' && (typeof event.requestId !== 'string' || !event.requestId)) return false;
      if (event.type === 'state' && !['starting', 'ready', 'busy', 'continuation', 'input', 'stopped', 'interrupting'].includes(event.state)) return false;
      if (!['state', 'inputRequested', 'commandAccepted', 'commandFinished', 'output', 'inputEcho', 'plot', 'notice', 'exited', 'started', 'capabilities', 'clearOutput'].includes(event.type)) return false;
      this.seq = event.seq;
      if (event.reportRun) this.rememberReportRun(event.reportRun);
      switch (event.type) {
        case 'state':
          this.state = event.state;
          if (typeof event.prompt === 'string') this.prompt = event.prompt;
          if (event.state !== 'input' && !(event.state === 'continuation' && this.requestKind === 'continuation')) { this.requestId = null; this.requestKind = null; }
          break;
        case 'inputRequested': {
          this.requestKind = event.kind === 'continuation' ? 'continuation' : 'input';
          this.state = this.requestKind === 'continuation' ? 'continuation' : 'input'; this.requestId = event.requestId; this.prompt = text(event.prompt);
          // A question is output, not R source. Keep it immediately, including
          // when Stop or an error arrives before the learner sends an answer.
          if (this.requestKind === 'input' && !this.entries.some(entry => entry.kind === 'question' && entry.requestId === event.requestId)) {
            this.entries.push({kind: 'question', text: this.prompt, requestId: event.requestId,
              commandId: event.commandId || null, number: ++this.questionSerial, answered: false});
            this.trim();
          }
          break;
        }
        case 'commandAccepted': this.state = 'busy'; this.requestId = null; this.requestKind = null; break;
        case 'commandFinished': this.requestId = null; this.requestKind = null; break; // Ready is authoritative only after R has unwound.
        case 'started': break;
        case 'capabilities': if (event.capabilities && typeof event.capabilities === 'object') this.capabilities = {...event.capabilities}; break;
        case 'inputEcho': {
          const source = text(event.text), origin = text(event.origin) || 'console';
          const prompt = typeof event.prompt === 'string' ? event.prompt : '> ';
          const question = origin === 'input' ? [...this.entries].reverse().find(entry => entry.kind === 'question'
            && !entry.answered && (event.requestId ? entry.requestId === event.requestId : entry.text === prompt)) : null;
          if (question) question.answered = true;
          // Native replies may repeat the question in their prompt field. Its
          // retained question entry already owns that text; show the answer once.
          this.entries.push({kind: 'input', text: source, prompt: question ? '' : prompt, origin,
            commandId: event.commandId || question?.commandId || null, ...(question ? {requestId: question.requestId} : {})});
          // Recall submitted Script/Continue in R batches too, without
          // duplicating their existing source in the editable Script.
          if (['console', 'script', 'continueInR'].includes(origin) && source.trim()) this.remember(source);
          if (origin === 'console' && source.trim()) {
            this.script += (this.script && !this.script.endsWith('\n') ? '\n' : '') + source + (source.endsWith('\n') ? '' : '\n');
          }
          this.trim(); break;
        }
        case 'output': {
          const commandId = text(event.commandId) || undefined;
          if (event.outputOmitted === true) this.markOmitted(commandId);
          const value = text(event.text); if (!value) break;
          const stream = event.stream === 'stderr' ? 'stderr' : 'stdout', previous = this.entries[this.entries.length - 1];
          if (previous?.kind === 'output' && previous.stream === stream && previous.commandId === commandId) previous.text += value;
          else this.entries.push({kind: 'output', stream, text: value, ...(commandId ? {commandId} : {})});
          this.trim(); break;
        }
        case 'notice': this.notice(text(event.text), text(event.filePath), text(event.label)); break;
        case 'plot': {
          const id = text(event.plotId || event.id), revision = event.revision === undefined ? 1 : event.revision;
          if (!id || !Number.isInteger(revision) || revision < 0) break;
          const key = this.sessionId + ':' + id + ':' + revision;
          if (this.plotKeys.has(key)) break;
          this.plotKeys.add(key);
          const commandId = text(event.commandId) || undefined;
          const preview = safePreview(event.preview);
          if (!preview) this.markReportOmitted(commandId);
          this.entries.push({kind: 'plot', plotId: id, revision, mime: text(event.mime), preview, label: text(event.label) || 'R plot', pages: event.pages || null, ...(commandId ? {commandId} : {})});
          this.trim(); break;
        }
        case 'clearOutput': this.clearOutput(event.commandId); break;
        case 'exited': this.state = 'stopped'; this.requestId = null; this.requestKind = null; this.notice(text(event.message) || 'R session ended. Restart R to continue.'); break;
      }
      return true;
    }
    notice(value, filePath, label) { if (value) this.entries.push({kind: 'notice', text: value, ...(filePath ? {filePath, label} : {})}); this.trim(); }
    trim() {
      let chars = this.entries.reduce((n, e) => n + (e.text?.length || 0), 0);
      let media = this.entries.reduce((n, e) => n + (e.preview?.length || 0), 0);
      while (this.entries.length > 1 && (this.entries.length > this.entryBudget || chars > this.textBudget || media > this.mediaBudget)) {
        const index = this.entries.findIndex(entry => !(entry.kind === 'question' && entry.requestId === this.requestId));
        if (index < 0) break;
        const candidate = this.entries[index];
        const newest = index === this.entries.length - 1;
        const remaining = Math.max(0, this.textBudget - (chars - (candidate.text?.length || 0)));
        // Cut only the overflow from the oldest output that still fits in part.
        // The newest entry may also share the budget with a pinned question.
        const keepOutputTail = candidate.kind === 'output' && remaining > 0 && media <= this.mediaBudget;
        if (this.entries.length <= this.entryBudget && (keepOutputTail || newest)) {
          if (candidate.text?.length > remaining) chars -= this.trimText(candidate, remaining);
          if (newest && media > this.mediaBudget && candidate.preview) { media -= candidate.preview.length; candidate.preview = null; this.markOmitted(candidate.commandId); }
          if (chars <= this.textBudget && media <= this.mediaBudget && (newest || candidate.text)) break;
        }
        const [entry] = this.entries.splice(index, 1); chars -= entry.text?.length || 0; media -= entry.preview?.length || 0;
        this.markOmitted(entry.kind === 'output' || entry.kind === 'plot' ? entry.commandId : undefined);
      }
      const first = this.entries[0];
      if (first?.text?.length > this.textBudget && !(first.kind === 'question' && first.requestId === this.requestId)) this.trimText(first, this.textBudget);
      // Large plot previews can be reopened from their original native assets.
      if (first?.preview?.length > this.mediaBudget) { first.preview = null; this.markOmitted(first.commandId); }
    }
    rememberReportRun(run) {
      if (typeof run?.commandId !== 'string' || !run.commandId || !Number.isSafeInteger(run.number) || run.number < 1) return;
      this.reportRuns.set(run.commandId, run);
      if (this.reportRuns.size > 500) {
        const oldest = [...this.reportRuns.values()].reduce((a, b) => a.number < b.number ? a : b);
        this.reportRuns.delete(oldest.commandId);
      }
    }
    markReportOmitted(commandId) {
      if (typeof commandId === 'string' && commandId) {
        this.omittedReportRuns.add(commandId);
        if (this.omittedReportRuns.size > 500) this.omittedReportRuns.delete(this.omittedReportRuns.values().next().value);
      }
    }
    markOmitted(commandId) { this.trimmed = true; this.markReportOmitted(commandId); }
    clearOutput(commandId) {
      this.entries = []; this.plotKeys.clear(); this.trimmed = false; this.omittedReportRuns.clear();
      this.markReportOmitted(commandId);
    }
    reportable(entry) {
      return entry.kind === 'output' && !!entry.text.trim() || entry.kind === 'plot' && !!entry.preview;
    }
    reportChoices() {
      const ids = new Set(this.entries.filter(entry => this.reportable(entry)).map(entry => entry.commandId));
      return [...ids].map(id => this.reportRuns.get(id)).filter(Boolean).sort((a, b) => b.number - a.number);
    }
    reportOutput(commandId) {
      const entries = !this.reportRuns.has(commandId) ? [] : this.entries
        .filter(entry => entry.commandId === commandId && (entry.kind === 'output' || entry.kind === 'plot' && !!entry.preview))
        .map(({kind, text, plotId, revision, preview}) => kind === 'output' ? {kind: 'text', text} : {kind, plotId, revision, preview});
      return {entries, omitted: this.omittedReportRuns.has(commandId)};
    }
    trimText(entry, remaining) {
      let start = entry.text.length - remaining;
      // Do not retain the second half of a UTF-16 surrogate pair by itself.
      const first = entry.text.charCodeAt(start), preceding = entry.text.charCodeAt(start - 1);
      if (first >= 0xdc00 && first <= 0xdfff && preceding >= 0xd800 && preceding <= 0xdbff) start++;
      entry.text = entry.text.slice(start);
      this.markOmitted(entry.kind === 'output' ? entry.commandId : undefined);
      return start;
    }
    remember(source) {
      if (this.history[this.history.length - 1] !== source) this.history.push(source);
      let size = this.history.reduce((n, value) => n + value.length, 0);
      while (this.history.length > 1 && (this.history.length > 100 || size > 500000)) size -= this.history.shift().length;
      this.historyIndex = null; this.historyDraft = '';
    }
    navigateHistory(direction, draft) {
      if (!this.history.length || this.state === 'input') return null;
      if (this.historyIndex === null) { this.historyIndex = this.history.length; this.historyDraft = draft; }
      this.historyIndex = Math.max(0, Math.min(this.history.length, this.historyIndex + direction));
      return this.historyIndex === this.history.length ? this.historyDraft : this.history[this.historyIndex];
    }
    submission(source, origin = 'console') {
      if (!this.sessionId || this.restarting || !this.acceptsInput()) return null;
      if (origin !== 'console' && this.state !== 'ready') return null;
      if (this.requestId) {
        if (origin !== 'console') return null;
        const reply = this.envelope('inputReply', {requestId: this.requestId, text: source});
        this.requestId = null; this.requestKind = null; this.state = 'submitting'; return reply;
      }
      if (!source.trim() && this.state !== 'continuation') return null;
      this.state = 'submitting'; return this.envelope('submit', {source, origin});
    }
    interrupt() {
      if (!this.sessionId || !['busy', 'input', 'continuation', 'submitting'].includes(this.state)) return null;
      this.requestId = null; this.requestKind = null; this.state = 'interrupting'; return this.envelope('interrupt');
    }
    restart() {
      if (!this.sessionId || this.restarting) return null;
      this.requestId = null; this.requestKind = null; this.state = 'restarting'; this.restarting = true; return this.envelope('restart');
    }
    // One request at a time: the host says when it has finished, so a second click is never silently lost.
    reportAdd(commandId) {
      if (!this.sessionId || this.addingReportOutput || !this.capabilities.addOutputToReport || !['ready', 'stopped'].includes(this.state)
        || !this.reportChoices().some(run => run.commandId === commandId)) return null;
      this.addingReportOutput = true; return this.envelope('addOutputToReport', {commandId});
    }
    reportAddFinished() { this.addingReportOutput = false; }
    plotAction(action, entry) {
      if (!this.sessionId || !['openPlot', 'copyPlot'].includes(action) || !this.entries.includes(entry) || entry.kind !== 'plot') return null;
      return this.envelope(action, {plotId: entry.plotId, revision: entry.revision});
    }
    snapshot() {
      return {protocolVersion: VERSION, sessionId: this.sessionId, generation: this.generation, seq: this.seq, state: this.state, prompt: this.prompt, requestId: this.requestId, requestKind: this.requestKind, mode: this.mode, script: this.script,
        outputText: this.entries.map(e => e.kind === 'plot' ? '[' + e.label + ']' : e.kind === 'input' ? e.prompt + e.text : e.text || '').join('\n'),
        transcript: this.entries.map(({preview, ...entry}) => ({...entry, hasPreview: !!preview})), history: this.history.slice(), trimmed: this.trimmed};
    }
  }
  if (typeof module !== 'undefined' && module.exports) module.exports = {ConsoleModel, safePreview};
  if (!global.document) return;

  const doc = global.document, model = new ConsoleModel();
  const byId = id => doc.getElementById(id), input = byId('console-input'), script = byId('script-source'), transcript = byId('transcript');
  let scheduled = false, renderingScript = false, focusAfterRender = false, transcriptDirty = true, opened = false;
  const transcriptPointers = new Set();
  const chartRows = new WeakMap();
  let followEnd = true, lastTranscriptTop = 0, transcriptVersion = 0, followScheduled = false, followVersion = 0;
  function selectingTranscript() {
    const range = global.getSelection();
    return !!range?.rangeCount && !range.isCollapsed && transcript.contains(range.anchorNode);
  }
  function trackTranscriptScroll() {
    if (!transcript.clientHeight) return;
    const top = transcript.scrollTop;
    if (top < lastTranscriptTop || selectingTranscript() || transcriptPointers.size) followEnd = false;
    else if (top > lastTranscriptTop && transcript.scrollHeight - top - transcript.clientHeight < 45) followEnd = true;
    lastTranscriptTop = top;
  }
  function resetTranscriptFollow() {
    if (selectingTranscript()) global.getSelection().removeAllRanges();
    followEnd = true; lastTranscriptTop = transcript.scrollTop;
  }
  function followTranscriptEnd(version = transcriptVersion) {
    if (version !== transcriptVersion || !followEnd) return;
    followVersion = version;
    if (followScheduled) return;
    followScheduled = true;
    global.requestAnimationFrame(() => {
      followScheduled = false;
      if (followVersion !== transcriptVersion || !followEnd || !transcript.clientHeight || selectingTranscript() || transcriptPointers.size) return;
      // A user's scroll can precede its scroll event. Image growth alone must
      // not turn off following just because the new bottom is farther away.
      if (transcript.scrollTop < lastTranscriptTop) { trackTranscriptScroll(); return; }
      transcript.scrollTop = transcript.scrollHeight;
      lastTranscriptTop = transcript.scrollTop;
    });
  }
  function post(message) {
    const handler = global.webkit?.messageHandlers?.statsDirectRConsole;
    if (handler) { handler.postMessage(message); return true; }
    if (global.chrome?.webview?.postMessage) { global.chrome.webview.postMessage({channel: 'statsdirect-r-console', ...message}); return true; }
    return false;
  }
  function send(action, fields) { return post(model.envelope(action, fields)); }
  function showBridgeFailure(previousState) {
    model.state = previousState; model.notice('Open this console inside StatsDirect to run R.'); transcriptDirty = true; render();
  }
  function schedule() { if (!scheduled) { scheduled = true; global.requestAnimationFrame(() => {scheduled = false; render();}); } }
  function element(tag, className, value) { const node = doc.createElement(tag); if (className) node.className = className; if (value !== undefined) node.textContent = value; return node; }
  function updateTranscript(rows) {
    const retained = new Set(rows.filter(row => row.parentNode === transcript));
    if (!retained.size) { transcript.replaceChildren(...rows); return; }

    // Retained charts stay connected and in their original relative order.
    // Replacing or moving them would discard focus on their action buttons.
    for (const row of [...transcript.children]) if (!retained.has(row)) row.remove();
    const pending = doc.createDocumentFragment();
    for (const row of rows) {
      if (retained.has(row)) transcript.insertBefore(pending, row);
      else pending.append(row);
    }
    transcript.append(pending);
  }
  function render() {
    trackTranscriptScroll();
    const selecting = selectingTranscript();
    // Keep copied text selected and keep a pressed plot button alive until its click.
    // Control, focus and selection changes alone must not replace transcript nodes.
    if (transcriptDirty && !selecting && !transcriptPointers.size) {
      transcriptVersion++;
      const rows = [];
      const canOpenChart = Boolean(model.capabilities.openPlot), canCopyChart = Boolean(model.capabilities.copyPlot);
      if (model.trimmed) rows.push(element('p', 'notice', 'Earlier output is omitted from this view. Your R script is retained.'));
      if (!model.entries.length) rows.push(element('p', 'notice', model.sessionId ? 'Enter R commands below, or switch to Script.' : 'An interactive R session will start here.'));
      for (const entry of model.entries) {
        if (entry.kind === 'input') {
          const row = element('div', 'input-entry' + (entry.origin === 'input' ? ' reply' : ''));
          row.append(element('pre', 'echo-prompt', entry.prompt), element('pre', '', entry.text)); rows.push(row);
        } else if (entry.kind === 'question') {
          const row = element('pre', 'question-entry', entry.text);
          row.dataset.requestId = entry.requestId; if (entry.commandId) row.dataset.commandId = entry.commandId;
          rows.push(row);
        } else if (entry.kind === 'output') rows.push(element('pre', 'output-entry ' + entry.stream, entry.text));
        else if (entry.kind === 'notice') {
          const row = element('p', 'notice', entry.text);
          if (entry.filePath) {
            row.append(doc.createTextNode(' '));
            const link = element('a', '', entry.label || 'Open file');
            link.href = 'file:///' + encodeURI(entry.filePath.replace(/\\/g, '/')).replace(/#/g, '%23').replace(/\?/g, '%3F');
            link.onclick = event => {event.preventDefault(); send('openFile', {path: entry.filePath});}; row.append(link);
          }
          rows.push(row);
        }
        else if (entry.kind === 'plot') {
          const cached = chartRows.get(entry);
          if (cached && cached.preview === entry.preview && cached.canOpenChart === canOpenChart && cached.canCopyChart === canCopyChart) {
            rows.push(cached.figure); continue;
          }
          const figure = element('figure', 'plot');
          figure.dataset.plotId = entry.plotId; figure.dataset.revision = entry.revision;
          if (entry.preview) {
            const image = element('img');
            image.addEventListener('load', () => {if (image.isConnected) followTranscriptEnd();}, {once: true});
            image.src = entry.preview; image.alt = entry.label; figure.append(image);
          }
          figure.append(element('figcaption', '', entry.label));
          const actions = element('div', 'plot-actions');
          if (canOpenChart) { const open = element('button', '', entry.mime === 'application/pdf' ? 'Open vector PDF' : 'Open chart'); open.type = 'button'; open.onclick = () => {const request = model.plotAction('openPlot', entry); if (request) post(request);}; actions.append(open); }
          if (canCopyChart) { const copy = element('button', '', 'Copy chart'); copy.type = 'button'; copy.onclick = () => {const request = model.plotAction('copyPlot', entry); if (request) post(request);}; actions.append(copy); }
          if (actions.childNodes.length) figure.append(actions);
          chartRows.set(entry, {figure, preview: entry.preview, canOpenChart, canCopyChart});
          rows.push(figure);
        }
      }
      updateTranscript(rows);
      transcriptDirty = false;
      lastTranscriptTop = transcript.scrollTop;
    }
    if (script.value !== model.script && doc.activeElement !== script) {
      renderingScript = true; script.value = model.script; renderingScript = false;
      // A script that is opened is shown from its first line. Setting the text leaves the cursor at its end, and the view follows the focus there.
      if (opened) { script.setSelectionRange(0, 0); script.scrollTop = 0; }
    }
    opened = false;
    input.disabled = !model.acceptsInput();
    const question = model.state === 'input' ? model.entries.find(entry => entry.kind === 'question' && entry.requestId === model.requestId) : null;
    // The current prompt remains visible beside the answer even while the
    // learner is reading older transcript output. It is also the field's label.
    if (byId('prompt').textContent !== model.prompt) byId('prompt').textContent = model.prompt;
    const announcement = question ? 'R question ' + question.number + ': ' + question.text : '';
    const announcer = byId('question-announcement');
    if (announcer.textContent !== announcement) announcer.textContent = announcement;
    input.placeholder = model.state === 'input' ? 'Type your answer · Enter to send' : 'Enter R code · Enter to run · Shift+Enter for a new line';
    const fresh = model.capabilities.persistentWorkspace === false;   // each command in a fresh R, through Rscript: nothing is retained or cleared
    const status = {starting: 'Starting R…', ready: fresh ? 'Ready · each command runs in a fresh R' : 'Ready · R workspace retained', continuation: 'Continue the R expression', input: 'R is waiting for your answer', busy: 'R is running…', submitting: 'Sending to R…', interrupting: 'Interrupting R…', restarting: fresh ? 'Restarting R' : 'Restarting R · workspace will be cleared', stopped: 'R session ended'};
    // The dedicated question region announces each new request once. Keep
    // ordinary output from rewriting either live region or the field's label.
    const stateText = status[model.state] || 'R console';
    if (byId('state').textContent !== stateText) byId('state').textContent = stateText;
    byId('run').disabled = model.mode === 'script' ? model.state !== 'ready' || !model.script.trim() : !model.acceptsInput();
    byId('run').querySelector('span').textContent = model.mode === 'script' ? script.selectionStart !== script.selectionEnd ? 'Run selection' : 'Run script' : model.state === 'input' ? 'Reply' : 'Run';
    byId('stop').disabled = !['busy', 'input', 'continuation', 'submitting'].includes(model.state);
    byId('restart').disabled = !model.sessionId || model.restarting;
    byId('save').disabled = !model.script;
    byId('ai').disabled = !model.capabilities.ai; byId('help').disabled = !model.capabilities.help;
    byId('open-in-r').hidden = !model.capabilities.openInR;
    byId('open-in-r').disabled = !model.script.trim();
    renderReportControls();
    sizeInput();
    if (focusAfterRender) {
      focusAfterRender = false;
      const focused = doc.activeElement;
      if (model.mode === 'console' && !input.disabled && !selecting && doc.hasFocus() && [doc.body, input, byId('run'), byId('stop'), byId('restart')].includes(focused)) input.focus({preventScroll: true});
    }
  }
  function sizeInput() {
    trackTranscriptScroll();
    input.style.height = 'auto'; input.style.height = Math.min(150, Math.max(26, input.scrollHeight)) + 'px';
    lastTranscriptTop = transcript.scrollTop;
    followTranscriptEnd();
  }
  transcript.addEventListener('scroll', trackTranscriptScroll, {passive: true});
  global.addEventListener('resize', () => {lastTranscriptTop = transcript.scrollTop; followTranscriptEnd();});
  input.parentElement.addEventListener('wheel', event => {
    if (model.mode !== 'console' || event.defaultPrevented || event.ctrlKey || event.metaKey || event.shiftKey || !Number.isFinite(event.deltaY) || !event.deltaY || Math.abs(event.deltaX) > Math.abs(event.deltaY)) return;
    // A long draft scrolls normally inside the textarea until its directional
    // boundary; the fixed prompt row then scrolls the earlier console results.
    if (event.target === input) {
      const limit = Math.max(0, input.scrollHeight - input.clientHeight);
      const top = Math.max(0, Math.min(limit, input.scrollTop));
      if (event.deltaY < 0 ? top > 0 : top < limit) return;
    }
    const style = global.getComputedStyle(input);
    const lineHeight = Number.parseFloat(style.lineHeight) || Number.parseFloat(style.fontSize) * 1.45;
    const scale = event.deltaMode === 1 ? lineHeight : event.deltaMode === 2 ? transcript.clientHeight : 1;
    const delta = event.deltaY * scale, previous = transcript.scrollTop;
    if (!Number.isFinite(delta) || !delta) return;
    transcript.scrollTop += delta;
    trackTranscriptScroll();
    if (transcript.scrollTop !== previous) event.preventDefault();
  }, {passive: false});
  function mode(value, takeFocus = true) {
    trackTranscriptScroll();
    model.mode = value;
    byId('console-panel').hidden = value !== 'console'; byId('script-panel').hidden = value !== 'script';
    lastTranscriptTop = transcript.scrollTop;
    for (const name of ['console', 'script']) { const tab = byId(name + '-tab'); tab.setAttribute('aria-selected', String(name === value)); tab.tabIndex = name === value ? 0 : -1; }
    send('modeChanged', {mode: value}); render(); if (takeFocus) (value === 'script' ? script : input).focus();
  }
  function run() {
    const previous = model.state, origin = model.mode === 'script' ? 'script' : 'console';
    const code = origin === 'script' ? script.selectionStart !== script.selectionEnd ? script.value.slice(script.selectionStart, script.selectionEnd) : script.value : input.value, request = model.submission(code, origin);
    if (!request) return;
    if (!post(request)) { showBridgeFailure(previous); return; }
    // Explicit console commands/replies resume following their new results;
    // background output and Script runs retain the reader's scroll position.
    if (origin === 'console') { resetTranscriptFollow(); input.value = ''; }
    else mode('console');
    render();
  }
  input.addEventListener('input', () => {model.historyIndex = null; sizeInput();});
  input.addEventListener('keydown', event => {
    if (event.isComposing) return;
    if (event.key === 'Enter' && !event.shiftKey) { event.preventDefault(); run(); return; }
    const lineHeight = Number.parseFloat(global.getComputedStyle(input).lineHeight);
    const singleLine = !input.value.includes('\n') && input.scrollHeight <= lineHeight * 1.8 + 6;
    if ((singleLine || model.historyIndex !== null) && input.selectionStart === input.selectionEnd && !event.metaKey && !event.ctrlKey && !event.altKey && ['ArrowUp', 'ArrowDown'].includes(event.key)) {
      const value = model.navigateHistory(event.key === 'ArrowUp' ? -1 : 1, input.value);
      if (value !== null) { event.preventDefault(); input.value = value; input.setSelectionRange(value.length, value.length); sizeInput(); }
    }
  });
  script.addEventListener('input', () => {if (renderingScript) return; model.edit(script.value); send('scriptChanged', {source: model.script}); render();});
  script.addEventListener('keydown', event => {if (event.key === 'Enter' && (event.metaKey || event.ctrlKey) && !event.isComposing) {event.preventDefault(); run();}});
  byId('run').onclick = run;
  byId('stop').onclick = () => {const previous = model.state, request = model.interrupt(); if (request && !post(request)) showBridgeFailure(previous); render();};
  byId('restart').onclick = () => {const previous = model.state, request = model.restart(); if (request && !post(request)) {model.restarting = false; showBridgeFailure(previous);} render();};
  byId('save').onclick = () => send('saveScript', model.scriptSeeded ? {source: model.script} : {});
  byId('open-in-r').onclick = () => send('openInR', model.scriptSeeded ? {source: model.script} : {});
  const reportOutput = byId('add-output-to-report'), reportRun = byId('report-run');
  let offeredRuns = '', newestRun = '';
  function renderReportControls() {
    reportOutput.hidden = !model.capabilities.addOutputToReport || model.mode !== 'console';
    const runs = reportOutput.hidden ? [] : model.reportChoices();
    const key = runs.map(run => run.commandId).join(',');
    if (key !== offeredRuns) {
      const selected = reportRun.value, latest = runs[0]?.commandId ?? '';
      reportRun.replaceChildren(...runs.map(run => {
        const option = element('option', '', 'Run ' + run.number + ' · ' + (run.preview ||
          ({script: 'R script', continueInR: 'Continue in R'}[run.origin] || 'R command')));
        option.value = run.commandId;
        return option;
      }));
      reportRun.value = latest === newestRun && runs.some(run => run.commandId === selected) ? selected : latest;
      offeredRuns = key; newestRun = latest;
    }
    reportRun.hidden = reportOutput.hidden || runs.length < 2;
    reportOutput.setAttribute('aria-busy', String(model.addingReportOutput));
    reportRun.disabled = reportOutput.disabled = model.addingReportOutput || !runs.length || !['ready', 'stopped'].includes(model.state);
  }
  reportOutput.onclick = () => {
    if (reportOutput.hidden || reportOutput.disabled || !reportRun.value) return;
    const request = model.reportAdd(reportRun.value);
    if (request && !post(request)) model.reportAddFinished();
    renderReportControls();
  };
  byId('ai').onclick = () => send('ai'); byId('help').onclick = () => send('help');
  for (const name of ['console', 'script']) {
    const tab = byId(name + '-tab'); tab.onclick = () => mode(name);
    tab.onkeydown = event => {if (['ArrowLeft', 'ArrowRight'].includes(event.key)) {event.preventDefault(); mode(name === 'console' ? 'script' : 'console');}};
  }
  doc.addEventListener('keydown', event => {
    const field = doc.activeElement, fieldSelection = field?.tagName === 'TEXTAREA' && field.selectionStart !== field.selectionEnd;
    const pageSelection = global.getSelection() && !global.getSelection().isCollapsed;
    const cancel = event.key === 'Escape' || event.key.toLowerCase() === 'c' && event.ctrlKey && !event.metaKey && model.mode === 'console' && !fieldSelection && !pageSelection;
    if (cancel && !event.isComposing && ['busy', 'input', 'continuation', 'submitting'].includes(model.state)) {
      event.preventDefault(); byId('stop').click();
    }
  });
  transcript.addEventListener('pointerdown', event => {transcriptPointers.add(event.pointerId); followEnd = false;});
  function releaseTranscriptPointer(event) {
    if (!transcriptPointers.delete(event.pointerId) || transcriptPointers.size) return;
    if (!selectingTranscript() && transcript.scrollHeight - transcript.scrollTop - transcript.clientHeight < 45) followEnd = true;
    if (transcriptDirty) schedule();
  }
  // The RAF runs after pointerup's click, so output arriving during a press cannot
  // detach the clicked button between its physical pointerdown and click events.
  doc.addEventListener('pointerup', releaseTranscriptPointer);
  doc.addEventListener('pointercancel', releaseTranscriptPointer);
  doc.addEventListener('selectionchange', () => {
    if (selectingTranscript()) followEnd = false;
    if (transcriptDirty && global.getSelection()?.isCollapsed) schedule();
  });
  global.StatsDirectRConsole = {
    receive(event) {
      const previousSource = model.script;
      if (!model.receive(event)) return false;
      if (event.type === 'session' || event.type === 'clearOutput') resetTranscriptFollow();
      if (event.type === 'session') opened = !script.value;
      if (['session', 'inputRequested', 'inputEcho', 'output', 'plot', 'notice', 'exited', 'capabilities', 'clearOutput'].includes(event.type)) transcriptDirty = true;
      if (previousSource !== model.script && event.type === 'inputEcho') send('scriptChanged', {source: model.script});
      if (event.type === 'inputRequested' || event.type === 'state' && ['ready', 'continuation', 'input'].includes(event.state)) focusAfterRender = true;
      schedule(); return true;
    },
    clearOutput() {
      if (model.sessionId && model.capabilities.addOutputToReport && send('clearOutput')) return;
      model.clearOutput(); transcriptDirty = true; resetTranscriptFollow(); render();
    },
    snapshot: () => model.snapshot(),
    script: () => model.currentScript(),
    reportOutput: commandId => model.reportOutput(commandId),
    reportAddFinished() { model.reportAddFinished(); renderReportControls(); },
    focusInput() { if (model.mode !== 'console') mode('console'); if (!input.disabled) input.focus(); },
    setMode: mode,
    paste(value) {
      const target = doc.activeElement === script ? script : input;
      if (target.disabled || typeof value !== 'string') return false;
      target.setRangeText(value, target.selectionStart, target.selectionEnd, 'end'); target.dispatchEvent(new Event('input', {bubbles: true})); return true;
    },
  };
  function maintainToolbarHeight(toolbar) {
    const document = toolbar?.ownerDocument, view = document?.defaultView;
    if (!toolbar || !view || typeof view.ResizeObserver !== 'function') return () => {};
    let pending = 0, stopped = false;
    const fit = () => {
      pending = 0;
      if (stopped) return;
      const style = view.getComputedStyle(toolbar);
      const number = value => Number.parseFloat(value) || 0;
      const border = number(style.borderTopWidth) + number(style.borderBottomWidth);
      const padding = number(style.paddingTop) + number(style.paddingBottom);
      const gutter = Math.max(0, toolbar.offsetHeight - toolbar.clientHeight - border);
      const controls = Array.from(toolbar.children).filter(child => child.getClientRects().length);
      const controlHeight = Math.max(0, ...controls.map(child => child.getBoundingClientRect().height));
      if (!controlHeight) return;
      // WebKit can omit a classic scrollbar from this flex item's automatic height.
      // A definite height also clears stale parent flex sizing, even when the row already looks correct.
      const required = Math.max(number(style.minHeight), Math.ceil(controlHeight + padding + border + gutter));
      if (toolbar.style.height !== required + 'px') toolbar.style.height = required + 'px';
    };
    const schedule = () => {
      if (!stopped && !pending) pending = view.requestAnimationFrame(fit);
    };
    const observer = new view.ResizeObserver(schedule);
    observer.observe(toolbar);
    for (const child of toolbar.children) observer.observe(child);
    view.addEventListener('resize', schedule);
    document.fonts?.ready?.then(schedule);
    document.fonts?.addEventListener?.('loadingdone', schedule);
    schedule();
    return () => {
      stopped = true;
      if (pending) view.cancelAnimationFrame(pending);
      observer.disconnect();
      view.removeEventListener('resize', schedule);
      document.fonts?.removeEventListener?.('loadingdone', schedule);
    };
  }
  maintainToolbarHeight(typeof doc.querySelector === 'function' ? doc.querySelector('.toolbar') : null);
  render(); post(model.envelope('ready'));
})(typeof window !== 'undefined' ? window : globalThis);
