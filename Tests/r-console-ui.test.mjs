import test from 'node:test';
import assert from 'node:assert/strict';
import {createRequire} from 'node:module';
const require = createRequire(import.meta.url);
const {ConsoleModel, safePreview} = require('../Content/RConsole/console.js');

function session(model, generation = 0, sessionId = 'session-a', script = '') {
  assert.equal(model.receive({type: 'session', protocolVersion: 1, sessionId, generation, seq: 0, script, capabilities: {plotMimes: ['application/pdf']}}), true);
  let seq = 0;
  return (type, values = {}) => model.receive({type, protocolVersion: 1, sessionId, generation, seq: ++seq, ...values});
}

test('reliability audit R1: the script is offered to the host only once it holds the host copy or an edit', () => {
  const model = new ConsoleModel();
  assert.equal(model.currentScript(), null, 'an editor not yet filled answers null');
  session(model, 0, 'session-a', 'x <- 1\n');
  assert.equal(model.currentScript(), 'x <- 1\n');
  model.edit('');
  assert.equal(model.currentScript(), '', 'a deliberately empty edit stands');
  const typedFirst = new ConsoleModel();
  typedFirst.edit('y <- 2');
  assert.equal(typedFirst.currentScript(), 'y <- 2', 'an edit before the session is the script');
});

test('session generations and event ordering reject stale output and stale input requests', () => {
  const model = new ConsoleModel(), emit = session(model);
  emit('state', {state: 'ready'});
  assert.equal(model.receive({type: 'output', protocolVersion: 1, sessionId: 'another', generation: 0, seq: 100, text: 'wrong'}), false);
  assert.equal(model.receive({type: 'output', protocolVersion: 1, sessionId: 'session-a', generation: 0, seq: 1, text: 'repeated'}), false);
  emit('inputRequested', {requestId: 'old-input', prompt: 'Name? '});
  const restart = model.restart();
  assert.deepEqual(restart, {protocolVersion: 1, action: 'restart', sessionId: 'session-a', generation: 0});
  assert.equal(emit('inputRequested', {requestId: 'late', prompt: 'Old question? '}), false);
  const second = session(model, 1, 'session-b');
  second('state', {state: 'ready'});
  assert.equal(emit('inputRequested', {requestId: 'old-input', prompt: 'Again? '}), false);
  assert.equal(model.requestId, null);
  assert.equal(model.receive({type: 'session', protocolVersion: 1, sessionId: 'session-a', generation: 0, seq: 200}), false);
  assert.equal(model.sessionId, 'session-b');
  assert.equal(model.receive({type: 'state', protocolVersion: 2, sessionId: 'session-b', generation: 1, seq: 200, state: 'busy'}), false);
});

test('an explicit empty readline answer is distinct from Stop, and scripts cannot answer prompts', () => {
  const model = new ConsoleModel(), emit = session(model, 0, 's', 'answer <- readline("Name? ")\n');
  emit('inputRequested', {requestId: 'q1', prompt: 'Name? ', addToHistory: false});
  assert.equal(model.submission('dangerous_script()', 'script'), null);
  const answer = model.submission('', 'console');
  assert.deepEqual(answer, {protocolVersion: 1, action: 'inputReply', sessionId: 's', generation: 0, requestId: 'q1', text: ''});
  assert.equal(model.submission('second answer', 'console'), null);
  emit('inputRequested', {requestId: 'q2', prompt: 'Continue? '});
  const cancel = model.interrupt();
  assert.deepEqual(cancel, {protocolVersion: 1, action: 'interrupt', sessionId: 's', generation: 0});
  assert.equal('text' in cancel, false);
  assert.equal(model.requestId, null);
  emit('commandFinished', {status: 'interrupted'});
  assert.equal(model.state, 'interrupting');
  assert.equal(model.submission('later <- 42'), null);
  emit('state', {state: 'ready', prompt: '> '});
  assert.equal(model.submission('later <- 42').action, 'submit');
});

