"""Exercise the real embedded-R prototype in an isolated child, without a GUI."""
from pathlib import Path
import hashlib
import json
import os
import re
import shutil
import signal
import struct
import subprocess
import sys
import tempfile
import time
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
WORKER = Path(sys.argv[1] if len(sys.argv) > 1 else ROOT / '.build/interactive-r-console-worker').resolve()
R_BIN = os.environ.get('R_BIN') or shutil.which('R') or '/Library/Frameworks/R.framework/Resources/bin/R'
R_HOME = subprocess.check_output([R_BIN, 'RHOME'], text=True).strip()
# Reliability audit T1: the worker's R keeps to the tests' own R folder and package library (Tests/r_runtime.py, as
# Scripts/test-r-folders.sh), never StatsDirect's own folder in this account, however this is run: on its own, from
# Tests/test_worker_signing.py, or from a CI step whose earlier preparation set that folder only for its own children.
sys.path.insert(0, str(ROOT / 'Tests'))
from r_runtime import outside_account_r_folder, own_r_library, test_r_folder, test_r_library
os.environ['STATSDIRECT_R_FOLDER'] = str(test_r_folder())
test_r_library()
for name in ('STATSDIRECT_CONSOLE_R_LIBRARY', 'STATSDIRECT_R_LIBRARY'):
    if os.environ.get(name): own_r_library(os.environ[name])
if os.environ.get('STATSDIRECT_R_WORKING_FOLDER'): outside_account_r_folder(os.environ['STATSDIRECT_R_WORKING_FOLDER'])


class Worker:
    def __init__(self, bootstrap=ROOT / 'Content/R/console-bootstrap.R'):
        self.temp = tempfile.TemporaryDirectory(prefix='statsdirect-r-console-')
        self.root = Path(self.temp.name)
        self.input = self.root / 'input.fifo'
        self.events_file = self.root / 'events.jsonl'
        self.data = self.root / 'data'
        self.data.mkdir()
        os.mkfifo(self.input, 0o600)
        self.events_file.touch(mode=0o600)
        self.writer = os.open(self.input, os.O_RDWR)
        self.reader = self.events_file.open('rb')
        self.events = []
        self.pending = b''
        self.number = 0
        self.session = 'worker-test-session'
        self.process = subprocess.Popen([
            str(WORKER), '--r-home', R_HOME, '--input', str(self.input),
            '--events', str(self.events_file), '--workdir', str(self.data),
            '--bootstrap', str(bootstrap), '--session', self.session,
        ], stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.PIPE)
        self.wait(lambda e: e.get('type') == 'state' and e.get('state') == 'ready')

    def read(self):
        self.pending += self.reader.read()
        while b'\n' in self.pending:
            line, self.pending = self.pending.split(b'\n', 1)
            event = json.loads(line.decode('utf-8'))
            assert event['protocolVersion'] == 1
            assert event['sessionId'] == self.session
            assert event['seq'] == len(self.events) + 1, event
            self.events.append(event)

    def wait(self, predicate, start=0, timeout=15):
        deadline = time.monotonic() + timeout
        while time.monotonic() < deadline:
            self.read()
            for event in self.events[start:]:
                if predicate(event):
                    return event
            if self.process.poll() is not None:
                out, err = self.process.communicate()
                raise AssertionError(f'R worker exited {self.process.returncode}: {out!r} {err!r}; events={self.events[-12:]}')
            time.sleep(.02)
        raise AssertionError(f'Timed out waiting for worker; events={self.events[-12:]}')

    def send(self, kind, payload=''):
        data = payload.encode('utf-8')
        packet = kind.encode('ascii') + struct.pack('>I', len(data)) + data
        while packet:
            count = os.write(self.writer, packet)
            packet = packet[count:]

    def begin(self, code, command=None, operation='E'):
        if command is None:
            self.number += 1
            command = f'command-{self.number}'
        start = len(self.events)
        self.send(operation, command + '\n' + code)
        return command, start

    def execute(self, code, operation='E'):
        command, start = self.begin(code, operation=operation)
        done = self.wait(lambda e: e.get('type') == 'commandFinished' and e.get('commandId') == command, start)
        return done, ''.join(e.get('text', '') for e in self.events[start:] if e['type'] == 'output'), self.events[start:]

    def interrupt(self):
        os.kill(self.process.pid, signal.SIGUSR1)

    def close(self):
        if self.process.poll() is None:
            self.send('Q')
            try:
                self.process.wait(timeout=5)
            except subprocess.TimeoutExpired:
                self.process.terminate()
                try:
                    self.process.wait(timeout=2)
                except subprocess.TimeoutExpired:
                    self.process.kill()
                    self.process.wait()
        self.reader.close()
        os.close(self.writer)
        self.process.communicate()
        self.temp.cleanup()