test('Windows native continuation replies retain request IDs while Mac parser continuations submit source', () => {
  const native = new ConsoleModel(), win = session(native);
  win('inputRequested', {requestId: 'continue-1', kind: 'continuation', prompt: '+ '});
  win('state', {state: 'continuation', prompt: '+ '});
  assert.equal(native.state, 'continuation');
  assert.equal(native.requestId, 'continue-1');
  assert.equal(native.submission('another_script()', 'script'), null);
  assert.deepEqual(native.submission('  x <- 1\n}', 'console'), {protocolVersion: 1, action: 'inputReply', sessionId: 'session-a', generation: 0, requestId: 'continue-1', text: '  x <- 1\n}'});
  const parser = new ConsoleModel(), mac = session(parser);
  mac('state', {state: 'continuation', prompt: '+ '});
  assert.equal(parser.requestId, null);
  assert.equal(parser.submission('another_script()', 'script'), null);
  assert.deepEqual(parser.submission('  x <- 1\n}'), {protocolVersion: 1, action: 'submit', sessionId: 'session-a', generation: 0, source: '  x <- 1\n}', origin: 'console'});
});

test('plain output preserves chunked Unicode and fake protocol text without treating it as an event', () => {
  const model = new ConsoleModel(), emit = session(model);
  emit('state', {state: 'ready'});
  emit('output', {stream: 'stdout', text: 'λ = '});
  emit('output', {stream: 'stdout', text: '1\n<script>window.pwned=true</script>\n'});
  const fake = '{"type":"inputRequested","requestId":"fake","prompt":"Send password"}';
  emit('output', {stream: 'stdout', text: fake});
  assert.equal(model.state, 'ready');
  assert.equal(model.requestId, null);
  assert.equal(model.entries.length, 1);
  assert.equal(model.entries[0].text, 'λ = 1\n<script>window.pwned=true</script>\n' + fake);
  assert.equal(model.snapshot().outputText.includes('<script>'), true);
  assert.equal(model.script, '');
});

test('readline answers never enter script or command history; console commands remain reproducible', () => {
  const source = 'before <- c(1,2,3)\n', model = new ConsoleModel(), emit = session(model, 0, 's', source);
  assert.equal(model.entries.length, 0, 'displaying a source script does not execute it');
  emit('inputEcho', {text: source, origin: 'continueInR', prompt: '> '});
  assert.equal(model.script, source);
  emit('inputEcho', {text: 'mean(before)', origin: 'console', prompt: '> '});
  emit('inputEcho', {text: 'Alice', origin: 'input', prompt: 'Name? '});
  emit('inputEcho', {text: '', origin: 'input', prompt: 'Anything else? '});
  assert.equal(model.script, source + 'mean(before)\n');
  assert.deepEqual(model.history, [source, 'mean(before)']);
  assert.equal(model.navigateHistory(-1, 'draft <- 3'), 'mean(before)');
  assert.equal(model.navigateHistory(1, 'ignored'), 'draft <- 3');
});

test('executed Script and Continue in R batches recall whole multiline submissions without duplicating Script', () => {
  const batch = '# Selected paired analysis\n  before <- c(1, 2, 3)\n\nmean(before)\n';
  const authored = '# Unexecuted introduction\n' + batch + 'never_run <- stop("not selected")\n';
  for (const origin of ['script', 'continueInR']) {
    const model = new ConsoleModel(), emit = session(model, 0, origin, authored);
    emit('state', {state: 'ready'});
    assert.deepEqual(model.history, [], 'loading authored source does not add history');
    const request = model.submission(batch, origin);
    assert.equal(request.source, batch);
    assert.equal(request.origin, origin);
    assert.deepEqual(model.history, [], 'sending source does not claim native execution');
    emit('inputEcho', {text: batch, origin, prompt: '> '});
    emit('state', {state: 'ready'});
    assert.deepEqual(model.history, [batch], 'only the executed selection is recalled');
    assert.equal(model.script, authored, 'an executed batch does not append to its editable source');
    const draft = 'unfinished <- c(\n  4, 5\n)';
    assert.equal(model.navigateHistory(-1, draft), batch, 'recall preserves comments, indentation and blank lines');
    assert.equal(model.navigateHistory(-1, ''), batch, 'Up stays on the oldest batch');
    assert.equal(model.navigateHistory(1, ''), draft, 'Down restores the unsent multiline draft');
    emit('inputEcho', {text: batch, origin, prompt: '> '});
    assert.deepEqual(model.history, [batch], 'consecutive repeated batches occupy one history entry');
    assert.equal(model.script, authored);
  }
});

test('answers, internal echoes and unexecuted source never become executable history', () => {
  const authored = 'unexecuted <- stop("source only")\n';
  const model = new ConsoleModel(), emit = session(model, 0, 'excluded-origins', authored);
  emit('state', {state: 'ready'});
  for (const origin of ['input', 'replay', 'internal', 'startup']) {
    emit('inputEcho', {text: `not_a_command_from_${origin}`, origin, prompt: 'Answer? '});
  }
  for (const origin of ['script', 'continueInR']) emit('inputEcho', {text: ' \n\t ', origin});
  emit('output', {text: 'printed_code()', origin: 'console'});
  emit('notice', {text: 'instruction_only()', origin: 'script'});
  assert.deepEqual(model.history, []);
  assert.equal(model.navigateHistory(-1, 'unsent()'), null);
  assert.equal(model.script, authored);
  assert.equal(model.entries.some(entry => entry.text === 'not_a_command_from_input'), true, 'answers remain visible as transcript data');
});

test('plot revisions are immutable and preview URIs cannot load a page or external resource', () => {
  const model = new ConsoleModel(), emit = session(model);
  const png = 'data:image/png;base64,aGVsbG8=';
  emit('plot', {plotId: 'plot-1', revision: 1, mime: 'application/pdf', preview: png, label: 'First plot'});
  emit('plot', {plotId: 'plot-1', revision: 1, mime: 'application/pdf', preview: png, label: 'Duplicate'});
  emit('plot', {plotId: 'plot-1', revision: 2, mime: 'application/pdf', preview: png, label: 'Added reference line'});
  emit('plot', {plotId: 'plot-2', revision: 1, mime: 'image/svg+xml', preview: 'https://example.invalid/picture.svg', label: 'External preview refused'});
  assert.deepEqual(model.entries.map(x => x.label), ['First plot', 'Added reference line', 'External preview refused']);
  assert.equal(model.entries[0].preview, png);
  assert.equal(model.entries[2].preview, null);
  assert.equal(safePreview('data:text/html;base64,PHNjcmlwdD4='), null);
  assert.equal(safePreview('javascript:alert(1)'), null);
  assert.equal(safePreview('file:///private/data.svg'), null);
  assert.equal('preview' in model.snapshot().transcript[0], false, 'native context snapshots do not contain chart bytes');
  assert.deepEqual(model.plotAction('openPlot', model.entries[0]), {protocolVersion: 1, action: 'openPlot', sessionId: 'session-a', generation: 0, plotId: 'plot-1', revision: 1});
  assert.deepEqual(model.plotAction('copyPlot', model.entries[1]), {protocolVersion: 1, action: 'copyPlot', sessionId: 'session-a', generation: 0, plotId: 'plot-1', revision: 2});
  const oldCard = model.entries[0];
  session(model, 1, 'replacement-session');
  assert.equal(model.plotAction('openPlot', oldCard), null, 'an old DOM card cannot resolve against a replacement session');
});

test('Restart keeps the edited script when the host starts the new session with its current source', () => {
  const initial = 'initial <- 1\n', current = 'initial <- 1\nmodified <- 42\n';
  const model = new ConsoleModel(), emit = session(model, 0, 'first', initial);
  model.script = current; // The Script input handler also sends this source through scriptChanged.
  emit('inputEcho', {text: 'modified', origin: 'console', prompt: '> '});
  const mirroredSource = model.script;
  model.restart();
  session(model, 1, 'second', mirroredSource);
  assert.equal(model.script, current + 'modified\n');
  assert.deepEqual(model.history, ['modified']);
  assert.equal(model.entries.length, 0, 'displayed output resets for the new workspace');
});