def check(condition, reason):
    assert condition, reason
    print('PASS: ' + reason, flush=True)


def svg_document(path):
    root = ET.parse(path).getroot()
    assert root.tag == '{http://www.w3.org/2000/svg}svg'
    assert len(root) > 0 and root.get('viewBox') and root.get('width') and root.get('height')
    assert not root.findall('.//{http://www.w3.org/2000/svg}script')
    return root


def svg_text(path):
    return ''.join(svg_document(path).itertext()).encode('utf-8')



def check_abrupt_parent_exit(during_input=False):
    # Keep another FIFO endpoint open here: shutdown must result from the
    # owner's death, rather than accidentally passing because of pipe EOF.
    with tempfile.TemporaryDirectory(prefix='statsdirect-r-parent-exit-') as folder:
        directory = Path(folder)
        fifo = directory / 'input.fifo'
        events = directory / 'events.jsonl'
        os.mkfifo(fifo, 0o600)
        events.touch(mode=0o600)
        writer = os.open(fifo, os.O_RDWR)
        launcher = ('import subprocess,sys,time; '
                    'p=subprocess.Popen(sys.argv[1:],stdin=subprocess.DEVNULL,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL); '
                    'print(p.pid,flush=True); time.sleep(60)')
        parent = subprocess.Popen([sys.executable, '-c', launcher,
            str(WORKER), '--r-home', R_HOME, '--input', str(fifo), '--events', str(events),
            '--workdir', str(directory), '--bootstrap', str(ROOT / 'Content/R/console-bootstrap.R'),
            '--session', 'orphan-test'], stdout=subprocess.PIPE, text=True)
        pid = None
        try:
            pid = int(parent.stdout.readline().strip())
            def await_event(predicate):
                deadline = time.monotonic() + 5
                while time.monotonic() < deadline:
                    lines = events.read_bytes().split(b'\n')[:-1]
                    if any(predicate(json.loads(line)) for line in lines):
                        return
                    time.sleep(.02)
                raise AssertionError(f'Parent-death regression timed out: {events.read_text()}')
            await_event(lambda e: e.get('state') == 'ready')
            if during_input:
                payload = b'orphan-command\nx <- readline("Await input: "); orphan_sentinel <- TRUE'
                os.write(writer, b'E' + struct.pack('>I', len(payload)) + payload)
                await_event(lambda e: e.get('type') == 'inputRequested')
            parent.kill()
            parent.wait(timeout=5)
            await_event(lambda e: e.get('state') == 'stopped')
            deadline = time.monotonic() + 5
            while time.monotonic() < deadline:
                try:
                    os.kill(pid, 0)
                except ProcessLookupError:
                    pid = None
                    break
                time.sleep(.02)
            check(pid is None, 'worker exits after abrupt host death' + (' during readline' if during_input else ' while idle'))
        finally:
            if parent.poll() is None:
                parent.kill()
            parent.wait()
            parent.stdout.close()
            if pid is not None:
                try:
                    os.kill(pid, signal.SIGKILL)
                except ProcessLookupError:
                    pass
            os.close(writer)


worker = Worker()
try:
    started = next(e for e in worker.events if e['type'] == 'started')
    check(started['capabilities']['plotMimes'] == ['image/svg+xml'], 'worker advertises SVG as its sole visible plot output')
    done, text, _ = worker.execute('interactive()')
    check(done['status'] == 'ok' and 'TRUE' in text, 'real R runs in interactive mode')
    _, text, _ = worker.execute('kept <- 41; invisible(123)')
    check(not text, 'assignments and invisible values do not autoprint')
    done, text, _ = worker.execute('kept + 1')
    check(done['status'] == 'ok' and '[1] 42' in text, 'variables persist and visible values autoprint')
    _, text, _ = worker.execute('data.frame(value=c(1, 2), label=c("A", "B"))')
    check('value label' in text and 'A' in text and 'B' in text, 'R tables print as text')
    _, text, _ = worker.execute('变量 <- "🧪 café λ"; 变量')
    check('🧪 café λ' in text, 'Unicode code, identifiers and output survive UTF-8 framing')
    _, text, _ = worker.execute('cat(rawToChar(as.raw(c(0xf0,0x9f)))); cat(rawToChar(as.raw(c(0xa7,0xaa))))')
    check('🧪' in text and '\ufffd' not in text, 'UTF-8 split across R output callbacks remains intact')
    _, text, events = worker.execute('for (i in 1:10000) cat("x")')
    check(text == 'x' * 10000 and len([e for e in events if e['type'] == 'output']) < 100,
          'tiny output callbacks are coalesced and their final tail is flushed')
    command, start = worker.begin('double_it <- function(x) {')
    worker.wait(lambda e: e.get('state') == 'continuation', start)
    worker.begin('x * 2', command)
    worker.wait(lambda e: e.get('state') == 'continuation', len(worker.events)-1)
    worker.begin('}', command)
    worker.wait(lambda e: e.get('type') == 'commandFinished' and e.get('commandId') == command, start)
    _, text, _ = worker.execute('double_it(5)')
    check('[1] 10' in text, 'multiline input uses R parser continuation and retains its command identity')
    done, text, _ = worker.execute('1 + * 2')
    check(done['status'] == 'error' and 'Error:' in text, 'syntax errors return to a usable prompt')
    done, _, _ = worker.execute('stop("deliberate"); after_error <- TRUE')
    _, text, _ = worker.execute('exists("after_error", inherits=FALSE)')
    check(done['status'] == 'error' and 'FALSE' in text, 'first evaluation error prevents later expressions in that input')

    done, _, _ = worker.execute('''
        sd_warning_count <- 0L
        sd_error_count <- 0L
        globalCallingHandlers(
          warning = local({
            label <- "GLOBAL-WARNING:"
            function(w) {
              sd_warning_count <<- sd_warning_count + 1L
              cat(label, conditionMessage(w), "\\n")
              invokeRestart("muffleWarning")
            }
          }),
          error = function(e) {
            sd_error_count <<- sd_error_count + 1L
            cat("GLOBAL-ERROR:", conditionMessage(e), "\\n")
          }
        )
    ''')
    check(done['status'] == 'ok', 'global calling handlers register without an active local handler')
    done, text, _ = worker.execute('invisible(gc()); warning("persisted"); cat("COUNTS", sd_warning_count, sd_error_count, "\\n")')
    check(done['status'] == 'ok' and 'GLOBAL-WARNING: persisted' in text and 'COUNTS 1 0' in text,
          'global warning handlers and their closure environments persist across commands and garbage collection')
    done, text, events = worker.execute('''
        trace("svglite", where = asNamespace("svglite"),
              tracer = quote(warning("capture-warning")), print = FALSE)
        plot(1:2, main = "Handler capture boundary")
    ''')
    check(done['status'] == 'ok' and 'GLOBAL-WARNING: capture-warning' in text
          and len([event for event in events if event['type'] == 'plot']) == 1,
          'global warning handlers remain active inside the separate plot-capture boundary')
    worker.execute('untrace("svglite", where = asNamespace("svglite"))')
    done, text, _ = worker.execute('stop("persisted-error"); sd_after_handler_error <- TRUE')
    check(done['status'] == 'error' and 'GLOBAL-ERROR: persisted-error' in text,
          'global error handlers run for errors in a later command')
    done, text, _ = worker.execute('warning("after-error"); cat("COUNTS", sd_warning_count, sd_error_count, exists("sd_after_handler_error"), "\\n")')
    check(done['status'] == 'ok' and 'GLOBAL-WARNING: after-error' in text and 'COUNTS 3 1 FALSE' in text,
          'global handlers survive an evaluation error without rerunning later expressions or duplicating handlers')
    command, start = worker.begin('Sys.sleep(30); sd_after_handler_interrupt <- TRUE')
    time.sleep(.1)
    worker.interrupt()
    done = worker.wait(lambda e: e.get('type') == 'commandFinished' and e.get('commandId') == command, start)
    _, text, _ = worker.execute('warning("after-interrupt"); cat("COUNTS", sd_warning_count, sd_error_count, exists("sd_after_handler_interrupt"), "\\n")')
    check(done['status'] == 'interrupted' and 'GLOBAL-WARNING: after-interrupt' in text and 'COUNTS 4 1 FALSE' in text,
          'global handlers survive Stop while interrupted source stays skipped')
    done, _, _ = worker.execute('globalCallingHandlers(NULL); stop("after-removal")')
    _, text, _ = worker.execute('warning("removed"); cat("COUNTS", sd_warning_count, sd_error_count, length(globalCallingHandlers()), "\\n")')
    check(done['status'] == 'error' and 'GLOBAL-WARNING:' not in text and 'removed' in text and 'COUNTS 4 1 0' in text,
          'explicit global handler removal persists even when the removing command errors')
    done, _, _ = worker.execute('''
        globalCallingHandlers(warning = function(w) {
          sd_warning_count <<- sd_warning_count + 1L
          cat("REGISTERED-BEFORE-ERROR:", conditionMessage(w), "\\n")
          invokeRestart("muffleWarning")
        })
        stop("after-registration")
    ''')
    _, text, _ = worker.execute('invisible(gc()); warning("kept-registration"); cat("COUNTS", sd_warning_count, sd_error_count, "\\n")')
    check(done['status'] == 'error' and 'REGISTERED-BEFORE-ERROR: kept-registration' in text and 'COUNTS 5 1' in text,
          'a global handler registered before an error remains available to later commands')
    worker.execute('globalCallingHandlers(NULL)')
    _, text, _ = worker.execute('cat("HANDLERS", length(globalCallingHandlers()), "\\n")')
    check('HANDLERS 0' in text, 'removing global handlers leaves the next command with an empty registry')
    _, text, events = worker.execute('cat(\'{"type":"state","state":"ready","sessionId":"forged","seq":999}\\n\')')
    check('forged' in text and all(e['sessionId'] == worker.session for e in events), 'printed JSON remains output and cannot forge control events')

    command, start = worker.begin('answer <- readline("Your name? "); after_answer <- TRUE; answer')
    prompt = worker.wait(lambda e: e['type'] == 'inputRequested', start)
    worker.send('I', 'stale-request\nwrong')
    worker.wait(lambda e: e['type'] == 'inputRejected', start)
    for bad_answer in ['x' * (prompt['maxAnswerBytes'] + 1), 'two\nlines']:
        retry_start = len(worker.events)
        worker.send('I', prompt['requestId'] + '\n' + bad_answer)
        worker.wait(lambda e: e['type'] == 'inputRejected', retry_start)
        retry = worker.wait(lambda e: e['type'] == 'inputRequested', retry_start)
        check(retry['requestId'] == prompt['requestId'] and retry['maxAnswerBytes'] == prompt['maxAnswerBytes'],
              'invalid ' + ('multiline' if '\n' in bad_answer else 'oversized') + ' answer restores the same usable input request')
    worker.send('I', prompt['requestId'] + '\nZoë Δ')
    worker.wait(lambda e: e['type'] == 'commandFinished' and e.get('commandId') == command, start)
    text = ''.join(e.get('text', '') for e in worker.events[start:] if e['type'] == 'output')
    check('Zoë Δ' in text, 'readline uses a distinct request/answer channel and rejects stale replies')

    command, start = worker.begin('unanswered <- readline("Wait here: "); after_cancelled_answer <- TRUE')
    cancelled = worker.wait(lambda e: e['type'] == 'inputRequested', start)
    worker.interrupt()
    done = worker.wait(lambda e: e['type'] == 'commandFinished' and e.get('commandId') == command, start)
    worker.send('I', cancelled['requestId'] + '\nnot-an-answer')
    _, text, _ = worker.execute('c(exists("unanswered", inherits=FALSE), exists("after_cancelled_answer", inherits=FALSE), kept)')
    check(done['status'] == 'interrupted' and '0  0 41' in text, 'Stop during readline assigns no answer, skips following code and preserves existing variables')

    command, start = worker.begin('waiting_value <- 7; cat("SLEEPING\\n"); Sys.sleep(30); after_sleep <- TRUE')
    worker.wait(lambda e: e['type'] == 'output' and 'SLEEPING' in e.get('text', ''), start)
    worker.interrupt()
    done = worker.wait(lambda e: e['type'] == 'commandFinished' and e.get('commandId') == command, start)
    _, text, _ = worker.execute('c(waiting_value, kept, exists("after_sleep", inherits=FALSE))')
    check(done['status'] == 'interrupted' and '7 41  0' in text, 'Stop interrupts Sys.sleep without resetting the R workspace')
    command, start = worker.begin('repeat {}')
    worker.wait(lambda e: e.get('state') == 'busy', start)
    time.sleep(.1); worker.interrupt()
    done = worker.wait(lambda e: e['type'] == 'commandFinished' and e.get('commandId') == command, start)
    check(done['status'] == 'interrupted', 'Stop interrupts a running R loop')
    command, start = worker.begin('second_unanswered <- readline("Wait again: "); second_sentinel <- TRUE')
    second_prompt = worker.wait(lambda e: e['type'] == 'inputRequested', start)
    worker.send('I', cancelled['requestId'] + '\nstale earlier answer')
    worker.wait(lambda e: e['type'] == 'inputRejected', start)
    worker.interrupt()
    done = worker.wait(lambda e: e['type'] == 'commandFinished' and e.get('commandId') == command, start)
    _, text, _ = worker.execute('c(exists("second_unanswered", inherits=FALSE), exists("second_sentinel", inherits=FALSE), kept)')
    check(second_prompt['requestId'] != cancelled['requestId'] and done['status'] == 'interrupted' and '0  0 41' in text,
          'readline still interrupts after loop and sleep interrupts, and rejects a previous request ID')
    command, start = worker.begin('if (TRUE) {')
    worker.wait(lambda e: e.get('state') == 'continuation', start)
    worker.interrupt()
    done = worker.wait(lambda e: e['type'] == 'commandFinished' and e.get('commandId') == command, start)
    _, text, _ = worker.execute('kept + 1')
    check(done['status'] == 'interrupted' and '[1] 42' in text, 'Stop clears incomplete input while retaining earlier variables')

    done, text, events = worker.execute('plot(1:3, 1:3)')
    plots = [e for e in events if e['type'] == 'plot']
    check(done['status'] == 'ok' and len(plots) == 1 and plots[0]['mime'] == 'image/svg+xml', 'ordinary R plot produces one completed SVG snapshot')
    first = Path(plots[0]['path']); first_hash = hashlib.sha256(first.read_bytes()).hexdigest()
    check(first.suffix == '.svg' and svg_document(first).tag.endswith('svg'), 'plot attachment is real SVG XML with a vector viewBox')
    _, _, events = worker.execute('cat("unchanged plot\\n"); mean(1:4)')
    check(not [e for e in events if e['type'] == 'plot'], 'nonplot expressions do not duplicate the previous chart snapshot')
    done, _, events = worker.execute('par(mar=c(4,4,1,1)); stopifnot(all(par("mar") == c(4,4,1,1)))')
    check(done['status'] == 'ok' and not [e for e in events if e['type'] == 'plot'],
          'graphics parameter changes without new drawing do not duplicate the previous SVG')
    _, _, events = worker.execute('abline(a=0, b=1, col="red")')
    next_plots = [e for e in events if e['type'] == 'plot']
    check(len(next_plots) == 1 and next_plots[0]['path'] != str(first) and hashlib.sha256(first.read_bytes()).hexdigest() == first_hash,
          'later drawing retains the original device and creates a new immutable snapshot')
    _, _, events = worker.execute('for (i in 1:3) plot(1:3, (1:3)*i)')
    paths = [Path(e['path']) for e in events if e['type'] == 'plot']
    check(len(paths) == 3 and len(set(paths)) == 3 and all(p.suffix == '.svg' and svg_document(p).tag.endswith('svg') for p in paths),
          'multiple plots within one expression retain separate SVG snapshots')

    done, _, events = worker.execute('plot(1:5); abline(h=3); abline(h=c(1,5), col="red"); mtext("Finished annotations", side=3)')
    plots = [e for e in events if e['type'] == 'plot']
    check(done['status'] == 'ok' and len(plots) == 1 and b'Finished annotations' in svg_text(plots[0]['path']),
          'one submitted chart with lines and text emits only its completed annotated page')
    done, _, events = worker.execute('plot(1:3, main="First page"); abline(h=2); plot(3:1, main="Second page"); mtext("Second finished", side=3)')
    plots = [e for e in events if e['type'] == 'plot']
    check(done['status'] == 'ok' and len(plots) == 2
          and b'First page' in svg_text(plots[0]['path']) and b'Second finished' in svg_text(plots[1]['path']),
          'two distinct plot pages in one submission remain separate complete chart snapshots')

    paired_source = (ROOT / 'FullEngine/Upstream/tests/RScript/examples/TPaired.R').read_text()
    done, text, events = worker.execute(paired_source)
    plots = [e for e in events if e['type'] == 'plot']
    check(done['status'] == 'ok' and 'Paired t-test' in text and len(plots) == 1
          and b'Mean difference and 95% limits of agreement' in svg_text(plots[0]['path']),
          'actual paired t agreement script emits one final chart including its last annotation')
    paired_svg = svg_document(plots[0]['path'])
    circles = paired_svg.findall('.//{http://www.w3.org/2000/svg}circle')
    limits = [node for node in paired_svg.findall('.//{http://www.w3.org/2000/svg}line')
              if '#FF0000' in node.get('style', '').upper() and node.get('y1') == node.get('y2')]
    check(len(circles) == 9 and len(limits) == 2,
          'paired agreement SVG contains all nine data points and both limits-of-agreement lines')

    done, text, events = worker.execute('plot(1:3, main="Before error"); abline(h=2); stop("EXPECTED_PLOT_ERROR"); after_plot_error <- TRUE')
    plots = [e for e in events if e['type'] == 'plot']
    _, sentinel_text, _ = worker.execute('exists("after_plot_error", inherits=FALSE)')
    check(done['status'] == 'error' and 'EXPECTED_PLOT_ERROR' in text and len(plots) == 1
          and b'Before error' in svg_text(plots[0]['path']) and '[1] FALSE' in sentinel_text,
          'error flushes existing drawing once without running remaining source')

    command, start = worker.begin('plot(1:3, main="Before Stop"); abline(h=2); cat("PLOT_WAITING\\n"); Sys.sleep(30); after_plot_stop <- TRUE')
    worker.wait(lambda e: e['type'] == 'output' and 'PLOT_WAITING' in e.get('text', ''), start)
    worker.interrupt()
    done = worker.wait(lambda e: e['type'] == 'commandFinished' and e.get('commandId') == command, start)
    plots = [e for e in worker.events[start:] if e['type'] == 'plot']
    _, sentinel_text, _ = worker.execute('exists("after_plot_stop", inherits=FALSE)')
    check(done['status'] == 'interrupted' and len(plots) == 1
          and b'Before Stop' in svg_text(plots[0]['path']) and '[1] FALSE' in sentinel_text,
          'Stop flushes existing drawing once, retains interruption status and skips remaining source')

    done, _, events = worker.execute('graphics.off(); par(mfrow=c(1,2)); plot(1:3, main="Left panel"); plot(3:1, main="Right panel")')
    plots = [e for e in events if e['type'] == 'plot']
    check(done['status'] == 'ok' and len(plots) == 1
          and b'Left panel' in svg_text(plots[0]['path']) and b'Right panel' in svg_text(plots[0]['path']),
          'mfrow emits one completed two-panel page without a blank or partial panel snapshot')
    done, _, events = worker.execute('graphics.off(); par(mfrow=c(1,2)); for(i in 1:4) plot(1:3, main=paste("Panel", i))')
    plots = [e for e in events if e['type'] == 'plot']
    check(done['status'] == 'ok' and len(plots) == 2
          and b'Panel 1' in svg_text(plots[0]['path']) and b'Panel 2' in svg_text(plots[0]['path'])
          and b'Panel 3' in svg_text(plots[1]['path']) and b'Panel 4' in svg_text(plots[1]['path']),
          'mfrow preserves two complete pages while omitting their unfinished panel states')
    done, _, events = worker.execute('graphics.off(); grid::grid.newpage(); grid::grid.text("Grid first"); grid::grid.newpage(); grid::grid.text("Grid second")')
    plots = [e for e in events if e['type'] == 'plot']
    check(done['status'] == 'ok' and len(plots) == 2
          and b'Grid first' in svg_text(plots[0]['path']) and b'Grid second' in svg_text(plots[1]['path']),
          'grid graphics still preserve separate completed pages')
    _, text, _ = worker.execute('length(dev.list())')
    check('[1] 1' in text, 'snapshotting never closes the learner graphics device')
    _, text, _ = worker.execute('"R_X11" %in% names(getLoadedDLLs())')
    check('[1] FALSE' in text and not (worker.data / 'Rplots.pdf').exists()
          and not list(worker.data.glob('Rplot*.svg')),
          'SVG capture loads no XQuartz graphics module and creates no default fallback plot file')
    print('PASS: interactive R worker integration completed', flush=True)