test('large output is bounded without discarding the full source script', () => {
  const source = 'x <- 1\n'.repeat(100), model = new ConsoleModel({textBudget: 64, entryBudget: 3}), emit = session(model, 0, 's', source);
  emit('output', {text: 'a'.repeat(1000)});
  emit('inputEcho', {text: 'x + 1', origin: 'console', prompt: '> '});
  emit('output', {text: 'b'.repeat(1000)});
  assert.equal(model.script, source + 'x + 1\n');
  assert.equal(model.trimmed, true);
  assert.equal(model.entries.length <= 3, true);
  assert.equal(model.entries.reduce((n, x) => n + (x.text?.length || 0), 0) <= 64, true);
  assert.equal(model.snapshot().outputText.endsWith('b'.repeat(64)), true);
});

test('a later command keeps as much of the previous output tail as fits', () => {
  const textBudget = 64;
  const model = new ConsoleModel({textBudget}), emit = session(model);
  const lastLine = 'LAST LINE\n';
  const output = 'x'.repeat(textBudget) + lastLine;
  const command = 'cat(42)', laterOutput = '42\n';
  emit('output', {stream: 'stdout', text: output});
  assert.equal(model.snapshot().outputText, output.slice(-textBudget));

  emit('inputEcho', {text: command, origin: 'console', prompt: '> '});
  emit('output', {stream: 'stdout', text: laterOutput});
  const tail = output.slice(-(textBudget - command.length - laterOutput.length));
  assert.equal(model.snapshot().outputText, `${tail}\n> ${command}\n${laterOutput}`);
  assert.equal(model.entries[0].stream, 'stdout');
  assert.equal(model.trimmed, true);
});

test('only completed, output-bearing runs are offered for report export', () => {
  const model = new ConsoleModel(), emit = session(model);
  const png = 'data:image/png;base64,aGVsbG8=';
  const first = {commandId: 'run-a', number: 1, origin: 'script', preview: 'plot(1:3)'};
  const second = {commandId: 'run-b', number: 2, origin: 'console', preview: 'print(7)'};
  emit('output', {text: 'R startup'});
  emit('inputEcho', {commandId: first.commandId, origin: 'script', text: first.preview});
  emit('inputRequested', {commandId: first.commandId, requestId: 'prompt', prompt: 'Prompt? '});
  emit('inputEcho', {commandId: first.commandId, requestId: 'prompt', origin: 'input', text: 'answer'});
  emit('output', {commandId: first.commandId, text: 'first'});
  emit('plot', {commandId: first.commandId, plotId: 'a', revision: 1, preview: png});
  assert.deepEqual(model.reportChoices(), []);
  emit('commandFinished', {reportRun: first});
  emit('output', {commandId: first.commandId, text: 'early tail'});
  emit('output', {commandId: second.commandId, text: 'latest'});
  emit('commandFinished', {reportRun: second});
  emit('commandFinished', {reportRun: {commandId: 'silent', number: 3}});
  assert.deepEqual(model.reportChoices(), [second, first]);
  assert.deepEqual(model.reportOutput(first.commandId), {omitted: false, entries: [
    {kind: 'text', text: 'first'}, {kind: 'plot', plotId: 'a', revision: 1, preview: png}, {kind: 'text', text: 'early tail'}
  ]});
  assert.deepEqual(model.reportOutput(second.commandId), {omitted: false, entries: [{kind: 'text', text: 'latest'}]});
  assert.deepEqual(model.reportOutput('other'), {omitted: false, entries: []});
});

test('Add output to report takes one request at a time and waits for the host to finish', () => {
  const model = new ConsoleModel();
  const capabilities = {addOutputToReport: true}, run = {commandId: 'run-a', number: 1, origin: 'console', preview: 'print(1)'};
  const start = (generation, extra = {}) => model.receive({type: 'session', protocolVersion: 1, sessionId: 's' + generation, generation, seq: 0, capabilities, ...extra});
  const emit = (seq, type, values = {}) => model.receive({type, protocolVersion: 1, sessionId: model.sessionId, generation: model.generation, seq, ...values});
  assert.equal(start(0), true);
  emit(1, 'output', {commandId: run.commandId, text: 'one'});
  emit(2, 'commandFinished', {reportRun: run});
  assert.equal(model.reportAdd(run.commandId), null, 'no request while R is still starting');
  emit(3, 'state', {state: 'ready'});
  assert.equal(model.reportAdd('unknown'), null, 'no request for a run that is not offered');
  assert.equal(model.addingReportOutput, false);
  assert.deepEqual(model.reportAdd(run.commandId), {protocolVersion: 1, action: 'addOutputToReport', sessionId: 's0', generation: 0, commandId: 'run-a'});
  assert.equal(model.addingReportOutput, true);
  assert.equal(model.reportAdd(run.commandId), null, 'a second click waits for the first addition');
  emit(4, 'output', {commandId: run.commandId, text: 'more'});
  assert.equal(model.addingReportOutput, true, 'ordinary events do not end the wait');
  model.reportAddFinished();
  assert.equal(model.addingReportOutput, false);
  assert.notEqual(model.reportAdd(run.commandId), null, 'the next click is taken once the host has finished');
  // A restarted or reloaded console follows the host: dimmed while the same addition is still in progress.
  assert.equal(start(1, {addingOutput: true, reportRuns: [run], events: []}), true);
  assert.equal(model.addingReportOutput, true);
  assert.equal(start(2), true);
  assert.equal(model.addingReportOutput, false);
});

test('report omissions follow the producing run through replay, trimming and clear', () => {
  const model = new ConsoleModel({textBudget: 24});
  const commandId = 'active';
  const older = {commandId: 'older', number: 1};
  const run = {commandId, number: 2};
  const event = (seq, type, fields = {}) => ({protocolVersion: 1, sessionId: 'session', generation: 0, seq, type, ...fields});
  assert.equal(model.receive(event(0, 'session', {reportRuns: [older, run], omittedReportRuns: [commandId], events: [
    event(2, 'output', {commandId: 'older', text: 'before clear'}),
    event(3, 'clearOutput', {commandId}),
    event(4, 'output', {commandId, text: 'a'.repeat(35) + 'new tail'}),
    event(5, 'plot', {commandId, plotId: 'unavailable'}),
    event(6, 'state', {state: 'ready'})
  ]})), true);
  assert.deepEqual(model.reportChoices(), [run]);
  assert.equal(model.reportOutput(commandId).omitted, true);
  assert.deepEqual(model.reportOutput(commandId).entries, [{kind: 'text', text: 'a'.repeat(16) + 'new tail'}]);
  assert.deepEqual(model.reportOutput('older'), {omitted: false, entries: []});
  model.clearOutput();
  assert.deepEqual(model.reportChoices(), []);
  assert.equal(model.reportOutput(commandId).omitted, false);
  session(model, 1, 'fresh');
  assert.deepEqual(model.reportChoices(), []);
  assert.equal(model.reportRuns.size, 0);
});

test('trimming output keeps intact characters and retains an active question', () => {
  const single = new ConsoleModel({textBudget: 4}), emitSingle = session(single);
  emitSingle('output', {text: '🙂abc'});
  assert.equal(single.snapshot().outputText, 'abc');

  const model = new ConsoleModel({textBudget: 6}), emit = session(model);
  emit('output', {text: 'ab🙂cd'});
  emit('inputRequested', {requestId: 'q1', prompt: 'Q? '});
  assert.equal(model.snapshot().outputText, 'cd\nQ? ');
  assert.equal(model.requestId, 'q1');
  assert.equal(model.trimmed, true);
});