finally:
    worker.close()

check_abrupt_parent_exit()
check_abrupt_parent_exit(during_input=True)

# Verify the native source flag without contacting CRAN or changing a real
# library. Use the real worker/evaluator with a recording setup closure.
with tempfile.TemporaryDirectory(prefix='statsdirect-ai-r-worker-') as folder:
    bootstrap = Path(folder) / 'console-bootstrap.R'
    shutil.copyfile(ROOT / 'Content/R/console-bootstrap.R', bootstrap)
    bootstrap.with_name('script-packages.R').write_text(
        'function(expression) message("PACKAGE_PREPARE ", deparse1(substitute(expression)))\n')
    worker = Worker(bootstrap)
    try:
        done, output, _ = worker.execute('cat("ORDINARY_INPUT\\n")')
        check(done['status'] == 'ok' and 'ORDINARY_INPUT' in output and 'PACKAGE_PREPARE' not in output,
              'normal input bypasses AI dependency preparation')
        command, start = worker.begin('value <- (11', operation='P')
        worker.wait(lambda e: e.get('type') == 'state' and e.get('state') == 'continuation', start)
        worker.begin('+ 6)', command=command)
        done = worker.wait(lambda e: e.get('type') == 'commandFinished' and e.get('commandId') == command, start)
        output = ''.join(e.get('text', '') for e in worker.events[start:] if e['type'] == 'output')
        check(done['status'] == 'ok' and 'PACKAGE_PREPARE value <- (11 + 6)' in output,
              'AI dependency preparation waits for a complete parsed expression across continuation')
        done, output, _ = worker.execute('print(value)')
        check(done['status'] == 'ok' and '[1] 17' in output and 'PACKAGE_PREPARE' not in output,
              'AI preparation preserves the workspace and is not applied to the next ordinary command')
    finally:
        worker.close()