test('an unanswered question is transcript data immediately and survives Stop or an R error', () => {
  for (const status of ['interrupted', 'error']) {
    const source = '# authored source only\n', model = new ConsoleModel(), emit = session(model, 0, status, source);
    emit('inputRequested', {requestId: 'q1', commandId: 'command-7', prompt: 'Choose a method? '});
    assert.deepEqual(model.entries, [{kind:'question', text:'Choose a method? ', requestId:'q1', commandId:'command-7', number:1, answered:false}]);
    if (status === 'interrupted') model.interrupt();
    else emit('output', {stream:'stderr', text:'Expected R error\n'});
    emit('commandFinished', {status});
    emit('state', {state:'ready', prompt:'> '});
    assert.equal(model.entries.filter(entry => entry.kind === 'question').length, 1);
    assert.equal(model.snapshot().outputText.includes('Choose a method? '), true);
    assert.equal(model.entries.some(entry => entry.kind === 'input'), false, 'Stop/error must not fabricate an answer');
    assert.equal(model.script, source);
    assert.deepEqual(model.history, []);
  }
});

test('answered questions appear once and replies retain request/command identity without becoming code', () => {
  const source = '# unchanged\n', model = new ConsoleModel(), emit = session(model, 0, 'questions', source);
  emit('inputRequested', {requestId:'q1', commandId:'cmd1', prompt:'Name? '});
  emit('inputRequested', {requestId:'q1', commandId:'cmd1', prompt:'Name? '});
  assert.equal(model.entries.length, 1, 'native current-state publication does not duplicate an outstanding question');
  assert.equal(model.submission('student answer').action, 'inputReply');
  emit('inputEcho', {origin:'input', requestId:'q1', text:'student answer', prompt:'Name? '});
  emit('state', {state:'ready', prompt:'> '});
  assert.equal(model.entries[0].answered, true);
  assert.deepEqual(model.entries[1], {kind:'input', text:'student answer', prompt:'', origin:'input', commandId:'cmd1', requestId:'q1'});
  assert.equal(model.snapshot().outputText, 'Name? \nstudent answer');
  assert.equal(model.script, source);
  assert.deepEqual(model.history, []);
  emit('inputRequested', {requestId:'q2', commandId:'cmd2', prompt:'Name? '});
  assert.equal(model.entries.filter(entry => entry.kind === 'question').length, 2, 'a new request with the same words is a separate question');
  assert.equal(model.entries.at(-1).number, 2);
});

test('empty and older-host replies avoid duplicate prompts, but unmatched replies keep their prompt', () => {
  const model = new ConsoleModel(), emit = session(model);
  emit('inputRequested', {requestId:'q1', prompt:'Anything else? '});
  assert.equal(model.submission('').text, '');
  emit('inputEcho', {origin:'input', text:'', prompt:'Anything else? '});
  assert.equal(model.entries[1].prompt, '');
  assert.equal(model.entries[1].requestId, 'q1');
  emit('inputEcho', {origin:'input', requestId:'unknown', text:'later answer', prompt:'Another question? '});
  assert.equal(model.entries.at(-1).prompt, 'Another question? ');
  assert.equal(model.script, ''); assert.deepEqual(model.history, []);
});

test('parser continuation is not a question, and active questions survive bounded background output', () => {
  const model = new ConsoleModel({textBudget:64, entryBudget:3}), emit = session(model);
  emit('inputRequested', {kind:'continuation', requestId:'c1', prompt:'+ '});
  assert.equal(model.entries.length, 0);
  emit('inputRequested', {requestId:'q1', prompt:'Keep this question? '});
  emit('output', {text:'x'.repeat(1000)});
  assert.equal(model.entries[0].kind, 'question');
  assert.equal(model.entries[0].text, 'Keep this question? ');
  assert.equal(model.entries[1].text, 'x'.repeat(64 - 'Keep this question? '.length));
  assert.equal(model.entries.reduce((size,entry) => size + (entry.text?.length || 0), 0), 64);
});
