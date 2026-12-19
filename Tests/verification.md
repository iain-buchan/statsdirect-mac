# Unreleased — Help menu command parity — 14 October 2026

Compared the actual Windows menu construction in `frmMain.Designer.cs` and
`LearningCommands.cs` at Windows main `76911c12`. Mac Help now has the same seven
commands: Learning, Learning Options, Contents and Index, Method Selection,
Example workbook, Check for Updates, and About StatsDirect. Labels match after
normalising Windows accelerator marks and ellipses. Mac retains the user's
requested Example workbook section **before** updates and About last; Windows
currently puts updates before the example section. Windows source was not edited.

Method Selection opens offline context 1213, the same topic as Windows. F1 and
document-toolbar context help remain available. Back/Forward stay in the Help
viewer; the existing automatic-update toggle moves to the StatsDirect app menu,
retaining its saved preference. Both native and in-window menus use this definition.

Native Help checks passed (48 PASS groups), including actual Contents/Method Selection menu actions,
worksheet-selection preservation, offline search, navigation, docking, context help
and PDF output. All 982 help files match the source manifest; all 800 aliases and
167 engine help context IDs resolve. The native Script suite also passed (65 PASS
groups), including opening the example workbook and inspecting its PEFR data.
Logs: `.build/help-menu-native.log` and `.build/help-menu-script.log`.
The Release native build passes matching-symbol and strict signature verification
(`.build/help-menu-package.log`) and is available at
`.build/help-menu/StatsDirect.app`, reusing the previously verified engine/content.
Existing AI WebView/session-sharing work is preserved. No commit, push or release.

# Unreleased — AI WebView output and session sharing — 14 October 2026

Report and Script AI now use an isolated WKWebView for their conversation output,
reusing the existing Learning renderer without changing it. Headings, tables, lists,
maths and R code render as HTML. Selection, copying, scroll position and following
new replies are preserved during streaming. Renderer termination recreates the view
from native messages and the latest partial reply, without resending a question.
The page blocks external resources, frames, media and popups; code actions use the
native conversation/message checks and Open in R still opens unexecuted code.
The HTML Copy and Open in R buttons were exercised through their real native bridge;
the rendered table, equation and R code were inspected visually.

Sharing acceptance is kept in memory across Report, Script and Learning for the
whole app session. Switching between those windows or starting a new conversation
does not reset it. Restarting the app, selecting another workbook tab, or choosing
a different workbook in the AI context picker requires fresh confirmation. Context
choices remain visible and editable, and every question is scoped to its selected
documents. Edits invalidate a question's read snapshot, not session acceptance.
Learning continues to save a context record before granting access, now recording
whether app-session acceptance was reused. No acceptance is loaded from disk.

Passed locally: native Report AI, native Script AI (64 checks plus completion),
native Learning context/consent with the real example workbook and engine, session
consent boundary/approved-set checks, and
45 report/Learning/worksheet JavaScript tests. The Report suite includes an actual
isolated WebKit renderer termination, rich HTML/math assertions, blocked external
fetches, Report-to-Script and Report-to-Learning consent reuse, selected-data resets,
and new-app consent reset. The native Script suite verifies streamed Unicode
selection/copying, reading position, keyboard routing and original-data R replay.
AI protocol traffic is synthetic and local; no live user data or AI account is used.

The Release app build passed 1,552 distribution checks, matching debug symbols and
strict ad-hoc signature verification. Build: `.build/ai-webview/StatsDirect.app`.
Logs: `.build/ai-webview-{report,script,learning,js,build}.log`.
The user's running `.build/report-ai/StatsDirect.app` was not replaced.
Windows, engine and shared report-editor sources are unchanged. These changes have
not been committed, pushed or published.

# Unreleased — Report AI dock — 14 October 2026

The later WebView/session-sharing entry supersedes the per-question confirmation
and native NSTextView behavior described in this first implementation.

The Mac Report toolbar and right-click menu now open AI assistance in the same
right dock as Script. Each report has its own conversation and draft. The existing
ChatGPT account and first-use setup are reused, with report-specific instructions
for interpreting estimates, uncertainty, assumptions and statistical methods.

Sharing starts off. Each question with report context requires confirmation; the
assistant receives a fixed, bounded snapshot of displayed report text, method IDs
and chart labels. It never receives hidden run records or chart pixels. Workbook
sharing is separate. Read-only tools provide approved context and bundled method
help; suggested R code opens for review without running. See
`Docs/Learn/TutorPrivacy.md` for exact limits and lifecycle.

Verified locally:

- Native report AI: 32 checks plus completion, including real nine-pair PEFR
  paired t/agreement output, report-specific provider instructions, method-help
  round trip, question-only privacy, consent, unshared-document exclusion, fixed
  snapshots, large/empty reports, separate conversations, Help docking, cancellation,
  keyboard/close behaviour and institutional policy.
- Existing native Script AI suite, including streaming selection/copying,
  Command-Return, full R replay and source boundaries, passed. The test now waits
  for activation before restoring composer focus, avoiding a macOS focus race.
- 19 unified report/grid toolbar checks plus completion, including narrow layouts,
  More commands, formatting selection, Find, clipboard, undo and save/export.
- 45 report/Learning/worksheet-privacy JavaScript checks and the tutor protocol,
  privacy and policy suites passed.
- Release build with engine 5.2.0 passed all 1,552 distribution regression checks;
  the final native rebuild verifies signatures and matching debug symbols.
- Native report/dock layout inspected with paired results and the agreement chart.

AI integration tests use a local synthetic protocol fixture, with no live AI
account, external question or private user report. App build:
`.build/report-ai/StatsDirect.app`. Logs: `.build/report-ai-native.log`,
`.build/report-ai-script-regression.log`, `.build/report-ai-toolbars.log`,
`.build/report-ai-protocol.log`, `.build/report-ai-js.log` and
`.build/report-ai-build.log`.

No changes to the engine pin, Windows sources or shared `Report`/`Content/Report`
editor. No commit, push or release has been made for this feature.

# Unreleased — Creole report presentation — 12 October 2026

The Mac report host now loads `Content/Mac/report.css` in the page head, using
the Windows Creole defaults: Arial 10pt, underlined titles/subtitles, the seven
semantic result colours, Courier New preformatted text, and plain left-aligned
tables with underlined headers. Instant-answer previews and the isolated HTML
importer use the same defaults. Fresh engine output retains its own title without
an extra host heading or timestamp. Inline and custom stylesheet formatting
continues to override defaults. Charts remain centred for the shared resize
gesture, with intrinsic and edited widths preserved.

The full native report suite passed all 49 check groups, covering real paired-t,
agreement, chi-square and R-generated reports, all Creole tags, Windows HTML and
legacy RTF import, HTML/PDF/DOCX, clipboard/Excel number formats, custom fonts and
borders, editing, deletion, drag/move, chart sizing, undo and Continue in R.
Independent Word-package checks verify the colours, 10pt typography and tables.
The native paired-test screenshot was inspected. The Release build passed all
1,552 distribution checks and strict signature verification.

Local build: `.build/creole-styles/StatsDirect.app`. Logs:
`.build/creole-build.log` and `.build/creole-report-checks.log`.
No changes to the engine, Windows sources or shared `Report`/`Content/Report`
editor. These changes are not yet committed or published.

# Mac 0.3.29 — follow-on analysis validation — 12 October 2026

Fixed a Mac host issue where follow-on worksheet output could lose the parent's
input range, worksheet snapshot or entered-data flag. Follow-ons now retain those
properties from the completed parent fit, including after writing output. A
worksheet or workbook selected subsequently cannot become the output destination
by accident. Entered-data analyses continue to create separate output worksheets.
The calculation engine, Windows sources and shared report editor are unchanged.

Validation passed:

- `Tests/test_form_follow_ons.py` against the released 0.3.28 engine: all 67
  follow-on operations and 21 supporting parent calculations.
- `Tests/test_follow_on.py`: suggestion inventory, inherited data, chained
  post-hoc tests, regression plots, invalid parents and released sessions.
- `bash Scripts/test-follow-on-workflow.sh Releases/0.3.28/StatsDirect.app`:
  101 native parent/follow-on paths covering every one of the 67 operations.
  Parents are calculated through the real engine using recorded fixtures;
  follow-ons are launched by their WebKit buttons and submitted through their
  rendered Mac controls. Includes one-/two-way and replicated ANOVA comparisons,
  simple/multiple/polynomial/logistic/Poisson/Cox regression, nonparametric tests,
  PCA, chained post-hoc tests and follow-ons after polynomial refitting. Checks
  active-report reuse, inherited help and worksheet output. A separate case
  switches both worksheet and workbook before Cox baseline export and verifies
  the original worksheet/range receives the output with unrelated data preserved.
- `Tests/test_follow_on_numerics.py`: Tukey critical value and pooled SD agree
  with independent R; chained Bonferroni matches direct use. Quadratic and refitted
  cubic predictions, confidence limits and prediction limits agree with R.
  Retained original and unrelated fits remain independent.
- `Tests/test_run_record.py`: 113 checks passed, including the 59 follow-ons with
  inherited R recipes, 142 inherited frames, and the four worksheet-only routes
  that correctly leave no report-step record. All 158 documented R scripts ran.
- Release build passed, including 1,552 distribution checks and matching native
  debug symbols. Local app: `.build/follow-on-app/StatsDirect.app`.

The new native suite is included in build CI and is available as the `follow-ons`
packaged-runtime workflow choice. Numerical/isolation checks are in `test.sh`.
These fixes are packaged as 0.3.29, retaining the tested 5.1.0 engine from 0.3.28.

# Mac 0.3.28 — report and Script toolbars, Open in R — 12 October 2026

Mac reports now expose Cut, Copy and Paste alongside their existing Undo/Redo
and formatting controls. The Script toolbar adds Undo, Redo, Cut, Copy and Paste;
Copy also works on selected output. Cut/Paste in read-only output cannot alter
an old selection in the script. These changes use the Mac host's existing native
clipboard and undo paths; Windows and the shared editor are unchanged.

Open in R now runs the saved script in a fresh R.app process through a private
startup profile, retaining the results, variables, editor and Quartz charts.
An existing R session and the user's startup profile are left intact. RStudio,
when installed, still opens the script in its editor, matching Windows.

The Release build, 1,552 distribution checks, native R integration, paired
workflow, script AI dock and report transfer/export suites passed. New checks
exercise the toolbar buttons, formatting/tables/SVG with undo, read-only output,
real R startup, once-only execution, quoted Unicode paths and agreement-chart
creation. The real desktop workflow using test.xlsx's nine PEFR pairs also
passed: select A/B, paired t with agreement, Run, report context-menu Continue in
R, then Open in R. R.app's console showed t = 4.925774 and the agreement limits
-10.868665 to 123.090887, with the Quartz chart visible.

This maintenance release retains 0.3.27's tested engine 5.1.0 pin at `3cc4cbc9`;
newer engine/help changes on main are outside its scope. The package copies the
tested app, changing its version, restoring the normal bundle identifier used
before side-by-side testing, and renewing its outer ad-hoc signature. Apple
Developer ID signing and notarisation remain outstanding.

# Mac 0.3.27 release verification — 11 October 2026

The tested AI-dock build at `2de31e4` is packaged as 0.3.27, retaining engine 5.1.0
at `3cc4cbc9`. Only its version and outer ad-hoc signature differ. Release preparation
fixes timing in the paired-selection and workbook-notice test fixtures, and includes
the report-toolbar/write-back fixture fixes from `3519ba3`; application, engine and
shared-editor source are unchanged.

The extracted package passed local native regression and Office-format checks, strict
signatures, matching archived symbols, all 982 Help hashes and version checks. The
complete GitHub build/regression suite and the separate macOS 15 packaged integration
suite passed. [Checksums, exact scope and run links](../Docs/Validation/Beta-0.3.27/README.md).
Apple Developer ID signing/notarisation remain outstanding.

# Verified engine and AI dock integration — 11 October 2026

The AI dock/interaction work from `3278ad2` is integrated with Mac main through `b5e0baa`.
The user authorised the verified engine update, superseding the earlier hold. The engine
is now 5.1.0 at `3cc4cbc92ab779880d7fc8f04d1a94ee47e2b620`, with 872 source/asset hashes
verified. No upstream numerical source or Windows repository file was changed. All 22
shared editor modules/bundles are byte-identical to incoming main and the released editor
pin. The 158 R recipe files and their 227-operation manifest match the engine exactly.

Continue in R retains the shared run-record writer and opens the normal Mac script tab
with the AI dock, method help and protection for subsequent edits. Incoming Find/Replace,
R-generated SVG, output-file links and Open in R remain available. The Mac-only toolbar,
editable reports and combined analysis forms are retained. Grouped history uses the same
parameter-kind mapping as the sequential host. The R integration fixture now quotes paths
without JSON's optional escaped slashes; the imported report tests exercise contextual
R toolbar actions instead of the removed top-level R menu. Native form fixtures follow
automatic data selection, preserve the Cuzick prepared-score checks, and explicitly use
the saved group-identifier layout for long data. The native control suite caught and
fixed a Mac input-resolution bug: JavaScript arrays have a `values()` iterator, which
must not be mistaken for a combined form's `values` object. List answers now stay arrays.

Completed checks on `.build/engine-ai-integration/StatsDirect.app`:

- Release build, 1,552 distribution checks, matching native debug symbols and strict deep
  ad-hoc signature verification; no compiler warnings. Bundled content matches the rebuilt
  Grid, Learn, Report, Mac and R sources.
- Full `test.sh`: all 208 menu hosts and offline links; help replay, numerical/R comparisons,
  concurrent forms and cancellation; 66 grouped workflows with matching results, active
  recorded inputs and settings; 113 run-record checks; all 227 recipe/help comparisons;
  109 JavaScript tests. Explicit nondefault confidence checks include the corrected Poisson
  and conditional-logistic 99% limits and a predictor named “Smoking status”.
- Native R integration (37 checks), AI dock/sharing (30), paired workflow (36), other analysis
  workflows (17), offline Help (41), and column selection gestures (18). Native Cuzick
  prepared scores/rejected edits, selected Woolf/Mantel–Haenszel tables and all 12 shared
  control variants also pass after the list-answer fix.
- Full native beta suite: learning/provider controls and privacy, report editing/transfer/
  deletion/undo, HTML/PDF/DOCX and legacy RTF, Windows report reopen and run records,
  relocated/changed/unavailable worksheet data, Find/Replace, million-row embedded input,
  grouped layouts, and automatic worksheet write-back/undo. Independent DOCX/clipboard
  package checks confirm styles, borders, tables, SVG/PNG sizes and Excel numeric formats.
- Excel import/export, edge cases, insertion/structural edits and compatibility; CSV/R data
  round trips and numeric formatting (46 checks); calculator engine (29 cases). Offline
  help provenance passes for 982 files, 800 aliases and 167 context mappings.

The grouped-run comparison permits only the shared processor's unused iteration, seed
and confidence defaults when a simulation control is false; active inputs and results
must still match exactly. No shared engine change was made to suppress those defaults.
AI tests use local protocol fixtures and fictional data; no live AI prompt or email was
sent. The candidate was built separately from the user's running app. This is a source
integration and local build, not a new installer release or Apple notarisation.

# Mac analysis and report interaction — 11 October 2026

Reports open as one editable area. Mac-only controls provide contextual Help and Continue in R in the toolbar and native context menu; Edit/Add text buttons, separate Report notes, engine-credit footer and visible input-history code are removed. Blank reports accept typing with undo/redo. Shared editor sources and rebuilt bundles are byte-identical to `4e9f9d10a7dbf795c28fc3dc3e5924476a3bc1d6`, the revision already released by Windows. No Windows source or engine pin was changed.

Compatible highlighted worksheet data is used automatically by the general forms. Engine parameter groups share Run, with conditional previews, original validation and saved confidence defaults. Dedicated weight/role selections remain separate; over-wide selections are not cropped. All 207 commands open and 66 grouped cases match sequential numeric/frame output. The complete `test.sh` suite (including 107 JavaScript tests), native analysis/paired/R suites, report editing/clipboard/export/import suite and Word package checks passed. Release build, TypeScript and signature/debug-symbol checks passed. [Implementation and release-boundary note](../Docs/mac-interaction-update-2026-10-11.md).

# Paired t-test click parity with Windows — 11 October 2026

Selecting the measurement columns and choosing Analysis → Parametric → Paired t now opens one form with the selected column names/range, an Agreement analysis checkbox and Run. The optional Change data button reveals the existing data-entry and group-layout controls. Both answers still pass through the original engine's validation; the saved confidence default is used without a separate step. One differences column disables agreement, and a selection wider than two columns is not silently cropped.

`Scripts/test-paired-workflow.sh` passed 35 native integration assertions through the actual worksheet, Parametric menu, WebKit message bridge, engine and active report. Checks include a single heading drag followed by checkbox/Run, the nine PEFR pairs (despite an unrelated longer column), the Windows mean and 95% confidence limits, all nine SVG markers, unchecked agreement, one differences column, optional data changes, cancellation, a saved 99% confidence level and the explicit-confidence preference. All 72 grid model tests, TypeScript checking, regenerated bundle and app signature verification passed. The suite is included in CI. The calculation engine and its pin were unchanged.

The updated local app was opened on its bundled test.xlsx PEFR selection; the selected rows 2–10, Agreement checkbox and Run were also verified visually. The source changes are not yet committed or published.

# Dragging to select worksheet columns — 11 October 2026

Column headings now support dragging to select adjacent whole columns, with horizontal edge scrolling. Shift/Command clicks, cell rectangles and edge resizing retain their existing behavior. Selection uses compact column ranges, including on sparse worksheets with Excel's maximum dimensions. Worksheet changes, mouse release, loss of focus and Escape cancel the drag.

Validation: all 72 grid model tests and the TypeScript check passed. `Scripts/test-grid-selection.sh` passed 18 assertions in actual WKWebView: both drag directions, starting on selected headings, clipboard column order, modifier clicks, cell selection, release outside the grid, focus loss, resizing, edge scrolling, pre-scrolled sheets, worksheet reload and Excel dimensions. The suite is included in CI. Desktop automation only clicked at the drag start for both the new column gesture and the existing cell gesture, so a physical-mouse check remains. Removed an obsolete width-reset call when switching worksheet tabs; widths already belong to their worksheet's column objects.
# Run record and R scripts from the engine — 11 October 2026

The record of a run and the R script written from it are the engine's own (`RunRecord`, `OperationRun`, `RScriptWriter`, `RRecipes` in the pinned Windows source, compiled into the Mac headless engine), so the record's fields, hashes and the script's text are the same as on Windows by construction. The Mac supplies what the engine cannot know: `OperationHost` adds the source Document's workbook name and saved path to a worksheet frame's answer (`worksheet.workbook`/`workbookPath`; the tutor's `TutorTools.frame` does the same), from which `HostParameters.ReadFrame` attaches `WorksheetOrigin` to the frame's variables; the completed snapshot carries the record as `record` (JSON text) and `recipe` (whether `Content/R/analysis-recipes.json` covers the operation), which `ReportEntry` keeps and `data-r` and the context menu (Continue in R / Open Data and Settings in R) follow. Continue in R (`Sources/ReportRHost.swift`, `Sources/RunRecordR.swift`) reads the columns a record points to and does not hold — from the open grid showing the workbook (by path, then by name) through `columnValues` with the cells' kinds, else from the file through the engine's workbook open and the typed snapshots, else it passes the Windows FrameReader's reason — and asks the engine's `statsdirect_r_script` entry for the script, which re-reads the texts under the recorded acquisition mode so unchanged cells give no NOTE and a changed cell exactly one; the text opens in a new R pane with the Windows status lines. A saved HTML report carries `<meta name="statsdirect-report-format" content="1">` and the `statsdirect-report-data` block (each result's id, title, operation, help and record, the engine's text verbatim, `<` escaped) as the Windows report writes it; reopening converts each saved result on its own (the page with only that result's block, or the block's markup for a Windows-saved report), validates the records (version 1, an operation name, columns 1…16,384, rows 1…1,048,576, 16-hex hashes, bounded text, no control character in any string or key — the writer puts the title, file, sheet, column titles and parameter names into the script's comment lines as they are, so a line feed would leave R to run — and ISO 8601 `run` and `source.modified` times) and restores them, so Continue in R works after reopening; a live record holding a control character (a worksheet title typed with a line break) is not written as a script either, until the shared writer neutralises them (raised with Windows). A frame pointing at more than 2,000,000 cells (its distinct columns over the rows they span), or taking the record's frames past 5,000,000, is left unread with the reason rather than asked of the grid or the engine. A closed workbook whose formula cells have no saved results (this program's own streaming save leaves formulas so, for Excel to recalculate) is reported as unreadable, as the grid refuses to analyse such cells, instead of being hashed as blanks and noted as changed. The saved page's metadata block carries each result's `html` as its block's markup in the exported page, with the presentation resolved, as the Windows report saves each `.report-body` and rebuilds the result from it. The Distributions form records the calculator's boxes as Windows does (`ctlPDF.Fill`): every shown box as an input under the calculator's names with the number the box shows (a probability to 15 decimal places), the report line its only output, so the record and the script are the Windows text; the forward fixtures and the normality checks take the tails from the report line. Save As of a workbook renames the Document (name, path, title) and asks the grid to follow (`renameWorkbook`). The Swift record builder and script generator (`RunRecord.swift`, `RScriptGenerator.swift`, their unit test and driver, `test_r_scripts.py`) are gone.

Checks: `Tests/test_run_record.py` (in `test.sh`, through `Tests/operation-driver` and `Tests/engine-driver`, mirroring tests/RScript on Windows check for check): the pointer record of a TPaired run from the example workbook (file, path, modified, prompt order and kinds, mode, columns, rows [1, 21] with the title row, hashes as defined, no values on a pointer, the settings and results, the kept data), rows [3, 22] without a title, an unsaved workbook, an entered frame, the 5,000-value threshold, a long layout as entered, a 2 by 2 table, a distribution calculation's boxes (value, lower, upper and two_sided to the 15 decimal places the boxes show, asked, and the report line as the only result); the script entry: the recipe's head and vectors, run in R against the engine's t, P and interval, the record's own title, no Data line for entered data, the re-read with no NOTE and with exactly one NOTE after one changed cell, the unreadable and mismatched cases, the matrix with its dimnames named by what the dialog's rows and columns stand for and R's chi-square against the engine's, a record without a recipe, malformed requests, the normal distribution's tails; that `Content/R` holds the pinned engine's 134 recipes and 142-operation manifest unchanged beside `session.R` and `data-files.R`, and that every setting and kind of data a recipe takes is what its operation asks for (Windows's `CheckRecipes`). Then the recipes against the help (Windows's `Recipes.cs`): for each of the 142 operations the record a run on the help's example would leave (`Tests/RScriptExamples`, the same files as Windows's `tests/RScript/examples`) goes through `statsdirect_r_script`, the text is compared line by line with an independent Python rendering of `RScriptWriter.cs`'s rules (head, column lines with by-name and list bindings, matrix, table with dimnames, settings, body; numbers in C# round-trip form), run in R and its figures compared with the help's own script: 142 of 142 agree. The same example inputs are then run through the engine as entered frames (139 operations; the three follow-ons start from a parent result): 120 leave a record at their report step (the 18 random number generators and the worksheet-only summary have no report step, and the quick summary reports through its builtin, so those leave none, as on Windows), each checked against the definition (entered columns with the example's values, the settings as proportions, a typed 2 by 2 with its counts and what its rows and columns stand for, scalar results), its script rendered by the engine and compared line by line with the writer's rules (120 of 120), run in R and compared with the help: 113 of 120 agree, the seven differences being the dialog's rather than the writer's (`Crosstabs`'s recipe takes `ci`, asked only with Monte Carlo; the Mac's rank correlation calculators have no statistic box; `LogRank`'s group identifier is recorded as text labels; `MiscRelRisk`'s help labels carry digits; `SizePaired`/`SizeUnPaired` write `sd` back as a result) and listed in the test so a change in either direction is noticed. The 15 inverse records of the Distributions calculator (`Inverse.cs`) print figures the help's scripts print. The native report-export suite (`Scripts/test-report-export.sh`, also run by `Tests/run_beta_feedback.py`) runs real TPaired and Chi2by2 engine sessions, takes the record and recipe flag from their output and carries the entries through the pane, HTML (with the metadata block), PDF, DOCX, the clipboard and reopening; its new `runRecords` stage drives the real TPaired form on the example workbook's Parametric sheet (the record's source file, path, sheet, columns 1 and 2, rows [1, 10], each hash the SHA-256 of the grid's texts; `data-r="recipe"`), Continue in R opening the pane with the script headed `# Paired Student t test, from StatsDirect, `, a 2 × 2,600 worksheet typed in and run over the threshold (read back from the open grid with no NOTE, exactly one NOTE for the one column edited through `setCellText`, none after undo), Save As through `saveExcel(_:to:)` (the Document, its path, the grid's name and the next record's `source.modified`), the closed grid (the saved file read through the engine with its snapshots cleaned up; the unsaved record and a record pointing at `/no/such/renamed.xlsx` reported as not found with the Windows status line), the context and R menus for results with and without a recipe, and `Tests/Fixtures/Reports/windows-report.html` (the Windows shape: `helpContextId`, no `helpPath`) reopening with its valid record kept verbatim and Continue in R working from its kept values, the invalid record (version 2, a 17-character hash, column 0) dropped with an import note; records refused for a control character in a title, a key, a column title, a value or a file name, or for a run or modification time that is not a timestamp (timestamps with and without a fraction, in Z or with an offset accepted), and a live record with a line feed in its title refused Continue in R with the status line; a record pointing at 500 whole columns (and five frames of one whole column, the fifth past the bound) left unread with the reason and its script still opening; and `Tests/Fixtures/Excel/formula-column.xlsx` (2,600 rows, column y formulas with saved results, written by `Tests/make-formula-workbook.py`) run through the form, read back from the open grid, saved in place unedited (a copy of the workbook as opened, with its saved results), then edited outside the run's columns and saved in place through the streaming patcher (its worksheet extension list routes it there), the grid closed and Continue in R reporting the file unreadable because its formula cells have no saved results, with no NOTE. The export stage checks that each result's `html` in the metadata block equals its exported block's inner markup with the presentation resolved. `Tests/test_distribution_menu.py` checks, for each of its 1,133 completed calculator cases, that the record holds exactly the boxes the Windows calculator records for that distribution, each within one unit of the last place the box shows of the mirrored rounding (5,519 boxes); `Tests/test_run_record.py`'s real runs of the rank correlation calculators now print the help's figures, since the score is recorded as `df2`. Windows's `Stop` check (`RController.RunScriptCapturingOutput`) has no Mac counterpart; the RPane's stop is covered by `Tests/r-pane-driver.swift`. The engine submodule is at Windows main `b46f5f04` (the writer's by-name bindings for the 142 recipes; the LOESS chart square since `40dd1e1d`), the published engine rebuilt from it with the 1,552 distribution regression checks passing.

# One editable report region — 11 October 2026

On Iain's instruction (relayed by the Windows session, which shares the editor): the report is one contenteditable region with results as identified blocks (`article.report-entry[data-result-id]`, with `data-help` and `data-r` for the host's menus); no help, width, Fit or notes controls sit in the report; the selection, formatting, deletion, clipboard and drag cross result boundaries; Clear formatting clears the paragraph at a caret or every block a selection touches, keeping headings and passing over charts; the toolbar shows a chart's width and Fit while one is selected and the Mac's context menu offers Method Help, Continue in R, Select Result, Select All Results, Fit Chart to Width and Chart Width…. Edits are attributed to blocks by comparing each block with its last reported markup; content WebKit lifts out of a block or splits off returns to its block (`Report/editor.mjs` absorbStrays). The editor also carries the hooks the Windows host needs (`extend`, `reveal`, `selectResult`, `selectAll`, `contextTarget`, `clampSelection`, `start({post})`, platform key labels), and the Office clipboard no longer adds line breaks after a picture. Verified by the native report suite (`Scripts/test-report-export.sh`): the new `singleRegion` checks plus the existing editing, sizing (now through the toolbar and the context menu's commands), transfer, deletion (earlier notes carried into the result), legacy, semantic-container, stylesheet and presentation checks.

# R charts as SVG — 10 October 2026

On Iain's decision that every chart in a report is a vector picture, the engine (Windows main `41518ad6`) draws its R charts with R's svg device and carries them as `ReportVectorPicture`, inlined by the HTML renderer. The Mac pins that commit (867 files). Its R host substitutes the svglite package for R's svg device, since CRAN's R for the Mac needs XQuartz for its own, and its copy of the results parser reads the .svg file by the same rules as Windows (markup from the svg element on; size from width and height in points, or the viewBox; either quote style). `Tests/test_r_operations.py` checks the LOESS chart arrives inline at 432 by 288 points with its points, fit and band; the native report-export driver carries it through the pane, HTML, PDF, DOCX and the clipboard, and the Word-package check finds it at 576 by 384 beside the resized engine chart.

# Engine 5.1.0 — 10 October 2026

The engine submodule moves to Windows main `44203cc8` (StatsDirect 5.1.0: HTML reports with WebView2 editing, dockable help and the calculator on Windows; the RTF and EMF renderers removed). The Mac now uses the engine's `ReportPicture` for R charts and shows the R script as text, as Windows does, so `ReportFragments.cs` and the Mac copy of `Nonparametric.cs` are gone; the manifest records 866 files. The chart's size in the report comes from the PNG's recorded resolution. Build, `test.sh` and the native WebKit driver suite pass on this build.

# LOESS curve fitting through R on the Mac — 9 October 2026

The engine's R script steps now run on the Mac: `FullEngine/RController.cs` finds Rscript, runs each operation's script in its own folder under Application Support, shims the Windows metafile device to R's quartz PNG device and returns the chart and the script to the HTML report as fragments (`ReportFragments.cs`). LOESS curve fitting is enabled in the analysis menu; method comparison regression stays deferred until its `mcr` package path is verified. `Tests/test_r_operations.py` (in `test.sh`) checks the help example's four printed figures and the fits and standard errors written back against R called directly on the same data, rows with missing values, two predictors, an error inside R, R not installed and cancelling while R runs. The help replay baseline includes the LOESS page; the menu test counts 207 input hosts and one R deferral.

# Advanced Excel structural edits — 9 October 2026

See [0.3.24 validation](../Docs/Validation/Beta-0.3.24/README.md) for feature coverage, Excel checks and the remaining genuine structural constraints. This replaces the earlier blanket exclusions for tables, merges, pivots, slicers, controls and worksheet extensions.

# Extended Mac validation — 9 October 2026

See [0.3.23 validation](../Docs/Validation/Beta-0.3.23/README.md) for the latest checks, host fixes, native Office results, fresh-profile boundaries and remaining limits. The historical entries below describe earlier builds.

# Two-dimensional grouping and tutor privacy — 8 October 2026

Integrated GitHub main `871e6ee` and independently checked nested and replicated two-way
ANOVA in long and wide layouts. Found a valid nested design rejected when parent groups
had distinct subgroup labels: global subgroup positions introduced null holes. The Mac
host now compacts subgroups within each parent. Nested ANOVA and its means follow-on match
the wide-layout reports, including this case. R snapshots preserve numeric-looking group
labels as text, and entered/lesson data can return to separate-column layout without
filling a throwaway table. No upstream engine source or submodule pin changed.

Tutor safeguards now implemented:

- Every Learning window starts in Lessons only, ignoring old sharing preferences.
- Choosing one document limits access to that document; all-open-document sharing is explicit.
- A native, unchecked confirmation is required for each question using document context,
  before names, headings or contents can be sent. It lists the documents and asks the learner
  to confirm they contain no person identifiers. Cancellation sends nothing; Lessons Only
  continues without new document context.
- Confirmation, timestamp, question ID, statement and document revisions are written to the
  local learning record before access is granted, and retained in review/export formats.
  Unavailable record storage prevents access. Closed/new documents and changed worksheets
  cannot silently enter the confirmed scope.
- Likely identifier headings are withheld from metadata and their columns cannot be read,
  including reads beyond the 128-column metadata preview. This is a conservative backstop,
  not anonymisation; previously shared conversation content is not removed by Lessons only.
- `DisableOnlineTutor` prevents connection startup, sign-in, questions and tool access. A
  detected policy change stops an active connection/reply. Local learning and practice remain
  available. See [deployment and limits](../Docs/Learn/TutorPrivacy.md); an enforced deployment
  requires forced macOS managed preferences, not an ordinary user-editable defaults entry.

Verification: `./build.sh` (including 1,552 distribution checks), the complete `./test.sh`
engine/R regression suite, all 82 JavaScript tests, Swift application compilation with
`-warnings-as-errors`, local mock tutor protocol tests, and the policy startup/in-flight
cancellation test passed. The native WKWebView suite passed confirmation and record tests,
fail-closed checks, offline UI under policy, provider-course requests with no document
metadata in lessons-only mode, nested grouping/fallback/R labels, report exports and clipboard,
10,000 × 10 worksheet paste, 1,048,576-row entered summary, and 500,001 × 2 prefill.

No live AI requests, Keychain authentication, email or release publication were part of
these checks. Engine remains 5.0.14 (`b10edfefa54b`). The local app is rebuilt; a new
versioned installer has not been published. Grouped-covariance identifier input, Apple
Developer ID signing/notarisation and CI remain separate outstanding work. Heading checks
and self-confirmation do not establish institutional approval for patient-level data.

Focused checks: `python3 Tests/run_beta_feedback.py --privacy-only` and `--groups-only`.
Run the standalone policy fixture with:

```sh
swiftc -warnings-as-errors Sources/ChatGPTTutor.swift Tests/tutor-policy-driver.swift -o .build/tutor-policy-test
.build/tutor-policy-test
```

# Groups by identifier handover — 8 October 2026

Incorporated `ab9a6c1` from GitHub main (handover 2), retaining the typed entry tables and
Excel actor-isolation fix. Independent checks found and fixed four integration defects:

- Balanced treatment/block totals could conceal duplicate combinations. Two-way ANOVA and
  Friedman then overwrote observations and analysed only the surviving complete blocks.
  The Mac host now rejects duplicate combinations, including explicitly missing observations.
  The pinned Windows selection code uses the same assignment pattern; the upstream core
  remains unchanged and this validation is in the Mac host.
- The first layout switch could save only `selectGroupsByIdentifier`, causing subsequent
  analyses to fail on missing preference keys. Saved keys now overlay the existing defaults;
  the default CI remains 95% and complete Analysis Options forms are still validated.
- Rejecting a long-data answer reset a custom row range to the worksheet selection. A native
  reproduction changed rows 2–5 to 1–12. Retries now retain the submitted range.
- Declining the unequal-group warning replaced the saved data answer with a Boolean. Answers
  are now restored by parameter, preserving the original roles and range for correction.

The complete engine/R regression suite and all 79 JavaScript tests passed. Native WKWebView
checks cover role selection, rejected and corrected ranges, first-use preference persistence,
ANOVA history and its R script, and declining the unequal-group warning. The existing native
workbook, tutor (mock), report/export, clipboard and million-row entry tests also passed.
`./build.sh`, 1,552 distribution checks, Swift with `-warnings-as-errors`, and the rebuilt
app's deep, strict local signature check passed. Engine pin: 5.0.14, `b10edfefa54b`.
Run `python3 Tests/run_beta_feedback.py --groups-only` for the focused native checks.

Remaining handover items: long-format acquisition for two-dimensional and grouped covariance
frames; tutor-sharing controls and recorded consent; institution-level tutor policy; Apple
Developer signing/notarisation and release CI. The existing tutor already explains what Send
shares, says “Avoid identifiers”, and offers “Lessons only”; it does not record the proposed
per-worksheet confirmation. Account-side contractual, training and residency claims in the
handover are not established by inspecting this code. No tutor-sharing policy, upstream
calculation source or published installer version changed in this integration.

# Embedded entry tables and Excel host — 8 October 2026

The general analysis entry forms now use the typed worksheet store, without a one-million-cell
limit. Large selected rectangles load through the existing column bridge when the form needs
them. Excel dimensions and method-specific restrictions remain; the separate exact r × c
prototype retains its existing 2,500-cell restriction. The calculation engine remains 5.0.14.

Verified locally:

- Full engine/R regression suite, all 77 JavaScript tests and the selected 2 × 2 table → engine
  comparison against R passed. Entry tests include 1,048,576 × 2 populated cells, 16,384 columns,
  exact quoted text, blank-column removal, and overflow rejection without partial writes.
- Native WKWebView integration pasted 1,048,576 alternating 1/3 observations into the actual
  univariate summary form: n = 1,048,576, mean = 2, sum = 2,097,152. A highlighted 500,001 × 2
  rectangle also prefilled through the application bridge. Existing workbook, tutor, report,
  export and clipboard checks passed using the mock tutor.
- The Excel queue's stateless FFI helper is explicitly nonisolated. Swift compilation with
  `-warnings-as-errors`, the complete app rebuild (including 1,552 distribution checks),
  and deep, strict local signature verification passed.

The rebuilt local app contains these changes. This verification does not create a new release
or change the published installer version.

# Mac beta feedback fixes — 6 October 2026

Local build 0.3.17 includes the enriched learning library and fixes described in [the feedback validation record](../Docs/Validation/Beta-0.3.17/README.md). The full engine/R regression suite and 63 JavaScript tests passed. Native checks verified options, course flows, safe Markdown/math/R rendering, per-lesson conversations, report editing, clipboard tables and all learning/report export formats. A live ChatGPT session read nine PEFR pairs from the native worksheet, ran the unchanged engine, produced an SVG agreement chart and streamed the correct result with equivalent R.

The engine remains pinned to 5.0.14. The .NET build path passed; Docker scripts were syntax checked but Docker is unavailable on this Mac. No assessment email was sent. This entry describes local verification, not a published GitHub release.

# Simplified Learning Options — 1 October 2026

Mac 0.3.16 uses two main form sections, adds statistical skill level and assessment type, groups course-pack controls with the training provider, and removes the learner web-resource list. Optional preferences and provider conditions remain expandable. Existing records, custom recipients and immutable submissions are retained. The default assessment email is support@statisticalhelp.org.

All 19 learning tests, the native provider/tutor-context workflow and Swift compatibility checks passed. Native visual inspection confirmed the new layout and CPD selector. Retired web caches are preserved but excluded from new tutor requests. No live AI assessment or email submission was made. The extracted release is locally signed and retains byte-identical core 5.0.14 engine files; numerical suites were not repeated. See [validation](../Docs/Validation/Learning-0.3.16/README.md).

# Provider courses and learning resources — 30 September 2026

Mac 0.3.15 adds a configurable learning URL list, provider course packs, practical submissions, report/R text evidence, provider-addressed review drafts and returned assessment records. The six starter links cover OpenLearn, CDC, Penn State, OpenIntro and Hernán/Robins. A three-lesson provider example and author/response templates are included. See the [feature validation](../Docs/Validation/Learning-0.3.15/README.md) and [author guide](../Docs/Learn/CoursePack/README.md).

Seventeen learning tests, native resource/parser tests, real downloads of all six pages and both linked PDFs, provider WKWebView integration, existing workspace integration and the normal engine build checks passed. The native tutor request was verified with a local protocol fixture; no live AI reply or assessment email was sent. Native UI inspection confirmed the source list, and the packaged app successfully loaded all six pages. The engine stays at 5.0.14.

The release ZIP contains the verified 0.3.15 bundle, with matching tested executable, engine and content. Deep, strict local signature verification passed after extraction. ZIP size: 153759575 bytes; SHA-256: `2e24566a89bb8b8d8ffadc9d412591ce553dd3bc77e1efda8b605cdb171521c5`. This remains an ad-hoc-signed, non-notarised Apple Silicon beta. Provider review, not StatsDirect, determines any CPD award.

# Published Mac update — 26 September 2026

Published [v0.3.10](https://github.com/iain-buchan/statsdirect-mac/releases/tag/v0.3.10), targeting commit `36bc277e5b9f0500e859e83ef7c3c5fa12f68c3f`, with the Apple Silicon application ZIP and SHA256SUMS.txt. Both assets were uploaded and verified before the draft was made public and latest. The ZIP is 153,314,538 bytes; SHA-256 `7484d55956fc7b8cda5d3f63abaf28339e221ee404ec1571a2db3f3e5739cd48`, also confirmed by GitHub asset metadata. Archive integrity and the extracted app’s deep, strict local signature verification passed. The release notes identify its ad-hoc signing/notarisation limitation and manual installation.

The real public update endpoint and website latest-release redirect both resolve to v0.3.10. Existing update-service tests passed. An isolated copy of the actual 0.3.9 app displayed “StatsDirect v0.3.10 is available” both automatically and when selecting Help → Check for Updates; its dialog correctly stated “You are using 0.3.9.” No updater code change was required: prior source pushes had not created a GitHub release.

# Example workbook menu — 26 September 2026

Mac build 0.3.10 replaces Help → Examples → StatsDirect Example Workbook with the direct Help → Example workbook command. Native UI verification in an isolated app confirmed the shortened entry and that selecting it opens test.xlsx with all 11 worksheets. The shared menu definition also supplies the macOS menu bar. Swift compilation and deep, strict signature verification passed for both packaged app paths. The calculation engine and workbook are unchanged.

# Teaching content audit — 26 September 2026

Mac build 0.3.9 incorporates the [educational-content audit](../Docs/Learn/CONTENT-AUDIT-2026-09-26.md): all seven lessons, 30 fixed questions, both tutor policies, the sample course pack, archived teaching content and R handoff explanations. Fourteen question wordings were revised; all answer keys remain unchanged.

The 16 learning/history/archive tests passed, including seven executed R examples and plots, independent numerical choices, preserved historical scoring and correct lesson attribution. All seven lesson workflows were exercised through the unchanged engine. All 37 generated-R operation fixtures and the existing data/setting handoff cases passed. Swift compilation, 0.3.9 packaging and strict local signature verification passed. Native UI checks in an isolated app confirmed the paired question and risk/NNT corrections without replacing the user’s open documents. The 5.0.8 engine binary is unchanged.

# Windows 5.0.8 core validation and Mac integration — 25 September 2026

The accepted core is `dcc2af8f0ec55d736a98acac029297510195e2df` (5.0.8). Before accepting it, the unchanged Windows numerical files were compiled independently of the Mac host and compared with 5.0.7 and R 4.6.1. The candidate completed 4,902 cases without a fault or timeout. All 322 candidate/R discrepancies passed independent high-precision checks under the documented tolerances; ten representative cases were repeated at 100 digits. The 400 ordinary seeded cases agree with R in both versions. Full inputs, raw outputs, source hashes, criteria and limitations are retained in the [numerical audit](../Docs/Validation/Core-5.0.8/README.md).

The Mac build imports all five new beta/special-function source files without modifying numerical algorithms. It verifies 879 source/asset hashes. The Mac distribution forms now request both tails directly from the new APIs; their old subtraction lost a t lower tail of 5e-41 as zero. Windows-only installer changes remain outside the Mac host. Existing platform copies, operation definitions, menus, workbook and imported help did not change in this core revision.

Validation passed:

- The upstream distribution suite: 1,552 checks, now included in normal builds.
- Original operation fixtures; paired analysis and SVG agreement geometry; all 224 menu commands and 206 enabled entry points; 47 analysis/calculator and 74 Data/Graphics cases; 14 R comparisons.
- Six interleaved forms, cancellation/validation and the complete saved-confidence/defaults suite.
- Existing normality/extreme-scale checks, plus new tiny t/F/chi-square tails, seven worksheet expressions using the updated SDMath functions, and the corrected 99.8% rate-ratio interval through the real report path. Reference calculations use stable R identities/forward-tail inversion where direct R quantiles are inaccurate.
- Dedicated chi-square tests, including independent R calculations, simulation and cancellation; all generated R-script checks and numerical comparisons.
- Full Swift build and package; strict local code-signature verification; packaged engine DLL and version metadata match the tested build byte-for-byte.
- Native About displays **StatsDirect 5.0.8**. Selecting Student's t from the menu opens its input form immediately. Entering t = −1e20 and 2 df produces a separate report showing lower tail `4.99999999999998E-41` and two-sided P `9.99999999999996E-41`, with the 5.0.8 footer and help/R links.

This remains a locally signed development build. The earlier help-suite and unsupported R-operation limitations below are unchanged; this does not certify every statistical procedure or Windows UI feature.

# Upstream refresh — 25 September 2026

The Mac build now uses Windows StatsDirect **5.0.7**, pinned to `c956b122c9b77683f58c4d10c221390183968cd3`, and statisticalhelp `d02543897aac61eb0a98e2c708628655c9e48072`. All 874 recorded engine source/asset hashes and 978 imported help-file hashes were verified. The bundled example workbook is byte-identical to the upstream workbook. The menu/help catalogue was regenerated; corrected operation titles are included.

The two changed Mac platform copies were reconciled with upstream: permutation-count formatting in Nonparametric and the zero-range axis message. The Mac distribution host also adopts the Windows normal-tail fix and the Kendall minimum of two observations. Numerical algorithms remain in the pinned upstream engine. About and report footers now read the imported version metadata.

Checks completed successfully:

- Full engine build and the original two populated operation tests (26 expected outputs; one empty test skipped).
- All 224 menu commands, 208 help links and 206 enabled input hosts; the two pre-existing R-dependent deferrals remain explicit.
- 47 completed analysis/calculator cases, 74 Data/Graphics cases and 14 independent R numerical comparisons.
- Paired-test output, original SVG agreement geometry, dedicated chi-square calculations against R, custom scores, seeded simulation, validation and cancellation.
- Six interleaved forms and the complete Analysis Options/default-confidence suite.
- New 5.0.7 regression checks: normality statistics under scaling by 1e300 and 1e-300 and translation by 1e12; Shapiro-Wilk against R; constant/two-value sample messages; tiny normal/F/Poisson tails against R; signed Kendall tau and the minimum sample size.
- All Mac-generated R-script checks and engine comparisons.
- Updated workbook round trip: 11 sheets, 14,363 populated cells, 22 formulas, cached results, types and styles; formula-input recalculation and invalid-file handling.
- Swift compilation; native About shows 5.0.7; the bundled workbook opens; the paired example runs with automatic 95% confidence and produces the expected report and SVG agreement chart. Its help link opens the refreshed offline topic, and the new R-code section expands correctly.
- Final app packaged with the rebuilt engine and content, verified byte-for-byte against the source build; local ad-hoc code signing and strict signature verification passed. This is still a development build, not a notarized installer.

The help repository's separate `RCode/check-rcode.R` suite passed **132 of 135** examples on the installed R. Three upstream reference checks remain unresolved; the imported help was kept unchanged:

- `agreement/mcr`: the optional `mcr` package is not installed, so this script could not run.
- `basic_descriptive_statistics/univariate_summary`: R prints the sum as `29985.239999999991`, while the literal expected fragment is `29985.24`.
- `regression_and_correlation/multiple_linear`: the Longley intercept and year coefficient differ in the final printed digit (`-3482258.63459583` versus `-3482258.63459582`, and `1829.15146461356` versus `1829.15146461355`).

At extreme numeric scales or very large offsets, normality statistics complete correctly but the existing chart axis renderer can report that the chart cannot be drawn. These tests do not claim complete Windows UI parity or coverage of every statistical procedure. The active user session was preserved; reopening the packaged app loads the updated engine.

# Verification — full headless engine, 23 September 2026

The updated application was built, launched and exercised on this Apple Silicon Mac. Code-signature verification passed for the local app bundle.

## Full engine

- Compiles the complete numerical/Builtins calculation source with the platform exclusions documented in FullEngine/README.md.
- Loads 284 original operation definitions.
- Original unmodified OperationsTester: paired t test passes all 15 specified outputs, exact sign passes all 11; one empty test is skipped. This checkout has no other populated operation tests.
- All 871 vendored source and asset files match the hashes recorded from upstream commit c56f888bd95604f9d656e90ad0236493a96f2ae7.
- The original C#/VB script engine compiles the paired operation's expression during execution.

## Application bridge

Tests/test_engine.py invokes a native test driver that loads the same hostfxr library and managed engine as the app. The driver avoids Apple's protected system Python process, which cannot host CoreCLR on this Mac.

- The live operation output agrees with all ten numerical fixture values and the formatted power.
- The engine's original HTML renderer produces the title, mean, confidence limits, P value and power expected in the help example.
- Swapping before/after reverses the mean, confidence interval and t statistic while preserving two-sided P.
- Doubling units doubles location/spread outputs while preserving t/P.
- Incomplete pairs are removed pairwise.
- Constant differences, insufficient usable pairs and invalid confidence levels fail explicitly.
- Editing the data changes the calculated report.

## Native UI

Using the application's native menu, Analysis → Parametric methods → Paired t test — PEFR example created Report 1. It displayed the original engine HTML: mean 56.111111, CI 29.842662 to 82.37956, t 4.925774, two-sided P 0.0012 at the engine's display precision, and power 98.98%.

Method help opened the original paired t topic in a separate tab, retaining the data and report tabs. Editing the first before value from 312 to 332 and pressing ⌘T created Report 2 with mean 58.333333, t 5.556956 and power 99.78%. Returning to Report 1 confirmed its original values were unchanged. The data value was restored to 312, and Report 1 was left selected.

## Limits

This verifies the paired viewer path and the two populated upstream tests. It does not establish coverage of every built procedure. Full chart rendering, external R integration, Office/RTF export, printing fidelity and notarization are not verified by this update. The optional agreement outputs are checked by the upstream paired test, but agreement rendering is off in the viewer.


## R tab update

Built the native R pane and tested it with the installed R 4.6.1. File → New R Tab (⌘R) started an R session alongside data and help tabs. Running the prefilled script produced paired t = 4.9258, df = 8, P = 0.001156 and mean difference 56.11111. Additional ANOVA code entered by the user also ran in that tab.

An isolated instance of the same RPane implementation verified that a variable assigned before a deliberate R error remained available in the next run; the error was displayed and the session returned to Ready. Stop / Reset terminated a script sleeping for 60 seconds. The next run started a fresh process and confirmed the old variable was absent. The corrected layout was visually inspected in that isolated instance so the user's active script and session were not interrupted.

The first R build is running in the user's current session. The final layout and contextual Save Script label are installed for the next app launch. The full calculation engine was unchanged by this update.


## Window frame controls

Added explicit titlebar Close, Minimise, Resize / Restore and Move controls using native AppKit window operations. An isolated window using the same frame-control implementation was visually inspected. Resize enlarged the window and restored its prior size; the Close control closed the test window. The move control uses AppKit's window-drag API, and custom sizing remains available by dragging the native window edges. The main viewer retains its miniaturizable window style. Closing the main window also checks for unsaved/running R work.

The on-disk executable was replaced atomically and re-signed, preserving the running user's R process and unsaved script. The final frame controls appear on the next launch.


## R launcher tab

Added a permanent “+ R session” tab. A separate copy of the full application verified that clicking it created R Session 1, a second click created R Session 2 while retaining Session 1, and closing a session left the launcher available. The final layout was visually checked with the toolbar and tab strip fixed at the top. The launcher is not counted as an open document. No changes were made to the user's active R session.


## Glide data-grid update

Glide Data Grid 6.0.3 is bundled locally with React 18. The TypeScript check and four data-store tests pass: rectangular paste with growth and atomic undo/redo, quoted clipboard text and numeric validation, CSV quoting, and selected-range extraction. The original operation tests and the native bridge tests still pass; an additional native test confirms arbitrary selected column names reach the engine's HTML report with unchanged numeric results.

A separate copy of the full Mac app displayed the real Glide canvas and accessible grid cells in its own tab. Live editing and analysis were observed in that window: the ninth before value changed from 290 to 333, and a new report displayed mean 60.888889, t 4.874386, and the input snapshot containing 333. An earlier report remained open in a separate tab. The user's open test window and its data were preserved. Native CSV-dialog and Office-specific clipboard behavior have not yet received a full manual verification pass.

This is not a million-row performance result. The store is sparse and text-backed, with numerical validation on analysis; typed column storage, Excel file import and benchmarking remain.


## Excel workbook update

Added native `.xlsx` Open/Save and a separate worksheet selector inside each imported grid tab, using ClosedXML 0.105.1 in the existing in-process .NET host. The bundled use case is upstream `StatsDirectUI/Assets/Data/test.xlsx` (the repository has no `text.xlsx`). Its unmodified source hash and revision are in Content/Examples/README.md.

The native C ABI test opens the actual workbook, imports its 11 sheets into the actual JavaScript workbook model, changes Parametric!A2 from 312 to 332, exports, and independently reads the result. All 14,355 populated cells, 22 formula expressions, cached formula results, worksheet names/visibility, cell types, number formats, fonts, fills, borders and alignment compare with the source, except the intended value change. A separate change to Graphics!T2 refreshes both dependent arithmetic results while retaining their formulas. Typed-export cases cover numerical values, dates, booleans, text identifiers with leading zeros, blanks and literal text beginning with an equals sign. Attempts to overwrite formula cells fail without changing the destination. Corrupt input and released workbook handles fail explicitly.

Eight JavaScript store/workbook tests and the TypeScript check pass. The existing engine fixtures and native paired-test regression tests still pass. Swift compilation and app signature verification passed.

In the isolated Mac test application, Open test.xlsx created a new document and displayed all 11 worksheet buttons with Parametric selected. Headers and data aligned with the Excel row numbers. Running the paired test on the imported first two columns produced a separate report with nine complete pairs. The native Save Excel dialog wrote a workbook, and the status confirmed that all worksheets were saved; the output file independently contained all 11 sheets. The final formatting-preserving export implementation was checked through the same native C ABI after that UI build. Existing running application sessions were retained.

Limits: `.xlsx` only; no legacy `.xls`/`.xlsb`, macro or password support. The grid displays values in its own style and is not a full Excel renderer. Formula cells are read-only; after edits, analysis on their potentially stale values is blocked. Supported expressions refresh at export, unsupported expressions retain their formulas with uncached results and a status message, and the file requests recalculation in Excel. Import limits are 50 MB compressed, 256 MB expanded, 128 sheets and 500,000 populated cells. Native Excel recalculation and general workbook feature conformance have not been independently verified in Excel itself.


## Chi-square r × c screen-data form

The original `ExactChiRbyCScreen` operation runs through the same in-process C ABI as the native form. The 4 × 3 help example produces Pearson χ² 9.958800186741366 (6 df), P 0.1263977896899532; G² 10.186039087816248, P 0.11703298636014443; Fisher–Freeman–Halton P 0.1426335176324087. These agree with independent R chisq.test, an independently calculated G statistic and pchisq, and fisher.test. Expected counts, cell contributions and the original low-expectation warning remain in the engine report.

Regression checks cover transpose invariance, edited counts, report options, custom trend scores, fixed-seed Monte Carlo reproducibility, validation of margins/counts/confidence/settings, individual zero counts, the original exact-test threshold and cancellation without a partial report. Four additional JavaScript tests check the actual form model and checkbox definitions, bringing the grid/model total to twelve. Both TypeScript entries pass type checking. No vendored calculation sources changed.

## Paired agreement SVG

The original TPaired operation receives doAgreement=true, calculates the limits, and invokes the original Ties chart renderer. Only Mac rendering boundaries changed: managed alignment values and CoreText font metrics replace Windows/GDI objects. The original Talbot axis-label algorithm is retained in platform-adapted rendering copies. SVG uses Arial consistently for drawing and measurement.

The nine-pair example retains exactly the same paired-test outputs with agreement on or off. Its limits are −10.868664691913338 and 123.09088691413557 around mean difference 56.111111111111114. The SVG test verifies all nine marker coordinates against paired means/differences, the three horizontal reference lines, axis bounds, safe label escaping, exclusion of missing pairs and redraw after an edit. Geometry tolerance is 0.0001 SVG units because the original renderer uses float intermediates. The standalone verified chart is Content/Examples/paired-agreement.svg. Broader chart conformance and Office paste behavior remain untested.

Native verification: selecting Agreement analysis (SVG) in the Glide tab and running the paired test created a new report with the original agreement limits and a visible SVG plot. The chart labels, all nine markers and three reference lines were visually inspected in WKWebView. The File menu enabled Save Chart as SVG for that report. The chi-square tab was also displayed with the embedded Glide grid and original option controls; its help-example report appeared in a separate tab.


## Complete Analysis menu update

The imported Windows menu has 148 commands, 135 unique operation definitions and 135 verified offline help paths. The interactive C ABI smoke test starts every enabled definition: 133 reach a real input boundary. LOESS and method-comparison regression are explicitly deferred because the engine R bridge still uses Windows discovery/graphics; their help and the separate native R tabs remain available.

The general host completes 47 representative analyses, including count/proportion/rate tests, sample size, random allocation, diagnostic tables, summaries, t and rank tests, ANOVA (including repeated/nested designs), grouped covariance, simple/multiple regression, agreement, Kaplan–Meier/log-rank, kappa, Mantel–Haenszel, meta-analysis, frequency tables and all ten distributions. These are end-to-end functional checks; they are not numerical certification of every menu entry. Fourteen independent R comparisons verify t-test confidence limits, Fisher P, one-way and replicated two-way ANOVA, Spearman correlation, regression slope and grouped-covariance interaction. Paired results and the agreement SVG remain checked against the original fixtures. Validation retry, stale-token rejection, the single-operation guard and cancellation while waiting for input are checked separately.

Seventeen JavaScript tests cover the existing grid/workbook paths plus ordered column selection, aligned missing tails, stale/error formula rejection, paste bounds and saving complete generated tables without a backing workbook. TypeScript and Swift compile checks pass. Original vendored calculation files remain unchanged. Native verification subsequently succeeded in a separate packaged app: the complete menu hierarchy was inspected, the general paired-test form selected the PEFR worksheet columns, 95% confidence and agreement, and produced the expected separate report with a visible nine-point SVG and both limits. Fisher's exact test opened its embedded 2 × 2 Glide grid; pasting 1/9 and 11/3 generated a separate report with two-sided P = 0.0028, and its method link opened the correct help tab while both reports remained open. Existing user sessions were retained.


## Dropdown menus, navigation and independent forms (23 September 2026)

Imported all Windows Data, Analysis and Graphics command trees, preserving label and operation order: 224 commands, 208 distinct operations and 208 existing offline help targets. All 206 enabled operations reach their first input; the two engine-R deferrals remain explicit. The complete menu suite passes 47 end-to-end analyses and 14 independent R comparisons; the Data/Graphics suite passes another 74 cases, including expected numeric/text transformations and SVG/text chart rendering without hidden renderer errors.

Plain arrow keys commit edited grid values and move in their indicated direction. Return moves down, modifiers retain the original shortcuts, and navigation clamps at table edges. Native tests exercised all four arrows in workbook and analysis cells, value-field entry and Escape cancellation. Both count-table hosts now fit the actual data dimensions; a 2 × 2 form shows exactly four entry cells plus headings.

Dropdown commands automatically open their first input. Separate forms retain their parameter state, report and suspended engine stack. A shared host execution lock is released at input boundaries and reacquired before the calculation continues; the original calculation source is unchanged. Six interleaved forms (including duplicate sign and paired tests, agreement SVG, seeded random allocation and generated data) match serial-run values, frames and input histories. Cancelling another form and rejecting stale/invalid input do not alter the remaining forms.

The command row contains File, Edit, Data, Analysis, Graphics, R, Help and Window. A separate document tab row provides direct selection and an accessible close button per document; Window retains the document list and keyboard switching. Closing an active generic form cancels only that job and releases it before removing the document. R and edited worksheets retain their unsaved-work checks.

Prototype boundaries: sort/filter generate new worksheets, basic search uses the advanced engine form, categorisation uses explicit boundaries, and Graphics Options exposes colour and boxed axes. These are working host equivalents, not full Windows UI parity.


Native final-build verification: two paired-test documents opened immediately via the menu shortcut. Advancing the second to its confidence question left the first on its original column-selection step. Closing the second via its own × button removed only that document; closing the first returned to the unchanged worksheet. Data → Generating → Fill Series opened directly at Length. An R session started alongside it and the tabs switched between both, retaining the form. The final tab layout was visually checked, and the packaged application's ad-hoc signature passed strict verification. The original engine-source hash check, paired regression/geometry tests and all 17 grid tests passed again.


## CSV/R data files and native frame controls (23 September 2026)

Added Open CSV and Save CSV to the grid and File menu, with Command-S routing for CSV documents. The parser and grid preserve quoted commas/quotes/newlines, Unicode, whitespace, leading-zero identifiers, literal formula text, empty fields and trailing blank records. Five new CSV model tests plus the previous 17 grid tests pass. The native Swift decoder/grid/export round trip passes UTF-8, UTF-8 BOM, UTF-16 little/big endian BOM and Windows-1252 fixtures, independently read with Python's CSV reader.

Added RDS and RData/rda import and table export through the installed base-R runtime, separate from interactive R sessions. The native Swift file host, actual grid model and native writer are exercised end to end. Base R's `identical` confirms unchanged data frames and matrices, including integer/double/logical/character columns, ordered factors with unused levels, row names, Date/POSIXct timestamps and time zones, NA/NaN/Inf, empty character strings, empty tables and all-missing rows. Edited integer/factor values persist; an invalid numeric edit leaves the previous destination byte-for-byte unchanged. Corrupt R input fails explicitly, and unsupported workspace objects are identified as omitted.

Native app verification: Open CSV loaded the test table, including `0012`, a quoted comma, café and a multiline note. Editing B2 from 12 to 13 then Command-S produced example-edited.csv with the expected values. Open R data loaded both table worksheets; Command-S saved all tables to RData, while Save RDS saved only the current table. Independent base-R reads of the actual files from the native dialogs matched the source tables exactly. The duplicate top-right frame controls are removed; native macOS window controls and document-tab close buttons remain.

## Worksheet/menu cleanup and About (23 September 2026)

A new launch opens one blank worksheet, with independent numbered worksheets from Command-N. Removed the worksheet paired-test footer, the separate PEFR data form and quick paired host path, default example observations, implementation badge, duplicate file toolbar buttons and automatic Help tab. R sessions now start with an empty editor. Analyses continue through the Windows operation menus and original engine forms.

File → Open consolidates XLSX, CSV, RDS/RData/rda and HTML selection. File → Export groups worksheet formats and SVG, with context validation; Command-S retains format-sensitive saving. Help contains the full library, contextual analysis help and an Examples submenu for the bundled workbook. A native About panel is available in both the app menu and Help, showing the prototype version and engine 5.0.5. Native Edit commands route grid Undo/Redo and clipboard operations to its store while retaining the text responder for editable fields.

Validation: Swift compile, TypeScript checking and all 23 grid/model tests pass. The new blank-workbook test verifies no demo cells or injected header row and correct physical coordinates on Excel/CSV export. Native UI verification in an isolated app build confirms the clean worksheet layout, two independent blank documents, paste → Command-Z → Shift-Command-Z, direct paired-test input, column/row snapshot, confidence prompt, agreement prompt and a completed report with SVG agreement chart. The three synthetic pairs produce mean difference 5.666667 and t 6.425396. The unified Open dialog imports the CSV fixture retaining identifiers, Unicode, quoted commas and multiline text; File then shows Save CSV and the expected export choices. A new R session has a blank editor and live R console. About opens correctly from both Help and the native app menu. The packaged app passes strict ad-hoc signature verification. Existing user documents were not closed or restarted.


## Completed reports to R scripts (23 September 2026)

Generated scripts use immutable completed-report snapshots. The generic host adds parameter names, input kinds and data-acquisition modes to input history; numerical source and calculation paths are unchanged. Both generic reports and the dedicated R×C screen retain an R script plan. Their report action and the R menu open a new independent R session, seed its editor and run once. The report bridge accepts only its generated report's main frame; externally opened HTML has no report bridge or script plan. Generated scripts remain unsaved until the user saves them.

The Swift generator quotes all data, names and text as R literals; numeric missing values retain row positions, independent groups retain different lengths, and source confidence percentages become proportions. Output tables and original scalar results are retained. Unsupported methods are explicitly labelled as data/settings starters. The 38 base-R mappings state their limitations, including auxiliary outputs, exact/tie conventions, quantile methods and Monte Carlo streams. R agreement plots use the base PDF device, which works without the optional XQuartz/Cairo libraries on this Mac.

Verification: the new `Tests/test_r_scripts.py` runs actual engine sessions, passes completed JSON to the compiled Swift generator, and executes the resulting standalone scripts with installed R. All 38 mappings run successfully, including the dedicated contingency snapshot. Numerical comparisons cover paired t/mean, summary t and CI, Fisher exact P, Spearman correlation, one-way ANOVA and simple regression. Additional checks cover paired missing-value alignment, 90% confidence, one-column differences, hostile-looking quoted text and Unicode, unsupported-method labelling, empty/duplicate labels, output tables, Fisher and Monte Carlo. Six interleaved engine forms still match serial runs including their expanded input histories. Swift compile and .NET publish pass; existing generated-parser duplication warnings remain in the .NET build.

To run: compile `Sources/RScriptGenerator.swift Tests/r-script-driver.swift` to a scratch executable with `swiftc`, then run `python3 Tests/test_r_scripts.py Tests/operation-driver /path/to/r-script-driver` after publishing the full engine. The generator uses the checked-in method recipes. Native on-screen verification passed after the Mac was unlocked: entered three synthetic pairs, completed paired t with agreement, closed the source analysis form, and clicked Continue in R on its report. A separate R tab opened with the generated script, ran automatically, and retained a live session. R returned t = 6.425396, two-sided P = 0.02337552, mean difference = 5.666667 and agreement limits 2.672772 to 8.660561, matching the report. The vector agreement PDF was saved in that session directory. Original user documents and R sessions were not closed. The final app package passes strict signature verification. A temporary caffeinate assertion was enabled at the user’s request to prevent idle display/system sleep while working; password/lock settings were not changed.

## GitHub repository and upstream engine link — 23 September 2026

The Mac project is published at `iain-buchan/statsdirect-mac`, retaining the complete prototype history and the repository's MIT licence. `FullEngine/Upstream` is now a Git submodule of `iain-buchan/statsdirect`, pinned to `c56f888bd95604f9d656e90ad0236493a96f2ae7`. Explicit remote updates follow upstream `main`; normal builds keep the pinned revision. All 871 recorded source and asset hashes remain unchanged.

A fresh recursive clone fetched the engine from GitHub and completed `./build.sh`, including the original operation tests, paired/agreement checks, every menu entry point, 121 completed analysis/data/graphics cases, 14 R comparisons and six interleaved forms. The resulting Apple Silicon app passed `codesign --verify --strict`. All 23 grid model tests also passed. No calculation code was changed; the project disables automatic Windows resource and unrelated grammar discovery when compiling the full upstream checkout.

## Analysis defaults and selected R data — 24 September 2026

Analysis → Options presents all six original Windows analysis defaults on one form, with group-identifier selection explicitly disabled until supported. The initial confidence level remains **95%**. A saved default is used without another prompt only when the original confidence parameter permits defaulting. Native UserDefaults persists the settings; each new analysis captures its own settings so open analyses cannot change underneath the user. Saving options creates no results report.

`test_analysis_defaults.py` passes: all six fields match the Windows XML; invalid/cancelled changes are atomic; an alternative saved 90% level is applied and recorded automatically while an already-open 95% analysis is unchanged; turning defaulting off restores the prompt; non-defaultable confidence still prompts; and restored native settings work in a fresh engine process. The original 121 analysis/data/graphics cases, 14 R comparisons and six interleaved-form checks also pass. There are now 26 passing grid tests. All 38 mapped R scripts pass, including selected-block and missing-cell alignment checks.

Native UI verification used a separate app identifier. Saved standard defaults (95%, statistics 6 decimals, P values 4 decimals) were present in its preferences after quitting. After restarting, a worksheet with four pairs alongside a 100-observation unrelated column selected only rows 2–5 for the pair. Continue went directly to Agreement analysis without a confidence form. The report showed n = 4, a 95% CI of 0.290019 to 8.709981 and two-sided P = 0.0424. Continue in R produced only the two four-value columns and ran successfully, matching the confidence interval and P value. Missing rows remain aligned; the input history references the data instead of duplicating it.


## Options layout and reusable tab numbers — 24 September 2026

The native app now chooses analysis titles from currently open forms instead of a lifetime counter. Verified in the packaged viewer: open Analysis options and Analysis options · 2; close · 2; reopen and obtain · 2 again; close both and reopen to obtain the unnumbered Analysis options. Existing open tab names stay unchanged.

Analysis Options uses one scrollable body for all six defaults, with Save defaults and Cancel in a fixed action bar. Saving does not display an input-step history. In the packaged app, all six fields appeared together at 95%, one Save action completed successfully, and Edit defaults restored all six saved values. The generated web bundle was also checked at an 850 × 412 content viewport: scrolling reached the final P-value option while both action buttons stayed visible. No numerical engine changes. The native build, 26 grid checks, defaults integration tests and app signature verification passed.


## Report footer and inline R plots — 24 September 2026

Continue in R is a small link beside method help below the analysis results, in both general operation reports and the dedicated contingency-table report. Mapping scope remains in the tooltip and generated script comments. Native verification used the bundled test.xlsx PEFR example: the footer link opened and ran the paired/95% agreement script and its agreement.pdf appeared as an image in the R output.

The R session bootstrap now supplies a headless PDF device for ordinary plotting and flushes graphics devices opened by each submitted script, even after errors. The native output embeds every page of new/updated PDFs and supported bitmap files in the session directory. Images fit the output pane, with links to the original files, and unchanged plots are not duplicated on text-only runs. The initial editor/output split leaves room for charts. A final native check ran a plain plot call without an explicit device and visually confirmed the complete chart, title and axes in the output pane.

`Tests/r-pane-driver.swift` runs the actual persistent RPane host: two default plots in one run, multiple explicitly closed/reopened devices, an error after plotting, persistent variables, the generated paired agreement recipe, replacement of agreement.pdf on a second run, no duplicate plots on text-only runs, and narrow-column attachment sizing. All checks passed. Compile Sources/RPane.swift, Sources/DocumentToolbar.swift, Sources/RScriptGenerator.swift and this driver with Cocoa and PDFKit; pass the absolute Content directory to the executable. The complete Swift app compiles and the packaged app passes strict signature verification.

## Learning, tutor course packs and original Windows symbol — 25 September 2026

Version 0.3.0 adds a closable Learning document, full scrolling Learning Options, five learner pathways, seven worked lessons and 30 original draft questions. Every pathway includes epidemiology and causal inference. Exam sources and access limitations are recorded in `Docs/Learn/EXAM-SOURCES.md`. Tutor packs accept searchable PDF, UTF-8 text/Markdown and schema-checked JSON; relevant excerpts are selected locally for the OpenAI request. The original Windows icon supplies the app, About and learning artwork. No upstream engine files or submodule revision changed.

Six JavaScript tests pass, covering question/help/operation mappings, withheld independent-practice keys, first-answer scoring and assistance, record export and reopen, malformed nested records, frozen question versions, saved learning goals, and all seven bundled R examples with plots. The Swift learning-client checks pass for the fixed API endpoint, credentials excluded from the request body, `store:false`, role filtering, response extraction, incomplete responses, six HTTP error cases, and course-pack validation/retrieval/persistence. `test_learning_examples.py` runs the exact paired, descriptive and regression fixtures through the real engine; the paired fixture agrees with R (mean difference 5.25, t 5.3712631000277415, df 7, two-sided P 0.0010400979673, 95% CI 2.93876015–7.56123985).

The complete engine build and regression suite passed, including 1,552 upstream tests and the existing Mac host/default/R comparisons. The final native app compiles and passes strict ad-hoc signature verification. Native UI checks verified Learning/Options menus, secure API-key entry (cancelled without a key), JSON course-pack import, the paired analysis form with exactly eight selected fictional rows, and its bundled R script producing text output and an embedded plot. Browser checks verified saved goal restoration, supported-practice hints and feedback, first-answer locking, independent-practice tutor restrictions, and reopening saved attempts.

Live OpenAI conversation and teaching quality remain untested because no API key was provided. Email attachment preparation is implemented with macOS sharing; no email was sent and external delivery/review/accreditation is not claimed. Pack retrieval is a bounded keyword search, not model fine-tuning or an exhaustive course-content guarantee.

## Managed tutor without learner API keys — 25 September 2026

Version 0.3.1 removes provider-key and model entry from the Mac. The publisher supplies a public HTTPS service address, and the native host automatically obtains a limited service session on the first question. Its token stays in service-scoped Keychain storage; an expired token is renewed once transparently. The server owns the OpenAI credential, model and teaching policy. Until a service is deployed, the learning window explicitly shows that activation is pending. Existing course packs, learning records, practice and engine/R examples remain available.

The new ASP.NET Core 10 service builds and publishes without warnings or third-party packages. Six HTTP integration tests pass against a loopback synthetic provider: automatic sessions and server-owned credentials/instructions; rejected schema/authentication/model overrides; persistent daily quotas across restart and spoofed forwarding; registration caps, revocation and safe provider errors; missing administrator credential; and production HTTPS enforcement. The service reserves allowances durably before paid requests and retains only token/address hashes, expiry and counters. Deployment is limited to one instance with persistent private storage; anonymous sessions do not verify learner identity or provide university SSO.

Swift checks pass for HTTPS-only configuration, session parsing, bounded context, credential separation and safe errors. `Tests/managed-tutor-driver.swift` exercises the **same asynchronous function used by the Mac host** against the real local service: automatic session creation, saving its token, receiving an answer and replacing an expired token without learner input. All six learning/quiz/R tests still pass. The complete native app compiles; the packaged 0.3.1 build passes strict ad-hoc signature verification. On-screen verification was blocked by the Mac being locked. No live OpenAI calls, public deployment, provider charges or email submissions occurred. Hosting and one administrator-managed provider credential remain necessary for live shared conversation.

## Selected tables, instant results, active reports and update checks — 26 September 2026

Version 0.3.2 copies compatible highlighted worksheet rectangles into screen-entry grids, including chi-square 2×2 and R×C. Position, zero and missing-cell handling are covered; oversized/mismatched selections are not cropped, unsafe formula caches and Excel errors are rejected, and edited/rejected answers override the original snapshot. All 30 grid tests pass, TypeScript checks pass, and the full native app compiles. `test_selected_table.py` sends the real grid helper's C5:D6 payload through the original Chi2by2 engine and compares the statistic/P value with base R. It also verifies the instant-method flag against every Windows operation definition. The calculation engine and its pinned commit are unchanged.

The 45 self-suggesting Windows operations use instant-result previews; the dedicated R×C screen follows the same workflow. Completed results appear above retained data/parameters, with Recalculate and Add to report. Edited inputs are replayed through the engine's normal validation; newly applicable questions still prompt. Ordinary results append automatically to the active report. File → New Report is the explicit way to start a separate report, and selecting a generated report changes the destination. Each saved result owns its immutable R script and help links; repeat Add messages cannot duplicate the same snapshot. Full report PDF/Print include accumulated results.

Native verification in an isolated app: paste [12,3;8,17] into a blank sheet, highlight exactly A1:B2, choose Analysis → Chi-square Tests → 2 by 2, and see all four counts prefilled. The completed form displays chi-square 8.64 without creating a report tab. Add to report creates Report 1. Editing the first count to −1 and recalculating invokes the original validation and retains the rejected value; correcting it to 13 resumes the remaining parameters automatically and yields 9.471244. Adding this result appends to Report 1 while preserving the earlier 8.64 result. The earlier result's Continue in R link opens its original [12,3;8,17] snapshot, not the edited counts. A paired test also appends automatically to Report 1. Creating Report 2 explicitly and keeping a selected-cell R×C calculation adds it to Report 2. The synthetic test app was then closed.

Help offers Check for Updates and an initially enabled automatic-check toggle. Automatic checks occur at most once daily, including during a long-running app session, and notify once per newer stable version. View Update opens the repository release/download page; installation remains manual. `update-service-test.swift` passes numeric version ordering, same/older releases, absent releases, draft/prerelease exclusion, HTTP failures, malformed responses and trusted GitHub release URLs. Both the real endpoint and the native menu reported no published release correctly. No release has been published as part of this change. Both packaged application paths pass deep, strict ad-hoc signature verification.

## 2026-09-26 — 0.3.3: Use my ChatGPT

- Built the native Mac shell successfully; the Windows calculation engine is unchanged.
- Bundled OpenAI Codex App Server 0.157.1 from its official Apple-silicon release. Archive SHA-256 verified (`9a6033c9fe30260e71d784d003ad1e2de2a55c93e24a24856e8433029a3f811a`). The build script pins this artifact, includes upstream licence/notice and signs nested executables.
- Real runtime probes passed initialization, signed-out account state, browser login URL creation, login cancellation, ephemeral thread creation with no selected environment, turn validation, interruption and unsubscribe. No existing Codex credentials were used and no live model answer was requested with a signed-in account.
- Swift protocol fixture passed completed OAuth notification/account refresh, split JSON frames, unrelated-thread rejection, bounded/role-filtered context, successful answer delivery, safe usage-limit errors, cancellation before the turn-start response, subsequent reply, logout, child-process disconnection and restart. Synthetic inherited API keys/server overrides were excluded from the child environment.
- All six existing Learning tests passed, including independent practice, 30-question bank validation, learner-option persistence and executable R examples. Native managed-service/core course-pack tests also passed.
- Native UI verified with a separate bundle ID and portfolio: **Use my ChatGPT** in Learning, no API-key field, browser opened to OpenAI's sign-in page, pending/reopen/cancel controls, and a complete draft preserved across a connection check. Status changes now update their own elements rather than rebuilding the learner's form. Temporary sign-in cancelled and its browser page closed; test app quit.
- `StatsDirect 0.3.3.app` and canonical `StatsDirect Viewer.app` passed deep/strict signature verification. These are ad-hoc signed prototypes, not notarised distribution builds.
- Remaining: learner completes browser login to verify a live teaching response and account-specific access/limits. The existing 0.3.2 session was not closed by this work. After it was no longer running, the finished 0.3.3 build was opened to Learning.

## 2026-09-26 — 0.3.4: Tutor application context and engine tools

- Built the native Mac shell and both web bundles. The bundled Windows engine is byte-for-byte identical to 0.3.3 (`dcc2af8f0ec5`, version 5.0.8); no statistical routines were changed.
- 28 Learning, worksheet extraction, operation-data and workbook tests pass. Coverage includes exact rectangles/column order, nine PEFR pairs without blank sheet padding, internal missing positions, hidden/oversized data rejection, formula/error flags, portfolio provenance, independent practice and executable lesson R examples.
- The actual engine ran all ten direct tutor methods through `TutorTools.run`: paired/unpaired t, univariate/quick summaries, chi-square 2×2, Fisher, Wilcoxon signed ranks, Spearman, agreement and normality. The host preserves row positions and requires an explicit chi-square study design; it refuses an oversized screen table rather than cropping it.
- The nine-pair example gives mean before-minus-after 56.111111, 95% CI 29.842662–82.379560 and two-sided P 0.001155573. Its generated R script has nine rows and agrees with engine mean/CI/P to the test tolerances (1e-10 / 1e-9 / 1e-12). The engine report contains an SVG agreement chart. With the third before value missing, the native helper retains row alignment: n=8, mean=49.625 and eight plotted points.
- Swift protocol tests pass tool round-trip JSON, registered-tool restrictions, wrong-thread/turn rejection, duplicate call suppression and cancellation of a running tool, alongside the existing login, answer, usage-limit, retry and disconnect checks. The pinned real App Server 0.157.1 accepts the dynamic tool definition with no selected computer environment; the probe remained signed out.
- `Scripts/test-learning-workspace.sh` compiled a separate native test app with its own bundle ID and portfolio. It opened the real bundled test.xlsx through the Excel host, located the PEFR columns, read their nine pairs from WKWebView, ran the engine, appended one report with SVG/R link, and verified repeat-result reuse. It also verified stale worksheet rejection, per-question document scope, cancellation, Lessons only, bundled help, actual rendered report reading, R script/output reading and draft preservation through context/account updates.
- Native UI checked the context choices and Lessons-only status; the typed draft remained intact. Tool-source references are escaped in the conversation and exported in the record. The isolated test app was closed.
- `StatsDirect 0.3.4.app` and canonical `StatsDirect Viewer.app` pass deep/strict code-signature verification. Packaged executable UUID matches the new native build. They remain ad-hoc signed prototypes.
- A live model/tool conversation was not sent from the user's signed-in account in this verification. Transport and host integration were exercised separately with the protocol fixture and the real native/engine harness. The user's running 0.3.3 session, including its open analysis form, worksheet and saved learning conversation, was left intact; opening 0.3.4 after closing that session is required to use the new native tools.

Additional reproducible checks:

```sh
node --test Learn/learning.test.mjs Grid/tutor-data.test.mjs Grid/operation-data.test.mjs Grid/workbook.test.mjs
swiftc Sources/ChatGPTTutor.swift Sources/TutorTools.swift Sources/RScriptGenerator.swift Tests/tutor-engine-driver.swift -o .build/tutor-engine-test
.build/tutor-engine-test "$PWD"
Scripts/test-learning-workspace.sh "$PWD/StatsDirect Viewer.app"
```

## 2026-09-26 — 0.3.5: Keep study-guide prompts with their lessons

- Confirmed the clinic-diagnosis question belongs to the epidemiology lesson. The shared conversation previously displayed all lesson prompts with the same generic label, making earlier questions look like part of the currently selected lesson.
- Guide prompts now carry their lesson title; prompts from other lessons or older wording are collapsed as earlier study guides. Exact-text matching labels legacy entries without rewriting or deleting the conversation. Reopening a lesson supplies its current prompt when needed; re-rendering does not duplicate it. Lesson titles are retained in exports and sent with model conversation context.
- The paired lesson explicitly establishes repeated observations on the same people or matched pairs and contrasts these with different unmatched patients in two periods. The teaching instructions likewise require actual pairing before selecting a paired method.
- All ten Learning/lesson-context tests pass, including legacy-record migration, lesson switching, duplicate prevention, draft/history preservation, export attribution and the seven executable R lesson examples.
- Built and verified ad-hoc signatures for 0.3.5 and the canonical app. Engine bytes and native executable UUID are unchanged from 0.3.4. No calculations or runtime protocols changed.
- Opened 0.3.5 after confirming the older window contained only an empty worksheet. In the restored real Learning record, the paired heading and revised prompt are correct, both earlier prompts are collapsed with their original lesson names, ChatGPT remains connected, and the complete prior learner/tutor conversation is retained. No question was sent to the live tutor during this verification.

## 2026-09-26 — 0.3.6: More room for the tutor conversation

- Moved Tutor context out of the chat header into a compact strip at the bottom of the Learning window, retaining the document selector, Refresh and current-source status. Long status text has a tooltip.
- The conversation now fills the available height instead of being capped at 160 pixels. The composer stays visible; lesson notes and the worked example are expandable. Other Learning pages retain their normal scrolling layout and hide the context strip.
- Built the learning bundle and visually checked the native layout in an isolated app with synthetic conversation history and a draft. Visiting Learning options and returning preserved the draft and restored the context strip. The isolated app was closed.
- Opened the finished 0.3.6 application to Learning and verified the bottom strip, expanded conversation area, fully visible composer, collapsed notes and restored real conversation. No live tutor question was sent.
- Both packaged application paths pass deep/strict ad-hoc signature verification. Native executable UUID and calculation-engine bytes are unchanged from 0.3.5; this is a web layout change.

## 2026-09-26 — 0.3.7: Download and install missing R

- Added shared R setup for new sessions, report/learning scripts and RData/RDS open/save. Missing R presents Download and Install R, progress, cancellation and retry. The R menu also exposes setup and recognises an existing installation. Repeated requests share one setup window.
- The package is pinned to official CRAN R 4.6.1 for Apple Silicon/macOS 14+, SHA-256 `67f6eea4ced4ce48f0a0d4fa3a1cac43d1859a05a88993ee3dff7c52e7edbc4b`. The actual URLSession download passed checksum verification, `pkgutil` verification of Developer ID Installer Simon Urbanek (`VZLD955F6P`) and macOS installer assessment. Downloads cannot redirect to another URL, exceed their size bound or open before verification. Cancellation/failure cleans the staging directory.
- Core tests cover runtime discovery, unsuccessful runtime probes, empty/oversized/wrong-checksum files, a matching-checksum unsigned file, changed URLs, HTTP errors and unexpected content lengths. Local HTTP fixtures exercise the real download path for 404, forbidden redirects, oversized/corrupt/unsigned payloads and cancellation; all pass.
- An isolated native UI fixture simulated missing R without removing or reinstalling the existing runtime. Verified download failure/retry, cancellation with script preservation, installer handoff state, rejection of an unfinished installation, and successful resumption of the original script with its plot after R became available. The fixture deliberately does not launch macOS Installer. It was then closed.
- Existing native RPane tests pass persistent variables, default plots, multiple devices, error-after-plot handling, agreement PDF replacement, attachment links and resizing. Real RData/RDS/CSV round trips also pass, including types, missing values, factors, edits, invalid input and atomic-save protection.
- Compiled the full native app; both 0.3.7 and the canonical bundle pass deep/strict ad-hoc signature verification. Calculation-engine bytes are unchanged from 0.3.6. Opened 0.3.7, verified R Is Installed in the menu, and opened a ready R session directly.
- The actual privileged installation on a clean Mac still needs colleague testing. StatsDirect opens the standard macOS Installer; it does not bypass its installation steps, administrator approval or managed-device restrictions. Returning to StatsDirect runs a real Rscript readiness probe before resuming the pending action.

Reproduce core/download and existing-R checks:

```sh
swiftc Sources/RInstallation.swift Tests/r-installation-test.swift -o .build/r-installation-test
.build/r-installation-test --fetch
python3 Tests/test_r_install_download.py .build/r-installation-test
swiftc Sources/RInstallation.swift Sources/RInstaller.swift Sources/DocumentToolbar.swift Sources/RPane.swift Sources/RScriptGenerator.swift Tests/r-pane-driver.swift -o .build/r-pane-test -framework Cocoa -framework PDFKit
.build/r-pane-test "$PWD/Content"
swiftc Sources/RInstallation.swift Sources/RDataFileIO.swift Sources/CSVFileIO.swift Sources/FileReplacement.swift Sources/Snapshot.swift Tests/data-file-driver.swift -o .build/data-file-driver
python3 Tests/test_data_files.py .build/data-file-driver /path/to/node
```

`Tests/r-installation-ui.swift` can be compiled with RInstallation, RInstaller and RPane into an isolated app containing `Content/R/session.R`. Its first download fails deliberately; subsequent downloads simulate progress without installing software. Creating `~/Library/Application Support/com.statsdirect.r-setup-ui/ready` after the simulated installer handoff lets Check Again use the existing local R and resume the retained script. Launching the fixture resets only this marker.

## 2026-09-26 — 0.3.8: Update checks when GitHub API DNS fails

- Reproduced the reported error on this Mac: both curl and native URLSession failed to resolve `api.github.com` (NSURLErrorCannotFindHost, -1003). `github.com` resolved and its repository `/releases/latest` address redirected successfully to the release list. No network or DNS settings were changed.
- The checker now falls back from a failed GitHub API request to GitHub's documented latest-release web address. It validates the final HTTPS host, repository path and numeric tag rather than scraping HTML. A successful redirect to the release list reports no published release. An unrelated/login page, invalid tag, HTTP failure or failure of both hosts remains an error.
- Manual connection errors have specific DNS/offline/timeout/TLS explanations and Try Again, Open Downloads and Cancel. The current-version message also handles local builds newer than the latest published version correctly.
- Unit/URLSession fixtures pass API-only success, DNS/rate-limit/server-error fallback, newer/current versions, missing releases, invalid URLs, failure of both hosts and cancellation without fallback. The live check succeeds on the affected Mac and reports no published release.
- Built and ad-hoc signature-verified 0.3.8 and the canonical bundle; calculation-engine bytes are unchanged. Opened 0.3.8 and selected Help → Check for Updates: the native dialog correctly says No published update is available and identifies version 0.3.8. No GitHub release or installer was published by this fix.

```sh
swiftc Sources/UpdateService.swift Tests/update-service-test.swift -o .build/update-service-test
.build/update-service-test --live
```

## 2026-09-26 — 0.3.11: Report export and Excel paste

- Save Report (⌘S) offers HTML, PDF and DOCX in a native format chooser; changing formats changes the filename extension. Verified the actual dialog through a successful DOCX save. File → Export provides direct entries too. The complete active report is exported.
- `Scripts/test-report-export.sh` ran the unchanged 5.0.8 engine for paired t/agreement and chi-square 2×2, appended a 65-row synthetic table with merged headings, and exported/reopened the combined report. All native assertions pass: portable HTML, five A4 PDF pages including the last result, SVG charts, and a reopened HTML-to-DOCX round trip. App-only controls/scripts and local help paths are absent from saved HTML.
- DOCX package checks verified three editable tables, all 65 observations, horizontal/vertical merges, two repeated heading rows, superscripts/subscripts, external help relationships, and SVG plus PNG chart media. Both the PDF and the four-page DOCX rendering were visually checked. Word uses semantic document formatting; PDF follows WebKit pagination (table headings do not reliably repeat there).
- Actual Microsoft Excel for Mac ⌘C/⌘V testing exposed chart-axis text leaking into cells, text-label and scientific-number formatting issues, and pictures covering later results. Corrected the report clipboard HTML and retested in a new synthetic worksheet. All 65 labels, decimals, negatives and scientific P values are present; numeric cells remain numeric, both header merges survive, and the picture ends before the next analysis. No Excel error cells occur. Excel retains destination column widths; wrapped labels remain visible and AutoFit gives more room.
- Native clipboard tests pass whole-report selection, a single selected table row with restored table structure, and empty selection; the plain-text fallback contains tab-separated cells and excludes chart-axis clutter. Node tests cover percentages, Unicode minus, identifiers, Excel's 15-digit precision bound, formula-like labels and nonnumeric values. No calculation code changed.
- The versioned and canonical 0.3.11 app bundles pass deep/strict ad-hoc signature verification. The calculation-engine binary is byte-for-byte identical to 0.3.10. The downloadable ZIP is 153,476,978 bytes; SHA-256 `77d0e0c8898463e77b0d1ad52f08996fb75e0cafd9361cab7fecc55891b0c5d1`.

```sh
node --test Report/clipboard.test.mjs
Scripts/test-report-export.sh "$PWD/StatsDirect Viewer.app"
```

## 2026-09-29 — 0.3.12: Engine 5.0.13 and matching help

- Advanced the pinned core from 5.0.8 to 5.0.13 (`30fa75dc342d`), imported 881 verified source/asset hashes and 399 help topics (`5d78253cb44b`). Reviewed every changed Mac platform copy; refreshed Nonparametric with only its two unused DevExpress imports removed. Calculation algorithms are the Windows source.
- Full Mac build and regression tests pass. Thirteen additional upstream suites pass on Mac, including 61,076 numbered checks plus GLM fitting. The Frequencies suite exercises the actual Mac worksheet converter; the single Windows-only DataGridView test block is explicitly omitted. The 4,902-case distribution results and all 322 previously adjudicated R discrepancies are unchanged. Fresh R noncentral-t and rates references also pass.
- New native bridge checks verify rate-difference confidence limits against R, valid direct-standardisation input with more events than person-time, matching screen/worksheet results, updated Cox precision and removal of the splitting-ratio prompt, Cox results against R survival, and integer-count validation in the single-proportion form.
- Packaged-app HTML/PDF/DOCX, report clipboard and tutor/workbook-context tests pass with the new engine. About visibly reports Mac 0.3.12 and calculation engine 5.0.13. Detailed scope, provenance, references and raw suite logs are in [the integration audit](../Docs/Validation/Core-5.0.13/README.md).

- Canonical, versioned and re-extracted ZIP applications pass deep/strict ad-hoc signature verification. Release ZIP: 153,622,445 bytes; SHA-256 `dc611d30b51d44a514ecc41e1226b2e8c9a4d65a9aa7e533dad907cc71f09b1f`. The extracted assembly is byte-identical to the tested engine.


## 2026-09-30 — 0.3.13: Latest core revision 176eef77b986

- Updated from engine commit `30fa75dc342d` to `176eef77b986`, retaining the upstream 5.0.13 version label. Imported 882 verified engine source/assets and matching help `9894a2641329` (399 topics, 979 assets). About visibly reports Mac 0.3.13 and the new engine revision.
- Refreshed the Mac Nonparametric copy directly from upstream, excluding only its two unused DevExpress imports. Updated Mac calculator hosting for small noncentral-t upper tails, Spearman limits, safe Kendall score validation and fractional t degrees of freedom. Original Windows numerical algorithms are retained.
- All 21 upstream suites pass, including eight newly added menu suites. Fresh R references for clinical epidemiology, parametric methods, nonparametric methods, descriptive statistics, ANOVA and sample size are regenerated and checked. Five agree directly; all 19 descriptive skewness discrepancies are independently proved to be R rounding residuals on exactly symmetric inputs (maximum 2.6e-17). The raw failing log and exact-arithmetic adjudication are preserved, without relaxing tolerances. The 4,902-case distribution audit reproduces its previously adjudicated output exactly.
- The normal Mac build now checks 1,156 supported forward-calculator/invalid-input cases with 2,327 probability comparisons, plus one-value summaries, large-offset ANOVA against R, very small signed ranks, and repeatable Gini/diversity bootstrap seeds. Unsupported Windows inverse/rank-score input routes are explicitly counted; details and raw logs are in [the integration audit](../Docs/Validation/Core-176eef7/README.md).
- Packaged-app HTML/PDF/DOCX, report clipboard and tutor/workbook-context regressions pass. Versioned, canonical and re-extracted applications pass deep/strict ad-hoc signature checks. ZIP: 153,631,867 bytes; SHA-256 `e8d0926d09cb564b2aded4989e5f8c42116a29430dc427ce52c9356ec0aaf690`. The packaged engine assembly matches the tested build byte for byte.


## 2026-09-30 — 0.3.14: Official engine 5.0.14 tag

- Pinned official `v5.0.14` at `b10edfefa54b`. Only the upstream Windows version metadata and changelog differ from the previously incorporated `176eef77b986`; all calculation code, fixtures, operation/report definitions and help are unchanged.
- Normal Mac build and all its regression checks pass, including 1,552 distribution checks and 1,156 Mac calculator cases. The previous 21-suite/R audit is retained as evidence for the unchanged source, not claimed as newly rerun. Details and full build output are in [the release audit](../Docs/Validation/Core-5.0.14/README.md).
- Canonical, versioned and re-extracted apps show Mac 0.3.14 and engine 5.0.14 metadata, have identical engine bytes, and pass deep/strict ad-hoc signature verification. ZIP: 153,631,869 bytes; SHA-256 `234051b29f0de0530432843b897e5a638666ced29fb00bdc7e84d4e95c9634c5`.
- Opened the new version and verified the actual About dialog: Mac 0.3.14, calculation engine 5.0.14, revision b10edfefa54b.

## 2026-10-09 — Engine pinned to upstream 85057e43

- The engine submodule moves from the `v5.0.14` tag (`b10edfef`) to `85057e43`, six commits later on the Windows `main` branch, still reporting version 5.0.14. `upstream-manifest.json` and `Content/engine-info.json` were regenerated: 873 hashed files, down from 886.
- The six commits fix group selection by identifier on Windows (a blank identifier keeps its row as a missing identifier, a value without an identifier and a group without numeric values are refused, and the two frequency commands no longer offer identifiers), retire the seven operations that no menu reached and no help topic described (GroupedOneWay, GroupedTwoWay, SortByExpression, StackedBarPlot, StackedBar100PercentPlot, ExploreContinuousDistributions, TransformZECDF, with their templates, registry entries and the code only they called), and delete the superseded `Assets/WebHelp` copy, which the Mac never used: `Content/Help` is the statisticalhelp `Docs/` build and is unchanged.
- Expectations updated: 277 operation definitions, of which 275 are reachable (208 menu commands, 67 follow-ons; only ImportWorksheet and ExportWorksheet are neither), and 36 frames that offer group identifiers (40 before: the two frequency commands and the two retired grouped analyses).
- On this engine the full build passes, `test.sh` reports 177 checks, the Node suites 82 tests, and the report export and the WebKit integration driver pass.

## 2026-10-09 — Engine pinned to upstream cd022814

- The engine submodule moves from `85057e43` to `cd022814`, three commits later on the Windows `main` branch (version still 5.0.14). They make the Windows grouped covariance selection refuse a value whose group identifier is blank, by row, through a `RowWithoutIdentifier` rule shared with the one-way selection, with the identifiers asked for again after a refusal; the other two commits add five checks of the rule to the Windows `tests/DataSelection` project and a changelog entry. Only `UI/GridSelectionProcessor.cs`, which the Mac host does not compile, changed, so the regenerated `upstream-manifest.json` lists the same 873 files with new provenance.
- Full build, `test.sh` (177 checks), the Node suites (82 tests), the report export and the WebKit integration driver pass on this engine.

## 2026-10-09 — Grouped covariance by identifier

- The analysis of covariance takes long data, as the Windows routine Gidxyr: `HostComplexData.GroupedCovariance` asks how the groups are laid out (each group's predictor series in its own column, or one X column and Y column(s) with group identifier columns), then `GroupedCovarianceFromIdentifiers` builds `GroupedCovarianceData` from the X column, the Y replicate columns and up to ten identifier columns, groups in first-appearance order titled `identifiers_label`. A value beside a blank identifier is refused by row (each Y column, then X). A row whose X is missing is left out of its group and a missing Y replicate out of its X level, which matches the separate-column path after missing values are removed within each series; Windows instead keeps missing values in the arrays and sums them (reported to the Windows session). The form gained an outcomes role; an option prompt re-asked with an error now pre-selects the engine's default (this also corrects the two-dimensional layout prompt).
- `Tests/test_group_identifier.py` compares long and wide reports number for number for a single Y, Y replicates, a missing X row and a missing first and last replicate, and checks the option prompt, the refusals and the record; `Grid/operation-data.test.mjs` covers the roles; `Tests/group-identifier-driver.swift` drives the real form (layout choice, X, Y replicate and identifier roles, history and R script). Adversarial review: eight candidates, two confirmed (low), fixed. Full build, `test.sh` (177 checks), the Node suites (83 tests), the report export and the WebKit integration driver pass.

## 2026-10-09 — Engine pinned to upstream b02a1541; help at statisticalhelp 2000ba0

- The engine submodule moves from `cd022814` to `b02a1541` (version still 5.0.14): the Windows analysis of covariance by identifier now leaves missing values out as the separate-column layout does (`PlaceByGroup` in `GridSelectionProcessor.cs`, after this port reported that it summed them), with its checks and changelog, and the rebuilt CHM. Only Windows selection code, its tests and the CHM changed, so the regenerated `upstream-manifest.json` lists the same 873 files.
- `Content/Help` was re-imported with `import_help.py` from statisticalhelp `master` at `2000ba0` (Flare output `72c8dff`): the grouped covariance topic gains the sentence on blank cells in the identifier layout; the search index and equation images are Flare's rebuilt output. `Content/help-manifest.json` records the commit.

## 2026-10-09 — Worksheet write-back as on Windows

- An operation's output frames are written into the worksheet the analysis came from, as the Windows shell writes them (`SDApplication.OutputFrame`, `frmSpreadsheetGear.WriteDataFrame`): the start snapshot carries `writesWorksheet` and the definition's default placement (the first output step, nested steps included), each frame carries its placement, keep-selection, missing indicator, formula flag and variable lengths, the form offers "Write the results" (a new document, or the five Windows positions for a live worksheet, defaulting to the definition's), and `Grid/write-back.mjs` plans the edits: first free column after the used ones, titles in the title row, `*` for missing values, insertions moving the columns to the right along with their cell kinds (`GridStore.apply` takes an explicit kind per edit), replacement clearing the target columns, later frames chained by their own step. One undo step; the written range is selected; the form's snapshot is refreshed after the write. Values align to the analysis rows when the output has one value per input row. Refused with a message: insertion into a file-backed workbook (cell formats and formulas would not move) or into a sheet with formulas. Entered data and instant forms do not write back.
- `Grid/write-back.test.mjs`, `Tests/test_write_back.py` (in `test.sh`) and `Tests/write-back-driver.swift` (in the WebKit suite) cover the positions, chaining, kinds, alignment, refusals and undo. Adversarial review: 23 candidates, 15 confirmed and fixed before the commit. The grouped covariance long layout now keeps an X level whose replicates are all missing with a count of 0, as Windows and the separate-column path do. Driver checks end a failed run normally rather than trapping (no macOS crash dialog). Full build, `test.sh`, the Node suites (93 tests), the report export and the WebKit suite pass.

## 2026-10-09 — Engine pinned to upstream 2a55c5c4

- The Windows `main` head removes `Assets/menu-sd2.xml`, the second menu layout the program never loaded, with a changelog line. The asset was never in the provenance manifest, so the regenerated manifest lists the same 873 files and the engine is identical; the pin moves only to stay at the branch head.

## 2026-10-09 — Continuous integration

- `.github/workflows/ci.yml` runs on every push to `main`, every pull request and on request, on a GitHub-hosted `macos-15` (Apple Silicon) runner with the .NET 10 SDK, Node 24 with pnpm through corepack, R and openpyxl: `build.sh`, a check that `node Grid/build.mjs`, `Report/build.mjs` and `Learn/build.mjs` reproduce the committed `Content` bundles, `test.sh`, the Node suites, `Tests/test_excel.py`, `Tests/test_excel_edges.py` and `Tests/test_data_files.py` with their drivers, `Scripts/test-report-export.sh` and `Tests/run_beta_feedback.py`. NuGet packages and the pinned ChatGPT runtime archive are cached. Actions are pinned by commit, as the release workflow pins them.
- The first run of the CI job on GitHub-hosted hardware (commit `195036d`) completed successfully: build, bundle check, `test.sh`, the Node suites, the Excel and data-file tests, the report export and the WebKit integration driver all passed on the `macos-15` runner.

## 2026-10-09 — The help's worked examples replayed through the Mac engine

- `Tests/help_examples.py` reads every help page that uses the test workbook (89 pages; 68 print an example output under "For this example"), the columns it names, the operation it documents (from the analysis menu's help links) and the figures it prints. `Tests/test_help_examples.py --report` runs each example through the engine host at the prompt/answer boundary with the named columns from `Assets/Data/test.xlsx` (columns matched to prompts by the roles the page gives them, numbers, options, yes/no answers and skips taken from the page's own instructions, follow-ons the page names run on the result) and looks for every printed figure in the Mac report, at the page's precision. The survey is `Tests/help-examples-results.md`.
- Result (after the harness learnt to read column roles, options and follow-ons from the page): 27 pages reproduce every figure (one-way, two-way and nested ANOVA, the paired, unpaired and single-sample t tests, F, normality, Kendall, Spearman, Mann-Whitney, Wilcoxon, Smirnov, Kruskal-Wallis with its pairwise comparisons, Mantel-Haenszel, Peto, relative-risk, risk-difference and summary meta-analyses, grouped linearity, logistic and logit, simple, multiple and polynomial regression with their follow-ons, Cox regression with its hazard ratios and model analysis, Kaplan-Meier, the follow-up life table); 12 plot pages run and draw. The rest are limits of the harness, not of the engine, which is byte-identical to Windows: pages that enter data or name no workbook columns (5), optional frames and layouts the page describes in prose (5), four pages whose example data the harness reads wrongly (a date column, a stacked block, a censor column of the wrong rows), three methods with bootstrap or simulated figures, LOESS (R-based, not enabled), and six pages where a few figures are not found: figures quoted in prose, a second variant of the same analysis (a conservative interval, another weighting) or a second example on the page. All are listed in the survey with the missing figures.
- `test.sh` runs the reproducing pages as a regression check (`python3 Tests/test_help_examples.py`).
- Polish of 9 October (evening): the harness reads names in single or curly quotes, takes a page's columns from the one worksheet most of them share and, where a title recurs there, from the block whose rows match the page's other columns, uses a column's own title words as its role when the page gives none, matches roles by word stems and prefixes, picks the repeat digit for "T1 (rep 1)" patterns, tries each value of an option prompt and credits a page whose printed variants are covered across runs, follows a second example on the same page to its own operation, and takes a few columns and answers from a per-page table. 33 pages now reproduce every figure (adding the replicate two-way ANOVA, the meta-analyses of correlations, effect sizes and incidence rate differences, preference allocation and the unpaired z test) and one more across two runs (the quantile interval, conservative and not); 13 plot pages draw. Left as limits of the harness: pages whose example data are not in the workbook under the names given (Latin square, nonparametric regression, Poisson after dummy coding, grouped covariance replicates, crossover's second group, the survival plot's second group, Cuzick's scores), three with bootstrap or simulated figures, LOESS, and four with prose figures or a second variant not reachable in one run (reference range, single-sample z, log-rank weightings, conditional logistic's longer predictor block).
- Seen on the way: the engine's HTML report renderer writes a P value as `P < 0.0001` with a bare `<` inside the `pval` span. Browsers tolerate it, but the HTML is not well formed; reported upstream.

## 2026-10-09 — Engine pinned to upstream 00aa1ced

- The Windows `main` head encodes every substituted value in the engine's HTML report renderer (`CreoleHtmlReportRenderer.cs`), after this port reported the bare `<` in `P < 0.0001`; a title with an ampersand or angle brackets was affected too. The Mac shows the engine's HTML, so this is the pin that carries the fix: a P value below the threshold now renders as `P &lt; 0.0001`. The regenerated manifest lists the same 873 files with the renderer's new hash. Full build, `test.sh` (including the help-example baseline), the report export and the WebKit suite pass.

## 2026-10-09 — Chart geometry beyond the agreement plot

- `Tests/test_charts.py` (in `test.sh`) draws twelve chart types from small fixed data through the engine host and reads the marks back through each chart's own axis tick labels (a linear fit of value to pixel, exact to the pixel): scatter and line plots (every point on both scales, joined in order), bar and frequency bars (from the baseline to the value or count), the histogram (equal bins covering the data whose heights count every observation), box and whisker (quartile box, median marker, whiskers to the data, the outlier as a point), the normal scores plot (rank order on the value axis), error bars (each bar from the lower to the upper limit), spread and ladder plots (every value, each ladder pair joined), the control chart (mean and sigma limits where the data put them), the forest plot (each estimate, its interval and its label), the population pyramid (proportional bars either side of the centre to the stated scale), the ROC plot (inside the unit square, the diagonal, and an area equal to the one the report states) and the survival plot (a marker at each event, steps through censoring). Every coordinate must lie within the SVG's viewBox and no chart may report "Chart not drawn". The tutor consent step the Mac build added on 8 October was checked against the second handover's concerns and covers them all (Lessons-only on every open, a per-question confirmation recorded before any document metadata is sent, a heading screen, a managed preference to disable the online tutor).

## 2026-10-09 — Columns inserted into opened workbooks

- A write-back that inserts columns is no longer refused for a workbook opened from a file. The grid records each insertion ({col, count}, in the coordinates of the moment) on the undo step and in `store.inserts`; the Excel save sends them beside the snapshot (`inserts` in the save request), and the ClosedXML patch path applies them before the cell edits: ClosedXML inserts the columns in memory and re-references every formula in the workbook, and `PatchOriginal` moves the original package's cells to their new addresses (styles with them), shifts the `<cols>` width definitions, writes each formula as ClosedXML re-referenced it, and updates the dimension. Refused with a message rather than risked: a streaming save (workbooks over a million cells), worksheets with merged cells, conditional formatting, data validation, tables, autofilters, hyperlinks or protection, workbooks with defined names, and workbooks with shared or array formulas; in the grid, an insertion before formula cells, which cannot move there.
- `Tests/test_excel_inserts.py` (in CI with the other Excel tests) builds a workbook with openpyxl, inserts a column through the save and reads the result back: the output lands in the new column, the moved column keeps its percentage format and its width, formulas in the same sheet and in another sheet point at the moved cells, two successive insertions apply in order, and merged cells, shared formulas and streaming saves are refused. `Grid/write-back.test.mjs` covers the recorded insertion and its undo.


## 2026-10-09 — 0.3.20 release integration and native optimisation

- Integrated through `9e60f13`, retaining engine `00aa1ced` and help `2000ba0`. Added shared Release/Debug flags for the native shell, bridges and test hosts; Release preserves safety checks and emits separate, verified dSYM bundles.
- Local build, full engine/R suite, 94 JavaScript tests, 33 help examples, chart geometry, Excel insertion/edge tests, CSV/R-data tests and the optimised native host against the extracted release all pass. The actual executable reports StatsDirect 0.3.20 and the updated engine revision.
- The latest upstream CI had another native wait timeout; waits now report file/line and CI retries that timeout once, retaining hard failures for other errors and for a second timeout. Simulated failure and recovery cases verify pipeline exit-code propagation.
- [Package identities, detailed checks and remaining limits](../Docs/Validation/Beta-0.3.20/README.md). Apple signing/notarisation remain pending.


# Excel compatibility — Mac 0.3.21, 9 October 2026

Opening/reading and source-column insertion safeguards are now explicitly separate. XLS, XLSB, macro-enabled, template, Strict and password-protected workbooks use a compatibility reader with typed snapshots; ordinary XLSX retains its preserving editor. New tests cover values, types, hidden/complex sheets, out-of-order BIFF rows, passwords and source preservation, plus 1,048,577 populated cells through the last Excel row and column. [Implementation, evidence and limitations](../Docs/Validation/Beta-0.3.21/README.md).

## Report editing and legacy RTF import (10 October 2026, local development build)

- Native WebKit checks cover typing, bold/underline, headings, bullets and numbering, paragraph alignment, undo/redo, retaining edits when analyses are appended, removing/restoring plots, and reopening edited HTML. Existing full-report/partial-table/empty clipboard checks still pass.
- Original fixtures in `Tests/Fixtures/Reports` cover RTF tables, Greek and superscript text, hidden help metadata, hex and binary picture storage, alternative-picture de-duplication, placeable and standard WMF, EMF, PNG, malformed RTF, and visible failure messages for unreadable charts. The source RTF is byte-identical after import/export.
- HTML, paginated PDF and DOCX exports pass for both edited reports and imported RTF. `Tests/verify-report-documents.py` inspects actual Word XML for formatting, alignment, headings, lists, tables and SVG images with PNG fallbacks.
- Six report JavaScript tests pass, including physical RTF cell boundary mapping, font fallback handling and rejection of truncated metafiles and record-limit overflows. Import sanitization rejects active content, local/external image references and unsafe links. Dependency notices follow the installed production graph and include embedded converter notices.
- The Release build and its 1,552 distribution regression checks pass. A native visual check confirms the converted table, Greek text, WMF/EMF charts, editing toolbar and Command-Z restoration. This is not a full rerun of unrelated worksheet/analysis suites.
- A user-supplied Windows RTF report (kept outside the repository) imports all three tables and four EMF charts as SVG, exports to HTML/PDF/DOCX, and remains byte-identical. All 159 numerical tokens in the visible report text match the original after excluding hidden help identifiers and normalizing superscript text boundaries.
- The real report exposed a missing-font fallback: its EMF charts request Calibri, initially available only privately inside Word on the test Mac. Chart conversion and HTML reopening now preserve the requested face and add suitable sans-serif, serif or monospace fallbacks. Synthetic Calibri EMF coverage verifies the fallback through native WebKit import, HTML export and reopening; a unit test covers quoted/case-insensitive names and preservation of custom fonts. Exact Calibri rendering requires that font to be available to WebKit; proprietary fonts are not bundled with StatsDirect.
- SVG bounds expand when the rendered lettering exceeds the original Windows viewport, preserving the recorded drawing coordinates while preventing substituted fonts from clipping edge labels. Native checks verify all text bounds in the real report, plus a synthetic label extending across the right edge. PDF inspection confirms Arial regular/bold replacing the unintended Times fallback; DOCX retains all four SVGs with their fallback families and PNG alternatives.
- At the user's request, the test Mac's existing Office Calibri files were installed in that user's macOS Fonts folder (regular, bold, italic, bold italic, light and light italic). The real report was reimported and exported again in all three formats: PDF font resources now confirm Calibri and Calibri-Bold, all four SVG charts have complete label bounds, and the source RTF remains unchanged. This is local font availability, not redistribution in the application or repository; other Macs still need those fonts installed for an exact face match.
- RTF layout now uses 16px body and 14px table text, preserves relative sizes/emphasis, removes surplus blank paragraphs and restores spanning headers from the RTF cell boundaries. A fixture with repeated Word row definitions checks header spans, numeric alignment and matching column coordinates across rows; two successive HTML reopenings preserve text sizes. DOCX XML confirms the spanning header and 12pt/10.5pt body/table text. The real report's three heading rows now match the Mac engine's spans (1+5, 1+1+3 and 1+1+1+3).
- Remaining fidelity qualification: one real report plus synthetic fixtures does not represent the complete archive of Windows reports. Complex drawing effects, unavailable fonts and advanced RTF page layout can differ. RTF import is limited to 30 MB and 200 pictures; RTF writing is deliberately unavailable.


## Expanded report editor (10 October 2026, local development build)

- The native Format menu and report toolbar provide font family, exact point size, headings, bold/italic/underline/strike, super/subscript, text colour/highlight, bullets/numbering, indentation, four alignments, line spacing and clear formatting. Formatting is enabled for reports in edit mode; ordinary Edit menu commands remain available.
- Native WebKit integration tests exercise real control focus changes, an 18.5pt font selection, typing at a 20pt caret, undo/redo, native Format dispatch, protected SVG charts, paragraph indentation and nested lists. New analyses and removal undo retain edited content.
- HTML/PDF/DOCX export and HTML reopen checks pass, including a user-sized paragraph in a normalized legacy RTF report. Word XML verifies Times New Roman, exact half-point sizes, red text, yellow highlight, strike/italic, super/subscript, double spacing, paragraph indent and true nested list numbering.
- Native UI checks on a disposable copy of the real Windows/Mac comparison report verify the visible Format dropdown, font selection (Calibri), keyboard entry of 14pt and retained text selection. The original user report and workspace are unchanged.
- The six report JavaScript tests pass. The Release build completes with the engine's 1,552 distribution regressions and matching native debug symbols. The user's existing report workspace remains open during installation.


### Compact report toolbar (10 October 2026)

The report toolbar now places common commands on one compact row, using labelled tooltips for the formatting icons. Less-used controls are in a More popover; opening it does not displace report text, and Escape or clicking outside closes it. Disabled removal undo is hidden, and the report's top padding is reduced during editing. The full Format menu remains available. The existing native editing/undo/reopen and HTML/PDF/DOCX suite and six report JavaScript tests pass; chart protection checks explicitly target report SVGs, excluding the new toolbar icons.

### Chart resizing (10 October 2026)

Edit mode adds a corner handle, pixel width and Fit control for report SVGs and raster pictures. Dragging preserves proportions and creates one native undo entry; Escape restores the starting size without adding history. Arrow keys resize a focused handle. Width lives on the picture itself, while controls are excluded from persistence/export. Native WKWebView tests cover width entry, drag/cancel, keyboard resizing, Fit, undo/redo, narrow-window fitting, unchanged vector contents, retained sizing when later results are appended, HTML/PDF/DOCX export, clipboard and HTML reopen. Word package checks confirm the selected 320px SVG and 200×100px raster sizes, including after reopening HTML. Existing report import/export/editor tests and all six JavaScript tests pass.

Native UI checks on the user’s saved Windows/Mac comparison report confirm a 480px imported EMF/SVG chart can be dragged to 360px and restored with one Undo; invalid zero width is rejected. The saved report was reopened unchanged after testing. PDF object inspection confirms the selected SVG/raster width ratio and original aspect ratios survive native page fitting.

### Rich report cut, paste and move (10 October 2026)

- Native cut/copy/paste uses a private HTML clipboard representation for vector charts and report formatting, plus Office-compatible HTML with PNG chart fallbacks and plain text. Cut removes content only after the clipboard write succeeds; pending cuts/pastes validate their original content before editing. External HTML and RTF retain supported formatting after offline sanitization.
- Moving a selection between result sections records all affected sections in one undo transaction. Partial table cuts preserve unselected cells and merged headings; complete tables, lists and sized charts retain their structure. Pasted SVG identifiers are rebased so duplicated clip paths and gradients remain independent.
- Direct pointer handling avoids WebKit's hold delay for native selection dragging and supports SVG charts as drag sources. Option copies, Escape cancels, and an insertion marker and edge scrolling guide the destination. A chart grabbed inside a mixed selection moves the complete selection.
- The native WKWebView suite passes for styled cut/paste and undo/redo, partial and merged tables, lists, SVG clip references and widths, same-paragraph moves, moves/replacements across sections, native drag and direct pointer paths, Option-copy, cancellation, self-drop and stale-cut protection. Moved content exports to HTML/PDF/DOCX and reopens intact; Word XML confirms the font, spanning cells and 240px SVG. Existing report editing, chart resizing, RTF import, export and six JavaScript tests also pass.
- Manual native UI checks in a disposable report confirm Command-X/Command-V and context-menu Cut preserve the selected bold blue 18pt Times New Roman text. Direct mouse moves of that text and a 240px SVG both restore with one Command-Z. The live user workspace remained untouched during these checks.
- The Release build, 1,552 engine distribution regressions, matching debug symbols and bundle signature verification pass. The installed app was replaced atomically with the previous build retained, then relaunched after confirming the live workspace contained only an empty worksheet. No unrelated worksheet/analysis suite was rerun for this report-only change.

### Report editor integration with the latest engine and LOESS (10 October 2026)

- Incorporated upstream commits `74b54cf`, `3c7501a` and `1b68ee6` while preserving the report editor and RTF import work. The calculation engine is pinned to Windows `4ee43dc66c03` (version 5.0.14); LOESS runs through the new R route.
- Combined export testing found and corrected two chart issues: DOCX now honours a raster chart's declared display width, and imported HTML preserves SVG text alignment and local clip/paint references. Tests confirm the 504px R chart, selected 320px SVG and 200×100px picture survive export and reopening without changing the SVG viewBox or aspect ratio.
- The final Release build passes its 873-file provenance check and 1,552 distribution regressions, matching debug-symbol checks and deep/strict ad-hoc bundle signature verification. Grid, Report and Learn browser bundles reproduce byte for byte.
- The full `test.sh` suite passes, including 54 worked help examples, numerical comparisons with R, chart geometry, 207 menu and 67 follow-on operation form coverage, and all 105 JavaScript tests. LOESS checks cover the help example's reported figures, fits and standard errors against a separate R run, missing outcomes, two predictors, R errors, unavailable R and cancellation.
- All six Excel/data-file suites pass: ordinary and edge-case import/export, column insertion, advanced structural edits, compatibility formats, CSV and R data. This includes streaming insertion of 1,000,010 cells and compatibility imports through Excel's last row and column. The insertion suite was rerun with Node on PATH after the initial local invocation could not locate Node.
- The native report suite and Word XML checks pass for editing, chart resizing, rich clipboard transfer, drag-to-move with undo, legacy RTF import, sanitization and HTML/PDF/DOCX export/reopening, including the new LOESS report.
- The full native WebKit integration suite passes against the final app: Excel formats and password handling, offline tutor/provider context and exports, report editing/transfers, 10,000×10 worksheet paste, 1,048,576-row embedded entry and summary, selection of a 500,001×2 block, Cuzick prepared scores, all 12 shared control variants, grouped analyses and file-backed insertion/undo. The descriptor audit reports 1,009 passes, 15 explicit host routes and no failures. Live external AI services were not exercised in this integration run.

### Shared DOCX exporter: semantic containers (10 October 2026)

- The Windows WebView2 prototype reported tables/charts flattening to text inside `main`. Reproduced on Mac with nine wrappers (`main`, `header`, `footer`, `aside`, `nav`, `figure`, `figcaption`, `address` and a custom element): the original DOCX had zero real tables or drawings; reopening HTML retained only the custom wrapper's table/chart because import removed that unknown wrapper. Normal generated Mac reports use supported `article`/`div`/`section` wrappers, but imported HTML retains semantic containers, and import warnings use `aside`.
- The shared exporter now recurses through semantic containers and other elements containing supported block content. Equation trees remain atomic. No calculation or native host code changed; the browser export bundle was rebuilt.
- The full native report suite and six report JavaScript tests pass. The new Word-package assertions verify all nine real tables, horizontal and vertical merges, nine SVG charts with PNG fallbacks, headings, ordered lists, hyperlinks and content order, both directly and after HTML export/import. Native checks also verify HTML and PDF retain the fixture contents. Existing editing, rich transfer, resizing, legacy import and export tests remain passing. These results cover WKWebView; Chromium validation remains with the Windows session.

### Arial report defaults and stylesheet formatting (10 October 2026)

- New report content and annotations default to Arial, retaining the existing Mac text sizes. Existing explicit/imported font choices take precedence. The Mac SVG renderer and its CoreText measurement already use Arial; native checks now verify the real paired/agreement chart's text face.
- The shared `FontDescriptor.TryParse` defect is present in the pinned C# source: it cannot parse the `pt` suffix emitted by `ToString`. The Mac `Settings` implementation has no engine-side persistence or load, and the native preferences path does not set `TitleFont`/`LabelFont`, so the reported saved-font reset path is not exposed by the Mac UI. No private copy or submodule edit was made; the Windows correction can be incorporated with its next committed engine revision.
- Reproduced fresh DOCX export losing stylesheet-only colours. Word export now resolves presentation styles into its detached copy, excluding SVG and report controls. HTML/PDF keep their stylesheets; the live document and revision remain unchanged. Inherited/default Arial and explicit Georgia/Times New Roman point sizes are verified in Word XML.
- The reopening regression also exposed ancestor classes being removed before descendants' CSS was resolved. HTML import now computes all presentation styles before removing HTML classes/IDs, preserving descendant selectors while retaining SVG identifiers.
- The full native report suite, Word-package assertions and six report JavaScript tests pass. Tests cover CI/P-value/warning class colours on the first export and after HTML reopening, custom report/chart fonts, unchanged live content and revision, existing RTF/Calibri fidelity, editing/transfers, chart sizing and semantic containers. Browser bundles and notices reproduce byte for byte. These checks do not imply a release, installation or engine update.

### Report controls in reading mode (10 October 2026)

- Chart/picture sizing controls appear only in report edit mode. The main toolbar, report notes and import notices remain available. Hidden report controls explicitly stay hidden despite the base flex layout.
- Native UI checks in an isolated test app confirm Edit report reveals width/Fit and the resize handle; Done editing hides them again while retaining the toolbar, notes, table and chart. The former removal buttons are superseded by selection/Delete below. No user workspace or installed app was changed.


### Selection, Delete and unified report history (10 October 2026)

- Click a chart and press Backspace/Delete, or delete it from an immediately adjacent caret. Clicking a result’s first heading selects that result; Shift-click selects a range of results, and Command-A selects the whole report. Partial table selections preserve the table structure and unselected cells. Fully selected result entries are removed, with their notes and analysis/R metadata retained for Undo.
- Text changes, formatting, picture sizing, selection deletion, rich transfers and Add text now share one chronological undo/redo history. Structural changes store affected entries and positions, so restoring a result preserves later engine output. Restored notes retain subsequent edits across redo/undo. Empty reports retain keyboard focus so Command-Z works after deleting everything. Remove result, Remove plot and the separate Undo removal control are gone.
- The new native checks pass for real Backspace and native menu Undo, forward deletion, SVG/raster pictures, adjacent carets, grouped result selection, merged/partial tables, selections crossing results, interleaved text/structural undo, later appended analyses, saved R recipes, empty reports, Add text, contextual deletion and read-only/input/composition guards. Width/font fields and notes keep their own text-input undo. HTML/PDF/DOCX and reopened HTML omit deleted results while preserving the remaining tables, notes and charts.
- Initial regression runs exposed invisible block-separator whitespace stopping adjacent-chart deletion; the caret traversal now skips only whitespace with no rendered width. The older sizing test expected Undo from inside the width field to undo the report; it now checks the requested input isolation and exercises report undo from the sizing handle instead.
- The Release build passes the 873-file engine provenance check, all 1,552 distribution regressions, matching debug symbols and deep/strict bundle signature verification. The engine submodule is unchanged. The six report JavaScript tests pass; browser bundles/notices reproduce byte for byte and match the Release app resources.
- The full native WebKit integration suite passes against that Release app, including the new deletion checks, existing editing/transfers/resizing, legacy RTF import, semantic-container and font/colour regressions, offline tutor/provider workflows, Excel and large worksheets, embedded forms, grouped analyses and file-backed insertion/undo. All Word-package assertions pass, including retained table merges, notes and SVG/raster drawings after result deletion. Live external AI services were not exercised.
- Manual UI checks in the isolated report test app confirm clicking a result heading and Backspace removes the result; Command-Z restores its text, table, notes and sized chart. Command-A/Backspace removes the whole report and Command-Z restores it from the empty state. Clicking the SVG followed by Backspace/Command-Z removes/restores just the chart. The user’s installed application and workspace were not changed.

### Report copy/export presentation and Excel number formats (10 October 2026)

- Copy preserves the report's resolved fonts, sizes, colours, alignment, fills and borders instead of applying a separate Arial/table theme. The private clipboard retains original report/SVG markup. The public Office representation uses explicit point units, compatible underline/per-edge border declarations, and the visible collapsed table outline on outside cells. Native Excel testing exposed both its pixel-as-point font sizing and its table-outline precedence over cell borders; these are now handled in the Office representation.
- Excel receives numeric values with the displayed decimal precision, percentage or scientific format. Leading-zero identifiers, values beyond Excel's 15-digit precision and formula-like labels remain text. Number-format hints are appended literally after CSS processing, since browser CSS declarations discard Office-only properties. Existing column definitions remain in the HTML; normal Excel paste still uses the destination worksheet's column widths.
- DOCX uses computed cell/run presentation, per-side borders, padding, row/table backgrounds, vertical alignment, paragraph spacing and heading styles. Borderless tables explicitly disable all six Word table borders. Preformatted text retains its font, point size, inline emphasis, spacing and newlines. HTML/PDF no longer override the report's typography with an export theme. Border longhands survive both clipboard and saved-HTML sanitization; active content and external resources remain blocked.
- The native presentation fixture compares live, reopened, private-pasted and public-pasted tables; checks unchanged live HTML/revision; verifies single-step paste undo; and exports HTML/PDF/DOCX. Word-package checks inspect original/reopened cell and run properties, custom mixed borders, plain underlined non-bold headers, row fills and preformatted text. PDF checks verify the chosen font and relative point sizes after page fitting. Eight report JavaScript tests pass, including merged-cell outlines and Excel number precision.
- A real Microsoft Excel paste/save was inspected with `Tests/verify-report-excel-paste.py`: Arial 10pt plain headers with single underlining; Georgia 16pt heading and 18pt purple/yellow custom cell; red solid/blue dashed edges; preserved row fill; decimal, percentage and exponent values/formats; and string identifiers/formula-like labels. The disposable workbook is `.build/report-export-output/report-copy-formats.xlsx`.
- The Release build passes all 1,552 distribution checks, engine provenance and matching-symbol checks. Final browser bundles are copied into the Release app and its deep/strict signature verified. The full native report suite and Word-package verification cover the existing editing, resizing, transfers, selection/Delete, unified undo, R charts, legacy RTF and semantic-container cases as well as the new formatting fixture. The engine pin and installed user application are unchanged.
- Report-test assertions now exit with a failure diagnostic instead of trapping and leaving macOS crash dialogs. The test host also exits cleanly with usage instructions when launched without its required output-directory argument. This was verified with exit status 2; it does not suppress crash reporting for the actual application.

### Offline HTML5 help and dockable Mac viewer (10 October 2026)

- Imported all 979 files from the Windows DesktopHelp bundle at `statsdirect` commit `5398b5baae9171439c24b5d65e592db2c0eeb771` (Flare source published in `statisticalhelp` at `50b0462a35d13c995300ad4fb257b373e1b96ebf`). Every file was compared with its upstream git blob. The manifest records the revision and hashes; the importer and application build replace the complete help directory to remove obsolete assets. The target was subsequently renamed from SWHelp to DesktopHelp in Flare source commit `ee3a3d4e94f88f5dc17ce02b3b284df469753c12`, without changing runtime assets. The calculation engine remains at its independently pinned revision.
- Help uses one WKWebView in a right-hand split pane or resizable companion window. Pop out/Dock and Close/reopen preserve browser state, history, expanded R examples, reading position and the chosen presentation/width. Help automatically floats without taking input focus during modal sheets and returns afterwards. F1 and analysis/report links retain the active document and worksheet selection. Help copy, close and print commands follow the focused pane.
- The viewer serves only bundled resources at `app://statsdirect-help/`, with no worksheet/report bridge. Flare recognises the `app:` desktop protocol; an arbitrary custom scheme left its XML-loader promises pending and prevented navigation/search initialization. The generated index/search redirect works with the supported scheme, with no edits to vendor JavaScript. CSP blocks remote resource requests; clicked external references are handed to the system browser.
- `Tests/test_desktop_help.py` passes: all hashes, 798 numeric/named aliases, all 167 operation context IDs, all Mac menu help links and absence of website analytics. `Scripts/test-help-pane.sh` passes 40 native checks covering rendering, images/equations, R expansion, scroll preservation, resizing/reopening, modal focus, history, full-text search/results, external-link routing, blocked external fetches, reference anchors, unchanged worksheet selections, PDF printing and help Copy/Close commands after all workspace documents close. The test host returns ordinary failure/usage exit codes instead of trapping. Both suites are included in CI.
- Native UI inspection confirms the paired t-test form remains active when F1 opens its help, the divider resizes through its accessibility control, and Pop out/Dock work with the expected layout. Release build, 1,552 distribution regressions, engine provenance, matching debug symbols and deep/strict ad-hoc signature verification pass. The built application contains exactly the manifest's 979 help files.

- The native report presentation/export regression and its Word-package and Office clipboard checks pass with the new shell layout. The installed user application and saved documents were not changed.

- A clean Git-archive check caught 27 help paths whose directory case had been retained by Git’s case-insensitive index handling. The tracked paths now match the upstream manifest exactly. Resource lookup uses the bundle’s filename catalogue case-insensitively, matching Windows semantics even on a case-sensitive Mac volume; generated HTML/runtime files remain unchanged. A native check covers mixed-case script links.

### Dockable calculator (10 October 2026)

- Tools → Calculator opens a session pane below the active document, without creating a tab. Pop out, Dock and Close retain the expression, result, saved calculations, input undo history and chosen mode/size. Help remains independently docked on the right. Both tools float temporarily during modal parameter dialogs without taking input focus, and return afterwards.
- The wrapping native text view calculates on Enter and inserts an explicit newline on Shift+Enter. Visual wrapping never rewrites the expression. Saved expressions insert at the current selection with undo; Copy all exports their expressions and results. Errors stay inline. Edit/Close commands and F1 follow calculator focus, including when no workspace document is open.
- `CalculatorIO` calls the existing Windows `Calcit` evaluator under the shared engine execution lock. No numerical source or engine pin changed. The Release build passes 873 source/asset hashes, 1,552 distribution checks, original operation tests, matching debug symbols and deep/strict ad-hoc signature verification.
- `Tests/test_calculator.py` passes 29 engine cases: arithmetic precedence, constants, functions, logical/string results, multiline and long expressions, decimal-comma locales, rejected syntax/code/variables and recovery. `Scripts/test-calculator-pane.sh` passes native menu, keyboard, wrap, save/insert/undo, docking, resizing, minimum-window layout, modal focus, help context, worksheet-selection preservation and no-document command checks. Both are included in CI. Native UI inspection also verified entering `SQRT(81) + 2^3` and obtaining 17 with Calculator and Help docked together.
- The existing offline Help suite passes all 40 checks with the nested document split, and all 979 help hashes, 798 aliases and 167 analysis context IDs still verify. The complete engine/R regression suite passes, including the 54 worked help examples. Native report presentation/export tests pass for HTML/PDF/DOCX, report styles, borders, Excel number formatting and undo after paste.
- The rebuilt app is in the repository's `StatsDirect.app`. No new installer/release or replacement of the running user application is part of this change. Calculator entries are retained for the current session; Copy all preserves them outside the session.

### Windows calculator alignment and refreshed help (10 October 2026)

- Imported the entire DesktopHelp bundle from published Windows commit `c40b49180132b457484696f4b512e24a81f7f9e4`, including the calculator topic and regenerated index/search chunks. Its Flare source was published at `statisticalhelp` commit `033eda0`. All 979 files remain byte-for-byte upstream assets; engine pin `4ee43dc66c03` is unchanged.
- Added explicit Copy result, Recall, Insert, Remove and Copy saved controls. Selecting a saved item alone does not change the input. Recall restores its exact expression and result; Insert replaces the current selection. Both edits support Undo. Editing clears the previous answer, and an invalid evaluation cannot save or copy a stale result. Copy saved matches Windows' one-line `expression = result` format, flattening line breaks only in the copied label.
- Calculator native checks additionally cover the separate controls, stale-result clearing, Recall/Insert undo, caret preservation, all controls at the minimum window size with Help open, and wrapping that shrinks again from narrow to wide. The help test also checks the updated calculator instructions. The 29 calculator engine cases, 40 native Help checks, full help hashes/aliases/context IDs, Release build, 1,552 distribution regressions and strict ad-hoc signature/debug-symbol checks pass.
- `STATSDIRECT_APP_OUTPUT` lets the build target a separate app directory, so rebuilding does not overwrite the executable or help resources of a running user session. No installer release is published by this update.


## Calculator menu and 0.3.26 release (10 October 2026)

- Calculator is the last command in Analysis; the one-item Tools menu is removed from both the native menu bar and the in-window menu row. Its offline Help topic presents the Mac menu location while the imported Windows bundle and provenance hashes remain intact.
- Native calculator checks exercise the Analysis command, engine evaluation, saved calculations, undo, compact layout, docking, modal focus, context Help and retained worksheet selection. Native Help checks pass, including editing and Close with no document open; that final check explicitly brings its owner window to the front to model clicking its search field.
- The Release build passes engine provenance and distribution checks, and produces matching native debug symbols. The engine/R regression suite (including 54 worked help examples and form coverage), all 107 JavaScript checks, report editing/export integration checks and update-service fixtures also pass.

- The hosted calculator check exposed a mismatch between the overridden text-view undo manager and AppKit's Edit-menu path. The pane now supplies its persistent manager through the NSTextView delegate, so text editing and menu commands share it across docking changes. The optimised native test uses the real Edit commands with separate event-loop turns; insertion, Recall, Redo and undo after reparenting all pass. A background watchdog turns any future stalled test into a clear failure.

- Native calculator checks now pass all 53 cases on this Mac and macOS 15 CI, including real Edit-menu Undo/Redo and retained history after floating/docking. Test fixture replacement clears only its own obsolete undo baseline. The hosted report suite also passes with R installed.
- The export invariant compares every live report element and style except disposable chart controls, whose positions and width limits legitimately change with layout. A deliberate window resize verifies that the controls move while all report content and the revision remain unchanged. HTML, PDF and DOCX must still leave that content and revision untouched.
- The combined native suite passes locally, including report transfer/deletion/export, 10,000 × 10 paste, a 1,048,576-row entered summary, 500,001 × 2 selection prefill, MacForms, grouping, write-back and Excel insertion/undo. The large-selection fixture now waits for React to publish the loaded worksheet's edit commands before Select All, avoiding a race with the previous empty store. Actual Word XML and Excel clipboard styles are checked separately.
- The release archive was extracted and compared with the built application, with strict local signatures, all 979 offline Help assets and matching native debug symbols verified. Its SHA-256 is `d5a60f6d528a360d3396693d50c6ef6539c854f52d48a852ae5bb94adeb6bfa2`; the GitHub asset has the same digest. Apple Developer ID signing and notarisation remain excluded from this beta.
- The packaged runtime passes the complete [macOS 15 native integration suite](https://github.com/iain-buchan/statsdirect-mac/actions/runs/38049314450), including the generated Word packages and Excel clipboard checks. Separate [calculator](https://github.com/iain-buchan/statsdirect-mac/actions/runs/38048021376), [report](https://github.com/iain-buchan/statsdirect-mac/actions/runs/38048332859) and [archive assembly/checksum](https://github.com/iain-buchan/statsdirect-mac/actions/runs/38047430512) jobs pass. Test and workflow follow-ups do not change the released application sources or content from `2433c86`.

## R integration and report input display — 11 October 2026

Compared the Windows `frmMain` and `frmScript` at `84706e463c2158bd2e6dabcbd1af0d5045b9bf88`. Removed the Mac's separate R menu from both menu bars. File → New R Script starts a numbered script tab; File → Open accepts `.R` without executing it; File → Save saves the active script. Report links continue the selected result in an editable script and run it once, with inline charts and context help. Generated scripts can close without a prompt until edited, matching Windows. The script toolbar owns Run (⌘Return), Stop / Reset, Save, Clear output, Output folder, Open in R (RStudio preferred, otherwise R.app), and missing-R setup. Its single row scrolls when Help narrows the document. Each R process keeps its own directory; stopping retains access to its files, while restarting uses a fresh directory.

Removed the input-history/code expander from ordinary, dedicated contingency-table and tutor-generated reports. The R script retains the original values, input history, settings and results. User-requested R scripts printed by engine operations, such as LOESS, remain part of those results. The engine pin and statistical recipes were not updated.

Checks: Release build, 873-file engine provenance verification and 1,552 distribution regression assertions; native `Scripts/test-r-integration.sh` (menus, ⌘Return, independent tabs, safe file opening, output copies, resets, minimum width/docked Help, real paired report → R with agreement plot, HTML export, screen-data report, fallback labels and missing R); all 45 generated-script/comparison pass cases; all six engine/R host scenarios; native R plot, persistence, resize and installation checks; and `Scripts/test-learning-workspace.sh` with the actual nine PEFR pairs. The standalone learning test's wait helper is now self-contained, fixing its dependency on the combined beta harness. Native R integration is included in the main CI workflow.

The final optimised app passed strict bundle verification and was promoted to the local `StatsDirect.app`, retaining the previous app in `.build/before-r-integration-g3nqvdn8`. A live UI check confirmed both menu bars omit R, File starts R Script 1, the compact toolbar renders correctly, and Open in R opens the exact script in the installed R.app editor. The temporary example text was cleared; the updated app is open with a blank R script. No installer or GitHub release was published in this change.
# 2026-10-11 — R script AI dock

The Mac script toolbar now opens a native ChatGPT conversation in the right-hand dock.
`Scripts/test-script-ai.sh` passes 30 checks against a local mock server with fictional
worksheet values. Coverage includes no document request on opening, question-only payloads,
per-question sharing consent enforced by the host, approved dynamic worksheet reads,
identifier and unrelated-document rejection, frozen script excerpts, changed-workbook
rejection, separate per-script conversations, cancellation, institutional policy, minimum
window layout, Help/AI switching and keyboard routing. Native accessibility and screenshot
inspection confirmed the icon, dock, sharing warning and disabled Send before confirmation.

Existing ChatGPT transport and policy regressions, R integration, and native offline Help
tests pass. The separate Release candidate `.build/script-ai-build/StatsDirect.app` passes
the 873-file engine provenance check, 1,552 distribution regressions, matching debug symbols,
and strict deep signature verification. All 22 checked shared report editor modules/bundles
remain byte-identical to Windows' released editor pin. The engine stays at 5.0.14
`4ee43dc66c038f6deff1933e4fb8d42f52fafbec`; no Windows source changes were made.

No live provider question was sent. The user's existing app was not replaced/restarted.
Script conversations are in memory only; see `Docs/Learn/TutorPrivacy.md` for sharing scope.
## R pane: Output folder and the files a run writes — 11 October 2026

As the Windows script window: the R pane's toolbar has **Output folder** (opens the session folder in the Finder), and after each run the files the script wrote (charts among them) are listed as links the user can open with a click. `Tests/r-pane-driver.swift` writes a CSV from R, finds it listed once as a link, sees no list after a run that writes nothing, and finds the button enabled.

R pane, later the same day: Run script while a run is going stops that run and runs the edited script in a fresh session (as the Windows script window does); closing the tab already stopped a run. The driver starts a 20-second script, runs an edited one half a second later and finds only the edited output.

## Engine pinned to Windows main 40dd1e1d: the LOESS chart square — 11 October 2026

The shared LOESS definition opens R's svg device at 6 by 6 inches (Iain: the example chart should be square), so the chart reaches the report at 432 by 432 points and the Word export at 576 by 576 pixels; the R operations test and the Word-package check expect those sizes. The pin also brings the engine's run record, R script writer and recipes source files, which the Mac headless build compiles or excludes as the platform copies require. The manifest records 871 files.

## Engine pinned to Windows main 35610300: the method comparison scatter square — 11 October 2026

The shared MethodComparisonRegression definition draws the test-against-reference plot at 6 by 6 inches with equal axes (the line of equality at 45 degrees); the difference, residual and bias plots stay 6 by 4. Method comparison regression is still an explicit R deferral on the Mac (no calculation form yet), so the definition is carried for when that host is enabled. The manifest records 871 files; every suite and the native beta check pass at the pin.

## The Distributions calculator inverts, and records its boxes as Windows does — 11 October 2026

The Mac's distribution form (FullEngine/HostAmendments.cs) has the boxes the Windows calculator (ctlPDF) has, under the same names, and its Invert: with the value box (for the Poisson distribution, the mean) left empty and exactly one probability box filled, the value of that probability is found through the engine's own routines, as on Windows (gauinv, tfromp, ppchi2, ffromp, quantsr, tnct, poissoni, rhofromp, taufromp, with the same symmetries for small tails); the binomial distribution has no inverse. The boxes as they stand after the calculation go into the run's bag as inputs (value, df, df2, lower, upper, two_sided, asked: calculate or invert-lower/upper/two-sided), so the engine's RunRecord writes them into the record's parameters as on Windows; for the Poisson distribution the three probabilities are of exactly this count, this count or more, and this count or fewer. `Tests/test_distributions.py` (in test.sh) checks every box of every distribution against R, the eleven inverse cases of the Windows checks against R's quantiles, the recorded names, and the refusals (no box, two boxes, a binomial inverse).

## Engine pinned to Windows main b46f5f04: the R script writer binds recipe data by input name — 11 October 2026

The shared RScriptWriter lets a recipe's "# data:" header take an input of the run by its parameter name ("name = input", "name... = input", and NULL with a note when the run has no such input), for the 142 operations whose recipes Windows now carries. The Mac's current script generator is unchanged by the pin; the recipes and examples arrive with the run-record work, which uses the engine's writer. The manifest records 871 files; every suite passes at the pin.

## Engine pinned to Windows main a1063881: 177 recipes, the frames a follow-on inherits, real runs of every recipe — 11 October 2026

The engine submodule moves from b46f5f04 to a1063881 (the shared content is d7a993f0's: the two commits after it are the Windows script window's toolbar icons and their check). What the Mac takes: the record carries the frames a follow-on inherits from the run it continues (marked `inherited`, prompt empty) and keeps a setting the operation echoed as a result under the same name (the sample size calculators' `sd`); the writer makes control characters spaces in its comment lines (`Plain`), writes a Data line once, gathers the columns of several inputs of one name, and leaves out an inherited frame no variable of the recipe takes; the multiple linear regression recipe takes any column titles and any number of predictors; the recipes for the follow-on operations, the tables typed on screen and the other shapes: 177 operations in 155 recipe files (Content/R, byte for byte the engine's Assets/R), with the 354 example files of tests/RScript/examples (Tests/RScriptExamples). The README's count is 177.

`Tests/test_run_record.py` mirrors the Windows checks as extended there (Script.cs, Recipes.cs, FollowOn.cs, Regression.cs, RealRuns.cs) and goes further where the Mac runs every operation: the recipe header check admits a follow-on's parent parameters and frames (`inherits`) and the screen-typed grids, and now also requires every `name = input` binding to name a parameter (KappaScreen is the one known otherwise, below); the independent rendering of the writer's rules has `Plain`, the gathering of one name's inputs and the inherited exclusion; the "subset" comparison (every figure printed is among the help's) joins "cut"; the real runs cover 161 operations (MethodComparisonRegression, R-based and not hosted on the Mac, is the one deferral), with the example's named inputs served as pools (a frame asked once per group or repeat takes the next column), an optional frame the example lacks skipped, the columns and settings a form wants beyond the example supplied (the 2 by k trend test's scores, the survival plot's Kaplan-Meier S of each group, the survival plot's group count, Wei-Lachin's four repeats, Poisson regression's exposure), and the record compared with the example's columns under each input's name, allowing an entered frame's padding of a shorter column, a date typed as text recorded as the worksheet's serial day, and a sorted column for the plots; and a new stage runs the 12 follow-ons the manifest marks `inherits` from a real parent run (34 inherited frames checked against the parent's asked frames; the follow-on's script is the parent's where it asked for no frame of its own, and holds every line of the parent's where it did; the text is what the writer's rules give). The scripts run with the program's own R library on R's path, where `mcr` (the help's method comparison script) is installed when missing, as the program's R operations install what they need; `Content/R/session.R` puts the same library on the path for the R pane, so a script continued there finds `svglite` and `mcr`.

Results on this Mac: 54 checks; the 154 help scripts run; all 177 recipes written exactly as the writer's rules give and agreeing with the help's figures; 161 real runs complete, 142 leaving a record, all 142 scripts written as the rules give; 136 of 142 agree with the help. The six that differ are shared behaviour, raised with Windows and listed in the test as expected until changed there: Crosstabs (classifiers recorded as text under the category mode, where the recipe takes the help's numbers), KappaScreen (the recipe binds `data` where the grid's parameter is `responsesCrosstab`), LogisticRegression (the recipe's rest list `predictors...` takes the inherited prediction-grid source too: the writer's inherited exclusion covers named vectors but not the rest list), MiscRelRisk (the help's labels carry digits), SurvivalPlot and WeiLachin (a frame asked once per group or repeat keeps its last ask alone in the record, OperationRun.Note replacing the earlier note). LogRank, SizePaired and SizeUnPaired now agree and left the list. Kept on the Mac for now: the refusal of a record holding a control character in any string or key (RunRecordR.validated, ReportRHost), a stricter rule than the shared writer now needs; Windows writes such a record's script with the characters as spaces.

## Engine pinned to Windows main e99fe24a: two-level inputs, a frame asked once per loop pass, all 180 recipes — 11 October 2026

The six shared-code differences the Mac's real runs found are changed on Windows (kappa-screen.R binds responsesCrosstab; logistic-regression.R binds its inputs by name and the rest list leaves the bag's frames out when the run asked for frames of its own; a recipe that names every input it takes leaves the run's other inputs out, which covers a prediction's own grid; crosstabs.R scores its classifiers, numbers as numbers else the levels in order; OperationRun.Note keeps a parameter asked in each pass of a loop once per pass with that pass's value, the processor keeping a stack of loop passes, and the record writes the input's own value and holds the kept values of repeated pointer frames under keys `name`, `name#2`… named by the input's `held`). The record takes a two-level input: `"kind": "frame2d"` with `value.frames`, an array per block or group of its columns, and the grouped covariance's data as `"kind": "covariance"` in the same shape (each group's predictor levels first, then the outcome's replicates at each level) with its grid-asked confidence as the setting `ci`; a recipe binds either with `# nested: var = input` and gets a list of lists. With the recipes for ReplicateTwoWay, TwoWayNested and GroupedCovariance every analysis whose help shows the method in R has a script: 180 operations in 158 files, with 360 example files; the README's count is 180.

The Mac's part: `RunRecordR.requests` reads a pointer frame unless its values are kept under the input's own name or the key its `held` names, so a frame asked in several passes gives several requests of one name in the record's order, and `RScriptIO` keeps the host's frames as a queue per name, each of the writer's reads taking the next (before, a dictionary by name gave every pass the last frame's values). `Tests/test_run_record.py` follows the Windows checks as extended (TwoLevel.cs, RealRuns.cs with seven real runs, Script.cs over nested bindings): the nested header and the two-level kinds in the rendering of the writer's rules (a recipe naming every input it takes, the rest list without the bag's frames, a nested list of lists with the inner vectors named by their titles) and in the harness records; the binding check over `# nested:` and the grouped covariance's `ci`; the three two-level analyses run through the Mac's own prompts (the layout question, the number of groups or repeats, one grid per group or per repeat with subjects in rows and treatments in columns, the covariance's predictor series then each group's replicates per X level) with their records' frames checked against the examples; two inputs of one name over the threshold supplied as two frames in order, each read with its own values and no NOTE; MiscRelRisk compared as the Windows check does, every figure printed among the help's; and no expected real-run difference remains.

Results on this Mac: 55 checks; 180 of 180 recipes written exactly as the writer's rules give and agreeing with the help; 164 real runs complete (method comparison regression still deferred), 145 leaving a record, all 145 scripts written as the rules give and all 145 agreeing with the help; the 12 follow-ons from a real parent with 34 inherited frames. The desktop help was re-imported from the same Windows commit in a commit of its own (982 files, the R script window's own topic among them; `Tests/test_desktop_help.py` passes: 167 context IDs and the menu links resolve).

## Method comparison regression through R; the control-character refusal removed — 11 October 2026

The last R-based deferral goes: MethodComparisonRegression (Deming and Passing-Bablok regression through the mcr package) runs on the Mac as LOESS does, through the engine's R step. The operation's own script installs mcr into the program's R library when it is missing, as on Windows; its charts come back as inline SVG through the svglite shim, the test against reference plot square (six by six inches, 432 by 432 points) and the others wider (432 by 288). The definition's precondition asks `RController.PreferredRVersion()` for the installed R's major version; the Mac controller answers it from Rscript itself (`cat(R.version$major, R.version$minor)`), read once per Rscript path, null when R is not installed (the dialog then shows the definition's own message about R 3.0.0). The menu entry loses its `unavailable` text, so every operation of the menu is hosted (test_menu: 208 input hosts, nothing deferred); the help replay's deferral line goes as dead code (the page's example carries no figures for the replay to match, so the replay never reached it).

`Tests/test_r_operations.py` runs the help's example (Plasma against Serum Creatinine, 108 pairs of the Agreement worksheet) with Deming jackknife intervals and the two charts: the report shows the help's figures (slope 1.054539, SE 0.024883, 1.005207 to 1.103872; intercept -0.058913, SE 0.034375, -0.127066 to 0.009239), the same as R called directly through the package on the same data to six places; the script is shown; the record carries the two frames, the settings and the recipe flag. The form's defaults (Deming jackknife and Passing-Bablok bootstrap, the test against reference plot each) run twice, the second from the first's seed, and give the same report. The run-record harness no longer defers the operation: its real run through the Mac's prompts agrees with the help. The R-operations test shares the program's R library (a symlink from its temporary STATSDIRECT_R_FOLDER) so that svglite and mcr are not downloaded again on a machine that has run the program.

On Iain's instruction the Mac-only refusal of a run record holding a control character in any string or key is removed (`RunRecordR.validated`, `ReportRHost`): the shared writer makes each one a space in its comment lines (`Plain`), escapes it in its string literals (`Quote`) and admits only letters and digits into variable names (`SafeName`), so a record from a file with a line break in its title validates as written and a live one is scripted with the break as a space, the head one comment. One character stays refused: U+0000, which R cannot hold in a string at all (the writer's `Quote` writes it as `\u0000`, which R's parser rejects with "nul character not allowed", stopping the whole script before any line runs), raised with Windows for the writer to make a space as `Plain` does. The native check (report-export-driver, section 8) asserts the neutralisation, the NUL refusal from a file and for a live record, and keeps the refusals of a record without a timestamp. The adversarial review of the change set (23 agents) also found that the script shown with a method comparison result set its working directory to the run folder the Mac deletes after the run, so a user running the shown script stopped at `setwd`: the head now creates the folder it names, and the R-operations test runs the shown script through Rscript.

## Engine pinned to Windows main 9562045a: a column that moved along the sheet is found again; every follow-on's recipe; the report's find bar; no NUL refusal — 11 October 2026

The record's pointers go stale when an analysis writes its result columns to the left of its data, or a column is inserted or removed by hand, because the record is written at the report step before such output (Iain's first question about the record). Windows fixed it in the reader rather than the record: `ColumnLocator.Find` looks for the column by its hash, and by its title when it has one, first at the recorded place and then one column at a time to the right and the left within 64; `FrameReader` reads single columns at the candidate places when a column's hash no longer matches, sets the pointer's column to the new place (so the script's "column n" comment is right) and marks the values moved; the writer adds "NOTE: "title" has moved along the sheet since the analysis ran, by columns inserted or removed to its left; its values are as they were", and only a column whose values really changed is reported changed.

The Mac mirrors the reader in two calls of the script entry (FullEngine/RScriptIO.cs, Sources/ReportRHost.swift): the engine's read of a frame looks for a column whose hash no longer matches among the candidate columns the host supplied with the frame (`candidates`, each a single column over the recorded rows with the sheet's own title), through the shared locator; when the frame carries none, the reply's `relocate` names each such column by the frame's index, its place within the frame, its recorded column and rows; the Mac then reads the band either side of each (as many columns as the cell limit allows, from the open grid or the workbook file, the title row read as the title when the pointer has one) and calls again. The status line counts the columns found again beside those changed. The locator's cases of tests/RScript/Relocate.cs run through the entry in `Tests/test_run_record.py` (the first call naming the stale columns; a column inserted to the left, both columns found one to the right with their new places and their values; columns removed to the left found to the left; changed values found nowhere and noted as changed, the same values under another title not taken; a column beyond the reach; without a title the hash alone; without a hash the recorded place kept), and the native driver (report-export-driver, section 3b) inserts a column to the left of a typed worksheet's data and gets both columns found again, noted as moved with their new places and the values as they were, the status saying so.

Windows took the Mac's NUL finding into the shared writer (b4737a6b: `Quote` writes U+0000 as a space, as `Plain` gives a comment line, so a title, a value or a setting holding one no longer stops R's parser; tests/RScript/Script.cs checks it), and the Mac's NUL-only refusal goes with it: a record with a NUL validates as written and a live one is scripted with the NUL as a space, which the native check asserts.

At 9562045a every operation that continues one with a recipe (its prerequisite operation, or the root of a chain of them) takes the root's recipe with `inherits = root`: 47 more (the logistic, Cox, Poisson, simple linear and linearized-estimates follow-ons, one way's multiple comparisons, PCR, probit and the rest), 227 operations in the manifest with their roots' examples, and the record's inherited-frames loop writes an inherited two-level frame (`frame2d`, inherited true), which TwoWayNestedMeans needs; Iain had found that Continue in R on a logistic follow-on gave the data alone. The Mac harness takes the manifest's `inherits` as it is, so its follow-on stage now runs all 59 inheriting operations from a real parent, accepts an inherited two-level frame against the parent's, and requires every follow-on of a recipe'd parent to have a recipe, as tests/RScript/Script.cs does.

A pictured tour of the app, `Scripts/app-tour.sh` with `Tests/app-tour-driver.swift`, builds a test copy of the app whose main program opens the example workbook, runs a paired t test through its form, continues it in R, opens the help and calculator panes and the learning window, and saves PNGs of the window pictured from inside the app (an app may always picture its own windows; a screen recording permission is not needed), for a look at the app from a session without one.

The shared report view on Windows gained find and replace for its find bar (window.find round to the start; insertText on a selected match that is the term; every match replaced from the start, counted); the Mac report window gets the same bar (Sources/ReportFind.swift: Edit > Find, Find Next and Previous, Replace, Replace All, Match case) with the same page calls, and the beta driver checks the seven behaviours of tests/WebReports/FindReplace.cs against it.

## Engine pinned to Windows main 449b1adf: recipes install the packages they load; Open in R — 11 October 2026

Windows's recipes now install a package before loading it when it is missing (`if (!requireNamespace("x", quietly = TRUE)) install.packages("x", repos = "https://cloud.r-project.org")` before each `library(x)`; the six survival recipes, the Gini bootstrap's boot and the method comparison's mcr), with the same line in the help's R code for those topics; the manifest is unchanged. The Mac takes the eight recipes and the examples as they are and adds the rule to its header check: every `library()` in a recipe has the guard. The help bundle is re-imported from the same commit (the R script window's topic now describes Run, the session look and Open in R; 982 files).

The Windows script window gained "Open in R": the script saved as an R file named after the window in the user's StatsDirect/R folder and opened in RStudio when installed, else in R's own window. The Mac's R pane gets the same button beside Save script: the script is saved as "<window title>.R" in the program's R Scripts folder (Application Support/StatsDirect Viewer/R Scripts) and opened in RStudio (org.rstudio.RStudio) when installed, else in R.app (org.R-project.R), else in whatever opens R files; the state line says which. The Windows window's output pane now reads as an R session (each command after its prompt with its output under it); the Mac pane has shown the session that way since it began (session.R sources the script with echo and print.eval). The beta driver checks that Open in R saves the file under the expected name with the script's text (the opening of an application is left out of the headless run).

## Engine pinned to the Windows release v5.1.0 (84706e46) — 11 October 2026

StatsDirect 5.1.0 for Windows is released (tag v5.1.0 = 84706e46 on main; the GitHub release published, the installer on the website). The tagged commit is the changelog on top of 449b1adf and a Windows-only help-check change, so nothing in the engine, the recipes or the help bundle moved since the previous pin; the Mac's pin moves to the release commit so that `Content/engine-info.json` names the released engine (5.1.0 at 84706e46), with the manifest regenerated (872 files) and the suites run again on the build.

## Engine pinned to Windows main 3cc4cbc9: the recipes take the run's options and confidence level; a skipped setting is NULL — 11 October 2026

A reviewer of the 5.1.0 scripts found that the recipes had been written for the help's examples and ignored the options a run had set: a multiple linear regression's script fitted an intercept and ignored the weights whatever the run's options, a logistic regression's assumed three predictors, an intercept, grouped counts and a 95% interval, a Poisson regression's eleven predictors and an exposure, a polynomial regression's degree 2, a Cox regression's no strata and the first predictor alone, a log-rank's the help's own stratified example, and so on through 34 recipes; on a recheck, intervals fixed at 95% where the run's level should rule. Windows rewrote them (1c6520d1, a97c4e89): every recipe binds the run's options in its header (`# settings:` lines) and takes the run's numbers of predictors, series and groups, with individual logistic responses merged by covariate pattern as the report does, the Cox model stratified as the run was, the log-rank's stratified test on the run's strata with the run's weighting method, the kappa's table of weights as given, the Gini's frequency weights, the effect size's type, the logit's and probit's log doses and centile, the meta-analyses' types and standard errors, the 2 by 2's study type and exact test, the LOESS formula over the run's predictors, the method comparison's regressions and seed, principal components of the covariance matrix through a new pca-covariance.R, and every interval at the run's confidence level (Poisson confint, the conditional logistic summary by column position with backticked titles, the exact limits of the log-rank, rate and diagnostic analyses, the non-central limits of the inconsistency, the life table's Monte Carlo quantiles, the agreement's F quantile, the slope's and the Mann-Whitney difference's limits); the help's own data and sizes left in some scripts (Brown's G of the help's births, the z test's first and last 50, the agreement's three dimensions, the normal plot's four values of 75) are cut; and the Mac takes the eleven more recipes of 9af538cb and 3cc4cbc9 with the rest. The writer (ab79862d) writes a bound setting the run skipped, or was not asked for, as `x <- NULL   # the run had no x` rather than leaving it out (the script stopped on the missing name), and a list as `list(...)`; the record keeps a pick from a list (the agreement's reference observer) as a JSON array of booleans. The Windows R runner now gives each run of a script files of its own (0f9b04c5): the Mac pane has always run each script from its own session folder and a file of its own, so there is nothing to mirror there.

The Mac takes the recipes, the manifest (227 operations, 158 files) and the regenerated examples as they are, and the shared writer and record compile into its engine unchanged. `Tests/test_run_record.py` mirrors the writer's new settings rule in its independent rendering (a setting held as null or a list written as its literal; one absent written as NULL with the note); its real runs answer a setting given as null by skipping the optional prompt, as a Windows run without it (MiscRelRisk's population proportion exposed, so that its record has none and its script says so), a list of options as the form sends them (the method comparison's regressions as flags, a pick from a list as indices); and the record check passes over an optional input the example leaves out and the settings the dialog asks only on another branch (the Fisher test of a cohort study, the control responders when there are controls) or never (the normal plot's score method, held by the chart options; the method comparison's regressions, recorded as a boolean each). The harness gains the Windows checks of tests/RScript/Options.cs, Options2.cs and Options3.cs: 40 runs through the Mac's own prompts with the options, sizes and confidence levels the help's examples do not have (a weighted regression without an intercept; individual logistic responses with one predictor and a 99% interval, grouped counts without an intercept and with prior weights; Poisson counts alone and with an exposure and prior weights, at 95% and 99%; a cubic; a stratified Cox model; a conditional logistic regression of ten pairs, at 95% and at 99% with a predictor titled with a space; a stratified log-rank test with the Gehan-Breslow weight; quadratic and user-weighted kappa; the Gini coefficient of frequency-weighted values; the weighted mean difference, effect sizes given and the exact and inconsistency limits at 90%; the z test with the population standard deviation; principal components of five items, of the correlation and of the covariance matrix; the logit on log doses with centile 80; relative risks with standard errors; proportions by Miller's inverse and each study's exact limits at 90%; a cohort 2 by 2 without the exact test; a crossover with baselines; a time series with a zero at time 0; the number needed to treat at an expected risk; the attributable risk with and without the proportion exposed; a reference range of 250 values with the conservative limits; an abridged life table with utility weights; the universal agreement coefficient with observer 2 as the reference; the slope, the Mann-Whitney difference, the diagnostic test's exact odds ratio, three raters' intraclass correlation, the pooled rate ratio's exact limits and the Mantel-Haenszel inconsistency at 90%), each run's script written by the engine and run in R, and the figures R prints compared with the engine's scalar outputs or with the report's own lines where the figure sits in a table (coefficients, odds ratios, eigenvalues, a subject's area under the curve, a study's limits); the bar chart of four series, the box plot of three groups and the records Windows builds by hand (LOESS over two predictors, the method comparison's Deming line with Wald limits, the linearized estimates' model, the normal plot's score method, the summary's two centiles) are built from examples as Recipes.cs builds them and their scripts run. Two differences of route from the Windows checks: a run that compares a confidence level asks it (the analysis preference "use the default confidence interval" off), and the dialog, as on Windows, offers to treat an integer predictor of 3 to 11 distinct values as categories, which the Windows checks' hand-built frames never meet; the Mac check answers "treat as a continuous variable" to run the same model. The meta-analyses' exact methods are a preference of the program on both sides (the Windows checking host's MetaExact; the Mac's `meta-exact` analysis preference), on where the exact limits are compared.

The Mac's real runs at 2570f206 found two of the new recipes binding a setting no dialog run records, on Windows as on the Mac: the method comparison's `methods` (the dialog records each regression as its own boolean, never the list, so the script's methods was NULL and `fits[[1]]` stopped) and the normal plot's score method (a chart option, never in the bag, so `switch(as.character(NULL))` stopped). Windows changed both at 3cc4cbc9 (5f960c38): the method comparison recipe binds the nine option booleans as the dialog records them and takes the ticked ones, and the normal plot's preamble sets the van der Waerden default with a note that the run does not record the score method; its header check now reads each definition without its XML comments (a parameter commented out is asked of no run) and admits the options of a set of options as recordable settings, which the Mac's header check mirrors, and its Options2.cs runs both operations through the engine, as the Mac stage does (the regressions answered as the nine booleans, the normal plot with no setting). The real-run stage keeps one expected difference, the 2 by 2: the help's example takes the Fisher test, which the dialog asks only for a cohort or neither study, so a case-control run's script prints no Fisher P, as the engine's report for that run. The agreement analysis offers its exact P simulation only when no observer is marked as the reference, and the regenerated example marks observer 1, so the follow-on stage runs that parent without the mark.

Suites at this pin: test.sh 486 checks, the report export suite 44, the beta check 61, all exit 0; the run-record harness 113 checks (227 of 227 recipes agree with the help; 165 real runs, 145 of 146 recorded runs' scripts agreeing with the help with the one listed; 59 follow-ons).

## Engine pinned to the Windows release v5.1.1 (ca768f1e) — 11 October 2026

StatsDirect 5.1.1 for Windows is released (tag v5.1.1 = ca768f1e on main; the GitHub release published as Latest; the signed build passed the Windows release run). The tagged commit is the version number and the changelog on top of 3cc4cbc9 (the fifteen Continue in R entries closed as 5.1.1), so nothing in the engine, the recipes, the manifest or the help bundle moved since the previous pin; the Mac's pin moves to the release commit so that `Content/engine-info.json` names the released engine (5.1.1 at ca768f1e), with the manifest regenerated (872 files) and the suites run again on the build: test.sh 486 checks, the report export suite 44, the beta check 61, all exit 0. Codex merged its AI dock and combined-form work into main (2de31e4) while this pin was being checked; rebased on that merge, test.sh gives 554 and the report export suite 45, exit 0, and the beta check was intermittent in two checks the merge brought (3 of 5 runs failed): the write-back driver's selection of the dose column by synthetic mouse events on the grid canvas, which the grid can take before its pointer handling is attached, and the report driver's read of the toolbar width field in the same turn as the click that selects a chart, before the toolbar follows the selection. Neither touches the engine pin or the product; both drivers now wait for what they read (the header click repeated until the grid shows the selection; the width field read until it is enabled), and the beta check passes at 62.

## Engine pinned to Windows main 99493c03: the toolbar's R button; help re-imported — 11 October 2026

On Iain's ask, Windows added an R button to the main toolbar after the Help icon, shown while a report is active (a5e54cc5): it continues in R the result the cursor or selection is in, else the latest result that has a record of its run, as the right-click menu's Continue in R continues the result under the pointer; a report with no recorded result says so in its status line ("No result to continue in R: run an analysis into this report first."); the editor host answers a `currentTarget` request with the result, how it was picked (selection, latest or none) and whether it has a record, so that a text entry the cursor is in is reported as such rather than another result's script opened. tests/WebReports/CurrentResult.cs checks the pick (the latest with a record and not the last entry; the selected result; a note without a record reported as such; none in an empty report); the help bundle's R script window topic names the button (99493c03). No engine, recipe, manifest or record change.

The Mac's report page already carries a Help and an R button in its format row (Codex's Content/Mac/report-host.js, 2de31e4), which followed the entry the cursor was last in and were disabled when that entry had nothing. Under the rule that the Mac's report functions keep parity with Windows's, the R button now picks its result as the Windows button does: the entry the selection or focus is in now (reported even without a record, so that the click says "<title> has no record of its run to continue in R"), else the latest entry that has a record, else nothing, when the click puts the Windows status line text in the Mac's; the button carries the Windows tooltip ("Continue in R: the result the cursor is in, or the latest result, as an R script", or "Open Data and Settings in R: …" for a result without a recipe) and reports its pick in `data-how` and `data-target` for the checks. The Help button keeps its contextual rule (the entry the cursor was last in, disabled when it has no help page). The report driver's Mac controls check now walks the CurrentResult.cs cases: no recorded result (none, the status line); the selected result; the text entry the cursor is in (selection, no record, the status line); the cursor in no entry with a note appended after the recorded result (latest, not last). The help bundle is re-imported from 99493c03 (982 files).

Suites at this pin: test.sh 554 checks, the report export suite 45, the beta check 62, all exit 0.

## Engine pinned to the re-released Windows v5.1.1 (575d7e58) — 11 October 2026

Windows rebuilt 5.1.1 from the head with the toolbar's R button and re-released it: the tag v5.1.1 moved to 575d7e58 (the changelog commit on 99493c03, which folds the button's entry into the 5.1.1 section; the GitHub release's notes replaced, the version string unchanged). Nothing in the engine, the recipes, the manifest, the record or the help bundle moved since the previous pin; the Mac's pin moves to the release commit so that `Content/engine-info.json` names the released engine (5.1.1 at 575d7e58), with the manifest regenerated (872 files) and the suites run again on the build: test.sh 554 checks, the report export suite 45, the beta check 62, all exit 0.
## 2026-10-12 — Startup, recent documents and R setup alignment

The local review build `.build/cross-platform-final/StatsDirect.app` opens directly into a
worksheet. Finder/Open With and File/Open share the import path; an early open event
waits for window construction. A successful import replaces only the untouched
startup sheet. An edited sheet or failed import preserves open work. File/Open
Recent uses the system recent list, records successful open/save operations and
excludes bundled examples. Alternate document associations preserve user defaults.

Open in R now uses the guided installer when R is missing, then resumes the requested
action with the current script. Reset clears pending external-open intent. Native
injected tests cover download failure/retry, incomplete installation, postponement,
active download cancellation, repeated Run resuming once, and reset before a later
Run. No actual installer is executed. Separate package/download checks pass runtime
detection, checksum/signature/URL validation and six HTTP/cancellation cleanup cases.

`Scripts/test-startup-r-setup.sh` passes its native checks, and its Launch Services
launch opens the actual requested file without executing the script. The broader
acceptance pass also passes learning workspace/provider/course packs, script AI,
paired t/agreement, actual R output and external startup, all 101 parent/follow-on
paths (67 operations), report editing/clipboard/HTML/PDF/DOCX (49 PASS groups), and
unified toolbars (20 PASS groups). Learning JavaScript: 27 passing tests. AI tests use
the local mock transport; no live model request or email is sent.

The final learning-workspace run also checks that tutor-generated paired/agreement
reports retain each engine heading once and use the same Creole colours as
menu-generated reports. The native tutor host no longer prepends a duplicate title.

Release compilation, 1,552 distribution checks, matching debug symbols and strict
deep signature verification pass. Logs are `.build/parity-*.log` and
`.build/startup-r-setup-checks.log`. Shared editor and engine source are unchanged.
This is an unreleased local review build; see
`Docs/cross-platform-acceptance-2026-10-12.md` for cross-platform scope and limits.

## Script AI reading during streaming — 12 October 2026

The native conversation updates only the changed attributed-text suffix. It keeps
the current selection and viewport, follows new output only when already at the
bottom with no selection, and ignores identical completion updates. New or changed
conversations reset independently. Sharing and request handling are unchanged.

`Scripts/test-script-ai.sh` passes all 44 native checks using the local mock
transport. Seven streaming checks cover following a growing reply, reading earlier
text without a selection, selecting and copying Unicode text, suppressing following
while selecting, resuming at the bottom, and retaining position and code formatting
at completion. The keyboard fixture posts Command-Return through the application
event queue so it reaches the existing local key monitor.

Release build, matching symbols and strict deep signature verification pass for
`.build/ai-stable-reading/StatsDirect.app`. Logs: `.build/script-ai-streaming-checks.log`
and `.build/ai-stable-reading-build.log`. Mac-only host/test changes; no engine or
shared editor changes, live AI requests, commit, push or release.

## Script AI layout and Help ordering — 12 October 2026

Sharing controls now precede Your question, its composer and Send/Stop; Conversation
and its history follow. In short docks the upper controls scroll while history
retains a 100-point minimum. Confirmation still collapses sharing, focuses the
composer and clears a stale confirmation reminder. Each subsequent shared question
still requires consent. The Script toolbar remains AI followed by text-only Open in R.
Example workbook is the final Help menu item, using its existing command.

All 54 checks in `Scripts/test-script-ai.sh` pass. These include expanded/collapsed
order, short-dock access, drafts across script switches and dock reopening, consent,
keyboard sending, cancellation, stable streamed selection/copy/reading and pane
geometry, plus invoking the final Help item and reading the bundled PEFR workbook.
Expanded, confirmed and short-dock captures were visually checked under
`.build/script-ai-layout-output/`. No Auto Layout constraint warnings were logged.

The review build is `.build/ai-layout-final/StatsDirect.app`; logs are
`.build/ai-layout-checks.log` and `.build/ai-layout-final-build.log`. Release compilation,
matching symbols and strict deep signature verification pass. No engine/shared-editor
changes or live AI requests; nothing committed, pushed or published.

Subsequent toolbar correction: the Script window now uses an R+ icon immediately
after AI for its existing Open in R action. The accessible name and overflow-menu
label remain Open in R. The native icon was visually checked; all 53 R integration
checks and the Release build pass (`r-plus-toolbar-checks.log`,
`r-plus-toolbar-build.log`). Review build: `.build/r-plus-toolbar/StatsDirect.app`;
strict deep signature verification passes. This is a Mac-only icon/host change.

Subsequent menu correction: Window now precedes Help in both the macOS menu bar
and the in-window menu row. Within Help, Example workbook has its own section
before the update commands, and About StatsDirect is last. This supersedes the
earlier Example-workbook-last arrangement above. All 55 native Script AI/layout/menu
checks pass, including invoking Example workbook and checking its PEFR data.
The Release build at `.build/help-menu-final/StatsDirect.app` passes matching-symbol
and strict deep signature verification. Logs: `.build/help-menu-final-checks.log`
and `.build/help-menu-final-build.log`. No engine or shared editor changes.

Script toolbar contrast follow-up: native buttons (including More) explicitly use
the system label tint. Enabled commands no longer use the default muted template
grey; AppKit retains disabled/inactive-state distinctions and dark-mode adaptation.
Light and dark preview renders were visually inspected. All 53 existing R integration
checks pass, including editing, overflow and Open in R. The Release build at
`.build/icon-contrast/StatsDirect.app` passes strict deep signature and matching-symbol
verification. Logs: `.build/icon-contrast-r-checks.log`, `.build/icon-contrast-build.log`.
Only the Mac native toolbar presentation changed; no shared editor or engine changes.

## Chart alignment — 12 October 2026

New Mac report charts default to left alignment. Left/Centre/Right now act on a
single selected chart or picture; text alignment is retained, and mixed selections
do not accidentally target the first chart. The selected alignment survives resize,
Fit, public HTML clipboard/paste, save/reopen and HTML/PDF/DOCX export. The resize
handle follows the free corner, preserving left/right anchors or the centre.
Alignment and resizing use the existing report undo/redo history.

The dedicated `--alignment-only` native checks and the full report suite pass.
Checks include toolbar and native Format commands, pressed/disabled states,
keyboard/toolbar focus, no-op alignment, single-step undo/redo, Escape cancellation,
text and mixed selections, responsive reopening, rendered PDF pixel positions and
actual DOCX drawing paragraphs with SVG/PNG fallbacks. Existing report editing,
transfer/deletion, legacy RTF import, Creole styles, Office numeric clipboard and
real engine/R report checks also pass. All eight Report JavaScript tests pass.

Release build `.build/chart-alignment/StatsDirect.app` passes 1,552 distribution
regressions, matching-symbol verification and strict deep code-signature checks.
Packaged report bundles and Mac report stylesheet match the final source assets.
Logs: `.build/chart-alignment-checks.log`,
`.build/chart-alignment-full-report-checks.log`, `.build/chart-alignment-build.log`.
Rendered PDF and reopened HTML captures are in `.build/report-export-output/`.

This changes the Mac copy of shared `Report/{chart-size,editor,export,fragment,import}.mjs`
and generated report bundles, alongside the Mac-only default stylesheet. Released
Windows and the calculation engine are untouched. No commit, push, publication or
restart of the user's running application was performed.

During the subsequently authorised Windows catch-up, a Windows native regression
found report margins retained on standalone SVG downloads. Both editor copies now
strip only root margin declarations in `exportableSvg`, preserving paint/font
styles and the source. The Mac native alignment suite passes the added assertion
for all three alignments and the existing undo/resize/clipboard/HTML/PDF/DOCX checks;
all eight Report JavaScript checks pass. Log: `.build/chart-alignment-svg-checks.log`.
The refreshed `.build/chart-alignment-svg/StatsDirect.app` contains the same verified
Release binaries with regenerated report assets. Deep/strict signature and matching
debug-symbol checks pass. The user's running application remains unchanged.

The full native report suite also passes after the SVG cleanup, including chart
PNG pixels, editing/transfer/deletion, RTF import, engine/R run records, styles,
Office clipboard and HTML/PDF/DOCX round trips. Evidence:
`.build/chart-alignment-svg-full-report-checks.log`. Packaged editor assets match
the final regenerated bundles.

Pre-commit source handover: rebuilt Grid, Report and Learn assets and confirmed a
second clean rebuild produces identical files. This refreshes the worksheet
bundle's embedded shared AI/R+ icon definitions. All 110 Grid/Report/Learn JavaScript
checks pass (`.build/precommit-js-checks.log`); no application or engine logic changed
after the native acceptance runs above. Commit identity is Iain Buchan
<buchan@liverpool.ac.uk>; source publication is on the development branches without
an installer or application release.

## First-use ChatGPT installation — 12 October 2026

The Mac now downloads the pinned OpenAI app-server only after an explicit
**Use my ChatGPT** selection in Learning or the script AI dock. The setup panel
shows progress, cancellation and retry, then continues the existing browser
sign-in flow. Passive account checks and opening either pane never install it.
Offline lessons remain available. The approximately 94 MB download is installed
under the user's Application Support directory without administrator privileges;
the existing `ChatGPT Tutor` account storage and Keychain identity are retained.

`Content/Tutor/runtime.json` pins version 0.157.1, the official GitHub release,
archive hash, all five payload files and the OpenAI publisher identity. Installation
uses an exclusive cross-process lock, private staging and an atomic directory
exchange when repairing an existing version. Cancellation cleans partial files;
a subsequent attempt removes staging left by a force-quit. Archive/file hashes
and publisher checks precede installation and cached-file startup. The official
licence and notice were compared byte-for-byte with the pinned upstream tag.

Validation performed on Apple Silicon:

- `Scripts/test-tutor-runtime.sh --real-root "$PWD/.build/first-use-real-runtime"`:
  download faults (404, forbidden redirect, corruption, excessive size and
  truncation), cancel/cleanup/retry, lock contention, damaged-file repair, failed
  repair preservation, symlink rejection, stale staging cleanup and offline reuse.
  A fresh real GitHub/CDN download also passed all hashes and publisher checks.
- `Scripts/test-tutor-setup.sh .build/ai-first-use/StatsDirect.app`, with the isolated
  real runtime cache: passive Learning/script opening, explicit setup, duplicate
  suppression, native progress/cancel/retry/close, retained drafts and credentials,
  policy changes, cached setup reaching the normal signed-out connection dialog,
  and absence of bundled AI executables. The panel was visually inspected.
- `Scripts/test-tutor-protocol.sh`: mock sign-in/completion, streaming, host tools,
  cancellation, retry, usage limits, sign-out, disconnect recovery and policy.
- `Tests/probe-chatgpt-runtime.py`: the freshly installed real signed-out runtime
  accepts strict configuration, isolated dynamic tools, thread/turn schemas,
  interrupt and unsubscribe. No live account or model response was used.
- `Scripts/test-script-ai.sh`: existing script AI consent, conversation, toolbar,
  document-scope and cancellation checks pass. All 34 Learning/tutor-data
  JavaScript tests pass.
- `Scripts/test-learning-workspace.sh`: native consent, exact worksheet reads,
  engine-generated results, stale-data rejection and offline policy behaviour pass.
- `Tests/run_beta_feedback.py --privacy-only`: combined native privacy checks
  pass. Its compile list now includes the existing chart-alignment helper, which
  was missing from that harness.
- The full Release build passes, including 1,552 engine distribution checks,
  matching debug symbols and strict deep code-signature verification. Packaged
  runtime metadata/notices match source; no AI runtime binary remains in the app.
  The application is approximately 240 MiB smaller than the preceding local build.

Evidence is in `.build/tutor-runtime-tests.log`, `.build/tutor-setup-tests.log`,
`.build/tutor-protocol-tests.log`, `.build/tutor-runtime-probe.log`,
`.build/first-use-script-ai-tests.log`, `.build/first-use-learning-js-tests.log`
`.build/first-use-learning-workspace-tests.log`, `.build/first-use-privacy-tests.log`
and `.build/ai-first-use-build.log`. The test download and sign-in storage are
isolated from the user's installed application and credentials. The running
application was not restarted. The engine pin and shared report editor are unchanged.

## The report toolbar's R button disables for a note without a record — 12 October 2026

Asked which is the better practice for the toolbar's R button when the cursor is in a note that has no record of a run, disable or notify, Iain chose disable: a toolbar button is scanned rather than read, so its state carries the information, as Bold, the alignment buttons and the Mac's Help button already do for a selection they cannot act on; a message is for a command invoked with intent, the menu or a shortcut. The Mac button now disables when the selected entry has no record and when the report has no recorded result, with the reason in its tooltip ("put the cursor in a result; this text has no record of a run", "run an analysis into this report first"), and still takes the latest result that has a record when the cursor is in no result; the native handler keeps the Windows status line text for a request with no result. The Windows branch already disables; the tooltip wording was sent to the Windows session for its button. The report driver's Mac controls check walks the same four cases with the new states.

## Engine pinned to Windows main 6c3a665f: Codex's Windows work merged; the R button's tooltips — 12 October 2026

On Iain's "merge and push on both", Windows main took Codex's feature/windows-unified-toolbars (ba61512c: one document toolbar per window type with the same order and glyphs as the Mac's, the shared editor copy equal to the Mac's file for file, Learning and the script AI dock, guided R installation) and, after Iain chose disable over notify, the report toolbar's R button disabled on a note without a record and in a report with no recorded result with the reason in its tooltip, in the Mac's wording (106393a9, its four checks 8eb495e9, changelog d8ac722c), then Codex's first-use download of the ChatGPT connection component (6c3a665f). The engine, operations, recipes, manifest, records and help bundle are unchanged from 575d7e58; one new source file, StatsDirectUI/R/RInstallation.cs, is the Windows installer of R (CRAN's download verified by Authenticode through wintrust), which the Mac's engine project leaves out as it leaves out the Windows R controller, the Mac having its own installer. The pin moves so that `Content/engine-info.json` names the head the two sides now share, with the manifest regenerated (873 files).

Suites at this pin: test.sh 556 checks, the report export suite 57, the beta check 72, the unified toolbar suite 20, all exit 0.

## Engine pinned to Windows main 1bf97548: Windows 5.2.0 — 14 October 2026

Windows main moved on 13 October to version 5.2.0 (5cf8689b, changelog 9d62a829) with the Help menu taking the Mac's order (Example workbook before About StatsDirect, which stays last), the Script AI conversation as a page that follows a reply as it arrives, replies read as UTF-8 and a dropped connection that says why, Send reconnecting by itself, Open in R and Open R code replaying the shared source and the earlier R blocks with the worksheet values the tutor read, the conversation view recreated after a renderer crash, the Learning pane keeping a selection and reading position through streamed chunks (the Mac's conversation-view.mjs applied to the vendored lesson app), and Codex's verification of the signed 5.2.0 build. The engine, operations, recipes, manifest, records and help bundle are unchanged from 6c3a665f (the new help topics are written in the help repository and not yet in the Windows bundle); the pin moves so that `Content/engine-info.json` names the head, with the manifest regenerated (873 files). The Mac counterparts of the Script AI and Learning fixes are Codex's two commits on feature/mac-unified-toolbars after the merge, taken next.

Suites at this pin: test.sh 556 checks, the report export suite 57, the beta check 72, all exit 0.

## Engine pinned to Windows main 406d2557: the 5.2 help bundle — 14 October 2026

Iain had the Windows help brought up to the 5.1 and 5.2 features (help source iain-buchan/statisticalhelp master e5ce524; Flare's desktop output committed to the Windows repository at 406d2557, 416 files): new topics for Script AI (the AI assistance button and pane, the user's own ChatGPT account, the first-use download and sign-in, what each Send sends and the per-question sharing behind the no-person-identifiers confirmation, the reply page's Copy, Open in R, Open R code and Stop, the DisableOnlineTutor policy), Learning (the shared lesson library, the tutor and what it is told, document sharing with confirmation, the learning record and its exports, Learning Options) and the Report window (results as items with run records, the toolbar and its overflow, selecting a result, delete and undo, drag moves and copies, the right-click menu with Continue in R and Save chart as SVG or PNG, chart alignment and resizing, copying into Office, Save As HTML, Export to Word or PDF, the find bar); the Example topic rewritten as Help > Example workbook; the Help, Tools and About menu topics and the seventeen old report topics rewritten; Exporting graphics become Saving a chart; the licence topic listing WebView2, the editor's and lesson library's packages, PdfPig and OpenAI's Codex app server; and Data/Alias.xml carrying SCRIPT_AI 1402, LEARNING 1403, EXAMPLE_WORKBOOK 1404 and REPORT_WINDOW 1405. The Mac re-imports the bundle (987 files) and moves the pin; the engine, recipes and manifest are unchanged from 1bf97548. Neither program yet asks for the four new aliases from its Learning and Script AI panes; that follows Iain's word on both.

Suites at this pin: test.sh 556 checks, the report export suite 57, the beta check 72, all exit 0.

## After Codex's merge of the Mac AI and Learning fixes: the drivers follow, and the marked notice — 14 October 2026

Codex merged its two commits (69e5f78, 0a112bae: the Mac counterparts of the Windows 5.2 Script AI and Learning fixes, with the eight lines the tutor's script instructions gained on Windows, Sources/ConversationRScript.swift, the recovery of a failed conversation view and a selection kept while a reply streams) into main itself (cbccc10, on 622c6d3). Three things follow here. A lesson's R block now opens in R as a reviewable replay (a header saying nothing has been run, the block under its label, the shared source and earlier blocks before it when there are any), as the Windows script window's Open R code does, so the beta check expects the replay in the pane and in the file Open in R saves, rather than the bare block. The R integration suite writes its picture of the narrow script window into the folder the unified toolbar suite makes, and failed when run on its own; it makes the folder itself now. And the Learn bundle contains marked 4.3.0, imported by Learn/rich-text.mjs from the Grid package's modules, which the notice generator in Learn/build.mjs did not list (the Windows session noticed in its vendored copy); the generator reads marked's notice from there and Content/Learn/THIRD-PARTY-LICENSES.txt carries it. The script AI suite's Command-Return check timed out twice on Codex's tip and once on the merge and then passed twice unchanged, a focus-timing flake to watch; the driver now prints the pane's state when that wait times out.

Suites on main cbccc10 with the help pin and these changes: test.sh 556, report export 57, beta 74, unified toolbar 20, R integration 53, startup and R setup 29, script AI 62, learning recovery 5, conversation R 16, all exit 0.

## 14 October 2026 — Mac parity closure (source update; no installer)

After incorporating Mac commits `497760a` and `5a20b86`, the engine pin and Help
manifest identify `406d2557` (5.2.0). All 873 engine and 987 Help file hashes match
the initially tested `1bf97548` / `76911c12` sources. Shared calculation and
report-editor sources are unchanged; the incoming harness fixes and marked licence
notice are retained.
The build remains version 0.3.29; no installer or GitHub release is created here.

- `.build/parity-final-core.log`: full engine/R/form suite passed; 208 menu methods,
  all 67 follow-ons, 227 R recipe comparisons and 115 JavaScript tests (zero skips).
  Build also passes all 1,552 distribution checks.
- `.build/parity-mac-parity-retest.log`: native TXT import with literal HTML-looking
  text/UTF-16; TSV File/Open and export; worksheet PDF from actual selected cells;
  repeat mode clearing old selection, pausing for new data, a second paired/agreement
  result on edited data and cancellation; native C#/VB Run, language/save-extension
  changes, no execution on File/Open, script printing and XLS data export.
- `.build/parity-managed-final.log`: real shared Roslyn/engine execution for C# and
  VB; interactive host prompt/report; compile/runtime errors, cooperative cancellation
  and independent console capture for two scripts suspended at different prompts.
- `.build/parity-xls-final.log`: xlrd independently reads genuine BIFF8 values, types,
  dates, multiple worksheets, literal formula-like text and final valid row/column;
  invalid dimensions/text lengths leave the existing destination byte-for-byte intact.
- `.build/parity-excel{,_edges,_compatibility,_inserts,_structures}.log`: all existing
  workbook suites passed, including preservation and streaming insertion of 1,000,010
  cells; failures keep destination/source packages unchanged.
- `.build/parity-data-files-final.log`: native Swift file I/O → real JS grid model →
  native export → base R `identical()` round trips. Added Date/POSIXct NaN, NA,
  fractional Date and sub-microsecond timestamps/timezone. The new fixture failed
  before the coordinated R protocol patch and passes afterward; existing corruption,
  factors, row names, literal text and atomic-failure checks pass too.
- `.build/parity-report-ai.log` (47 PASS groups), `.build/parity-script-ai.log`
  (65) and `.build/parity-help-pane.log` (48) pass with real WKWebViews and controlled
  provider fixtures. `.build/parity-sharing.log` checks consent session/reset rules.
  Help asset validation checks all 987 file hashes, 808 aliases and 167 context IDs.

The R exchange fix is coordinated with Windows: explicitly represent Date/POSIXct
NaN as text because the raw numeric channel uses NaN for absence; only the explicit
NaN representation bypasses missing-value validation. No file protocol change.
Windows separately reports its native Learning/AI/file, report, shell and Help
checks passing. This is remote evidence, not execution on this Mac.

Explicit limits: XLS export is a values/types data copy, not rich XLS editing; SDW
conversion requires StatsDirect 2 on Windows. Printing asks for a smaller selection
above 250,000 cells. C#/VB cancellation is cooperative at engine checkpoints. Live
account sign-in and final signed/clean-machine installer acceptance remain release
checks; neither mocks nor this source update claim to replace those checks.

Additional fresh native evidence:

- `.build/parity-fresh-grid-selection.log`: 18 whole-column/cell drag checks,
  including modifiers, resize edges, blur cancellation, horizontal scrolling and
  Excel-sized dimensions.
- `.build/parity-fresh-paired-workflow.log`: one heading drag, automatic selected
  inputs, one Run, nine-pair agreement SVG and Windows-equivalent figures, active
  report reuse, wider/one-column selections, cancellation and confidence settings.
  The harness no longer waits indefinitely on requestAnimationFrame: WebKit can
  suspend it in an automated app even when the native frame is visible. It settles
  React/DOM layout before dispatching the same synthetic mouse gestures. No product
  grid behaviour was changed for this harness correction.
- `.build/parity-fresh-follow-on-workflow.log`: all 67 follow-on operations through
  101 native parent/child paths; one active report, inherited Help, original
  worksheet/range output after changing the active sheet and workbook.
- `.build/parity-fresh-conversation-r.log`: 15 checks, including six fresh real-R
  executions; original data, earlier code, selection and excluded non-R fences.

Integrated source checks after the two incoming Mac commits:

- `.build/parity-integrated-build.log`: clean Release development build; 1,552
  distribution checks and matching native symbol UUIDs. Strict deep signature
  verification passes; all 1,270 packaged Content files match current source.
  This is an isolated `.app`, not an installer or published release.
- `.build/parity-integrated-core.log`: full engine, R, form, recipe and browser
  model suite exits 0; 115 JavaScript tests pass without skips.
- `.build/parity-integrated-r-integration.log`: 53 native R checks pass. The new
  language selector sits beside Run, after the seven common editing commands.
- `.build/parity-integrated-unified-toolbar.log`: 20 native toolbar checks pass.
  Worksheet Find now focuses after React mounts its input instead of depending
  on a display-refresh callback after returning from a native sheet. Cut, undo,
  delayed clipboard acknowledgement, overflow and format-aware Save pass too.

The Report context-menu regression expectation includes the new AI Assistance
command; its action and document scope are exercised by the Report AI suite.
The copied R exchange file is identical to Windows `52146ce5` after normalising
line endings, including its explanatory NaN comment.

- `.build/parity-integrated-report-export.log`: all 57 native/export checks pass,
  including legacy RTF/WMF/EMF, editable HTML reopen, actual DOCX package styles,
  PDF pagination, charts, source records, cut/paste/drag, Delete and chronological
  undo, Excel numeric clipboard formats and selected-chart alignment.

- `.build/parity-integrated-startup-r-setup.log`: 29 startup/Finder/recent-file and
  guided R setup checks pass. Opening a script now creates no R process, working
  folder or console output. Run/explicit setup starts R on demand; cancellation,
  retry and resuming the requested action exactly once retain the edited code.
- `.build/parity-integrated-final-build.log`: final clean Release rebuild after
  passive Script opening; matching symbols, strict deep signature verification
  and all 1,270 Content files rechecked against source. No installer was built.

- `.build/parity-integrated-learning-workspace.log`: six native context/consent
  groups pass, including exact PEFR data, engine reports, stale-scope rejection
  and offline institutional policy.
- `.build/parity-integrated-mac-parity.log`: 19 native groups pass, including
  repeat analysis, TXT/TSV, printing, C#/VB execution and correctly named AI
  context that excludes non-R code from R replay, plus XLS data-copy export.
- `.build/parity-integrated-script-ai.log`: 65 native AI/menu groups pass after
  integration, with sharing, HTML conversation selection/streaming, recovery,
  R replay, cancellation, narrow layouts and the matching Help commands.
- The R integration suite also passed again after passive startup. It verifies
  that Reset retains the current R output folder, a later process uses a new
  folder, and copies made before the first Run remain intact.

Windows coordination: main `52146ce5f34b2d3ce54fc84a18819fd150ad0d22` was reported
clean and pushed by the Windows chat, with 822 passing checks and 12 physical
clipboard checks explicitly skipped to preserve existing clipboard contents.
The Mac engine pin retains incoming `406d2557`; calculation sources and the shared
report editor have not changed. No installer, release tag or version bump.

## Engine pinned to Windows main 27a20d8a: Codex's Windows parity work and the tutor texts — 14 October 2026

Windows main took Codex's two commits of 14 October (76911c12: Learning conversations and their R context kept across a browser recovery; 52146ce5: Report AI, offline maths rendering in the conversation page, session-wide sharing consent, the current Learning content and the Help menu order, R and CSV dispatch, typed Excel and R-data imports and a legacy RTF import through new SpreadsheetFiles.cs, LegacyReport.cs and R/RDataFiles.cs, and the R Date and POSIXct NaN fix in the shared data-files.R, coordinated with the Mac's 13ca3d3). The engine, operations, recipes, manifest, records and help bundle are unchanged; the new R/RDataFiles.cs is the Windows reader and writer of the R data-file exchange over SpreadsheetGear and the Windows UI, which the Mac engine project leaves out beside the Windows R controller and installer, the Mac having its own (Sources/RDataFileIO.swift). The shared files compared file for file with the Mac's 13ca3d3: Assets/R/data-files.R, Tutor/instructions.txt and Learn/lessons.json identical; Learn/app.js differing by the Windows build-time adaptations as designed; the Learn licence notice lacking marked until the next Windows sync; and the Tutor's script-instructions.txt and report-instructions.txt saying the same things in different words on the two sides, though the Windows lock vendors the Mac's by hash, settled by Iain as described below and written identically on both sides at Windows 27a20d8a. The pin moves so that `Content/engine-info.json` names that head, with the manifest regenerated (874 files).

Suites at this pin: test.sh 557 checks, the report export suite 57, the beta check 74, all exit 0.

## The tutor's instruction texts: one wording on both sides — 14 October 2026

Codex had rewritten the Windows copies of the tutor's three instruction files (Assets/Tutor/instructions.txt, script-instructions.txt and the new report-instructions.txt) in its own words while the Windows lock vendors the Mac's by hash, so the two sides told the tutor the same things differently. Iain settled it by statistical robustness: the Mac's wording is canonical (pairing by design, non-significance not proof of no effect, a non-significant bias test not establishing agreement, the methods' interval conventions, operational importance, missing design, population or decision context asked for rather than invented, grounding in the supplied results), with two sentences added on both sides: that Open in R includes only R source snapshots and R code blocks and does not translate C# or VB, and that the lessons are original teaching drafts with external subject-expert review pending. The three files are byte-identical on the two sides (LF, no BOM; SHA-256 25b486db…, 2a27b3b3…, 21cec7fb…), the Windows lock's adaptation hashes updated there.

## Engine pinned to Windows main 949419d3: the report AI pane offers the result's workbook — 14 October 2026

Iain found on the installed Windows build that the report's AI pane offered for sharing the workbook last activated, whatever the result came from. Windows (949419d3, ScriptAIPane.cs OfferResultWorkbookAsync and RecordWorkbook; tests/Learning/ReportWorkbook.cs) now has the pane, opened for a report, read the record of the result it was opened on (else the result the cursor is in, else the latest with a record) and select the open workbook the record names, found as Continue in R finds it (the record's input paths and file names, or an unsaved workbook's name, against the open windows); the selection goes through the same path as a choice by hand, so the session's data document follows and the sharing is confirmed again, the status line names the workbook, and a result without a record, or whose workbook is not open, leaves the box as it was. The Mac's pane follows the same rule (Sources/ScriptAIPane.swift offerResultWorkbook): opened for a report from the toolbar's AI button it has the result the page names, from the menu it takes the latest result with a record; the record's inputs and source are matched to the open worksheets by file path and by name, as the R reader does; the match is selected through the viewer's data-document path and the picker, the status line saying "The workbook offered for sharing is the result's: …"; the report AI driver checks a result whose record names an unsaved workbook other than the active one, and a result without a record. The engine, recipes, help bundle and tutor texts are unchanged; the manifest is regenerated (874 files).

Suites at this pin: test.sh 557 checks, the report export suite 57, the beta check 74, all exit 0; the report AI suite passes its first 44 checks here, the three new ones among them, and then waits for its composer to hold key focus, which this session's conditions do not give it (the same wait fails on earlier mains rebuilt in these conditions and passes on Codex's interactive run), so its remaining checks are Codex's and the CI's to confirm.

### R package guidance sync, 14 October 2026

Mirrored the three instruction-file additions from Windows commit
`472be7f287e02407b97e37aedcbe1d48b7be5898` into `Content/Tutor`. The guidance
requires actionable package checks, commented one-time installation with an
explicit HTTPS CRAN repository, Stan/compiler prerequisites, explicit Bayesian
assumptions and printed results/diagnostics. Existing Mac-specific wording is
preserved. Each addition was compared against the source commit; all three are
identical, with 14 added lines per file and no removed lines.

`Scripts/test-tutor-protocol.sh` passes: native protocol framing, controlled tool
calls, cancellation/retry, sign-in/sign-out, private diagnostics and institutional
policy. `git diff --check` passes. These are deterministic checks, not a live-model
compliance test. No packages were installed; no app or installer was rebuilt for
this guidance-only change. The engine/submodule pin is unchanged.
## Engine pinned to Windows main 914d325b: the tutor's prerequisites paragraph; Enter sends in the AI composer — 14 October 2026

Two more Windows commits, shared on Iain's ask. Codex's 472be7f2 adds the same fourteen-line paragraph to the tutor's three instruction texts after an example of Iain's with brms failed for want of the package: prefer base R, assume no package is installed, explain prerequisites before a package-dependent example with a requireNamespace check and an actionable stop, show the one-time install as commented-out code with an explicit HTTPS CRAN repository, note that Open in R includes earlier R blocks so a setup block alone does not prevent execution, that Stan-backed packages such as brms need a Stan backend and a C++ compiler besides the R package, offer a simpler base-R approach where appropriate stating any change in assumptions or priors, state likelihood, priors, difference direction and estimand for Bayesian examples and distinguish posterior estimation from a Bayes-factor test, print the requested estimates and intervals with MCMC diagnostics, and never call a missing-package error a failure of the model. Under the one-canonical-text decision the Mac's Content/Tutor files take the Windows bytes (SHA-256 956e1d82…, bc604375…, fbe790bb…; LF, no BOM), so the Windows lock holds. The Windows session's 914d325b has the AI pane's question box send on Enter, as the ChatGPT prompt does, and add a line on Shift+Enter, the convention the calculator already has, the label reading "Your question (Enter sends; Shift+Enter adds a line)", a send with the connection or sharing not ready doing what pressing Send would; the Mac's composer follows (Sources/ScriptAIPane.swift AIComposerInput, as the calculator's input), Command-Return still sending as before, with a driver check that Return sends and Shift+Return adds a line without the window holding focus. The engine, recipes and help bundle are unchanged; the manifest is regenerated (874 files).

Suites at this pin: test.sh 557 checks, the report export suite 57, the beta check 74, all exit 0; the report AI suite passes its first 46 checks here, the Enter and Shift+Enter ones among them (placed after the first working send, since a later point in the suite deliberately kills the renderer and leaves the connection down), before the composer-focus wait this session's conditions do not satisfy; one run failed its first check at the pane's opening and passed it on the next run unchanged, a transient to watch.

## Windows 5.2.0 released from 914d325b, the Mac's pin — 14 October 2026

StatsDirect 5.2.0 for Windows is released on Iain's word: tag v5.2.0 = 914d325b, the commit the seventh signed build came from and the one the Mac is pinned to (0bb639f), so nothing moves here; `Content/engine-info.json` already names 5.2.0 at 914d325b. The GitHub release carries the changelog's seventeen entries with a short section for the Report AI, the offline maths and session consent, and the file formats, and the hashes of its three files (StatsDirectSetup.exe 299,044,640 bytes, SHA-256 81190261…; StatsDirect-x64.msi 24,633,344 bytes, 6C937D40…; StatsDirect-5.2.0-WebHelp.zip 7,611,775 bytes, 7A134D99…); the website's Specifications page and the web help with the Script AI, Learning and Report window topics are live. The Mac's own 1.0 follows this week's work and Iain's Developer ID for signing and notarization.


## Mac CI and Report AI focus — 15 October 2026

Preserved incoming Mac commits `0bb639f` and `89a3d20`; the Windows engine remains
pinned to `914d325b`. No calculation sources, shared report-editor files, Windows
files, installer, release tag or version number changed.

The hosted Learning failure was reproduced locally with a 30-pixel conversation
viewport: padding occupied the whole area, and WebKit returned empty selected
text even though the DOM endpoints existed. The chat now reserves 130 pixels for
messages, includes the controls in its minimum height, and uses size containment
so long replies scroll within that viewport. The surrounding page can scroll in
a short window. The native fixture runs at 850 × 520 and checks the actual initial
selected words, streaming, backward endpoints, scrolling and completion. It no
longer lets two empty selections count as a successful preservation check.

AI command ownership now follows the document window's first responder rather
than requiring global key-window status. Composer focus is set after layout and
its selected text is scrolled into view. An attached sheet blocks dock commands;
the Command-Return monitor accepts only events addressed to the document window.
The Report AI regression explicitly removes key-window status, verifies that
Replace cannot target the report, opens/closes a sheet, restores composer focus,
and closes the dock without closing the report. Enter and Shift+Enter remain
covered. The CI-only optional-to-Any warning in report R source relocation is
removed by giving the column title an explicit String type.

The repeat-analysis test had waited only for a `.selection` element that was
already present in the empty chooser. It now waits for the actual selected
column names after the asynchronous worksheet refresh, uses a real heading drag,
and verifies the second run's mean changes from 56.111111 to 57.222222 after
editing the data. Named waits identify the failed stage rather than timing out
without context.

Local validation:

- `.build/ci-fix-build.log`: clean Release development app, no warnings; 1,552
  distribution checks, matching debug symbols and strict deep signature check.
  All 1,270 packaged Content files match source.
- `.build/ci-fix-full-tests.log`: full engine, form, follow-on, R recipe and
  JavaScript suite exits 0; 115 JavaScript tests pass without skips.
- `.build/ci-fix-report-ai-final.log`: complete native Report AI suite, including
  source-workbook matching, rich HTML, consent, focus loss, sheets and shortcuts.
- `.build/ci-fix-script-ai.log`: complete native Script AI and consent suite,
  including actual Command-Return dispatch, streaming selection and R replay.
- `.build/ci-fix-mac-parity-final.log`: all 19 native parity checks pass, including
  repeat analysis with the changed numerical result, cancellation, printing,
  C#/VB scripting and XLS export.
- `.build/ci-fix-learning-recovery.log`: all eleven selection checks in the short
  window and actual isolated WebKit crash/recovery, persisted drafts, later
  streaming and one Open in R bridge.
- `.build/ci-fix-tutor-runtime.log` and `.build/ci-fix-tutor-protocol.log`: pinned
  runtime installation, integrity/failure cases, native protocol, cancellation,
  private diagnostics and institutional policy pass.

The development build is `.build/ci-fix/StatsDirect.app`; no installer was built.

## Signing and notarization prepared for the Developer ID — 15 October 2026

Iain's Apple Developer account is enrolled. The app is still ad-hoc signed by build.sh, so two pieces are added for the signed release: `StatsDirect.entitlements` beside Info.plist, and `Scripts/sign-app.sh`, which signs every Mach-O inside the bundle first (the .NET runtime's libraries under Resources/Engine/dotnet, the engine and the text layout library, each with the hardened runtime, the entitlements and a secure timestamp), then the bundle, verifies the signature strictly and, with `--notarize <keychain profile>`, submits the zipped app to Apple through notarytool, waits, staples the ticket and validates it; the profile is made once with `notarytool store-credentials`. The entitlement set was found by trial on this Mac before any certificate exists: the engine runs on CoreCLR through hostfxr, which compiles code at run time, so the hardened runtime refuses it without `com.apple.security.cs.allow-jit`; with that entitlement alone the app tour (worksheet, analysis form, report, Continue in R, help pane, calculator, learning) runs in full on an app signed with the hardened runtime, and `allow-unsigned-executable-memory` is not needed. An ad hoc signature carries no team, so library validation refuses every library in the bundle (the tour stopped at "The Excel component could not be loaded"); for testing without a certificate the script switches validation off in a temporary copy of the entitlements, which a Developer ID signature does not need, every library then carrying the team. What remains is Iain's: a Developer ID Application certificate in the login keychain, a notarytool profile from an App Store Connect API key or an app-specific password with the Team ID, and the bundle identifier and version of the first signed release; then the release workflow takes the same script with the certificate and profile as secrets.

## Engine pinned to Windows main c01cb8f7: tab captions follow the document — 16 October 2026

The Windows head moved one commit past 5.2.0. c01cb8f7 (16 October) keeps the Windows workbook and report tab captions in step with their documents: a tab takes its caption from the form's title and follows every later change to it (Save As, a rename, a report's title, an imported file that gets its name after its tab exists), its tooltip the file's path or, unsaved, the title; a WindowsShell check covers it. It touches only the Windows shell and its tests. The engine's 874 files, the recipes, the examples and the help bundle are byte-identical, so the pin, the manifest, `Content/engine-info.json` and `Content/help-manifest.json` move to c01cb8f7 and nothing else from upstream changes.

The Mac had the rule only for a workbook saved as Excel: a worksheet saved as CSV or TSV, a grid saved as RDS or RData, a report saved as HTML and a script saved from its pane kept their old captions, and the tooltip was always the title. Now `Viewer.noteDocumentSaved` (Sources/main.swift) records the file and retitles through `retitleDocument` (the tab, the tab-view item, the Window menu and the window's title), and every save path calls it: Excel as before, CSV/TSV and RData when the save is the whole document, the report's HTML copy (PDF and Word remain copies, as before) and the script pane through a `scriptSaved` callback (Sources/RPane.swift). The caption keeps the Mac's conventions by kind: a workbook shows the file's name with its extension (as the Save As check in the report export suite asserts), a report and a script take the stem, which keeps Open in R writing `<stem>.R`. The tooltip is the file's path when the document has one (`Document.savedPath`: the opened or saved file, else an imported report's source), otherwise the title. The script's language change goes through the same helper, so its window-title suffix now matches the rest.

Two older differences are raised rather than changed, for Iain's word: Windows captions every saved document by its stem where the Mac shows a workbook's extension (the macOS document convention), and the Windows example opens captioned "Example workbook" where the Mac's opens as test.xlsx. Iain's word (16 October): keep the Mac convention on both, so a workbook's tab shows its file name with the extension and the example opens as test.xlsx; the Windows side keeps its own, a deliberate platform difference rather than one to close. Also noted for later: a CSV or RData save retitles the tab but leaves the grid's own workbook name, so a later run record's source file still names the workbook; and a report's saved HTML `<title>` is captured before the retitle on the first save (reopening titles by the stem, so nothing shows).

Suites at this pin: test.sh 557 checks, the report export suite 58 (one new: after Save As the workbook's tab reads renamed.xlsx with the file's path as tooltip and the Window menu follows; a new report's tooltip is its title; after `noteDocumentSaved` a report is captioned by its stem with the path as tooltip and the old name is gone from the Window menu), the beta check 75; Codex's suites unified-toolbar 20, r-integration 53, script-ai 65, report-ai 56, startup-r-setup 29, mac-parity 19, grid-selection 18, paired-workflow 37, learning-workspace 6, provider-learning 6, ai-sharing 1, learning-recovery 5, conversation-r 16; all exit 0, the focus-dependent suites among them.

## Engine pinned to Windows main 099b7193 (5.2.1 in the making): SVG charts captioned by their one link; Save and Save As for the report — 16 October 2026

The Windows head moved eleven commits past 5.2.0 as a 5.2.1 release is built (the tag not yet cut): the script window's output pane became a web page that draws the charts a run writes (a1ff485b, 3b31a250), the run's default graphics device became SVG, Codex's c01cb8f7 tab captions, 40e6da56 (the RTF import registers the code-page provider, since RtfPipe needs Windows-1252), 238dcf64 (report Save As offers Word and PDF copies beside HTML; Save stays HTML), 47e2f3b8 (the startup logo stays until the main window shows; a disposed-icon error on closing the last report), c941e949 (the WindowsShell, Learning and Calculator suites print an exception that escapes to the UI thread as UNHANDLED and fail), the version ce8c33e1 and changelog entries, and the help rebuilt (7e80e582) with the Save As formats, RTF reports opening and the charts in the script output. In the engine set only `StatsDirectUI/R/RController.cs` (Windows-only, excluded from the Mac build) and the csproj version changed; the recipes and `analysis-recipes.json` are identical; the help bundle re-import changes 101 files (the rebuilt search index and the three topics). The RTF fix does not apply: the Mac reads RTF through Cocoa's own importer (`Sources/LegacyReport.swift`), which handles the code pages itself.

Ported to the Mac, as the Windows script window now behaves:

- `Content/R/session.R`: a plot drawn without a device of its own goes to an SVG file, one per page, which the pane draws. R's own `svg()` needs X11's Cairo on a Mac (this machine: "failed to load cairo DLL" although `capabilities("cairo")` says TRUE), so the wrapper opens `svglite`, the device the program's library carries for its own charts, at R's default 7 by 7 inches as Windows draws; without svglite it keeps the PDF device as before. The file is `plots-<run>-<device>-<page>.svg`, keyed by a per-run device counter so a second device in the same run cannot overwrite the first's pages (R's `Rplot%03d` naming, which Windows uses, restarts at 001 for each device; raised with the Windows session as an observation).
- `Sources/RPane.swift`: SVG (and GIF, BMP) join the chart files; a chart is drawn under the caption "Chart: <file>", which is its one link (the plain "Plot ·" caption and the separate "Open plot file" line go); the files-written list names only the files not shown as charts, so a run of charts alone lists nothing. The AI pane reads the same plain text, so a chart stands as "Chart: <file>" there. An SVG from svglite loads in `NSImage` with a vector representation; a Bland-Altman plot with a legend, dashed lines and rotated axis labels, and a histogram, rendered through it correctly.
- `Sources/ReportExport.swift`, `Sources/main.swift`: Save (⌘S, the toolbar's Save report, the close and quit prompts) writes the report's own HTML file again without asking once it has one (`Document.reportFileURL`: the file it was saved as, else the HTML it was opened from); a report without a file, and the Export items with their fixed format, go through Save As. Save As… (⇧⌘S, "Save Report As…" for a report) is the panel with the format choice, HTML or a Word or PDF copy, proposing the report's own name and folder; for any other document it does what Save does. The chosen format is remembered as before.

Checks added: Tests/r-pane-driver.swift (five SVG files from four runs named as the wrapper names them, each captioned by its file as its one link, no "Open plot file" or "Plot ·", a run of charts alone lists no files, a run writing a chart and a CSV lists the CSV alone); Tests/report-export-driver.swift (Save writes a report's own file again without asking and clears the dirty state).

## Report save semantics and independent imported R charts — 16 October 2026

Save As now always starts with HTML unless the user explicitly chooses an export command. A remembered PDF or Word choice no longer changes that default. Only an HTML save advances the report's saved revision or establishes its file; PDF and Word remain copies. Closing after an export still asks about unsaved edits, and edits made while any save is running remain dirty. The close prompt explains that HTML keeps the editable report.

The multiple-chart checks exposed duplicate SVG identifiers, dropped `use` glyphs, svglite clip identifiers containing `=`, and chart styles losing their scope. The shared report modules now give each SVG its own identifiers, preserve local glyph references, and resolve its safe drawing styles independently before inlining them. Inherited glyph paint is retained. External glyph references and active SVG content remain blocked. Both import and paste use the same helper; the browser bundles are rebuilt from source. No Windows files or engine pin are changed by this fix.

`report-saving-checks.swift` exercises the actual native format picker, cancellation, new and existing reports, explicit export choices, close prompts, direct Save and edits during a save. `report-svg-checks.swift` imports five charts together: two reproducible R/svglite fixtures, a repeated first chart and two Cairo-style glyph fixtures with conflicting styles, glyphs, clips and gradients. Pixel comparisons check separate versus combined charts, HTML reopen, paste and undo/redo. A separate visibility assertion prevents missing glyphs from passing as matching blank pictures. HTML, PDF and DOCX are exported; `verify-report-svg.py` inspects all five Word vectors and their PNG fallbacks. The Cairo-style fixtures are synthetic: this Mac's base-R Cairo device requires XQuartz, which is absent; real R charts are generated with svglite.

Validation: Release build and its distribution checks pass (`.build/report-save-review/build.log`); the complete native report driver passes (`report-full.log` in the same folder), as do all 115 browser model tests (`all-javascript.log`). All Word/package verifiers pass in `package-checks.log`. The new verifier initially expected five separate PNG files, then was corrected to check five valid picture relationships with four PNG files because the identical repeated chart legitimately shares its fallback. The rendered PDF was inspected with all five charts intact. The prior native failure on duplicate SVG references is captured in `svg-before.log`. No installer was rebuilt.

## PDF by default for ordinary R output; SVG retained for reports — 16 October 2026

`Content/R/session.R` now uses R's built-in PDF device for ordinary script output. Each run/device owns its filename, with all pages in one PDF by default; the existing native output view displays every page and links to the original file. Report charts keep their separate SVG generation/import path. Explicit graphics devices still work, and the default remains seven inches square unless the script changes the PDF settings.

The Mac and Windows sessions jointly checked a subtle R requirement: `dev.new` filters arguments against the default device's formal signature. A wrapper accepting only `...` silently loses its arguments. The PDF wrapper therefore adopts the installed PDF device's signature and forwards only supplied arguments, preserving `pdf.options`, custom size/page mode, explicit filenames and `file=NULL`. Numbered files retain all pages when `onefile=FALSE`. An empty supplied-argument list is converted to `character(0)` before `mget`; otherwise a no-argument plot fails. Both cases were reproduced and fixed before the final checks.

Validation logs under `.build/r-pdf-default`: `r-pane-verified.log` passes the native output checks for multiple pages/devices, errors, variable persistence, agreement plots, file links, explicit SVG/PDF devices, independent concurrent tabs, unchanged earlier chart bytes/timestamps, `dev.new`, `pdf.options` and stopping/restarting a run. `r-integration-final.log` passes the full actual-application R workflow, including PDF output through Continue in R with the original report's SVG and HTML export intact. `report-r-operations.log` passes the engine's R operation comparisons, including SVG LOESS and method-comparison charts, numerical agreement, errors and cancellation. The standalone output suite now has a repeatable `Scripts/test-r-pane.sh` runner and is included in CI. The engine pin and shared report-editor sources are unchanged. No installer was rebuilt.

## Selected analyses and chart replay — 17 October 2026

The Mac pins verified shared production commit `85234f62`, now on Windows main. Shared R recipes, their manifest and worked references are copied unchanged. Box-and-whisker forms retain all six methods, fences, confidence, orientation, labels and axis controls. Follow-ons retain their parent model; ROC direction and final cutoffs, optional survival bounds, forest scales, selected quantiles and summaries are reproduced from the saved run. Positive-control natural response and heterogeneity-adjusted dose intervals remain explicitly unsupported in R replay; native analysis is unaffected.

Two Mac integration corrections accompany the pin. The recipe-manifest reader accepts nested `parentFiles`, preserving Continue in R after HTML reopening. The native report test waits for the actual rendered prompt token, avoiding a race with automatically answered paired-test prompts. The shared editor is unchanged.

Validation logs are under `.build/recipe-audit`. Release build and 1,552 distribution checks pass. The main suite's engine, forms and numerical stages pass, including 50 box-plot record/PDF cases, 44 additional analysis/follow-on/guard cases and 13 survival/forest/ROC cases. After adapting the old synthetic linearized-model fixture to named X/Y inputs, the record suite passes all 113 checks, 227 worked references, 165 root acquisitions and 59 inherited follow-ons. All 115 JavaScript tests pass. Native analysis selection, R integration, complete report editing/export/save/reopen, multiple imported R charts and the Word/Excel-format verifiers pass. Ordinary R output remains PDF and report charts remain SVG. No installers were rebuilt.

## Fitted-control and heterogeneity dose-response replay — 17 October 2026

The Mac pins shared production commit `255620cf`, contained in Windows main
`79d69ce3`. This resolves the two R limitations noted above. Probit/logit scripts
now fit the original treatment and control counts jointly, retain uncertainty in
the fitted natural response, and use the selected normal or heterogeneity-adjusted
Student's t Fieller calculation. The self-contained helper needs only base R.
The same shared corrections are used by Windows: controls are counted once,
Pearson goodness of fit includes controls, information is evaluated at the final
fit, and every interval term uses the selected covariance and critical value.
Lower-asymptote treatment groups still contribute background information and
residual degrees of freedom. More preserves complete treatment rows in worksheet
order, labels the background standard error correctly, and reports a slope
variance consistent with its selected standard error. Chart confidence bands use
the full covariance. Forward prediction distinguishes excess and total response;
inverse prediction retains the native excess-response interpretation. R describes
unbounded/disjoint confidence sets explicitly, while native analysis explains
when the selected dose interval cannot be bounded.

Validation passes: 246 actual Mac analysis/saved-record/R replays, covering both
links, 80/95/99% confidence, raw/log doses, separate/embedded/zero-response controls,
heterogeneity, shuffled and missing rows, every follow-on, observed and fitted
chart points, both plotted confidence bands, widely spaced doses and unbounded
sets. The independent oracle uses a separate binomial likelihood fit and full
Fisher matrix, then solves a centered Fieller polynomial. The centered polynomial
avoids spurious imaginary roundoff when two roots are close but far from zero.
The old six unsupported-case guard tests are replaced by these numerical checks;
the other 38 analysis replay regressions also pass.

The Release build and 1,552 distribution checks pass. The full suite's engine,
forms, chart and other numerical stages pass. After updating the independent
More reference for its additional statistics, all 113 saved-record checks and
227 worked-example comparisons pass, including 165 native root acquisitions and
inherited follow-ons. All 115 JavaScript tests and 55 native R-window checks pass.
The final development app's two bundled copies of every R recipe/helper match
source bytes; engine provenance, debug symbols and strict ad-hoc signing verify.
Ordinary R output remains PDF and report charts remain SVG.

Logs: `.build/dose-response-completion/` (`final-dose-tests.log`,
`final-record-tests.log`, `final-r-integration.log`, `js-tests.log`,
`full-tests.log`, `final-build.log`, `edge-build.log`). Development app:
`.build/dose-response-completion/final/StatsDirect.app`. The running user app and
its work were preserved. No installers or releases were rebuilt.

## Report pictures, native clipboard and Enter parity — 17 October 2026

The Mac copies `editor.mjs`, `transfer.mjs` and `export.mjs` from verified
Windows commit `8d6e7a6d98f26eff1535acf226a867a185aaceb2`, while keeping the
calculation-engine pin at `255620cf`. Enter after a selected or adjacent picture
creates an editable paragraph in the same result. A plain picture click retains
its selection through pointer capture; text selection and actual drag moves keep
their existing paths. Optional native image output is derived from the captured
clipboard fragment, reusing the Office PNG conversion rather than reading the
selection again after asynchronous work.

The Mac clipboard publishes public SVG and PNG alongside private report HTML,
Office HTML and text for a single selected picture. Mixed selections stay rich
content. Cut removes its captured selection only after clipboard publication.
Native SVG-only, PNG and TIFF pictures can be pasted into existing or blank
reports. XML decoding handles UTF-8/UTF-16 and legacy SVG document types without
loading external entities; the existing report sanitizer isolates each chart's
IDs and strips active/external content. Saved HTML retains the picture bytes.

R output offers Copy image and native Copy of a selected attachment. Original
SVG bytes are captured when displayed, so overwriting the R file later cannot
change a previously displayed chart's copied vector. Its PNG fallback is rendered
to 8-bit sRGB because macOS SVG previews may use a backing format that ImageIO
cannot encode directly. Ordinary R output still uses PDF; copying one PDF preview
offers PNG. The script editor's native Cut/Copy/Paste menu remains unchanged.

The new `report-image-checks.swift` runs in both the report and combined WebKit
suites. It covers native Enter/typing/undo, protected/final pictures and table
cells, result metadata, clipboard priority and size/error cases, SVG/PNG/TIFF
paste and HTML reopen, mixed versus picture copying, independent rendered SVG
glyphs/gradients/clips, R chart copying and original-byte snapshots, and the
native script context-menu actions. Mouse tests use real NSEvents delivered to
the hit-tested WebKit view and assert trusted pointer events, including in a
158-pixel viewport; this avoids an inactive test window consuming the first click
without delivering any DOM event. Image consumer checks use AppKit's pasteboard
image reader and PNG decoder, not a claim of manually pasting into every Office
or chat application.

Validation: Release build, 1,552 distribution checks, matching symbols and strict
ad-hoc signing pass. All 115 JavaScript tests pass. The full native report suite
and Word/Excel verifiers, R integration and R output suites pass. After the final
shared gesture/export alignment, the final Release image, transfer/drag and
deletion/undo suites pass. The mouse-event control also passes with the older Mac
transfer bundle: the initial failure delivered no DOM events because the test
window was inactive, so the Windows-specific retargeting defect is not claimed
as a reproduced Mac defect. The synchronized guard passes Mac regression checks.

Logs: `.build/report-image-parity/` (`final-build.log`, `javascript-final.log`,
`report-full.log`, `r-integration.log`, `r-pane.log`, `final-images.log`,
`final-transfer.log`, `final-deletion.log`). Development app:
`.build/report-image-parity/final/StatsDirect.app`. The user's running app and
work were preserved. No installers or releases were rebuilt.

## Decoded pixels for PNG exports — 17 October 2026

Hosted run `39023008527` passed the individual suites but failed the combined
WebKit driver's existing Save Chart as PNG ink assertion. The unmodified combined
suite subsequently passed locally, so the precise hosted failure is not claimed
as locally reproduced. Both shared SVG raster paths now await `Image.decode()`
before drawing, instead of relying on the load event: the editor's Save Chart PNG
path and the exporter's Word/Office/native-clipboard PNG fallback. The exporter's
existing timeout and error handling remain. The Windows session reviewed and
tested the equivalent change; these two shared source files therefore extend
the `8d6e7a6d` import described above. The engine pin is unchanged.

The native check retains its nonblank and exact SVG pixel assertions, adds
positive width and height checks, and tests twelve distinct uncached SVG-to-PNG
exports. Failure diagnostics distinguish canvas ink, native colour conversion,
decoded image dimensions and WebView layout; the actual PNG and SVG are saved.
`--single-region-only` allows this regression to run without unrelated suites.
No blanket retry, arbitrary delay or relaxed pixel assertion was added.

Validation: the Release build, 1,552 distribution checks, strict ad-hoc signing,
matching symbols, all 115 JavaScript tests, focused native chart checks and the
complete combined native integration suite pass. All five report document,
alignment, SVG, Creole and presentation verifiers pass, including multiple R
charts and Office numeric formatting. Logs: `.build/report-image-parity/`
(`decoded-build.log`, `decoded-js.log`, `png-decoded.log`,
`combined-decoded.log`; unchanged-source control in `combined-before.log`).
Development app: `.build/report-image-parity/decoded/StatsDirect.app`.
The user's running app/work were preserved. No Mac installers were rebuilt.

## Hosted WebKit test host and raster diagnostics — 17 October 2026

Full hosted run `39026292288` still failed the combined driver's nonblank PNG
assertion after the decode change. Its image was decoded, its dimensions and
WebView frame were valid, and native colour conversion had no failures; the
canvas itself contained no ink. The individual report suite passed on that same
runner. Therefore the decode change is not claimed to fix the hosted failure.

The combined integration runner now copies the complete selected application
into a fresh test bundle, replaces its executable, gives it a unique identity,
then signs and strictly verifies the complete bundle. This matches the individual
test hosts and preserves the resources and engine chosen by `--app`. The previous
host used resource/framework symlinks and had no sealed resources or bound
Info.plist. No production rendering or engine changes accompany this correction.

Focused hosted run `39029006216` passed both the previous-host control and the
corrected host on a fresh runner, including the complete native report and
integration suites; the corrected run also passed the Word/Excel export verifier.
Both reached the one-region PNG checks and new native picture tests. This
validates the corrected host but does not establish packaging as the cause of
the full-sequence failure. The temporary nonfatal control step has been removed.
The manual workflow can now build current source when no release tag is given;
its existing checksum-verified release path and fatal test failures remain.

Failure-only probes distinguish canvas fills, PNG, simple SVG and the failing
SVG, data/blob URLs, detached/attached images, normal/frequent-read contexts,
alpha/colour samples, window visibility and WebKit process/memory state. They
cannot turn the original failure into a pass. All eleven probes pass their
explicit local `--single-region-only --raster-diagnostics` self-check. The local
corrected combined suite and all five report verifiers also pass. The complete
hosted CI sequence remains the final check; a focused pass is not substituted
for it. Logs: `.build/report-image-parity/bundled-ci.log`,
`combined-bundled.log`, `raster-probes.log`. The running user app/work and engine
pin remain unchanged, and no Mac installers were rebuilt.

## Analysis workflow gesture synchronization — 17 October 2026

Full run `39030231040` passed build, bundles, numerical/R comparisons, JavaScript,
selection gestures, parity, paired and follow-on workflows, data files, help and
calculator. It stopped in the analysis workflow fixture before reaching report
export or the final combined WebKit suite. The first unpaired form correctly
requested two columns because its captured selection contained only column A.
The test had sent one synthetic endpoint move without checking the completed
worksheet selection before dispatch. The unchanged suite passed locally, so a
production defect is not claimed as reproduced.

The fixture now waits for workbook metadata, native layout/focus and a bounded
rendered-frame barrier before its one gesture. It uses the intermediate mouse
moves already used by the paired workflow suite, then waits for the exact
selection and row range. The selection is checked again immediately before menu
dispatch and against the form's native source snapshot. No gesture is resent,
no selection is set directly, and the form's data rules and numerical assertions
are unchanged. Failure logs include gesture targets, focus events, worksheet
metadata and the captured source. A display-frame wait after mouse-up proved
inappropriate when WebKit became hidden after a correct selection; completion
therefore uses actual selection state rather than another display refresh.

The complete corrected native analysis suite passes locally, including automatic
unpaired selection, four-cell chi-square/Fisher, weighted and wider-selection
guards, box plot/histogram options and both PDF R replays. Logs:
`.build/report-image-parity/analysis-unmodified.log` and
`analysis-synchronized-final.log`. Only the test fixture and this record change;
application code, shared editor, engine pin and installers remain unchanged.
The full hosted run must still be completed; this focused pass does not clear
the earlier combined PNG failure.

## Native deployment target checked during release preparation — 17 October 2026

The installer rebuild from CI-passed `670175d` exposed a deployment metadata
problem on this Mac's SDK 27: the Swift executable advertised macOS 14, but clang
had marked both custom bridge libraries as requiring macOS 27. The affected
copies were `Frameworks/StatsDirectEngine.dylib`, its duplicate under
`Resources/Engine`, and `Resources/Engine/libStatsDirectText.dylib`. The other
15 vendor/runtime binaries target macOS 12. This is a build configuration issue,
not a calculation-source change.

Shared native flags now explicitly use `-mmacosx-version-min=14.0` in Release
and Debug, including the prebuilt-engine path. The existing final build verifier
also inspects every packaged Mach-O deployment target against
`LSMinimumSystemVersion` before checking matching UUIDs and usable debug symbols.
It fails closed if native minimum-version metadata cannot be read. SDK 27 is
permitted; a minimum OS newer than the application's advertised minimum is not.

The previous signed bundle fails this guard as a negative control. A fresh
normal Release build passes all 1,552 distribution checks, all 19 packaged native
minimum-version checks and the three debug-symbol checks. Both custom libraries
now encode a macOS 14 minimum. Independent read-only review and shell/Python
syntax checks pass. Logs are under `.build/release-2026-10-17-macos14/`; the
rejected first package is retained separately under the previous build's
`rejected-host27` directory. Actual macOS 14 execution is not claimed from this
Mac; the package's encoded compatibility is now consistent. Engine pin
`255620cf`, calculation sources, report editor and R PDF/SVG policy are unchanged.

## Hosted Mac parity timeout diagnostics — 17 October 2026

Full hosted run `39032973109` passed the complete sequence at `670175d`, including
analysis selection, report export and the combined WebKit ink checks without a
retry. The next run, `39036657756` at `ebf0ab8`, passed build, numerical/R,
JavaScript and grid checks, then stalled immediately after the C# parity result.
Its fatal 240-second watchdog fired more than 252 seconds after the C# PASS
timestamp (the watchdog itself was delayed); the ordinary 45-second VB wait did
not report a timeout. No production cause is inferred from these logs. The
unchanged parity suite subsequently passed locally, as did the instrumented
suite, with C# and VB completing and their temporary operation documents removed.

The parity fixture now flushes timestamps and native script/operation state
before and after language selection, source replacement and Run. Completion
waits are named and the language transition has an explicit assertion. If the
suite remains alive at 210 seconds, a background process sample captures native
thread stacks; the independent fatal 240-second watchdog remains. Test output
and the sample are preserved on hosted failure. A focused `parity` manual
workflow supports diagnosis without replacing the complete CI requirement.
Existing assertions, deadlines and application/engine/shared-editor code are
unchanged; no retry or state-forcing workaround has been added. Local log:
`.build/release-2026-10-17-macos14/parity-diagnostics.log`. Installer rebuilds are
deferred at the user's latest instruction.

## Signed release and update discovery — 18 October 2026

The signed 17 October preview retained app version 0.3.29 and used a prerelease
tag, so the existing stable-release updater intentionally did not offer it.
Release 0.3.30 assigns a new numeric app/build version and matching stable GitHub
tag. The update endpoint and its numeric comparison remain unchanged; older
installations can discover the release without first installing an updater fix.

Focused tests cover 0.3.30 discovery from 0.3.29 and earlier versions, no update
for the current/newer version, exclusion of drafts/prereleases, and the public
latest-release redirect fallback. Publication validation checks GitHub's live
API and redirect, the uploaded archive's digest, the update prompt in an older
packaged app, and the current-version result in the new signed app. Release
artifacts retain matching native symbols and deployment/signature verification.
The Developer ID signature does not imply notarisation: no Apple submission or
stapling is part of this release. The engine pin, calculation source and Windows version are unchanged. The
subsequent raster-readback correction below changes the two shared report-editor
modules before publication.

## Codex's sixteen Mac commits d329267..e8eeaff checked against the Windows side — 18 October 2026

Iain: Codex is working on the Mac; the pin policy agreed through the Windows session is that this session owns the Windows engine pin on the Mac and moves it to Windows release tags only (next v5.2.3 = 8401a7db once tagged, then v5.2.4), Codex's work landing as ordinary commits on the current pin. Codex's commits (16-18 October) moved the pin to 255620cf (5.2.2, not a tag; the recipes and `analysis-recipes.json` are blob-identical to that commit), made ordinary R-script plots a PDF per run and device through a wrapper that exposes `pdf()`'s formals and forwards only the caller's arguments (`Content/R/session.R`), kept each chart's caption as its one link and the files-written list for the rest, added the native image clipboard for a selected picture (PNG and SVG) and SVG/PNG/bitmap paste (`Sources/ReportImageClipboard.swift`, `Sources/ReportClipboard.swift`), Enter after a picture, chart PNG export waiting for decoded pixels, a `Scripts/test-r-pane.sh` suite, CI diagnostics and a macOS 14 minimum enforced in the build flags and symbol check, and version 0.3.30 with `CFBundleVersion` for the updater. Iain's ruling, relayed by the Windows session: ordinary R-script charts are PDF on the Mac and SVG on Windows (macOS's native SVG rendering lacks the stylesheet support svglite's text relies on; PDF through PDFKit needs nothing installed), report charts SVG on both with id isolation; the 16 October svglite default here is superseded.

Three independent readings against Windows origin/main (d4912360) found no functional defect: the shared editor's 23 sources in `Report/` are blob-identical to the Windows copy (`ReportEditor/upstream/Report/`, its README pinning fragment/import/svg-isolation to d1494f2, which they still match; the built bundles differ only by the Windows adapters); report Save still writes the report's own HTML without asking and Save As offers HTML, Word and PDF, now starting at HTML and with PDF/Word copies no longer marking the report saved, as the Windows dialog does; the clipboard order on paste matches Windows with RTF accepted in addition; the PNG decode rule is the same change on both sides; the PDF device wrapper behaves with `dev.new()` with and without arguments, `file=`, `file=NULL`, `onefile=FALSE` and `pdf.options()`. Noted, not changed: copying an automatic chart from the Mac pane gives a raster only (PDF source) where Windows copies SVG and PNG; `Report/README.md` says editor/transfer/export match Windows 8d6e7a6d where they now match 8401a7db; no workflow signs or notarizes (the 17 October `v0.3.29-signed.20261017` preview was signed by hand with the Developer ID and hardened runtime, not notarized or stapled, and is a prerelease the updater ignores); `README.md` already calls 0.3.30 Developer ID signed before a 0.3.30 release exists; the bundle identifier is unchanged, and changing it would move Application Support and the defaults domain.

Suites on e8eeaff here (build clean, `DOTNET` set for every suite): test.sh 616, beta 84, r-pane 11, calculator-pane 53, report-export 68, r-integration 55, unified-toolbar 20, script-ai 65, report-ai 56, startup-r-setup 29, mac-parity 20, grid-selection 18, paired-workflow 37, learning-workspace 6, provider-learning 6, ai-sharing 1, learning-recovery 5, conversation-r 16, analysis-workflow 47, follow-on-workflow 104, help-pane 48, tutor-setup 15, tutor-protocol 2, tutor-runtime 37, form-descriptors; all exit 0. In the sequential chain the beta check first stopped at "Wrong password must not remain in the field" and the calculator suite at "saved expression insertion supports Undo", both passing on a rerun alone. These reruns do not establish a cause. The hosted status available during that independent review was incomplete: full run `39100979941` subsequently completed at e8eeaff and failed the blank-PNG assertion in its final combined WebKit step. Its raster probes, rather than a presumed runner stall, support the readback correction recorded below.

The Windows head d4912360 is six commits past the Mac's pin and changes the engine set the Mac compiles (`Charting/Options/BoxWhiskerOptions.cs`, `Charting/Renderer/BoxWhiskerChartRenderer.cs`, `R/RRecipes.cs`, `R/RScriptWriter.cs`, `R/RScriptWriter.Tukey.cs`, the 5.2.3 csproj), 51 recipes (`chart-common.R`, the native box plot and Tukey hinges, bar, Kaplan-Meier, meta-analysis, method comparison, random and rate recipes) and the rebuilt help; the Windows session's review of those commits confirmed the dose-response rewrite by derivation and R and found recipe defects (the exported dose-response script's control-adjusted polish loop reporting non-convergence on ordinary data; help-example variable names kept in printed text for the user's data in paired-t.R and unpaired-t.R; the L'Abbe plot's fixed 0-25% axes) whose fixes follow on Windows and reach the Mac at the next tag.

## Report raster readback correction — 18 October 2026

Full hosted run `39100979941` at `e8eeaff` passed the preceding checks but failed
in the final combined report suite: Save Chart PNG contained zero inked pixels.
Publication of that candidate was held. Its failure-only probes finally
separated the canvas paths: default 2D contexts returned transparent pixels for
a solid fill, a known PNG and every SVG variant; contexts first created with
`willReadFrequently: true` returned the expected coloured pixels in every case.
The window was visible and focused, and the SVG had decoded dimensions. Earlier
packaging/decode changes alone therefore do not explain or clear this failure.

The three fresh, temporary canvases used by chart saving, clipboard/Word SVG
fallbacks and bitmap/canvas export now request that readback setting when their
contexts are first created. It is a backend hint for immediate PNG serialization;
no global WebKit/GPU setting, retry or blank-image acceptance was added. Existing
image decoding, white SVG backgrounds, bitmap transparency, size limits, SVG
originals and interactive rendering are retained. Pixel reference/fixture
canvases use the same readback setting; diagnostic default-context controls stay
unchanged. The two authored Report modules and generated bundles are shared
with the Windows editor. The Windows session reviewed the approach; its released
application and installers have not been changed by this Mac correction.

A native regression deliberately makes default contexts draw nothing, while
retaining native canvas types and PNG encoding. It validates both negative and
positive controls in the page and export JavaScript worlds, then independently
decodes the actual saved chart PNG, native SVG-copy PNG and both PNG media files
inside a generated DOCX (SVG fallback and raster input). All must contain ink.
The isolated fault is restored and its temporary report removed after the check.
The ordinary native suite retains its nonblank, exact-pixel and twelve cold-SVG
assertions. Three separate negative bundles restore just one old context setting
each, to establish that the regression catches every affected production path.

Local validation passes: all 115 JavaScript tests, the native report suite with
this forced-backend regression, all five report document verifiers and the
0.3.30 update-discovery fixtures. Each of the three single-context negative
bundles fails at its expected blank Save Chart, clipboard or DOCX image check.
Logs are under `.build/release-0.3.30-2026-10-18/` (`raster-fixed.log`,
`raster-negative/*.log`, `report-full-fixed.log`). Final hosted CI and the fresh
signed archive remain publication gates recorded with the release, rather than
being inferred from this local pass.

## Focus readiness for the standalone grid gesture fixture — 18 October 2026

Full hosted run `39103525006` at `8ed33c3` passed the engine/R and JavaScript
stages, then failed the first standalone heading drag with selection `[0]`.
Its native/browser diagnostics were `keyWindow=false`, `appActive=false`,
`document.hasFocus()=false` and Finder in front. The test deliberately used an
accessory application and an inactive window; a nonzero canvas width alone did
not establish the normal worksheet interaction preconditions. This log does not
establish a production grid defect or implicate the report raster change.

The fixture now uses the focused-window readiness contract already exercised by
the analysis suite: regular application, key window, WebKit first responder,
and a bounded native/browser-focus and rendered-canvas wait before sending the
first gesture. It also checks that fixture metadata has committed. Render-frame
waits are bounded and failed gestures report their actual hit targets and focus
history. All 18 selection/copy/resize/scroll/Excel-size assertions are unchanged;
events are sent once through the existing synthetic MouseEvent handler path,
not a direct selection API or retry. These are not claimed to be trusted native
pointer events. The existing 60-second fatal watchdog is retained.

The corrected standalone suite passes all 18 checks locally. Application/grid
code, report source, engine pin and Windows remain unchanged by this fixture
correction. Separate hosted report and combined integration runs at `8ed33c3`
exercise the new canvas behavior independently of this earlier CI stage; a full
run of the final commit remains the release gate.

## Engine pinned to Windows v5.2.4 = 512646c7: the axis layout Windows compiles, Tukey hinges, the harness following the simplified recipes — 18 October 2026

The pin now moves to Windows release tags only (Iain's ruling through the Windows session: this session owns the pin, Codex's Mac work lands on it, a tag names the engine state). v5.2.3 = 8401a7db is passed over; v5.2.4, re-cut once at 512646c7 after the review fixes, is the pin. From the Mac's previous pin 255620cf (Codex's, not a tag) the engine set gains `Builtins/Regress.cs` (the dose-response Pearson term), `Charting/Options/BoxWhiskerOptions.cs` and `Charting/Renderer/BoxWhiskerChartRenderer.cs` (Tukey hinges), `R/RRecipes.cs`, `R/RScriptWriter.cs` (a `<variable>_title` line after every bound column, so a recipe's labels never carry the help example's names) and the new `R/RScriptWriter.Tukey.cs`; 52 recipes change and `box-whisker-tukey-plot.R` is new (`chart-common.R`, native `boxplot()`, Kaplan-Meier, meta-analysis, method comparison through mcr's own summary, random and rate recipes simplified to the selected analysis); the example workbook, `Assets/R/README.md` and `data-files.R` are unchanged; the help bundle re-import changes 147 files. The Windows session's review of Codex's Windows commits confirmed the dose-response rewrite by derivation and R, and its fixes (the exported dose-response script's Newton polish, the title lines, the L'Abbe axes) are in the tag.

Two Mac-side corrections found by comparing the 5.2.3 and 5.2.4 changelogs with the Mac:

- The Mac had compiled the axis layout from the repository's top-level `Layout/` (`FullEngine/StatsDirect.Headless.csproj`, `FullEngine/import_upstream.py`), a stale duplicate last touched on 8 October; the Windows application compiles `StatsDirectUI/Layout` through its csproj's default glob, and nine files differed (`Axis.cs`, `AxisLayout.cs`, `AxisLabelers/ExtendedAxisLabeler.cs`, the formatters), so the 5.2.3 and 5.2.4 axis fixes (no insignificant decimal zeros, one notation along an axis, no decimal underflow on a tiny range) had not reached the Mac. Both now take `StatsDirectUI/Layout` (875 manifest files); the Mac's platform copy `FullEngine/QuantitativeFormatter.cs` (font measurement through MacText) is unchanged, since the Windows copy differs from the old one only in syntax. The Windows session removed the top-level copy afterwards (3fec47c5, after the tag).
- The box-and-whisker form (`FullEngine/HostChartForms.cs`) offers "Tukey hinges (median of each half)" (method 7) with the inner and outer fences enabled for it, as the Windows dialog does.

The run-record harness (`Tests/test_run_record.py`) follows the Windows changes: the writer's `<variable>_title` line after each column; `Tests/RScriptExamples` re-synced from the tag's `tests/RScript/examples` (33 files, now part of the pin routine) so the references are the ones Windows checks; the chart probes for BarPlot and BarPlotFrequency check the values only (the recipes draw with `barplot()` now, `bar_segments` is gone) and HistogramPlot also emits the Doane edges the reference derives; the method comparison checks read mcr's `printSummary` table (`Slope` row, "analytical method") since the recipe no longer prints its own `Slope:` line; and `REAL_RUN_SETTINGS` answers RandomPairs' "Try balanced allocation" as the help example does, because the simplified recipe honours the recorded choice and an unrecorded yes/no question is answered no (the Windows session added `"balance": true` to the example upstream in 63ce1963, after the tag). With these the harness passes 114 checks and the recipe figures agree with the references for all 227 operations.

Raised for Iain or Codex, not changed here: the paste of a picture copied from Word, PowerPoint or a browser falls to "[External image omitted]" on the Mac (Windows 9c70c6d1 takes the pasteboard's PNG or bitmap first); the single "Share open workbook data" option for every open workbook with the chooser removed (Windows 8c4b1c45; the Mac's AI pane still picks one workbook, and the two Tutor instruction texts differ by that wording); "New Script" where Windows says "New R session".

Suites at this pin (build clean, `DOTNET` set throughout): test.sh 616, the beta check 85, r-pane 11, report-export 69, r-integration 55, unified-toolbar 20, script-ai 65, report-ai 56, startup-r-setup 29, mac-parity 20, paired-workflow 37, learning-workspace 6, provider-learning 6, ai-sharing 1, learning-recovery 5, conversation-r 16, follow-on-workflow 104, tutor-setup 15, tutor-protocol 2, tutor-runtime 37, form-descriptors, all exit 0. Four suites need the Mac unlocked and failed at their first focus-dependent check while the screen was locked during this run (`frontmost=com.apple.loginwindow`): calculator-pane at the saved expression's Undo (24 of 53), grid-selection before its first gesture, analysis-workflow waiting for the form, help-pane at the key-window check (44 of 48); the same four passed this morning on Codex's 7dedc7e with the screen unlocked, and the change here touches none of them.

## Engine pinned to Windows v5.2.4 as finally cut, 0c3cae7b — 18 October 2026

The tag was re-cut a second time, at 0c3cae7b, so that the last loose ends are in the release; nothing in the engine set or the recipes changed after 512646c7. The pin takes the Flare desktop-help output with the three amended topics (script_ai.htm: Enter sends and Shift+Enter adds a line; licence.htm: ExcelDataReader and RtfPipe; report_window.htm: AI assistance on the toolbar; 121 help files), the example `RandomPairs.json` now carrying `"balance": true` upstream (63ce1963), so the harness's own answer to that question is removed again, and the manifest at 0c3cae7b (875 files; the Windows repository's stale top-level `Layout/` is deleted in 3fec47c5, which changes nothing here since the Mac compiles `StatsDirectUI/Layout`). The Windows UI help-id change (2c305137) and the changelog entries have no Mac counterpart to port.

Suites at this pin: test.sh 616, the beta check 85, r-pane 11, report-export 69, r-integration 55, unified-toolbar 20, script-ai 65, report-ai 56, startup-r-setup 29, mac-parity 20, paired-workflow 37, learning-workspace 6, provider-learning 6, ai-sharing 1, learning-recovery 5, conversation-r 16, follow-on-workflow 104, tutor-setup 15, tutor-protocol 2, tutor-runtime 37, form-descriptors, all exit 0; calculator-pane, grid-selection, analysis-workflow and help-pane again stopped at their first focus-dependent check with the screen still locked, to be rerun unlocked.

## Engine pinned to Windows v5.2.5 = caa26b98 — 18 October 2026

Windows 5.2.5 is released and tagged, so the pin follows. The release is Windows-side: the script output pane's Copy image of an SVG chart pastes into PowerPoint and Word as a native SVG graphic (the root's width and height rewritten as the picture's pixel size, the SVG format written last and without an HTML form, since Office ranks image/svg+xml above PNG and only CF_HTML beats it in Word), with an opt-in Office paste probe and five sizing checks. In the engine set only the csproj version changes; the recipes, `analysis-recipes.json`, the reference scripts, the example workbook and the R assets are byte-identical to v5.2.4; the help gains one sentence in r_script_window.htm and its rebuilt index (92 files). The Mac copies its ordinary R charts as PDF-sourced rasters under Iain's device ruling, so nothing is ported.

Suites at this pin: test.sh 616, the beta check 85, r-pane 11, report-export 69, r-integration 55, unified-toolbar 20, script-ai 65, report-ai 56, startup-r-setup 29, mac-parity 20, paired-workflow 37, learning-workspace 6, provider-learning 6, ai-sharing 1, learning-recovery 5, conversation-r 16, follow-on-workflow 104, tutor-setup 15, tutor-protocol 2, tutor-runtime 37, form-descriptors, all exit 0; calculator-pane, grid-selection, analysis-workflow and help-pane stopped at their first focus-dependent check with the screen still locked, to be rerun unlocked.

## Engine pinned to Windows v5.2.6 = 6be3bafd: the shared editor's exportable module and label alignment for Office — 18 October 2026

Windows 5.2.6 supersedes 5.2.5, whose chart copy proved insufficient. Windows-side: the R script output's Copy image publishes exactly as the report window publishes a chart, so PowerPoint's own Paste takes the SVG as a vector graphic, and R's cairo glyph references are flattened into positioned paths so that Convert to Shape keeps the labels in place (both user-verified on Windows). In the engine set only the csproj version changes; the recipes, references and examples are identical to v5.2.5; the help gains its sentence and index (101 files).

The one shared change (Windows 454ccff9) is taken into the Mac's editor sources: `Report/exportable.mjs` (new) holds `exportableSvg`, `Report/editor.mjs` imports and re-exports it, and `Report/export.mjs` applies it to the clipboard's `nativeImage.svg`, which until now carried the chart as drawn; the three files are the Windows bytes with CRLF removed, the other sources were already identical, and the Mac's `Report/README.md` stays. `exportableSvg` now also converts text alignment: a converter that places every text by its left edge whatever `text-anchor` says (Office's Convert to Shape) kept centred and end-anchored labels off their places, so such a text takes an explicit left-edge x from its width measured on the page (`getComputedTextLength` on the live element, or on a hidden copy appended to the body when the element is detached, as on the clipboard path) and its anchor becomes start; a text whose spans carry x or y of their own is left alone. The committed bundles `Content/Report/editor.js` and `export.js` are rebuilt from the sources (`node Report/build.mjs` with the Node 24 beside the checkout; `build.sh` does not regenerate them, and the first suite run on the unrebuilt bundles showed the old code still running), and the pin routine now includes that step.

A check in `Tests/report-alignment-checks.swift` mirrors the Windows one (tests/WebReports/Charts.cs): a live chart with a centred label in a span carrying the styling and an em baseline shift, a right-anchored label, and a label whose span has its own x; through `exportableSvg` on the page and on a detached clone the first two come out with anchor start and x equal to 150 minus half the measured width and 290 minus the width (to a thousandth), the baseline folded to y 16, and the third keeps its anchor and x. It passes in WebKit in both the report export suite and the beta check. What is not verified here is Mac Office itself: PowerPoint for Mac and Word are installed, but a paste and Convert to Shape need the screen unlocked and the user's permission to drive Office, so the Windows measurement is taken as the design and the Mac behaviour of Office's converter remains to be seen.

Suites at this pin: test.sh 616, the beta check 86, report-export 70, report-ai 56, r-pane 11, r-integration 55, unified-toolbar 20, script-ai 65, startup-r-setup 29, mac-parity 20, paired-workflow 37, learning-workspace 6, provider-learning 6, ai-sharing 1, learning-recovery 5, conversation-r 16, follow-on-workflow 104, tutor-setup 15, tutor-protocol 2, tutor-runtime 37, form-descriptors, all exit 0; calculator-pane, grid-selection, analysis-workflow and help-pane stopped at their first focus-dependent check with the screen still locked, to be rerun unlocked.

## Follow-ons after the Windows fault: the Mac's unaffected, and an engine check — 21 October 2026

Iain reported that Codex had broken the follow-on functions and asked for the Windows session's work to be watched. The Windows session's finding: on Windows since 5.2.0, after an analysis whose first follow-on waits for Run rather than starting on its own (ten operations: MultipleLinearRegression, LogisticRegression, CoxRegression, PoissonRegression, Probit, Logit, PCRCorrelation, PCRCovariance, ReplicateTwoWay, TwoWayNested), the Further analysis drop-down was laid out just below the visible edge of the top bar while a report was in front, so it could not be opened; the bar had kept the default panel's height, which Codex's unified document tools (ba61512c, in 5.2.0) made short while a report is active by hiding the main toolbar. The follow-ons themselves, their results and records were never affected; nothing in the engine set, the recipes or any follow-on template changed. The fix is Windows-shell only (0630a7f3: `frmMain.ResizeContainer` sets the bar's heights whenever it is shorter than its content; 317c561e: a shell check running the regressions through the real request flow with a report in front, and a sweep of the 67 operations with follow-ons), pushed, with 5.2.7 cut from it on Iain's word.

The Mac has no counterpart to the fault: its follow-on suggestions are a "Follow-on analyses" section in the operation's own page (`Grid/operation.tsx`), chosen by a click there, not a row in a shared top bar, so a report in front cannot clip them. On the current head (c8253f2, pinned to v5.2.6) rebuilt today, the follow-on suite passes its 104 checks, 101 native parent-to-follow-on paths over all 67 follow-on operations through those visible buttons, with the parity (20) and paired-workflow (37) suites green. For the shared half, the run-record harness gains a check: every operation whose template names suggested operations must suggest each of them after its run on the help's example, an operation naming itself (a screen-typed table or a calculator offering another, 44 templates) being left out since the Mac's form can rerun it, as `FullEngine/OperationSessions.cs` documents; 19 of the 165 runs have such follow-ons and all suggest them, the ten Windows operations among those covered. The harness passes 115 checks.

## Engine pinned to Windows v5.2.7 = 20e9b64d: the chart follow-ons of the regressions draw their plots in Continue in R — 21 October 2026

Windows 5.2.7 is released. Beyond v5.2.6 it holds the Further analysis fix and its checks (Windows shell only, above), the version and changelog, the shell suite's click probe retry, and one shared change: Iain found that after a multiple linear regression's "Plot residuals" follow-on Continue in R drew nothing, since a chart follow-on's recipe was its parent's, which prints tables and draws nothing. Windows 37fc69ed lets a manifest entry name a plots section under `recipes/` ("after") whose body the writer appends after the recipe's body and one blank line, its own "# settings:" header binding further settings written after the parent's (the bands plot's `level = reggamma`, `NULL` with a note when absent, the R falling back to the parent's confidence); its other header lines bind nothing and its body starts at the section's opening comment. Five follow-ons of the two linear regressions have sections (the multiple regression's residual plots; the simple regression's residual plots, its line, its line with standard error and confidence bands, its line with the prediction interval), labelled with the run's column titles through the `<variable>_title` lines. `RRecipe.After` and the writer's append are in `StatsDirectUI/R`, which the Mac compiles, so the Mac's Continue in R draws the same plots from this pin (as PDF pages in the pane, under the device ruling). Mirrored: the manifest's five entries and details, `Assets/R/README.md`, the five section files; the recipes and references are otherwise identical to v5.2.6; the help output is unchanged (the Flare run's output is not yet committed on Windows). Still drawing nothing in R on both platforms, for Iain's call: CoxHazardPlots, LogisticRegressionDiagnostics, LinearizedEstimatePlot and PolynomialRegressionPlot (no recipe at all).

The run-record harness follows: `recipe_of` returns the section, `expected_script` binds its settings after the recipe's and appends its body after one blank line, and the manifest check validates a section as Windows's `Script.cs` does (present, taking only settings the operation asks for, binding no data). The engine's writer agrees with that model line by line for all 227 operations' help examples and for the 146 real runs, and the figures agree for 227 of 227. The Windows `FollowOnPlots.cs` checks are ported into the follow-on loop: each of the five, run on its parent's run of the help's example, carries every line of the parent's script (the header's detail line aside), says in its header that the parent's analysis is followed by its plots, ends with its section's body, and run in R with a page-per-file device draws 4, 3, 1, 1 and 1 pages; the bands plot, given a level of 90% (its prompt asked rather than the default taken), writes `level <- 0.9`. The harness passes 116 checks.

Suites at this pin: test.sh (563 checks before the harness's first run, then the harness alone at 116 with the level asked), the beta check 86, follow-on-workflow 104, r-integration 55, report-export 70, report-ai 56, r-pane 11, unified-toolbar 20, script-ai 65, startup-r-setup 29, mac-parity 20, paired-workflow 37, learning-workspace 6, provider-learning 6, ai-sharing 1, learning-recovery 5, conversation-r 16, tutor-setup 15, tutor-protocol 2, tutor-runtime 37, form-descriptors, all exit 0; calculator-pane, grid-selection, analysis-workflow and help-pane stopped at their first focus-dependent check with the screen still locked, to be rerun unlocked.

## Engine pinned to Windows v5.2.8 = f54f5d05: the plots of every chart follow-on in Continue in R — 22 October 2026

Iain asked for the four chart follow-ons that still drew nothing in R to be made ("make those recipes"). The recipes being Windows-mastered, they were authored on a branch of the Windows repository (mac/chart-follow-on-plots, from v5.2.7), verified here through the Mac's engine and R, built and run by the Windows session against the released 5.2.7 program (its Continue in R suite 1413 checks), merged on Iain's word (019164b7) with the changelog entry (01a989d2), and released as Windows 5.2.8 (tag f54f5d05, with the version, the 5.2.8 changelog section and the desktop help output of Iain's Flare run, edd63287). The pin follows the tag.

The plots sections, named under `after` as the five of 5.2.7 are, draw after the parent's analysis what the program draws for the follow-on: `cox-regression-plots.R` for CoxHazardPlots (the survival and cumulative hazard curves from `survfit` at the all-zero baseline, stype 1 and ctype 1 as the parent recipe, split by the strata or by the binary predictor the follow-on chose from the same list the program offers, tics at censored times and markers at observed times when asked, and for a split by a predictor the plot of -log(-log S) against log t in which the groups run side by side if their hazards are proportional; settings `use_tics = use-tics`, `use_markers = use-markers`, `split = group`, the pick's marks); `logistic-regression-diagnostic-plots.R` for LogisticRegressionDiagnostics (the eight plots of Hosmer and Lemeshow's case-wise diagnostics from R's Pearson and deviance residuals and hat values, prior weights included: delta beta r²h/(1-h), its standardized form r²h/(1-h)², delta deviance d²+delta beta and delta chi-square r²/(1-h), against the event probability and the leverage, the chi-square-against-probability plot's markers sized by delta beta, and `stop()` for a saturated model as the program refuses); `linearized-estimate-plot.R` for LinearizedEstimatePlot (the selected model through the data on their own scales, y = a e^bx, a x^b or x/(a + b x), the y-range covering the curve); and `polynomial-regression-plots.R` for PolynomialRegressionPlot (the fitted curve alone, then with the confidence bands, then with the prediction bands through `predict`, at the follow-on's own level, `level = gamma`), the last gaining its manifest entry, which it had lacked, and an example. The manifest's details say what follows; the R README names them. The Windows checks (`tests/RScript/FollowOnPlots.cs`) run each on its parent's run and count 3, 8, 1 and 3 pages, the polynomial's bands taking a given 90%; the existing diagnostics check now reads the follow-on's script as beginning with the regression's and going on to its plots.

Here the run-record harness gains the four in `PLOT_PAGES` (3 for the Cox plots split by the help example's binary predictor, 8, 1, 3) and `recipe_of`/`expected_script` already applied the plots-section rule, so the engine's writer agrees with the model line by line for all 228 operations' help examples and the 146 real runs, the figures for 228 of 228, and the nine chart follow-ons draw their pages in R (the harness 116 checks). Two findings on the way: R's `plot.survfit` rejects `fun = NULL`, so the survival plot's arguments are assembled without it; and the engine reads the recipes from `FullEngine/publish/R`, so a recipe change needs `build.sh` before the harness sees it. The plots were viewed: the Cox survival curves with tics and markers and the log-log plot, the logistic diagnostics with the sized markers, the linearized curve and the polynomial bands, the last two with their y-range widened to the curve and bands.

Suites at the shared head 01a989d2 (the tag adds only the version and changelog): test.sh 618, the beta check 86, follow-on-workflow 104, r-integration 55, report-export 70, report-ai 56, r-pane 11, unified-toolbar 20, script-ai 65, startup-r-setup 29, mac-parity 20, paired-workflow 37, learning-workspace 6, provider-learning 6, ai-sharing 1, learning-recovery 5, conversation-r 16, tutor-setup 15, tutor-protocol 2, tutor-runtime 37, form-descriptors, all exit 0; calculator-pane, grid-selection, analysis-workflow and help-pane stopped at their first focus-dependent check with the screen still locked, to be rerun unlocked. At the tag itself the build, test.sh and the follow-on suite were run again as confirmation.
# Jupyter notebook export — 24 October 2026

File → Export Jupyter notebook replaces the duplicate report-format export commands. Save As still offers HTML, PDF and DOCX; worksheet and chart exports remain. The notebook contains the edited report, styled tables, SVG charts with real PNG fallbacks, original run records, complete resolved inputs and separate unexecuted R replay cells. R analyses use separate `local` scopes. No R or package version is fabricated; execution provenance can be obtained with R’s `sessionInfo()` after running the replay.

The report renderer and platform-independent managed writer are the tested Windows checkpoint `d9bad4f751b13e075fefbb129d44b03b9c8577e3`. `FullEngine/Notebook/upstream.json` pins the exact helper and its SHA-256; it is compiled without changing the calculation-engine submodule at Windows 5.2.8 (`f54f5d05`). The offline help is imported from `f6c09fb9` and describes the command. Swift captures the report and its result order in an isolated WebKit world, checks revisions around asynchronous work and replaces the destination atomically only after complete validation.

Validation:

- Release application build, the 1,552 distribution checks, advertised macOS 14 binary minimums and matching debug symbols passed. The final Swift build includes the report-wide acquisition guard and reuses the unchanged managed engine/native bridges.
- All pre-existing native report cases completed (54 PASS groups); the added notebook fixture initially stopped at a missing JavaScript `return` in the test. That fixture was corrected, unchecked result casts removed and its focused native run passed. Existing HTML/PDF/DOCX, Office formatting, alignment and SVG-package verifiers passed against the full run's files.
- Native notebooks cover edited text and tables, real agreement SVG/PNG attachments, imported vector/raster pictures, no-record/no-recipe results, original JSON integer precision, report changes during capture, malformed/missing/changed/omitted inputs, protection of an existing destination, multiple results with independently moved columns, duplicate source-read reuse and acquisition limits.
- Jupyter `nbformat` 5.10.4 validates both actual exported notebooks against schema 4.5. Their generated R cells execute independently, draw plots and retain isolation between analyses.
- The analysis-form suite passes all 47 checks, including all seven box-plot method values and the saved 95% default. Its first background launch timed out before worksheet focus; the same compiled binary passed after desktop activation. No assertions or gestures were weakened and no automatic retry was added.
- Eight report JavaScript checks and all three offline-help groups passed (987 files, 808 aliases and all 167 engine help contexts).

Limits are explicit: the shared writer caps notebook input values at five million; the Mac preflights aggregate worksheet acquisition before reading, and caps initial/candidate range acquisition at ten million cells. Original held data are preferred. Changed/unreadable required data and omitted nested inputs refuse export with recovery guidance. Historical pointer records without hashes are labelled as unverified, never presented as verified original values. Existing Mac reader limitations for unresolved negative whole-column row conventions and per-column worksheet overrides remain; unrecoverable inputs fail safely. These limits concern notebook recovery, not opening Excel workbooks.

No installers, release tags or application version numbers changed. The unrelated AI workbook-consent parity work is outside this change.

## Opening StatsDirect notebooks — 24 October 2026

File → Open and Finder can open StatsDirect `.ipynb` files into a new editable report, an unexecuted R script and an unsaved data workbook containing the recovered tables as worksheets. Current notebook Markdown/HTML cells, current R code (including source arrays) and supported saved R outputs are used; stale `metadata.statsdirect.reportHtml` is archived, never substituted for the current report. Original native records are copied and rehydrated with embedded data, retaining their original provenance, so Continue in R does not require the old workbook. Generic notebooks and other kernels are rejected with guidance; this is not a general notebook editor.

The shared reader and sanitized renderer are exact Windows checkpoint `467cc53c21919f21e155a4b64ec333de1de875a7`, pinned in `FullEngine/Notebook/import-upstream.json`. The calculation-engine submodule remains Windows 5.2.8 (`f54f5d05`). Marked 4.3.0 is pinned with its MIT notice; the renderer runs in the existing offline, unprivileged converter before report handlers are attached. Desktop help is refreshed from Windows `c5adc159`.

All report conversion and typed data preparation finish before any tabs are registered. Hidden staging views acknowledge complete snapshot loading; only then are the recovered documents published. Failures or cancellation clean up owned views and snapshot files and retain the previous workspace. The original notebook is never assigned as a report/script/workbook save target. Formula-looking and ISO-looking strings remain text, booleans remain boolean and missing values remain blank. Numeric cells follow the shared reader's finite double representation; original JSON provenance is retained separately without a Foundation numeric rewrite.

Validation passed:

- Release application build, the 1,552 distribution checks, macOS 14 binary minimums, matching debug symbols and strict local app signatures.
- Native import checks cover current colleague edits, new Markdown notes, source-array R code, saved R outputs, SVG/PNG/raster attachments, blocked script/external-image markup, unsaved destinations, selected-report keyboard focus, no automatic R execution (a valid R file-write sentinel plus an empty console), unchanged original files, unsupported formats, and cancellation during staging without document/snapshot leaks.
- Imported run records replay without an original workbook; an independent Rscript run produces the paired-test results and agreement plot from those recovered values. The first verifier path used JSON's JavaScript-only escaped slash; only that test fixture's R quoting was corrected before the final passing run. Imported current code is not rewritten.
- Typed worksheet recovery preserves numbers, blanks, booleans, literal formula text, ISO date text and zero-prefixed identifiers. HTML save/reopen preserves the raw provenance and native records, including a record larger than 4 MB, long cell strings and held whole-column row conventions.
- Eight report JavaScript checks and the offline-help checks pass (987 files, 808 aliases, all 167 engine contexts).

Record validation now shares the existing 30 MB HTML file envelope. Structural text/depth and unresolved worksheet bounds stay restricted; complete held data can retain longer cell strings and historical whole-column provenance without an external read. HTML export refuses an oversized report plus provenance before replacing a destination, rather than writing a file that cannot reopen. Notebook import uses the shared 90 MB file, five-million-value and expanded-content limits.

No installer, application version, release tag or calculation routine changed. Local logs are in `.build/notebook-import`; the native import fixtures are part of the report suite and have a `--notebook-import-only` mode.

## 1.0.0 release candidate on the notebook commits: every suite green; the notebook interoperability review — 24 October 2026

The release branch (version 1.0.0, the download note, the updater's expectations, SIGNING.md for IT Services and Scripts/package-release.sh) was rebased onto main 706141c, Codex's notebook export and import, and rebuilt. Every suite ran on that build with the screen unlocked, the four focus-dependent suites first:

- build; analysis-workflow 47, calculator-pane 53, grid-selection 18, help-pane 48, update-service 5; test.sh 618; run_beta_feedback 90; follow-on-workflow 104; r-integration 55; report-ai 56; r-pane 11; unified-toolbar 20; script-ai 65; startup-r-setup 29; mac-parity 20; paired-workflow 37; learning-workspace 6; provider-learning 6; ai-sharing 1; learning-recovery 5; conversation-r 16; tutor-setup 15; tutor-protocol 2; tutor-runtime 37; form-descriptors; report-export 78 (rerun with nbformat).
- The report-export suite needs nbformat for Tests/verify-report-notebooks.py: locally `NOTEBOOK_PYTHON=../nbenv/bin/python` (a venv with nbformat 5.10.4 and nbconvert 7.17.2); CI installs nbformat itself.

Notebook interoperability (the review Iain asked for, with the Windows session using JupyterLab 4.6.4 and IRkernel on the PC; this Mac has no Jupyter IDE or R kernel, only the venv): the Mac's reader is Windows's ReportNotebookImport.cs pinned verbatim, and the shared export.mjs/import.mjs match Windows main. Two shared defects were found and reproduced here through the engine:

- Held workbook data in a run record (`record.data`) was compared with the notebook's columns by object position; nbformat sorts keys on every save, so a StatsDirect notebook saved by JupyterLab, VS Code or nbconvert was refused ("conflicts with the original held input values or titles"). The Mac suite's exports hold only entered data (arrays, unaffected); a held-frame copy of the review export was refused when its keys were sorted and accepted in column order.
- Chart attachments stored the SVG as raw XML and listed it first; JupyterLab (first key, image types only), VS Code (first entry) and nbconvert (prefers SVG) all hardcode base64, so every attachment-only chart was a broken image (nbconvert here: `src="data:image/svg+xml;base64,&lt;svg …"`).

Both are fixed on Windows for v5.2.9 (reader by key with DeepEquals; PNG first then base64 SVG, import accepting either; one PNG map per cell; blank lines stripped from HTML blocks). On Iain's word the public v1.0.0 tag and the draft release wait until those files are re-pinned here; the release branch is on main without a tag. The IDE-shaped variants of the Mac export (nbformat re-save, executed outputs with ANSI errors, VS Code, Colab and widgets metadata) all import; nbformat_minor 6 is refused; a plain IRkernel notebook without `metadata.statsdirect` is refused with the same message as Windows.

## Two report-view parity items from the notebook review: no script tab without R code; no network loads from document pages — 24 October 2026

- Opening a notebook whose R cells were all deleted opened an empty "R Script" tab on the Mac; Windows (frmMain.Notebook.cs) opens a script only when the recovered script is non-blank. The Mac now applies the same rule; the import checks open a code-free copy of the review notebook and require its report and data without a script tab.
- The Windows report view answers every request outside its own origin, data: and blob: with 403 (ReportView.cs WebResourceRequested). The Mac's document pages had no such rule: DOMPurify strips external image `src` on import, but `poster`, `background` and CSS `url()` survive, and engine report bodies are not sanitised at all. A new check (Tests/report-network-checks.swift) starts a local listener, renders a report carrying poster, table and cell backgrounds, an external image and a CSS background-image pointing at it, and requires the listener to see only the control request. Before the fix it saw poster.png, image.png, table.png and style.png fetched by the report page. Document web views now carry a WKContentRuleList blocking every http, https, ws and wss load (one rule per scheme: WebKit's filter grammar has no alternation), compiled once at launch and added to any web view made before it was ready; the check waits for the compiled rules. Help, AI and export web views keep their own configurations and content security policies.
- Rebuilt and ran every suite on the change: so far (the chain is still running when this is committed): build exit 0; report-export 79; analysis-workflow FAILED(0); calculator-pane FAILED(24); grid-selection FAILED(0); help-pane 42; update-service 5; test.sh 618; beta 91; ai-sharing 1; conversation-r 16; follow-on-workflow 104; form-descriptors 0; learning-recovery 5; learning-workspace 6; mac-parity 20; paired-workflow 37; provider-learning 6; r-integration 55; r-pane 11; report-ai 56;  grid-selection passes alone (18) after its chain run failed on focus; the chain's analysis-workflow, calculator-pane and help-pane runs failed or stopped early on focus while another window was frontmost and are rerun one at a time after the chain, results in the next note.

## Engine pinned to Windows v5.2.9 = 2652fee4: the notebook fixes, shared with Windows — 25 October 2026

Windows 5.2.9 carries the notebook fixes from the interoperability review (held workbook data matched by column title rather than position; chart attachments PNG first with the SVG as base64; one PNG map per import cell; blank lines kept out of HTML blocks; media tags and poster/background/cite/download attributes forbidden by the sanitiser; digest-stamped export notes skipped only while unedited; helpContextId in the provenance; the StatsDirect check before the kernel check; MaxDepth 60; the 90 MB bound and the shared held-key refusal on export; `$` and `~` escaped in Markdown; RScriptWriter.RunTime through Plain()). The Mac takes them by its usual pins:

- Engine submodule at 2652fee4 (875 files), recipes, examples and desktop help (987 files) re-imported; `data-files.R` and `test.xlsx` unchanged.
- `Report/export.mjs` and `import.mjs` copied from `ReportEditor/upstream/Report` and the bundles rebuilt (`marked` 4.3.0 is now a dependency of the shared editor; `Report/build.mjs` keeps the Mac's licence notice, which names marked). `FullEngine/Notebook/ReportNotebook.cs` and `ReportNotebookImport.cs` copied with their provenance files at 2652fee4.
- Checks: the import checks build a held-frame record from the review export (columns Before, After: alphabetical order differs from column order) and import it written with sorted keys, as nbformat writes; the two fixtures Windows made with real tooling (`Tests/Notebooks/review-saved-by-jupyterlab.ipynb`, `review-executed-by-nbconvert.ipynb`) import with their data, tables and chart vector, the JupyterLab edit kept and the R kernel's output labelled as not recomputed. `Tests/verify-report-notebooks.py` mirrors the Windows validator: nbformat.reads must read the export back, every attachment lists its PNG first and its SVG is base64 that decodes to `<svg`.
- Suites on the re-pinned build: build green; update-service 5; the report-export suite's first run failed to compile the new check (a missing type annotation, fixed before this commit) and its rerun, test.sh, the beta driver and the remaining suites were still running when this was committed on Iain's word; the four focus suites wait for the screen to be unlocked. Results follow in the next note.

## The v5.2.9 build: two Mac checks follow the shared notebook format, and the Mac export keeps its attachment order — 25 October 2026

Chain on cf55ad7 with the screen unlocked (caffeinate keeps it so): build; update-service 5; test.sh 618; the driver suites ai-sharing 1, conversation-r 16, follow-on-workflow 104, form-descriptors, learning-recovery 5, learning-workspace 6, mac-parity 20, paired-workflow 37, provider-learning 6, r-integration 55, r-pane 11, report-ai 56, script-ai 65, startup-r-setup 29, tutor-protocol 2, tutor-runtime 37, tutor-setup 15, unified-toolbar 20; the focus four analysis-workflow 47, calculator-pane 53, grid-selection 18, help-pane 48. Three things failed and were corrected:

- The export check in `Tests/report-notebook-checks.swift` required the chart's `image/svg+xml` attachment to contain `<svg` as text; it is now the base64 of that text beside its PNG (JupyterLab, VS Code and nbconvert decode every attachment as base64), so the report-export suite and the beta driver, which share the check, failed. The check decodes the base64 and requires the PNG beside it.
- The new held-frame check compared the recovered values as numbers; the grid reports column values as text with their kinds. It compares the text and the kinds and names the sheet.
- Real defect, Mac only: the tightened verifier found one attachment bundle listing its SVG before its PNG. The shared editor writes PNG first, but the Mac host took the editor's cells as Swift dictionaries (`page["cells"] as? [[String: Any]]`), and Foundation dictionaries have no key order, so the order reaching the engine was arbitrary (one bundle each way in the review export). JupyterLab takes an attachment's first key and renders rasters only, so such a chart would have been missing there. The capture in `ReportNotebookHost.swift` now hands each entry's cells over as the JSON text the editor produced, and `FullEngine/RScriptNotebook.cs` parses that text inside the managed bridge, as it already did the record; every bundle in the exports now lists its PNG first and the verifier passes.

Suites on the final source: all green: build; report-export 80; update-service 5; analysis-workflow 47; calculator-pane 53; grid-selection 18; help-pane 48; test.sh 618; beta 92; ai-sharing 1; conversation-r 16; follow-on-workflow 104; form-descriptors 0; learning-recovery 5; learning-workspace 6; mac-parity 20; paired-workflow 37; provider-learning 6; r-integration 55; r-pane 11; report-ai 56; script-ai 65; startup-r-setup 29; tutor-protocol 2; tutor-runtime 37; tutor-setup 15; unified-toolbar 20;  all with the screen unlocked.

## The R output pane could not scroll past its first screenful: later output and every chart were out of reach — 28 October 2026

Iain ran a paired t test with the agreement analysis in 1.0.0, chose Continue in R, and could not see the chart in the R output window. The script was right (its Bland-Altman section is there, plain R draws it, and R wrote `plots-0001-001.pdf` in his session folders), and the pane had appended the chart to its text storage, which is all the R pane suite checked; but the console text view is built on an explicit TextKit 1 stack, and a text view made with its own text container starts with a maximum size equal to its zero frame, which the clip view then sets to one screenful, so the view never grew: the first screen of output was all a user could reach, and the chart at the end was invisible. Reproduced in the installed app with the example workbook (the pane sat at "R version…" with no scrolling), and in the suite: the console's document height equalled its visible height, 369 points, with `maxSize` (866, 369).

Fixed in `RPane.swift` by lifting `minSize` and `maxSize` of both text views (the editor already had a large maximum from its default initialiser). The R pane suite now runs a 150-line output with a chart and requires the console's document to exceed its visible height and to show its end afterwards; it failed before the fix and passes after it (12 checks). Confirmed in the rebuilt app: Continue in R from the paired t with agreement ends with "Chart: plots-0001-001.pdf" and the chart in view.

## Release 1.0.1: the R output pane fix — 28 October 2026

On Iain's word, 1.0.1 is 1.0.0 (engine 5.2.9) plus the R output pane fix above. Version 1.0.1 in Info.plist; the updater's test expects v1.0.1 after 1.0.0 and older and excludes 1.0.1 and newer, drafts, pre-releases and malformed tags (5 checks on the rebuilt app). The chain on the fix's source ran in the release worktree: r-pane 12, analysis-workflow 47, calculator-pane 53, grid-selection 18, help-pane 48, report-export 80, update-service 5 at the time of this note, with test.sh, the beta driver and the other driver suites following; their results go in the next note. Packaged as StatsDirect-1.0.1-macOS-arm64-unsigned.zip for IT Services to sign and notarise, published ahead of that as 1.0.0 was.

## The R pane fix passes every suite — 28 October 2026

Chain on the fix's source with the screen kept awake: r-pane 12 (with the new scrolling check), analysis-workflow 47, calculator-pane 53, grid-selection 18, help-pane 48, report-export 80, update-service 5, test.sh 618, beta driver 92, ai-sharing 1, conversation-r 16, follow-on-workflow 104, form-descriptors, learning-recovery 5, learning-workspace 6, mac-parity 20, paired-workflow 37, provider-learning 6, r-integration 55, report-ai 56, script-ai 65, startup-r-setup 29, tutor-protocol 2, tutor-runtime 37, tutor-setup 15, unified-toolbar 20: all green. 1.0.1 (b15088e) differs from that source only in its version, the updater's expectations and the README.

## The suites remove their temporary app bundles — 31 October 2026

Iain found many "Mac prototype" copies of the app on this Mac: 243 bundles in the session folders, nearly all left by the suites. Each driver suite copies the app into a `mktemp` folder under `.build` and only one of the eighteen removed it afterwards, and the beta driver kept a `bundle-<uuid>` folder per run; 288 such folders (17 GB) had accumulated and Launch Services had registered each copy under the app's bundle identifier. The folders were removed and unregistered; every suite script now removes its work folder at exit and the beta driver removes its bundle after the run, whatever the outcome; the logs and exports stay under `.build`. Checked by running the R pane suite (12, no folder left) and the beta driver (its bundle gone; the run itself stopped at the tutor checks with "ChatGPT disconnected", which the unchanged driver in the other worktree also reports today, so it is the ChatGPT connection on this Mac, not the drivers).

## Remove exported help footers from reopened Mac reports — 31 October 2026

The export helper added a portable method link in commit 3278ad2f on 11 October.
The live report renderer never added that footer. The Mac importer flattened its
class into editable content, so subsequent exports could add another footer.
Mac saved-report import now removes marked generated help paragraphs and matching
legacy trailing copies, retaining the result's help metadata. Mac capture opts
out of new footer generation through `includeMethodLinks: false`; the shared
export helper's default remains true for existing callers, including Windows.
No Windows application or frozen signing candidate was changed.

The focused native `--help-links-only` suite passes three save/reopen cycles:
no generated Mac footer, four authored links retained, numeric text, table border
and alignment, SVG chart, help metadata and exact run record preserved. A separate
omitted-option capture confirms the shared helper's previous default remains
unchanged. The actual edited paired-test report was backed up and reopened in the
rebuilt prototype: zero footer links in its UI, Method Help and Continue in R still
available. A separately saved cleaned copy removes three accumulated footer links;
every other visible word/value and the run record compare equal with the backup.

## 1.1.0 candidate for the University's signing on 4 November: every suite green on e46db34 — 31 October 2026

On Iain's word the 1.0.1 candidates were withdrawn and deleted (the v1.0.1 pre-release and Codex's two release candidates, with their tags); 1.1.0 from main takes their place for Wednesday's signing. The whole chain ran on e46db34, Codex's 1.1.0 head (interactive R console with its R worker, chart zoom, Office SVG clipboard, StatsDirect window titles, a blank workbook at start, the pinned report toolbar and the SVG isolation check below it), with the screen kept awake: build; analysis-workflow 47, calculator-pane 55, grid-selection 18, help-pane 48, report-export 83, r-pane 16, unified-toolbar 24; test.sh 618; update-service 5; beta driver 95; ai-sharing 1, conversation-r 16, follow-on-workflow 104, form-descriptors, learning-recovery 5, learning-workspace 6, mac-parity 20, office-svg 64, paired-workflow 37, provider-learning 6, r-chart-export-lifetime 7, r-chart-export-render 5, r-console-integration 115, r-integration 55, report-ai 56, script-ai 65, startup-r-setup 32, tutor-protocol 2, tutor-runtime 37, tutor-setup 15. Tagged v1.1.0 at e46db34 and packaged as StatsDirect-1.1.0-macOS-arm64-unsigned.zip on a pre-release for IT Services; 1.0.0 stays the live release.

## The newest Apple Silicon R is used, and the interactive console states its minimum R — 1 November 2026

Iain's word, relayed by the Windows session: the two small items of the Windows 5.3.0 R policy, not the Rscript fallback. Before, the app took the first Rscript found of the CRAN framework's Current link, /opt/homebrew/bin and /usr/local/bin, and the console embedded whatever R that was with no version check (tested on 4.6.1 only; its entry points exist from R 4.1.0).

- `RRuntime.installations` now lists every R the candidates reach: each series under `R.framework/Versions` (not only Current), Homebrew's and /usr/local's Rscript, de-duplicated by real path. `RRuntime.executable` picks a native (Apple Silicon) R before an Intel one, then the newest version, then the earlier candidate. The version is read from the framework folder ("4.6", "4.3-arm64") or the Cellar folder ("4.5.1_2"); the architecture from the Rscript binary's Mach-O header (thin arm64 or a universal image with an arm64 slice), because CRAN names an arm64 build's folder "4.6" on this Mac and "4.x-arm64" elsewhere, with the folder name only as the fallback for a non-Mach-O file. On this Mac the choice is unchanged: R 4.6.1 in Versions/4.6, now recognised as arm64.
- `RRuntime.consoleMinimum` = 4.2, as on Windows, stated once. The console's R home probe now also prints `getRversion()`, and an older or unreported version is refused before the worker starts with "The interactive console needs R 4.2 or later; this R is 4.1.3. Install a current R, then choose Restart." The script pane and Continue in R run any R as before; the README says so.
- Checks in `Tests/r-runtime-architecture-checks.swift`: a fake framework with 4.4-arm64, 4.6-arm64, an Intel 4.7 and a Current link to 4.4 yields the native 4.6; versions and architectures from framework and Cellar names; a copied universal /bin/sh in a plain "4.5" folder is native by its header and still loses to the native 4.6; unknown paths keep their candidate order; 4.6.1, 4.2.0 and 5.0.0 accepted, 4.1.3 and an empty version refused with both versions named. Only R 4.6.1 is installed here, so the older-R refusal is exercised by the pure check, not by a real old R.
- Suites on the change: all green: build; r-console-integration 115, startup-r-setup 32, r-pane 16, r-integration 55, analysis-workflow 47, calculator-pane 55, grid-selection 18, help-pane 48, report-export 83, unified-toolbar 24; test.sh 618; update-service 5; beta driver 95; ai-sharing 1, conversation-r 16, follow-on-workflow 104, form-descriptors, learning-recovery 5, learning-workspace 6, mac-parity 20, office-svg 64, paired-workflow 37, provider-learning 6, r-chart-export-lifetime 7, r-chart-export-render 5, report-ai 56, script-ai 65, tutor-protocol 2, tutor-runtime 37, tutor-setup 15 (the five foreground suites rerun with the Mac idle, after failing only on window focus while Iain was typing). Real R here: 4.6.1 only.

## Engine pinned to Windows v5.3.0 = 95082f3b: the console page mirrored, the Calculator from the Windows menu, keep-selection checked — 1 November 2026

Windows 5.3.0 (tagged 95082f3b, released 1 November) brings the interactive R console to Windows; the engine's results are unchanged. The Mac follows the tag.

- Submodule at 95082f3b; `FullEngine/import_upstream.py` recorded 879 files (the new `StatsDirectUI/R/Interactive/*.cs` compile into the Mac engine through the csproj's `R/**` glob and are BCL only); `Content/engine-info.json` 5.3.0. The two shared notebook helpers are unchanged at the tag (SHA-256 checked against `git show v5.3.0:…`), so only their recorded commit moves. Recipes, `analysis-recipes.json`, `data-files.R`, `test.xlsx` and the reference R scripts are unchanged. Desktop help imported at 95082f3b (987 files, 192 changed). `Report/build.mjs` taken as Windows has it (its Windows path fix); the committed bundles are unchanged by it.
- Shared console page: `Content/RConsole/console.js` takes the v5.3.0 status line (the fresh-R wording when `capabilities.persistentWorkspace === false`, which the Mac host never sends because the Mac has no Rscript fallback, and the live status carrying R's question) and `index.html` the aria changes (`aria-describedby="prompt"`, no `aria-label` on the prompt label); the Mac keeps only its Open in R button and scroll following. The minimum R the Mac enforces (4.2) is stated by the host's refusal message, nothing on the page names a version. 15 console unit checks pass.
- Windows 5.3.0 gives the Calculator its own section of the Analysis menu before Options as a `command="calculator"` menu item. `import_analysis.py` now carries such items as `"command"` and `populateOperationMenu` maps the calculator command to the Mac's calculator pane, replacing the Mac's own hand-inserted item; the menu ends separator · Calculator · separator · Options as the calculator-pane driver expects. The script had gone stale (it still marked LOESS and method comparison regression unavailable); it now reproduces the committed menu. Both `Content/analysis-menu.json` and `Content/windows-menu.xml` regenerated; `Tests/test_menu.py` checks them against each other.
- Windows 61de3eb6 (in 5.3.0) fixed the document host writing a keep-selection frame into the data's workbook whatever sheet was picked. The Mac host does not have the defect: the form's placement applies to the first frame whatever its keep-selection, and later frames follow the frame before (or replace, by their own step), as `Grid/write-back.mjs` has always done. A new check with three keep-selection frames (as MultipleLinearRegressionResiduals writes them) at LastColumn and BeforeSelection: first at the pick, the others after it, the selected column moved along once (17/17). Platform difference raised with Iain, unchanged: the Mac's "new worksheet document" choice opens one document per frame, where Windows' new-sheet pick now makes one sheet for all frames.
- Four suite scripts had no executable bit (CI runs them through bash); they now have it like the others.
- Suites on the pinned source, the Mac's screen locked (Iain away): build; test.sh 618; update-service 5; startup-r-setup 32, r-pane 16, r-integration 55; form-descriptors (1009 descriptors, 0 failed), tutor-protocol 2, tutor-runtime 37, learning-recovery 5, conversation-r 16, ai-sharing 1, office-svg 64, r-chart-export-lifetime 7, r-chart-export-render 5, report-ai 56. The app-driving suites stall or fail under the lock (report-export stalled at its clipboard-outlines check), so they ran once Iain unlocked the Mac (09:39 to 10:11, each after the screen had been idle for 90 s), all green on 6ce6854: report-export 83, unified-toolbar 24, learning-workspace 6, mac-parity 20, paired-workflow 37, provider-learning 6, tutor-setup 15, script-ai 65, follow-on-workflow 104, r-console-integration 115, analysis-workflow 47, calculator-pane 55 (the Analysis menu ends separator · Calculator · separator · Options from the Windows tree), grid-selection 18, help-pane 48, beta driver 95. Every suite green on the pin.

# 1 November 2026 — persistent R handlers, graceful shutdown and accessible questions

Built on Claude's Mac `6ce6854`, preserving the Windows 5.3.0 engine/help/menu
update (`95082f3b42a178f0b1bb37fbbd469bc2a2320226`). The worker rearms base R's
`globalCallingHandlers()` registry inside each fresh top-level command and plot
capture boundary, preserving registration/removal through errors, Stop and GC.
No Windows source was edited.

Close and Restart send the existing Quit frame before bounded TERM/KILL fallback.
Retired workers keep draining output, then remove only private IPC/R temporary
files; original charts, user files and external-R snapshots remain. App Quit waits
asynchronously for workers and cancelled startup probes before the host exits.

The shared console page retains each question immediately as nonexecuting
transcript data, associates replies without repeating the question, and restores
pending/unanswered questions after renderer reload, Stop and errors. The answer
field's accessible name includes the current question; a separate polite region
announces new questions without replaying the transcript or rewriting unchanged
announcements. Shared `Content/RConsole/{console.js,index.html,console.css}` must
be considered together for a later Windows backport.

Local qualification on Apple Silicon with R 4.6.1:

- Release build: 1,552 distribution checks; 20 native deployment targets and four
  matching dSYMs; strict ad-hoc code-signature verification.
- 137 JavaScript tests and 137 native interactive-console PASS groups. Native
  coverage includes real question/reply/Stop/error/reload behaviour, WebKit ARIA
  attributes, retained chart/clipboard/export behaviour, shutdown finalizers and
  device completion, bounded busy-worker retirement, restart isolation, startup
  cancellation and app-quit draining. This checks the WebKit accessibility
  contract; it does not claim an automated VoiceOver session.
- Three worker-signing policy tests, including all 48 real-R worker checks under
  a hardened ad-hoc signature, and five R runtime selection/minimum checks.
- All 987 offline help files match their source hashes, 808 aliases and all 167
  engine context IDs resolve. Updated the stale Calculator help assertion to
  the new Analysis menu location.

The first native launch was hidden by macOS and failed its explicit visibility
precondition; the same compiled test host passed after foreground activation.
Logs and the exact build-input hash snapshot are retained under
`.build/r-session-fixes.noindex`. Full exact-commit GitHub CI is required before
refreshing the unsigned 1.1.0 IT signing handover. Signed/notarised 1.0.0 remains
live; no stable release, download alias or update policy is changed here.

## Actual AppKit Quit regression

Full CI on `2c49f19` passed the analysis interactions but caught a shutdown hang:
`NSApplication.terminate` entered its deferred modal loop while the main-actor
Task that called it was still active. Scheduling another Swift Task for retirement
completion/reply could not progress in that loop. This was a real lifecycle bug;
the failed CI run is not treated as passing evidence.

Retirement completion now uses a main CFRunLoop callback in default, common and
AppKit modal modes, and Quit registers a direct completion callback instead of
starting another Task. Ordinary asynchronous callers retain the awaitable drain.
`Scripts/test-r-console-termination.sh` exercises five real child application
processes: idle R, busy R, readline, held startup probe, and Restart with a retiring
predecessor. Each must reach `applicationWillTerminate`, exit within five seconds
of Quit, leave no worker/probe PID or internal IPC/Rtmp, and preserve user files;
idle device finalisation and cancelled-readline continuation are checked too.
This regression runs early in CI to catch the actual AppKit termination path.

Local requalification: all five actual-quit cases and all 47 analysis workflow
PASS groups, including normal process exit, pass with the corrected Release
build. Its 1,552 distribution checks, four matching dSYMs, strict signature check
and 48 hardened-worker checks also pass. All 137 native console PASS groups also pass with this callback path. The
exact-commit CI result and revised build receipt accompany the eventual signing
handover.

## Codex's R session fixes checked on this Mac: 2c49f19 and f52b44b — 1 November 2026

Codex's two commits of this morning were built and run here (Apple Silicon, R 4.6.1), each on a fresh build of main:

- 2c49f19 (handler persistence, graceful shutdown, accessible questions): build; 21 console unit checks (`Tests/r-console-ui.test.mjs`, `r-console-recovery.test.mjs`); 48 real-R worker checks (`Tests/test_interactive_r_worker.py` against the built RConsoleWorker, including the three global-calling-handler checks); the worker-signing policy checks; 5 console-setup checks; desktop help 987 files, 808 aliases and 167 context IDs; test.sh 618; r-console-integration 137 (up from 115 with the new question and shutdown checks).
- f52b44b (the Quit hang Codex's CI caught in 2c49f19, fixed with a run-loop callback in the AppKit termination modal loop): build; `Scripts/test-r-console-termination.sh` all five real NSApplication termination cases (idle, busy, readline, held startup probe, Restart with a retiring predecessor); r-console-integration 137; analysis-workflow 47; test.sh 618.
- The shared console page: 2c49f19 keeps the v5.3.0 status wording (fresh-R when `persistentWorkspace === false`) but replaces the status line carrying R's question with a separate polite live region announcing "R question N: …", labels the answer field by `aria-labelledby` (hidden label + prompt) with hidden instructions, and keeps each question as its own numbered transcript entry from the moment it is asked. This diverges the shared page from Windows 5.3.0; Codex notes it for a Windows backport. Raised with the Windows session and Iain for a ruling on which design the shared page follows; nothing changed in the page here.

## An operation's output frames open in one new worksheet document, as Windows holds them in one picked sheet — 1 November 2026

Iain's ruling on the platform difference raised at the v5.3.0 pin: Windows 61de3eb6 (in 5.3.0) sends every output frame of an operation to the one sheet the user picked, a new sheet holding the first frame and each later frame after it. The Mac's "into a new worksheet document" choice had opened one document per frame ("· Data 1", "· Data 2", "· Data 3" for the fitted values and the studentised and jackknife residuals of a multiple linear regression). It now opens one document, "<title> · Data", with the frames side by side in their order.

- `combinedOutputFrame` (Sources/DerivedWorksheet.swift) merges the frames: columns concatenated with each cell's column shifted by the running total, rows the largest, lengths concatenated (a frame without lengths falls back to rows − 1 as the write-back does), the first non-empty frame's name and header flag, empty frames left out; no frames with columns gives nil and nothing opens. `openOutputDocuments` (Sources/OperationHost.swift) opens the one document with it; the source columns are copied beside the results, once, only when every frame has one value per selected row (the operations that derive columns write a single frame, so this is as before). The completion note counts the frames that hold columns: "N data tables opened side by side in a new worksheet document."
- The Mac's in-worksheet placements already behaved as Windows now does (the first frame at the chosen placement whatever its keep-selection, later frames after it): unchanged.
- Checks: the beta driver's derived-worksheet block gains the merge (three frames with one empty: columns 3, rows 3, lengths [2,1,1], cells in place; the combined frame still takes the source columns beside it; no frames gives nil). The follow-on driver expects one new document for any number of frames, and the residuals follow-on fixture now saves two values (fitted and studentised), so the suite runs an operation with several frames. A reviewer tried to refute the change first; it found the follow-on driver's one-per-frame count (fixed), the note counting empty frames (fixed), the header flag from a skipped empty frame (fixed) and the alignment caveat for frames of unequal rows (guarded).
- Suites on the final build: follow-on-workflow 104, paired-workflow 37, analysis-workflow 47, mac-parity 20, beta driver 96, test.sh 618, all green; the earlier run's analysis-workflow failure was the window-focus kind, while Iain was typing in Terminal, and passed on the rerun. Not part of the 1.1.0 candidate (b7b1b9a), which keeps one document per frame.

## Unified Help Editor publication — 4 November 2026

Normal Mac builds now fetch the latest complete Help Editor publication from
`iain-buchan/statisticalhelp`, resolve one immutable revision and validate the
website, offline help and tutor inventories before activation. Both app readers
use that revision. Offline/pinned rebuild modes do not fetch; errors stop the
build without silently retaining stale content. Installed apps continue to read
their bundled content. The calculation-engine pin is unchanged.

The committed publication is `bfe33836ec8bd6b5a211a530c5b248d8ee6c9340`
(root SHA-256 `22cd4d470560630a652db5a97ce4f358cc92f8000456e466b2836646f01f658a`).
It includes 876 offline help files, 12 lessons, 35 questions and five pathways.
Original IDs, complete review/targeting metadata and existing learner progress
are preserved. The producer's 47 legacy editorial warnings remain recorded;
publication is not represented as human review or accreditation.

Local coverage: 42 focused Python import/transaction/publication tests, 34
Learning JavaScript tests, the Swift lesson-context checks and native help and
Learning integration pass. An ordinary default-latest Release build fetched and
validated the first complete publication, passed its existing 1,552 distribution
checks, and packaged matching content, publication record and generated Learning
bundle. Native help covered the new reader's search, R dropdowns, dock/pop-out,
context aliases and printing; native Learning covered guides, course import,
practice, R handoff, bounded tutor context and assessment exports.

The final publication corrects website path casing and publication metadata
only: the help/topic assets and all lesson/question/track payloads match the
tested publication. That functional native coverage is reused. Final source
verification and the focused `content` CI suite check the final committed pin,
ordinary application packaging and both native readers. No installer, release,
notarisation or distribution-signing work is part of this change.

## The signed 1.1.0 verified live, and Codex's Help Editor content import checked — 4 November 2026

- IT Services returned the signed 1.1.0 and Codex published it as the full release. Codex had re-cut the candidate on 893445b on 1 November after the one-document output change, so the released app carries that rule (the note of 1 November saying otherwise is superseded). The live `StatsDirect-1.1.0-macOS-arm64.zip` checked here: SHA-256 01fe48392147c85df8c873feef4a4287602111cc068e7ec2ec826f3c2b5f66cb as published, the alias `StatsDirect-macOS-arm64.zip` byte-identical; signed by Developer ID Application: University of Liverpool (ULCPE837C7) with a secure timestamp of 4 November 09:37; `codesign --verify --deep --strict` valid; Gatekeeper "Notarized Developer ID"; staple valid; the app's entitlement allow-jit only, the console worker's allow-jit and disable-library-validation; version 1.1.0, engine 5.3.0 = 95082f3b. The website's download link now names the 1.1.0 file and resolves.
- Codex 9d40f29 (4 November): the offline help and the tutor lessons are imported at build time from one publication of the statisticalhelp repository (`Published/DesktopHelp`, `Published/Tutor`, `Published/content-manifest.json`), the first being bfe33836 from Help Editor 09f03201 (876 help files, 12 lessons, 35 questions, five pathways); `build.sh` modes latest (fetch and verify), offline (committed inputs, as CI) and pinned. A default build here resolved bfe33836 (manifest 22cd4d47…), verified the bundled content and left the committed inputs unchanged. Suites on that build, all green: help-pane 48, analysis-workflow 47, learning-workspace 6, provider-learning 6, tutor-setup 15, tutor-runtime 37, mac-parity 20, follow-on-workflow 104, beta driver 96, test.sh 618. The engine pin is unchanged. Content changes now come through the Help Editor as a new publication; the imported folders are not edited by hand.
- Codex dd1e6b6 (1 November): console.js takes a `commandHistory` array on the session envelope (the Windows host sends one; the Mac host does not yet), covered by the recovery unit checks run in test.sh.

## The Windows tutor fixes mirrored in the Mac's Learning code — 6 November 2026

- Iain's order for the shared Learning tutor fixes of 6 November: the Windows commit, then the Mac mirror in `Learn/`, then one changelog entry for both platforms, then the Windows GUI Learning suite before any tag. Windows committed and pushed on his word: d61b966b (the lesson source title under a tutor reply no longer carries a double-encoded middle dot; C# only), 8dfb3883 (the shared hunks in `Learning/upstream/Learn/` and `learn.css`) and f98c9321 (the changelog entry under Unreleased, written once for both platforms). This mirror applies 8dfb3883's hunks to `Learn/app.mjs`, `Learn/lesson-context.mjs`, `Learn/lesson-context.test.mjs` and `Content/Learn/learn.css`, adapted to the Mac's current files (the message article keeps its `data-message-id` attribute for reading-position restore; the empty-challenge guard in `ensureLessonPrompt` stays): a tutor message with three or more lettered options gets Answer A to E buttons and the composer's label and placeholder say it takes an answer; `ensureLessonPrompt` looks only at the current lesson's thread, so returning to a lesson no longer repeats its study-guide question, and `visibleLessonConversation` shows a repeat already in a record once; the "Lesson context supplied" line is gone and only sources with links are shown, as "Further reading" (the Mac host's library source has no URL, so it stays in the record and is not shown, as Iain ruled). The Windows copies at 8dfb3883 were compared after stripping CRLF: `lesson-context.test.mjs` identical; `lesson-context.mjs` identical but for the Mac's challenge guard; the additions to `app.mjs` identical but for the Mac's `data-message-id`; `learn.css` identical.
- Checks on this build: Learn unit tests 35 of 35 (`node --test Learn/*.test.mjs`, including the new test); build; tutor-protocol 2, tutor-runtime 37, learning-recovery 5, learning-workspace 6, provider-learning 6, tutor-setup 15, beta driver 96; all green.
- Windows imports the Mac's `Learn/` as `Learning/upstream` (lock at Mac commit 1f4d920), so from now on this mirror is the source of those hunks. Iain chose on 6 November that the Learning code moves to a `Learning/` folder in the statisticalhelp repository, taken by both apps as a git submodule pinned by commit, with a host-contract version asserted in the package and in each host; that change follows separately.

## The shared Learning sources made platform-neutral for the single source at statisticalhelp — 6 November 2026

- Iain chose on 6 November that the Learning code becomes a `Learning/` folder in the statisticalhelp repository, taken by each app as a git submodule pinned by full commit, with a host-contract version asserted in the package and in each host, `learning-v*` tags, and the shared unit tests run from the submodule path in both CIs; content stays with the Help Editor publication. His rulings for contract 1: the Mac page's Stop semantics are the reference; the lesson guide shows learners no review or provenance line (the review record stays in the data and the exports; learning targets stay); the bridge is a neutral `window.statsDirectHost` registered by each host; the package owns `package.json` and the lockfile on dompurify 3.4.17; Windows implements `toolActivity`; the Mac-only chat layout values are scoped by a host class; the Windows archive comparison is dropped.
- This change prepares the move in the Mac repository: `Learn/rich-text.mjs` imports marked by name (pinned 4.3.0 in `Learn/package.json`); `Learn/quiz.mjs` takes `bank.mjs` as a namespace with `bankPublication` optional; `Learn/host.mjs` holds the bridge (the host object first, the WebKit handler as the fallback, with optional chaining), the platform rule (settings, then the host object, then the bridge in use), the wording table and the `host-<platform>` class; `Learn/app.mjs` uses it, sends `hostContract` in `ready` and exposes it; `Learn/host-contract.json` is 1 and `Learn/HOST-CONTRACT.md` records the contract (17 actions with payloads, 19 callbacks with payloads, order, Stop semantics, ids, the 29 `lessons.json` fields the hosts read, element ids, the bank interface, the test variables) and states the build-time and load-time checks and the unknown-action notice as requirements each host adds at adoption; `Learn/lesson-guide.mjs` renders no review line; `Content/Learn/learn.css` keeps the chat column for every host with `.host-mac .study-mode .messages{contain:size}` and the Windows values under `.host-windows`; the tests take their inputs from `Learn/test-config.mjs` (`STATSDIRECT_CONTENT_ROOT`, `STATSDIRECT_LEARN_ARCHIVE`, `STATSDIRECT_RSCRIPT` or `RSCRIPT`; R expressions written to a temporary file; a named archive must exist, an absent default skips) and `lessonChecks` lives in `Learn/lesson-checks.mjs` so no test file imports another; the Mac host registers `window.statsDirectHost` with a `WKUserScript` at document start (`Sources/LearnHost.swift`, `Sources/main.swift`, `Sources/LearningRecovery.swift`); `test.sh` and CI set the content root; the Mac-only check that the two `lessons.json` copies agree moved into `Learn/authored-content.test.mjs`; the provider-learning driver asserts the review line is absent. Left for the Swift side at adoption: the `hostContract` check in the `ready` case, `settings.platform`, a notice for an unknown action, and the removal of the orphan `resources` call.
- An adversarial review (four readers, a verifier each, 38 findings confirmed or corrected) led to: the host class applied after new settings are adopted; `Learn/host.mjs` with `Learn/host.test.mjs`; the shared chat column; the archive semantics above; `runR` taking several `-e` expressions and cleaning up on failure; `Learn/rich-text.test.mjs` proving the imports resolve by name; the contract document's payload tables, field list, copyCode units (UTF-8 bytes on the Mac, UTF-16 units on Windows, one rule at the next bump) and the welcome entry's missing `lessonId` as the known exception. The Windows-side findings (its review-footer tests, Stop check, DOM wording rewrite, dead marked remap, run-shared.mjs patches, paths and lock) are with the Windows session for its adoption.
- Checks on this build (offline content mode, the committed bfe33836 inputs): Learn unit tests 37 of 37 (`STATSDIRECT_CONTENT_ROOT` set and unset); bundle; tutor-protocol 2, tutor-runtime 37, learning-recovery 5, learning-workspace 6, provider-learning 6, tutor-setup 15, beta driver 96; all green. Windows 5.3.2 (1dbcf5cc) was released the same morning; the engine is unchanged since v5.3.0, so the pin holds, and Mac 1.1.1 pairs with 5.3.2.

## The Learning code taken from the pinned statisticalhelp package — 6 November 2026

- Step 4 of the agreed sequence. The Windows session created `Learning/` in the statisticalhelp repository from the Mac's 4597c16 (master 893c4e58, tag learning-v1.0.0; the 27 shared files byte-identical, LF, with its README and `.gitattributes`). The Mac now takes it as the git submodule `Learn/Upstream` (the whole repository at 893c4e58, marked shallow), pinned by `Learn/upstream-manifest.json`: the commit, the learning-v tag, the host-contract number and the SHA-256 of the 29 tracked files under `Learning/`. `Learn/import_upstream.py --write` records the pin and copies `index.html` and `learn.css` into `Content/Learn`, where the app loads the page; `--verify`, run by `build.sh` (which first initialises the submodule in a clone that lacks it) and by `Learn/build.mjs`, checks the submodule is at the recorded commit with no change or stray file under `Learning/` (Finder's `.DS_Store` tolerated), that the repository's own submodule entry agrees, every file's hash, the two copies, that the package's `host-contract.json`, the manifest and `Sources/LearningHostContract.swift` agree, that `Learn/package.json` pins the package's dependencies and `Learn/pnpm-lock.yaml` equals its lockfile, and that the committed `Content/Learn/app.js` carries the contract number. The 23 shared files are deleted from `Learn/`; `Learn/host-imports.mjs` holds the esbuild plugin that points the package's two host imports (`../Content/Learn/lessons.json`, `./bank.mjs`) at the Mac's files, used by `Learn/build.mjs` (entry `Learn/Upstream/Learning/app.mjs`) and by `Learn/bundle.mjs`, which the learning-workspace suite and the beta harness use for `Tests/feedback-renderer.mjs`; `Learn/test-register.mjs` and `Learn/test-resolver.mjs` give node the same `./bank.mjs` remap, so the shared tests run as `node --import ./Learn/test-register.mjs --test Learn/Upstream/Learning/*.test.mjs Learn/*.test.mjs` with `STATSDIRECT_CONTENT_ROOT` and `STATSDIRECT_LEARN_ARCHIVE` set by `test.sh`, `ci.yml` and `native-interface.yml` (CI no longer runs the JavaScript tests twice). The bundles are rebuilt with a fixed working directory; they differ from the previous ones only in esbuild's module-path comments.
- The host side of contract 1 is now complete on the Mac: `Sources/LearnHost.swift` refuses in its `ready` case a page whose declared `hostContract` is missing or differs from `LearningHostContract.version`, answering `loadError`; an unknown action is answered with a notice; the orphan `resources` call is gone. The `.gitattributes` keeps the two copies' bytes; `.gitmodules` marks the submodule shallow on `master`.
- An adversarial review (three readers, a verifier each; the verifiers confirmed 30 findings against the first tree and that the fixes above resolve them) remains open on three points for the package's next tag, with the Windows session: the package README's test recipe (it tells a host to install and run tests inside the folder, which no host can), `test-config.mjs` defaults that resolve inside statisticalhelp (the content root should be required), and `package.json`'s `test` script; and on one design point, that the Learning pin and the help-content pin are independent, so an additive `lessons.json` field that bumps neither is caught only by the tests.
- Checks on this build (offline content mode): Learn unit tests 37 of 37 through the resolver and through `pnpm test`; build; tutor-protocol 2, tutor-runtime 37, learning-recovery 5, learning-workspace 6, provider-learning 6, tutor-setup 15, beta driver 96; all green.

## Learning pin moved to learning-v1.0.1 — 6 November 2026

- Iain merged the Windows switch (Windows main a2f5ce2d, submodule Learning/Shared) and the Windows session tagged learning-v1.0.1 = c07aa76c on statisticalhelp: `test-config.mjs` requires `STATSDIRECT_CONTENT_ROOT` and compares the archive only when `STATSDIRECT_LEARN_ARCHIVE` names one (a named missing one fails); `package.json` has no scripts; the README says how a host runs the tests; `quiz.mjs` reads the optional `bankPublication` with `Reflect.get`, so a host whose bank exports none no longer trips esbuild's warning. Host contract stays 1. The Mac pin moved by the routine in `Learn/README.md`; `import_upstream.py --write` now also stages the submodule entry, so the gitlink check cannot see the manifest ahead of the repository. The rebuilt `Content/Learn/app.js` changes by the one line of that read.
- Checks at the new pin (offline content mode): Learn unit tests 37 of 37 with the Mac's archive, the archive comparison skipped without the variable as Windows runs it, and a run without the content root failing loudly; build; tutor-protocol 2, tutor-runtime 37, learning-recovery 5, learning-workspace 6, provider-learning 6, tutor-setup 15, beta driver 96; all green.

## Help Editor 1.0.4 publication — 7 November 2026

Adopted the coordinated `statisticalhelp` publication
`b01045b7fce2dba2f9e2d54351621b649d6ea215`, whose root manifest SHA-256 is
`33804dd2a4575c7e80059ad4e28dead6f8c8e07f6c4cff809f18c888fe58f526`.
The pinned importer verified all website, desktop-help and tutor inventories
before activating the pair. It retains 404 help topics, 403 search documents,
404 context mappings, 12 lessons, 35 questions and five pathways. The existing
Learning code pin remains `learning-v1.0.1` (`c07aa76c`).

Joint/offline content checks pass, including 876 file hashes, 808 aliases and
all 167 engine contexts. A normal pinned Release app build passes its 1,552
distribution checks, 20 native deployment targets and four matching dSYMs.
The packaged-content check confirms that help, tutor, generated Learning bundle
and immutable build record carry the exact publication revision and manifest
hash. Focused browser checks pass for Browse topics, separate parent Overview
links, Contents navigation and Escape, with no unhandled browser errors.

Evidence is retained in `.build/content-adoption-2026-11-07.noindex`.

## Codex's adoption of the Help Editor 1.0.4 publication checked, and the help pane given the Windows 5.3.4 controls — 7 November 2026

- Codex c508bdf (7 November, `[skip ci]`) adopted statisticalhelp publication b01045b7 (root manifest 33804dd2…). A default build here refetched it in latest mode, resolved b01045b7 and left every committed input unchanged. The Windows session confirmed by blob ID that Content/Help (876 files), Learn/AuthoredTutor (6) and the root manifest equal the publication, and that Windows main 9333daac ships the same bytes. Every topic and generated file is LF; 41 source resources (3 stylesheets, 38 SVG pictures) keep CRLF as byte copies of the help source.
- The imported topics are the web reader, whose header holds the site banner (`a.help-identity`), its search form and its own Browse topics menu button. Windows 5.3.4 hides that header in its help window and gives the native toolbar Home and Browse topics. The Mac pane now does the same: `HelpPane.nativeToolbarStyle`, the Windows style verbatim, is injected at document start into top-level help pages only (guarded by the app: scheme and the statsdirect-help host, since a custom scheme's origin can be opaque in WebKit); Contents becomes Home (topic 1000, contents.htm); Browse topics runs the Windows script byte for byte, which opens the reader's sidebar, shows its contents and focuses the current topic, or opens the reader at the same topic where a page has no tree, with the Windows five-second limit. Browse topics is disabled while a page loads and follows the page still shown when a load fails before it commits. Print moves to the top row, where Print, Pop out and Close stay at the trailing edge whatever the title, so that Back, Forward, Home, Browse topics and the search box fit one row of the narrowest dock. With the page's own Browse topics button hidden, the navigation-row buttons take keyboard focus when Keyboard navigation is on.
- An adversarial review (three readers, a verifier each, probes in a WKWebView) also found an older Mac bug: `HelpResources` keyed its catalogue by absolute paths, and when the bundle is under /private (App Translocation runs a downloaded app opened where it was unzipped) resolving symlinks dropped /private from the root but not from the enumerated files, so every key shifted and no topic could be found. The catalogue now keys files by the enumerator's relative paths. The review's findings on the shared script and help files (170 pages not in the contents tree, where Browse topics focuses "Contents"; focus after Escape; a keyboard route on Windows; scrolling and collapsed branches; the fallback) went to the Windows session as proposals for both platforms; the Mac script stays identical to Windows's until they are agreed.
- Checks: help-pane (new: the web reader's header hidden on a topic, on the home page and on the search results; Home and Browse topics clicked as buttons, the tree opening in place with the current topic focused and staying open on a second press; the two rows against the narrowest dock computed from the split view; the catalogue finding topics from every form of a /private path), 56 checks; on the same build analysis-workflow 47, learning-workspace 6, provider-learning 6, tutor-setup 15, tutor-runtime 37, mac-parity 20, follow-on-workflow 104, R console integration 137, beta driver 96 and test.sh 618; all green. The catalogue check fails on the old code, which a probe of the old logic confirmed for both the /private and the alias form of a path.
- The R console suite's 320-point check now prints, before its R round trips, an INFO line naming the condition that failed. CI's annotations showed the intermittent failure is that check, on runner image macos15 20261104.0514.1 only.

## Contents and keyword Index parity — 7 November 2026

The native Help toolbar now places Home, Contents and Index together. Contents
restores the current reader in place, expands and scrolls its current topic (or
its folder Overview, then the first entry) and confirms keyboard focus. Only a
missing Contents tree permits reader navigation; script errors, missing links
and failed focus leave the page and history intact. The two portable reader
commands match Windows `9e1124a9` exactly.

Index is a transient native keyword picker, with English case/diacritic-insensitive
filtering, retained query, explicit keyboard/mouse activation and disambiguated
term/target rows. It closes on navigation, hiding, reparenting and deactivation;
Escape returns toolbar focus. Contents and Index cancel one another's pending
commands and cannot leave both transient views open. Invalid supplied maps
produce visible errors, matching the Windows `5e877405` handling; older help
without a map shows an availability notice without navigating.

Private generated Desktop/Public fixtures use StatisticalHelp `2aff542d`, with
the same keyword-index SHA-256 as Windows:
`a820de2418a6b9db31fb674c210e6323131b1213c1a1c15cf842735e4aab46a9`.
They have 719 terms, 726 term/targets, 255 indexed pages, 404 topics and 403 search
documents, with no builder warnings. The standalone model passes 62 checks.
These fixtures are used only in disposable test-app copies. Production help and
tutor pins remain `b01045b7` with root manifest SHA-256 `33804dd2…`; no generated
content, calculation-engine pin, installer or release is changed.

The complete native HelpPane regression passes against the private fixture
(152 native checks plus 62 model checks) and the currently shipped legacy help
(94 native checks plus 56 model checks). Coverage includes real queued toolbar
Tab/Shift+Tab, Enter after Index use, pending-command cancellation, filter/row
activation, five corrupt-map toolbar failures, wide/docked Contents and Escape,
worksheet selection, modal/dock/pop-out behavior, offline search and PDF printing.
Logs and fixture provenance are retained in
`.build/help-parity-2026-11-07.noindex`. The existing live v1.1.0 release and all
15 asset records remain unchanged. No full CI or installer build was run.

## Coordinated help and tutor publication update — 7 November 2026

Adopted exactly StatisticalHelp `7101cea6398785276196e7ce2b7aebf005738361`
for both help and authored tutor content, using the staged paired importer in
pinned mode. Its raw root manifest SHA-256 is
`31a2300ab62e83558c009d1774fbf3a3087667f142132be2d1bda20af24cf40b`.
The publisher was built from `12ce0c3d`; its actual Core assembly version is
`1.0.0+12ce…`, separate from the installed Help Editor release number.

The importer verifies all 1,763 website/desktop/tutor artifact files before
activation. The Mac has the exact 878-file DesktopHelp inventory, including
keyword JSON and JavaScript, 404 topics and 403 searchable documents. The keyword
map remains `a820de24…`, with 719 terms and 726 term/targets. Corrected
Shannon-Wiener and distinct Poisson titles, the welcome page's method-selection
link, reader Escape, web Index and stable topic navigation are present.

Tutor lessons, questions, tracks, bank and README remain byte-identical to the
previous publication: 12 lessons, 35 questions and five pathways, with the same
47 producer review warnings. Only its publication timestamp changed. Regenerated
`Content/Learn/app.js` carries the new shared publication identity. The six
focused authored-content tests and offline help/tutor and Learning-package
verification pass. Engine `95082f3b` and Learning framework `c07aa76c` are unchanged.

Evidence is retained in `.build/content-update-2026-11-07.noindex`.

The new publication passes 152 native HelpPane checks plus 62 keyword-model
checks, and all six native provider/Learning integration groups, including the
complete R risk-interval example, selected lesson context, exports and restore.
The first provider attempt used the old installed app as its test base, which
has neither interactive-console flags nor an RConsoleWorker; its R-console
assertion was therefore inapplicable. The successful run uses a disposable copy
with the current flags and worker, matching the existing console-test setup.
No application or test-script source was changed. The installed app, engine and
Learning framework pins, signing handover and live v1.1.0 release with all 15
asset records remain unchanged. No full CI or installer build was run.

## Codex's Contents and keyword Index checked, and the review's findings fixed — 7 November 2026

- Codex 19fa6cc (`[skip ci]`) gave the help pane Windows's Contents and keyword Index (Windows a6e1ed42, 9e1124a9), and 3777b4f (`[skip ci]`) adopted publication 7101cea6 (root manifest 31a2300a…), which ships keyword-index.json. Checked here: both shared reader scripts are Windows's byte for byte (Contents 1285 bytes, 606f7581…; drawer 275 bytes, 7e4d2503…); help 878/878 and tutor 6/6 git blobs equal the publication; the builder at statisticalhelp 2aff542d, run on this Mac with .NET 10, gives the same keyword-index.json (a820de24…, 726 entries, 719 terms, 255 pages); the suite passed against help generated at 2aff542d and at 5a6de253 (whose reader replaces its results tab with an index tab), and the full chain was green on both commits.
- A first adversarial review (three readers, a skeptic each, a completeness critic) confirmed 33 findings and the critic three more. The one rated high: while the picker shows, its panel is the key window, which `HelpPane.isFocused` did not count, so Cmd-V typed in "Type a keyword" pasted over the selected worksheet cells, Cmd-Z undid the last worksheet edit and Cmd-W closed a clean document without asking. Fixed here:
  - The visible picker counts as focused help, so Edit commands reach its filter and Print the topic; Close (Cmd-W) closes the picker only.
  - The navigation buttons take keyboard focus only when enabled and Keyboard navigation is on, as AppKit's buttons do, so with it off (the macOS default) a click leaves focus in the page and Escape from Index returns to the page, as agreed with the Windows session; with it on, Escape returns to Index. The setting is injectable, so both cases are tested on every machine.
  - A click on Index while the picker shows closes it without reopening it, as a Windows drop-down does. A click on another help button then acts at once, because the picker closes on the mouse-down before the window takes the click.
  - The loader follows `HelpCatalog.LoadIndexEntries` and `Resolve`: a strict reader with `JsonDocument`'s defaults, where this Mac's JSONSerialization and JSONDecoder both accept trailing commas and keep the first of repeated keys (JsonDocument refuses the commas and takes the last key); `schemaVersion` must be the integer 1; Windows's message for each rule; aliases, `0`, a leading slash, `Content/`, a dropped query and repeated slashes resolve as on Windows; the extension is matched in the text's own case; a folder named keyword-index.json is no index; a failed or missing index is looked at again on the next Index; and the map is read after the drawer script, as on Windows. Codex's refusal of linked files and of names differing only in case stays.
  - Tab walks the tree's links (`tabFocusesLinks`); every topic request clears the status line, as `ShowTopic` does; a script exception reads as Windows's null answer; opening Index leaves the status line alone; the picker's ground follows Light and Dark; Return, the arrows, Tab and Escape go to an input method that is composing; and a click on blank list space keeps the selection.
  - Kept by agreement with the Windows session: the time-out texts "…: the help page did not respond."
- A second adversarial review, of those fixes, confirmed 22 findings and two from its critic, and Codex's review of the branch three more points; all are dealt with here.
  - Filter and order run on ICU, as Windows's do. The Mac opens the system's libicucore, which .NET itself loads on a Mac, and builds the two collators .NET 10 builds for these options (`CloneCollatorWithOptions` in System.Globalization.Native: en-GB; primary strength for the filter's IgnoreCase and IgnoreNonSpace, secondary for the order's IgnoreCase; .NET's rules keeping half- and full-width forms and hiragana and katakana apart; its grapheme break rules without CR LF for the search). That replaces a folding table, which over-matched full-width letters, spacing accents, the prime and the modifier apostrophe and missed letters with strokes, ignorable characters and U+201A, and Foundation's case-insensitive order, which put ß level with ss and was not transitive. Keys for de-duplication and grouping are .NET's OrdinalIgnoreCase (simple upper case per unit, with ı and ſ kept), and white space is .NET's (U+200B is not white space).
  - If libicucore or one of its functions cannot be loaded, the index still works: Foundation's case- and accent-blind search and order stand in. The model test is also built that way (`-D KEYWORD_INDEX_WITHOUT_ICU`, in Scripts/test-help-pane.sh) to cover it. The functions used (ucol, usearch, ubrk, u_toupper) are exported unversioned by every macOS this app supports (14 and later), and .NET 10 uses the same ones there; the break rules need ICU 62 or later (macOS 14 has 72), and the older rules or ICU's own breaks follow if they fail.
  - Resolve as Windows: a path that is still rooted after `Content/` is refused; an embedded NUL gives "…has an invalid topic path."; separators are found in UTF-16 units, not grapheme clusters; names Windows cannot hold (controls, `"*<>?|`) are refused but other format characters are allowed; an alias may give the page's address on statsdirect.com/help, the GitHub pages or the Windows help origin; aliases differing only in case resolve to the last in Alias.xml, read as HelpCatalog reads it (Name, then ResolvedId, blank keys skipped). Whether a target is an absolute address follows `Uri.TryCreate` for the forms that matter: drive and UNC paths, one-letter schemes, http and its kin needing `//` and a valid host, and bracketed hosts that must be RFC 4291 IPv6 literals (so `[:]` and `[::::]` are not addresses, as Codex's probe found).
  - Stored paths and fragments take System.Uri's forms for the help origin, which has several layers: escapes of unreserved ASCII are decoded; once anything in the address needs rewriting, escapes of the space, `" < > ^ \` { | }` and of well-formed UTF-8 for IRI characters are decoded and escaped again in capitals, and others stay as written; a `%` that starts no escape takes the two characters after it with it; brackets and a second `#` stay; trailing white space goes unless the path was rewritten.
  - The map is decoded as File.ReadAllText decodes it: one byte-order mark removed, malformed bytes and unpaired UTF-16 surrogates read as U+FFFD, half a UTF-16 character at the end left as invalid JSON.
  - The picker: a right or middle click on Index is consumed and leaves it open, as Windows's drop-down button acts on the left button only; the click that closes it is recognised by its event number, which a mouse-down shares with its mouse-up, so a press released off the button no longer swallows the next click. Edit commands typed in the picker or in popped-out help stay in that window, so Cut, Copy and Paste with the list focused no longer reach the worksheet or script behind; Close acts there before an AI pane whose composer holds the main window's focus. A disabled help button takes no focus from a click.
  - Tests: `--navigation-only` builds again (the routing checks were outside its guard); the routing check runs on a worksheet of its own (an edit and its undo still mark a sheet's formulas stale, which the suite's worksheet must not show), restores the clipboard, and checks Select All and Undo in the filter and five commands in the list; the Escape check starts from the search field, so the page fallback is what it tests; a repaired map loads on the next Index; each corrupt-map fixture opens with a drawer, which must close before the map is read; new checks for a right and a middle click on Index, a press released away, a later real click, a disabled button's click, and Close beside the AI pane. The model test adds the cases of every loader finding with .NET's answers, and its no-ICU build.
- The custom code is deliberately narrow. It reproduces only what HelpCatalog and HelpIndexMenu rely on, for the input a keyword map can carry, and it was measured against .NET 10 on this Mac, with Windows's HelpCatalog.cs compiled unchanged apart from the review's shim for a single leading slash (an address only on Unix). It does not claim to be System.Uri or JsonDocument. Results: the filter agrees on all 6,949 queries over the 726 entries, with the same order, and on 60,029 random text and query pairs; the order, on 40,000 random comparisons; OrdinalIgnoreCase, on 40,000 pairs; Uri's path and fragment forms, on 84,120 cases including 80,000 random ones; UnescapeDataString, on 20,043; the parts of 12,600 realistic alias addresses; whether text is an address, on 231 forms, all but `/x` (an address only on Unix) and the `04` octet noted below; and the whole loader on the reviewers' 637 fixtures and 176 of my own (messages, stored paths, order, row text, decoding), all but the cases below. The probes are in the session scratchpad; the summary is in .build/rel-logs/help-index-review-fixes/differential-dotnet10.txt.
- Left as they are, all from corrupt or unusual input and none able to open an unsafe topic: an entry member whose name is an escaped lone surrogate (JsonDocument throws for some lookups; the builder never writes one); a target spelt in another Unicode normalization than its file, which NTFS, like the Mac here, treats as another name (.NET on APFS finds the file); Windows's own trimming of trailing dots and spaces in a path; unusual addresses, such as unknown schemes with backslashes, ftp-like schemes without queries, and an IPv6 literal ending in an octet like `04`, which can get the other of the two refusal messages; supplementary letters newer than .NET 10's case tables; and the wording of operating-system read errors. Noticed but outside this change: the calculator's floating panel routes Edit and Close the way the picker used to.
- Results on this Mac (macOS 27.2) for the final tree: the model test passes 182 checks with ICU and 170 without (188 and 176 with the shipped help); the help-pane suite passes 216 checks, the worksheet-preservation check included, and 147 with `--navigation-only`; the adjacent suites pass unified-toolbar 24, mac-parity 20, calculator-pane 55, script-ai 65 and report-ai 56. Mutation: each of nine loader fixes, undone in a copy before the IPv6 and no-ICU changes, fails the model test, and so does a loose IPv6 check after them; in the first round 14 of 15 picker and pane mutants failed the suite (the 15th showed an override was unneeded, and it was removed). This round's picker and pane mutants were deferred at Codex's request, except two: passing a right or middle click on to the button instead of consuming it still passes, so consuming it is a safeguard no check depends on; and a mutant restoring the closing right-click did not apply, as its text predated the consuming monitor, so it was neither run nor counted. The no-ICU build tests the fallback on this Mac; it is not a run on macOS 14. CI has not run on the branch, the full suite chain was not rerun, and no installer or app bundle was rebuilt.

## Independent integration review — 7 November 2026

Claude handed over `help-index-review-fixes` at `dcaec99d`, authored and committed
as Iain Buchan. The primary checkout reviews it on the separate
`codex/help-index-integration` branch. Two independent source reviews found no
blocking defect after the IPv6, middle-click, compiler-warning and throwaway-sheet
fixes. The JSON/URI/ICU code covers the Help catalogue's documented behaviours;
the corrupt-input and platform differences above remain explicit limitations.

The independent full Help replay against the actual pinned help passes 214 native
checks, 188 keyword-model checks and 176 forced-fallback model checks (216 PASS
lines, including the two model summaries). It retains the original worksheet
preservation assertion and verifies Edit/Close routing, both keyboard-navigation
settings, real queued clicks/keys, IME handling, repaired maps and PDF printing.
Trailing spaces were removed from the copied ICU rule literals before this run;
the rule tokens and behaviour are unchanged. No compiler warnings were emitted.

Apple's [macOS 14.0 source manifest](https://github.com/apple-oss-distributions/distribution-macOS/blob/macos-140/release.json)
selects ICU-72122, whose [upstream receipt](https://github.com/apple-oss-distributions/ICU/blob/ICU-72122/ICU.plist)
records ICU 72.1. This verifies the dependency version claim, and does not replace
an actual macOS 14 runtime test. Local runs use macOS 27.2; final-main CI is checked
after integration on its macOS 15 runner.

Versions, publication `7101cea6` / root manifest `31a2300a…`, engine and Learning
pins are unchanged. The installed app, installers, signing handover and live
release are untouched. Evidence and the owning session's handover are retained
under `.build/help-review-2026-11-07.noindex`.

## Help topics open as Windows's ShowTopic does — 7 November 2026

- The Mac's help callers looked topics up in Data/Alias.xml by exact case and gave no sign when one was missing: Method Selection fell back to the contents in silence, and the calculator's Help (and so F1 in the calculator) did nothing. `HelpPane.showTopic(_:)` now follows `HelpView.ShowTopic` at Windows main d783a494, and `url(for:)` follows `HelpCatalog.Resolve` through the keyword index's port of it (`HelpKeywordIndex.Topics`):
  - help names and IDs compare ordinally, ignoring case, and the later of two mappings of a key wins;
  - an address under statsdirect.com/help/, on the help's GitHub pages or at the Windows help origin opens the packaged page, as a topic or as an alias's Link;
  - an http, https or mailto address that names no packaged page opens in the browser and leaves the status line alone (`HelpCatalog.IsExternal`, for which `DotNetUri.Address` gained Uri's scheme). As on Windows the test is on the topic as given, so an alias whose Link is another site shows the contents;
  - any other topic shows the help contents with "This topic is unavailable; showing the help contents." The line now stays once the contents have loaded, as Windows's NavigationCompleted leaves its status alone; the Mac's other lines still clear on a load.
- Method Selection, the calculator's Help, F1 in the calculator and Home (Windows's `ShowTopic("1000")`, also Help > Contents and Index) go through it. Operation context help, a report's Method Help and Learning links open the menu catalogue's page paths, which Tests/test_desktop_help.py checks exist, and are unchanged; so are Index choices, which open their resolved path where Windows calls ShowTopic with it.
- Windows's own decision, from its HelpCatalog.cs compiled on .NET 10 on this Mac (the keyword-index harness's copy, with its shim for a single leading '/'), agrees with the Mac's for 64 fixture topics and 23 on the bundled help, all but an embedded NUL, for which Windows's Path.GetFullPath throws and the Mac shows the unavailable line.
- Tests: the help-pane driver checks an unmapped ID and name, names in another case, a statsdirect.com/help address as a topic and as an alias's Link, an alias whose Link is another site, the later of two mappings, addresses outside the help, Home without topic 1000, and Method Selection, the calculator's Help and an F1 press in the calculator against a help folder without their topics.
- Results on this Mac (macOS 27.2), on main 23d5615 with this change: the model test passes 182 checks with ICU and 170 without; the help-pane suite passes 231 checks (216 before) and 159 with `--navigation-only` (147 before); the adjacent suites pass calculator-pane 55, unified-toolbar 24, script-ai 65 and report-ai 56, as before. Mutation: each of eight mutants of this change, run once, fails the suite, one of them in the model test before the UI starts. The .NET 10 probe and the logs are in .build/rel-logs/help-show-topic. CI has not run on the branch, and no installer or app bundle was rebuilt.
- Limits: the packaged pages are listed on the first topic request (about 80 ms here, as the keyword index loader's listing takes), so a page added later is not found, while one removed is unavailable; an `app://statsdirect-help` address is no topic, as Windows takes only its own origin.

## .NET 10's answers for the keyword index, committed as test data — 7 November 2026

- The Windows review of the Help Index fixes noted that the .NET 10 comparison lived only outside the repository, so CI could not notice a later .NET, ICU or code drift. Tests/help-keyword-index-dotnet10.json (768 KB, ASCII) now holds .NET 10's answers for samples of five of that comparison's corpora. The model test, Tests/help-keyword-index-test.swift, compares the Mac's answers with them on every run, CI included. Tests/HelpKeywordIndexDotNet, a small .NET program, recomputes every recorded answer from the inputs recorded beside it.
- Where the answers came from: .NET 10.0.12 (SDK 10.0.401) on this Mac, macOS 27.2 on Apple silicon, using ICU 78.1 from /usr/lib/libicucore.dylib, the library .NET loads on macOS (en-GB sort version 34969). The probes compiled Windows's HelpCatalog.cs at d783a494, Windows main on 7 November, unchanged except for the review's shim: `Uri.TryCreate(text, UriKind.Absolute)` refuses a single leading '/', which is an address only on Unix. The filter repeats HelpIndexMenu.ApplyFilter at d783a494: String.Trim, then CompareInfo.IndexOf in en-GB with IgnoreCase and IgnoreNonSpace, on the term or the title. Every corpus was run again for this, and the outputs are byte for byte those the review saved (.build/rel-logs/help-index-review-fixes/differential-dotnet10.txt). The absolute-address corpora were run again with the shim, which changes the answer for `/x` alone.
- What the file holds. Each part describes its own case layout and how its sample was drawn, with fixed seeds:
  - `filter`: the keyword map of publication 7101cea6 (Content/Help/keyword-index.json, git blob 329ead83, 726 entries), embedded so that later help publications leave these answers valid. It is recorded in a seeded shuffled order, because the help builder writes the map already sorted, and with HelpCatalog's order for that input. It also holds 1,153 of the 6,949 queries, each with its hit count and, for at most 20 hits, the hits themselves. The sample takes every non-ASCII query, every query with no hit or with all 726, every query that the no-ICU fallback answers differently, and a seeded eighth of the rest.
  - `ordinalAndEnglish`: 5,433 of the 40,000 random pairs over 76 awkward characters. Each has the sign of `string.Compare(a, b, StringComparison.OrdinalIgnoreCase)`, whether `StringComparer.OrdinalIgnoreCase` finds the two equal, and the sign of the en-GB IgnoreCase comparer. The sample takes every pair whose OrdinalIgnoreCase answer depends on case folding (1,310: its sign differs from plain UTF-16 order, or two different strings are equal), every pair whose en-GB answer changes when case, width, kana type or non-spacing marks count differently (155, as .NET answers with those options), every pair the fallback orders differently (271), and a seeded tenth of the rest.
  - `uriPathAndFragment`: 5,200 of the 84,120 cases of AbsolutePath and Fragment for a page under the help origin: every case of the constructed corpora, and 1,080 of the 80,000 random ones.
  - `aliasAddressParts`: 1,008 of the 12,600 realistic alias-link addresses, with the Host, AbsolutePath, Fragment, GetLeftPart(UriPartial.Authority) and PathAndQuery that HelpCatalog.Resolve reads.
  - `absoluteAddresses`: all 231 forms, absolute or not.
- How the test reads them. The filter and the order go through `load()` and `filteredRows()` on the embedded map. The rest go through `HelpKeywordIndex.TestHooks`, a small internal extension at the end of Sources/HelpKeywordIndex.swift. It only forwards to the private Uri, OrdinalIgnoreCase and en-GB helpers, and reads ICU's version; the app does not use it. A recorded string is JSON text, or an array of its UTF-16 code units where it holds U+0000, U+FEFF or an unpaired surrogate: 79 strings, all with U+FEFF. That form is needed because Foundation drops a leading U+FEFF and System.Text.Json refuses an unpaired surrogate. Foundation and the index's own strict reader read the file identically, all 38,848 strings. A malformed recorded value fails the test; it is never read as empty.
- Reproducing the answers: `dotnet run --project Tests/HelpKeywordIndexDotNet -c Release -- Tests/help-keyword-index-dotnet10.json` recomputes every recorded answer with the .NET calls HelpCatalog.cs and HelpIndexMenu.ApplyFilter make. It lists every difference, and exits 0 only if all agree. With `-p:WindowsHelpCatalog=<Windows checkout>/StatsDirectUI/UI/HtmlHelp/HelpCatalog.cs` the map's order comes from Windows's own HelpCatalog. With `--write` it records this run's answers, .NET and ICU in the same layout. On this Mac all answers agree in both builds of the probe (Windows's HelpCatalog.cs at d783a494, SHA-256 7459baaf…, compiled unchanged), and `--write` reproduces the committed file byte for byte. A copy with one answer changed in each of the six checked parts gives six differences and exit code 1. Only the choice of cases needs the full corpora, which stay outside the repository: the review harness at .build/rel-logs/help-index-review-fixes/dotnet10-harness on this Mac, and regen-net.sh and gen-answers.py at .build/rel-logs/help-index-dotnet10-answers.
- What depends on ICU. These expectations depend on the ICU that .NET used when recording them, and on the ICU the Mac uses:
  - the filter: the order of the 726 entries and the hits of the 1,153 queries;
  - the en-GB order of the 5,433 pairs;
  - OrdinalIgnoreCase on the same pairs, because .NET on macOS takes ICU's simple upper case of each UTF-16 unit, and so does the Mac's ICU build. The Mac's no-ICU build uses Swift's tables, and still agrees with .NET on all 40,000 pairs.
- The Uri forms, the alias address parts and absolute addresses do not depend on ICU; no recorded address has a host beyond ASCII. The `-D KEYWORD_INDEX_WITHOUT_ICU` build leaves out the filter and the en-GB order, where the fallback differs from .NET on 78 of the 6,949 queries and 271 of the 40,000 pairs. The ICU build skips nothing, whatever the system's ICU. When an ICU part differs, the test lists every differing case, up to 200 a part. It then fails with the ICU and en-GB sort version recorded (78.1.0.0, 34969) and those of the Mac it ran on (u_getVersion and ucol_getVersion), and says whether they are the same. Only one ICU was available here, so dependence on the ICU version is not measured. CI runs on macos-15, whose ICU is older. The probe measures it directly on any other ICU, Windows's included, by listing each recorded answer that this .NET there gives differently.
- The one documented difference is kept: `http://[::1.2.3.04]/one.htm`, an IPv6 literal whose IPv4 tail has a leading zero, is an address to .NET and not to the Mac, which gives it the other refusal message. The test expects the Mac's answer there and reports it if that ever changes.
- Not committed, and still only in the harness on this Mac: UnescapeDataString (20,043 cases), the white-space list, the 60,029 random text and query pairs, and the loader fixtures.
- Results on this Mac, macOS 27.2: the model test passes 190 checks with ICU, in about 6.5 seconds, and 175 without; with the shipped help, 196 and 181. Scripts/test-help-pane.sh passes, with the screen unlocked: exit 0 and 216 PASS lines, none failing, which are the two model builds' summaries and 214 native checks. The independent workflow re-derived every case in the earlier 754,307-byte fixture (5,237 ordinal/en-GB pairs), finding no differences. After the sample was enlarged, both Swift model builds and the committed .NET probe checked the final 768,380-byte fixture (5,433 pairs); the earlier workflow artifact does not independently cover that enlargement. A review's three confirmed findings are dealt with here: the OrdinalIgnoreCase sample, which had been drawn for the en-GB order only; the ICU note, which gave the macOS version in place of ICU's; and this entry. Its hardening point, that malformed values were read as empty, is taken too. Mutation: 19 mutants change the Uri, OrdinalIgnoreCase, collation, IPv6 and white-space code one at a time, in copies. 13 of them pass the model test as it was before this change, and the .NET answers alone catch all 13, and 18 of the 19 in the ICU build. The 19th trims U+200B from a query, which cannot change an ICU search, since ICU ignores U+200B; the older checks catch it. In the no-ICU build the five mutants of the collation code change nothing, as that build does not use it. CI has not run on the branch.

## Every help request goes through ShowTopic — 7 November 2026

- A follow-up to the entry above, from the Windows session's review of a615930. On Windows every help request goes through `HelpService.Show` to `HelpView.ShowTopic` (d783a494: HelpService.cs line 39, called from SDApplication.cs line 456). Ten Mac callers still opened a page path directly through `Viewer.openHelp`, so a missing page failed to load ("Help could not load: …") where Windows shows the help contents with "This topic is unavailable; showing the help contents." `Viewer.openHelp` now passes the page to `HelpPane.showTopic(file:)`: the topic is the file's path within the help folder, with any fragment of the address, as Windows's callers give ShowTopic a page's path. A file outside the help folder is refused, as before.
- A missing page is resolved through its nearest existing folder. Foundation resolves links only in what exists and keeps a leading /private on a path that does not exist, so under App Translocation the old check would have refused a missing page in silence.
- Every page path the app passes is a lower-case .htm or .html page, as Windows's Resolve requires: the 165 catalogue paths and the 176 lesson and course paths in Content. No help file name contains '%' or '#'.
- Tests: the help-pane driver checks a page given as a file with an anchor, a missing page in the plain and /private forms of its path, a file outside the help folder, and F1 on an analysis whose catalogue page is missing.
- Results on this Mac (macOS 27.2), on a615930 with this change: the help-pane suite passes 239 checks (231 before) and 165 with `--navigation-only` (159 before); calculator-pane passes 55, as before. Mutation: four mutants of this change, each run once, all fail the suite. One of them, which stopped refusing a page outside the help folder, first survived: that check's outside file had a shorter path than the help folder. The check now uses a sibling folder whose name is as long, and the rerun fails at it. The logs are in .build/rel-logs/help-show-topic (paths-*). CI has not run on the branch, and no installer or app bundle was rebuilt.

## Combined next Mac candidate — 7 November 2026

- Combined the reviewed topic routing (`a615930`, `6ae04a6`), floating-calculator keyboard routing (`d60bd23`) and committed .NET reference tests (`7d9c067`). Both appended verification records were retained. The independent-workflow claim above is limited to the earlier fixture it actually examined.
- On the combined source, the complete native Help run passed with 239 PASS lines, including the model summaries: 190 checks with ICU and 175 without. The direct .NET 10.0.12 reproduction probe agreed with every answer in the final fixture. The calculator change already passed its focused native run with 64 PASS lines; the combined Help build retains its exact command-routing changes.
- The existing Offline HTML5 help CI step now runs the committed .NET reproduction probe before the native Help suite. It verifies the fixture without rewriting it, so a later .NET/ICU change reports differences directly. Older-ICU results remain for CI to qualify; no macOS 14 runtime check was performed here.
- Logs, tested source hashes and review receipts are retained under `.build/next-release-evidence-2026-11-07.noindex`. Versions, engine/Learning pins, paired help/tutor publication, installers, signing handover and the live release are unchanged.

## R console classic scrollbars and final candidate qualification — 7 November 2026

- Native WebKit reproduced clipped controls with classic horizontal scrollbars in the original flex toolbar. The correction measures the existing controls, padding, borders and actual scrollbar gutter, then sets a definite height. Original HTML/CSS, command order and R behavior are retained.
- The real app passed both complete live R console/vector-chart runs on hosted macOS 15, with classic and overlay scrollbar preferences explicitly verified: [run 42402138233](https://github.com/iain-buchan/statsdirect-mac/actions/runs/42402138233), product source `1608a7d` plus a diagnostic workflow only. Each run exercised 420→320→420→320→900 points in Console, Script and restored Console: all 30 mode/layout samples retained full control bounds/hit tests, required horizontal scrolling, no vertical overflow, the 9px main-pane gap and correct wide recovery. Real Console/Script results 42/43 retained the same R variable across resizes; prompts, Stop, startup, history, charts and sharing checks also completed.
- Geometry is sampled coherently within each mode after bounded settling. The wider Script Run label can legitimately introduce a scrollbar; subtracting a pre-switch header from a post-switch main rectangle is invalid. Earlier extra-gap test failures did not establish a separate startup product defect. Synthetic inline-style checks are excluded; the original fast suite and real WebKit assertions remain.
- The combined Help candidate's reference gate also passed on hosted macOS 15.8.2, .NET 10.0.14 and ICU 76.1: [42398940930](https://github.com/iain-buchan/statsdirect-mac/actions/runs/42398940930). Actual pinned Windows HelpCatalog.cs reproduced every answer; Swift passed 190 normal and 175 deliberate-fallback checks, with all input hashes unchanged. This supersedes the older-ICU pending statement above.
- Full consolidated CI is a separate gate after this scope freeze. No macOS 14 runtime was exercised. Versions, engine/Learning pins, published help/tutor, live release, installers and signing handover remain unchanged.

## Shared 5.3.5 engine integration — 7 November 2026

- Pinned the Windows-verified source `3de5558cfb5f4f05f2e5bb3f68628f741f7af73b`, engine 5.3.5, and regenerated provenance for 879 source/asset files. Review from `95082f3b` found five consumed C# changes and 45 operation definitions containing only explicit row-alignment flags. R sources, layout, test-host/platform-renderer sources and notebook-copy receipts are unchanged.
- The shared fixes preserve missing dummy values, correct Cartesian buffers/counts, use overflow-safe worksheet capacities, trim tied-X slope output and omit missing binomial totals before either stacking merge. The Mac host honors the new selection modes: numeric 108 and mixed 109 retain rows, categorical combinations preserve missing positions without phantom groups, numeric origins use 108, and transformed dummy data remain entered snapshots. Legacy categorical mode 4 and independent sample/count-table acquisition remain separate.
- Added `test_shared_engine_update.py` to the ordinary test loop. Eight actual-engine groups pass against independently generated base-R references: unequal-observed Cartesian samples in both orders; Walsh means and row limits; a 2**32 Cartesian rejection before allocation; tied-X output lengths; missing dummy rows and regression N=4 with coefficients 1; paired N=99/mean=-52 with mode-108 pointer rereads; categorical stratum labels/missing tails with mode-5 pointer hashes; and grouped-logistic missing-total duplicates in either order.
- Local engine build passed 1,552 distribution checks. Existing run-record checks passed 115, acquisition replay passed 18 real analyses, and the grouped-data and form-contract suites passed. Focused DOMPurify 3.4.17 checks remain valid: the tested bundles are byte-identical to `0e63d2d`. One full CI run will qualify the final combined commit.
- Help/tutor publication `7101cea6`, Learning `c07aa76c`, Mac version 1.1.1, installed apps, release assets, installers and signing handover are unchanged. Test logs, source hashes and review receipts are retained in `.build/shared-engine-integration.noindex`.

## Mixed predictor acquisition parity — 7 November 2026

- Windows independent review found three bounded Mac mode-109 differences: literal missing markers could create categories, a longer valid label containing the displayed missing marker could be discarded, and missing rows suppressed the repeated-integer category decision. Actual operation-host fixtures reproduced all three on `f1a1d6b`; the distinct-observation threshold control already passed.
- Mode 109 now recognizes Windows' exact trimmed missing markers case-insensitively, retains legitimate longer labels, and bases integer-category decisions on observed values/counts while keeping missing row positions. Numeric mode-108 pointer rereads recognize the same markers accepted by the original mixed acquisition; initial mode-108 and legacy independent/count policies are unchanged.
- Managed rebuild passed. All 13 focused actual-engine groups passed, including five added mixed-input cases: marker/null handling, valid longer labels, repeated numeric categories with missing rows, the observed-count threshold, and an unheld mode-108 pointer reread whose unchanged hash, complete row positions and R vector missing values are checked.
- Baseline full CI [42416825523](https://github.com/iain-buchan/statsdirect-mac/actions/runs/42416825523) passed build/bundles and the complete engine/R suite, then was cancelled during native workflows when this review required a source correction. It is baseline evidence, not qualification of this final correction. The corrected frozen candidate receives one full CI run. Shared engine `3de5558c`, DOMPurify bundles, Help/Tutor/Learning pins, installers and signing handover remain unchanged.

## Engine pinned to Windows v5.3.6 — 8 November 2026

- The shared engine moves from the untagged `3de5558c` (5.3.5) to the Windows tag v5.3.6 = `506cb4bf9a47c06a1a76fb97fdd5c7e2c10f5965`. `import_upstream.py` regenerated provenance for the same 879 source and asset files, of which two changed: `StatsDirectUI/Templates/RunRecord.cs` and the version in `StatsDirectUI.csproj`. The rest of the range is Windows only: `StatsDirectUI/UI/GridSelectionProcessor.cs` (85569122, selection recovery and repeated matrices; the Mac's selection paths are its own), the setup's .NET 10.0.14 Desktop security update (3780aaaa), the changelog and Windows tests. Compared as the re-pin routine does, these are unchanged at the tag: the R recipes, `analysis-recipes.json`, `README.md` and `data-files.R`; the 457 reference scripts in `Tests/RScriptExamples`; `menu.xml` (the analysis menu's source hash), `windows-menu.xml` and `test.xlsx`; the report editor. The notebook copies hash as recorded, so only their recorded commit moves to `506cb4bf`. Learning `c07aa76c` is unchanged.
- The Mac compiles the shared Templates, so the 5.3.6 fix applies here as on Windows. When a run's frames are held with its record (5,000 values or fewer in all), the record keeps them up to the last row holding a value in any of their columns, the same count for every frame. Continue in R, Open in R and notebooks then no longer carry the trailing rows, blank in every column, that a selection past the data takes in; interior missing values and a trailing blank in only some columns stay. Above the threshold nothing is trimmed, on both platforms.
- `test_run_record.py` mirrors Windows `tests/RScript/TrailingBlankRows.cs`: two PEFR columns of 9 values padded to 298 rows record rows [1, 10] with the hashes of the kept values and hold 9 values each; the script names rows 1 to 10 without NA padding, and the paired t recipe prints Windows's figures in R (mean of differences 56.111111, n = 9, power 98.98%, limits of agreement −10.868665 to 123.090887); a ragged pair keeps its interior missing values and rows [1, 7]. It also checks that a selection blank in every row, not under a title, records no rows, [3, 2], with empty held values. The Mac's record reader refused that range, which Windows's readers take, so a saved report would have dropped the analysis on reopening: `RunRecordR.validated` now accepts [first, first − 1] for a held frame, whose values are the held ones and are never read again (checked in `report-notebook-import-checks.swift`). The two `test_shared_engine_update.py` alignment cases that recorded a wholly blank tail row (the paired 101st, the conditional logistic 21st) now expect the 5.3.6 rule for every frame alike, the mode-5 stratum included, as Windows adapted `tests/RScript/AnalysisReplay.cs`; the analyses they check are unchanged (n = 99, mean −52; matched-pair estimate log 5).
- An independent review (three reviewers, a skeptic for each finding and a critic; evidence in `.build/rel-logs/pin-5.3.6-help-d59e49f1`) found nothing blocking. Its confirmed follow-ups are pre-existing and outside the pin. On the Mac a selection's blank tail stays in text-mode label frames and NumericReplaceMissing columns, which Windows's acquisition drops, so those records stay untrimmed and a Select All on ChiSquareGoodnessOfFit gives a script that stops in R. A later repeat with a different number of treatments ends a replicated two-way run instead of being asked again; that report's Variables line names the frames' sources where Windows names the repeats' column titles; and the unequal-length refusal names only the required rows, where Windows 5.3.5 names both. The app bundles .NET runtime 10.0.12 from the local SDK, while the Windows setup moved to the 10.0.14 security update.
- Checks: the offline build with 1,552 distribution regression checks; `test.sh` in full before the reader change (636 checks, run record 120, node 149 of 149), then run record 121 and shared engine 13 after it; report export 83; help pane 239 and provider learning 6 under the UI lock. Mac version 1.1.1, installers, the signing handover and the live 1.1.0 release are unchanged; the v1.1.1 pre-release at d161a349 carries engine 5.3.5 and help 7101cea6. Full CI runs on this push.

## Help publication d59e49f1 — 8 November 2026

- Help and tutor content move to statisticalhelp publication `d59e49f1c3517be606fec3ef9b71abdfe436a1f3` from Help Editor 1.0.5+c1fc2911, root manifest SHA-256 `748b5e2c4e95a97e94b400daca13954b98b25055a7b1860d0f9cdfafbe15fa1c`, 1,763 files (879 website, 878 desktop, 6 tutor), by `prepare-content-build.py --mode latest` and `node Learn/build.mjs`, as Windows adopted it in `ae6d8c41`. Its one source change, f31ee8f2, removes the Google Analytics tag from the help master footer. No topic, keyword, reader or tutor content changed, so only the four producer receipts, the three import manifests and the publication hash embedded in `Content/Learn/app.js` move. All 878 `Content/Help` files and the 6 `Learn/AuthoredTutor` files are blob-identical to Windows's copies and to the publication, the receipts included.
- Checks: `check-content-imports.py`; desktop help (878 files, 167 context IDs, no analytics), desktop help import 12, authored tutor import 8, content publication 6 and content build 16; packaged content and the Learning library test on the offline build; help pane 239 and provider learning 6 under the UI lock.

## Engine pinned to Windows v5.3.7 — 9 November 2026

- The shared engine moves from v5.3.6 (`506cb4bf`) to the Windows tag v5.3.7 = `eb4861f84cab34f5883cee2c8115a25347bc87ad`: Windows PR #6 (R replay and missing-data fixes) with Codex's deferred 5.3.8 fixes merged into it. `import_upstream.py` regenerated provenance for the same 879 files, of which ten changed: `Templates/RunRecord.cs`, `Templates/OperationRun.cs`, `R/RScriptWriter.cs`, `Builtins/Regress.cs`, `Meta.cs`, `Anova.cs`, `SimpleLinearRegressionContext.cs`, `Data/WorksheetOrigin.cs`, `Configuration/SDConfiguration.cs` and the csproj version. The 38 changed recipes and `analysis-recipes.json` are copied to `Content/R`, the five changed reference scripts to `Tests/RScriptExamples`; the notebook copies hash as recorded, so only their recorded commit moves. Help (`d59e49f1`), the menu, `test.xlsx`, the report editor and Learning `c07aa76c` are unchanged at the tag. The rest of the range is Windows only: the grid's hidden-row map (`UI/CellColumnSelection.cs`, `GridSelectionProcessor.cs`, `IGetCells.cs`, `frmSpreadsheetGear.cs`, `Program.cs`; the Mac grid has no hidden or filtered rows), Windows CI and tests.
- What reaches the Mac through the shared code: Continue in R and notebooks trim a selection's blank tail in the positional modes even above the 5,000-value embedding limit, and embed a run's values by the observations it holds, not the cells it selected; dummy-coded predictors, saved as entered data, are trimmed together with the worksheet frames they align with; a wholly blank selection keeps its range; typed missing markers in NumericReplaceMissing selections keep their pointers; matched recipes keep complete cases jointly and independent ones each sample's; `# repeat:` recipes (normality, Poisson interval, diversity) run once for each selected column; the selected confidence levels, the meta-analysis's exact or approximate method (`metaExact`) and the PCA follow-ons' parent (`parentFiles`) are carried; native weighted models leave out zero-weight rows, Hosmer–Lemeshow grouping is deterministic with fractional weights, and agreement groups near ties consistently. The `STATSDIRECT_USER_DATA_ROOT` override does not apply: the Mac's R work lives in its own Application Support folder.
- Mac test harness, mirroring Windows's own 5.3.7 test changes: `test_run_record.py` takes Script.cs's new binding rules (parent operations of `parentFiles`, the confidence owners of the PCA and Cox recipes, `metaExact`), the writer's repeat header in its independent rendering, Recipes.cs and RealRuns.cs's model worked-example check for the five model recipes (the recipe's fit and the help's script refitted at high precision agree in coefficients, covariance, Wald limits, reported diagnostics and rendered figures, and the native results agree with the fit; the Mac host returns a run's scalar outputs, so the native comparison takes every diagnostic Windows compares and leaves the coefficient blocks to the R comparison), the PCA follow-ons run from each parent that offers them, Options.cs's fitted-model checks for the weighted regression without an intercept and the stratified Cox model, the paired real run answering the agreement analysis as the help's example has it, and a wholly blank selection's kept range; `test_shared_engine_update.py`'s marked-predictor reread checks the data line and the recipe's complete cases.
- Codex's Mac work for these changes, adopted with Iain's leave to read its working tree: `Tests/test_pr6_replay.py`, its 12 actual host and R regressions for PR #6 (padding at and beyond the embedding limit, a large sample, immutable acquisition and inherited snapshots, staggered paired missing data with and without agreement, one column of differences at 80%, power at the selected level, compacted independent data, mixed entered and worksheet frames, physical row maps), adapted to the released rule that embeds by observations held and given RecordPadding.cs's 10,000-row case, registered in `test.sh`. Its PCA eligibility patch for reopened results (`future538-pca-menu.patch`, kept with its 36 fixtures in `.build/rel-logs/pin-5.3.7/codex-pca`) is not adopted: Windows labels a reopened result by `RRecipes.Has(operation)` (`ReportView.cs:396`), as the Mac does, so the Mac alone would diverge; it is raised with the Windows session to change both together. Not mirrored on the Mac and covered by Windows's own CI on the same shared code: AcquisitionModeReplay, IndependentMissingReplay, IndependentReview537, MatchedMissingReplay, ModelMissingReplay, DummyPredictorReplay (the Mac covers MLR's aligned dummies), SelectedConfidenceReview, DeferredRecord538 and the other Deferred*538 checks, TemporaryOwnership and RecipeGeneralSimplicity; RecordPadding's notebook exports and PairedMissingReplay's and PairedDifferenceReplay's further variants in part.
- Checks: the offline build with SDK 10.0.403 and its 1,552 distribution regression checks, bundling runtime 10.0.14 alone; `test.sh` in full (650 checks: run record 121, shared engine 13, the PR #6 replay 13, node 149 of 149); the 21 upstream calculation suites, Frequencies 3,603 of 3,603 with the runner fixed. The app-driving suites run on the 5.3.8 pin, which supersedes this one for 1.1.1.
- Review: four reviewers, a skeptic for each finding and a critic (evidence in `.build/rel-logs/pin-5.3.7`) found nothing blocking. Introduced by this pin and Mac-owned: the Mac host keeps a selection's blank tail in the non-positional modes (`HostParameters.cs` keeps empty tail cells whenever the grid sends preserveRows), which Windows cuts when it reads the selection; 5.3.6's trimming of every held frame hid it, and 5.3.7 trims only the positional modes, so a selection past the data (Select All, a dragged range) for ChiSquareGoodnessOfFit, RiskDifference, RelativeRiskMeta, PetoMeta or Mantel now gives a script that stops in R. Native results are unchanged and the released 1.1.0 behaves the same way; the Windows rule (cut empty tails, keep typed markers) is to be adopted in the Mac host after 1.1.1, which ships with this known issue (decided on 9 November). Pre-existing and Mac-owned: the upstream suite runner called `HostParameters.ReadFrame` with three of its five parameters, so its Frequencies suite has failed falsely since 9 October (fixed here); and the app-driving suites write session folders into the user's own `~/Library/Application Support/StatsDirect Viewer` (the script pane hard-codes it), where Windows 5.3.7 isolates its tests. Shared, raised with the Windows session: the Poisson model's scaled Wald P reads below 0.0000001 when the scale is undefined; weighted MLR fits with fewer positive-weight rows than parameters; the relative-risk, Peto and risk-difference meta recipes stop in R on a study with a missing count, and their Egger and Harbord intervals are fixed at 90%; kendall.R stops on a tie, prints a normal approximation as its exact test from 50 pairs, and does not clamp tau's limits; mann-whitney.R's exact table has no large-sample branch; and PCRCoefficients after PCRCovariance and the multiple comparisons after a two-way analysis still route by one parent (`inherits`).
- The build now uses SDK 10.0.403, so the app bundles .NET runtime 10.0.14, the 25 October 2026 security update the Windows setup has carried since 5.3.5, and ships the build SDK's runtime alone: `FullEngine/build.sh` replaces the runtime folder and `build.sh` the app's engine folder as units, so a runtime an earlier SDK left cannot be bundled beside it.
- Mac version 1.1.1, installers, the signing handover and the live 1.1.0 release are unchanged. The Windows session advises not signing the v1.1.1 pre-release at d161a349 (engine 5.3.5) and cutting 1.1.1 once from main on 5.3.7; Iain decides. Full CI runs on this push.

## Engine pinned to Windows v5.3.8 — 9 November 2026

- The shared engine moves from v5.3.7 (`eb4861f8`) to the Windows tag v5.3.8 = `f24edb134244ad912fbd35be89d2a1c095a6ce75` (Windows PR #7), the engine of Mac 1.1.1. `import_upstream.py` regenerated provenance for the same 879 files, of which three changed: `Builtins/Regress.cs`, whose refit after dropping a collinear predictor now takes the prior weights' column (since 2012 it had taken the outcome as the weights), `Builtins/Meta.cs`, where the Mantel–Haenszel, effect size, correlation and proportion meta-analyses read the exact or approximate method once and record it as `metaExact`, and the csproj version. The 13 changed recipes and the manifest, where PCRCoefficients now routes by parent, are copied to `Content/R`, and the changed PCRCoefficients reference script to `Tests/RScriptExamples`; the notebook copies hash as recorded. Help, the menu, `test.xlsx`, the report editor and Learning are unchanged.
- The Mac harness mirrors Windows's 5.3.8 test changes. Script.cs's `metaExact` list gains `mantel.R`, `effect.R`, `meta-correlation.R` and `proportion-meta.R`; PCRCoefficients runs after both of its parents; the Mantel–Haenszel screen's real run answers its exact methods as the help's example has them, since `try_exact` has no default. Three new tests in `test.sh` mirror Windows's new checks through the Mac host and R: `test_weighted_refit.py` (PosthocWeighted537: the three collinear fixtures' dropped predictors, reduced model, coefficients and standard errors at 12 decimals, ANOVA and Durbin–Watson at full precision, fitted values and residuals, against R's weighted `lm`), `test_meta_missing_studies.py` (MetaMissingStudies: ten meta-analyses with an incomplete study as a blank row or a typed `*`, with and without study names, under both methods; 194 checks and 52 R replays) and `test_posthoc_meta.py` (PosthocMeta537: 215 checks). `FullEngine/README.md` no longer names an old engine version or file count.
- Checks: the offline build with SDK 10.0.403 and its 1,552 distribution regression checks, bundling runtime 10.0.14 alone; `test.sh` in full (1,084 checks: run record 121, the PR #6 replay 13, the weighted refit's 3 fixtures, the missing meta-analysis studies 194 with 52 R replays, the post-release meta-analysis checks 215, node 149 of 149); the 21 upstream calculation suites; and under the UI lock report export 83, paired workflow 37, follow-on workflow 104 and the beta driver 96; all green.
- Review: three porting agents and a reviewer, a skeptic for each finding and a critic (evidence in `.build/rel-logs/pin-5.3.8`) found nothing blocking. Shared findings, raised with the Windows session for its next release: chi-square goodness of fit given expected counts stops in R (`rescale.p`); a meta-analysis study with every event in one arm and none in the other stops the risk difference, relative risk and Mantel–Haenszel scripts; the summary meta-analysis of a difference replays as an odds ratio and stops at its forest plot; a two-study meta-analysis's script stops at Egger's P. The Mac review of Windows PR #8 (`e7fbfee1`, whose regression code is this engine's) found more in 5.3.8: a multiple regression whose engine drops a collinear predictor replays with NA analysis of variance rows and stops when none is left; repeated or blank predictor titles in the five model analyses drop a term from the R script or stop it; a fit with no residual degrees of freedom stops its script; and native multiple regression counts a lone dropped predictor in its degrees of freedom, while its analysis of variance follow-on fails when every predictor is dropped. PR #8 fixes the first two for the next Windows release. The Mac's blank-tail limitation ships in 1.1.1 as a known issue; with the 5.3.8 recipes it reaches fewer analyses.
- Mac version 1.1.1; the University signing candidate is built from this source. Full CI runs on this push.

## A reopened result's R label follows its record — 9 November 2026

- A result offers Continue in R where the shared recipes cover its run and Open Data and Settings in R otherwise. The script writer chooses the recipe from the record (`RRecipes.Find`): a follow-on the manifest routes by its parent (`parentFiles`: Cronbach, PCRCoefficients, PCRMatrix, PCRScores, the four dose-response follow-ons and Ranv) has one only after a parent the manifest names, which is the record's `rootOperation` or, where the record has none, the analysis its settings identify (the regression analysis of variance by its `model`, the dose-response follow-ons by their link). The Mac decided the label by the operation's name alone: the engine's snapshot flag was `RRecipes.Has(operation)`, and for a result reopened from a saved report or recovered from a notebook the Swift host read `analysis-recipes.json` itself. So principal component scores saved without the analysis they continued came back offering Continue in R, which opened a data-and-settings script headed by the writer's reason ("The saved result does not identify its original analysis"). Windows 5.3.8 labels the same way (`ReportView.cs:396`); its 5.3.9 asks `RRecipes.Find(record) != null`, by its session's account, and its session asked for the same change in the Mac 1.1.1 rebuilt on 5.3.9. This is that change, to be checked against the Windows code at the tag. It needs nothing from 5.3.9: `RRecipes.Find` is shared code the 5.3.8 pin already has.
- The engine's `statsdirect_r_script` entry takes `{"recipes": [record, …]}`, each record an object or its JSON text, and answers one flag each in the request's order: the `hasRecipe` the writer reports for that record. It reads no data and does not wait at the engine's gate, the manifest being only read. A record that cannot be read has none, including one whose `parameters` are not an object, where the shared routing throws. The completed snapshot's `recipe` follows the record once the run leaves one (`OperationJob.SetRecord`), as does the R × C screen's reply; a run that leaves no record still says whether its operation has a recipe. The Swift host asks for all of a reopened report's or a recovered notebook's results in one request before the tab is made (`recipesAvailable(for:)`), and its own reading of the manifest is removed (`RunRecordR.manifest`, `recipeAvailable(for:)` and the cache), so the label and the script are the one choice of the writer. The saved report still carries no label: it is asked again at each opening.
- Tests. `Tests/test_recipe_by_record.py`, new in `test.sh`, asks the engine and compares every answer with the `hasRecipe` of the script the writer makes from the same record: each operation of the shared manifest alone, naming an analysis it does not continue and after each parent the manifest names (228 operations, 478 records; the nine routed follow-ons have a recipe after each of their parents and none alone); 25 named saved records as objects and as JSON text, where a follow-on naming no analysis has a recipe only where the writer infers it; 32 answers among unreadable records and settings that are no object, the records beside them answered in order and a request that is no list refused; 18 follow-ons run through the host from their 6 parents, whose snapshots say `recipe` true and name the analysis continued, then the same records saved without that name (the 8 principal components follow-ons become data and settings only, with the writer's reason; the regression analysis of variance and the dose-response follow-ons keep the recipe their settings identify); and the R × C screen's reply. The report export suite's records section gains two parts: four follow-ons from real records, saved as HTML and reopened (the saved block carries each record and no label; the flag, the rendered action, the context menu, the toolbar's R action and the script each opens agree), and Codex's 36 routing fixtures, made on 9 November against Windows `04aa9501` for its PCA eligibility patch and adopted unchanged as `Tests/Fixtures/RecipeRouting`: the same records as a saved report and as a notebook, answered by the engine in the Python test and read by the app through both import paths (`Tests/report-recipe-routing-checks.swift`, 72 results: the imported flag, the writer's `hasRecipe`, the rendered action and the context menu agree with the fixtures' own answers). The fixtures cover eight of the nine routed follow-ons; PCRCoefficients, routed by parent since 5.3.8, is covered by the manifest-wide check. This supersedes the v5.3.7 entry's note that the patch was not adopted: its fixtures are, and its Swift copy of the routing rule is not, since the engine answers. `Tests/learning-workspace-driver.swift` reads the entry's own flag.
- Checks: the worktree's offline build with SDK 10.0.401 and its 1,552 distribution regression checks; `test.sh` in full (1,090 checks: the 1,084 of the v5.3.8 pin and this test's 6; node 149 of 149); and under the UI lock, with the screen locked: the report export suite's records section (16 lines, the two new parts among them) and its notebook import section (7 lines in a fresh output folder, where it makes the notebook capture first; 5 when rerun after the last change to the tests, the capture's notebook being in the folder already), the Learning workspace suite (6) and the combined beta driver's Learning section (6), which compiles every report check file. Three mutants were each killed, and the files restored and verified by SHA-256 (the engine's assembly rebuilt to the published one's hash): the report import labelling by the operation's name (killed by the reopened follow-ons), the engine answering by the operation's name (the Python test's manifest check) and the notebook import labelling every recovered record as a recipe (the routing fixtures, at the notebook's parentless Cronbach). The full report export run, made before the routing fixtures were added, passed its first 62 lines, the reopened follow-ons among them, and then met the locked screen's known stall at the chart clipboard check; the rest of that run, the workflow suites and the full beta driver are left to CI on the pull request or an unlocked screen.

## Engine pinned to Windows v5.3.9 — 10 November 2026

- The shared engine moves from v5.3.8 (`f24edb13`) to the Windows tag v5.3.9 = `f41aad46cafc8b8746beee232deee35fe935d574` (Windows PRs #8 to #11), the engine of Mac 1.1.1. `import_upstream.py` regenerated provenance for the same 879 files, of which 17 changed. `Builtins/Regress.cs`: a multiple linear regression with fewer complete, positively weighted observations than parameters is refused, aliased predictors are dropped and the model refitted, and an exact fit or a model left with its intercept alone is reported without failing; logistic regression's Schwarz criterion, Hosmer–Lemeshow cut points and count of observations dropped are corrected; a Poisson scaled Wald statistic that is unavailable has no P beside it. `Builtins/Regress1.cs`: a constant predictor beside the intercept is aliased in logistic and Poisson fits. `Builtins/Coxreg.cs`: Cox plots are split by the place of the chosen subgroup, and a confidence of 0% or 100% is taken as 95% in the hazard ratios. `Builtins/Meta.cs` and `Builtins/Chi.cs`: forest plots number unlabelled studies by their kept place, two studies get the test-based I² interval when Q exceeds 2, and four meta-analyses record their continuity correction (`metaCC`, `delayContinuityCorrection`) for their replays. `Builtins/Parametric.cs`: Royston's K2 above a raw 1,400. `Data/ClassifierVariable.cs`: unequal columns of ratings are padded with missing values, not with the first category. `TemplateProcessing/ValidationProcessor.cs`: NoMissingData refuses a blank identifier or category. `R/RConvert.cs` and `Assets/Operations/LOESS.xml`: LOESS predictors of one title are named apart for R. `R/RRecipes.cs`: the multiple comparisons after an analysis of variance and the regression analysis of variance are routed by the analysis they continue. `R/RScriptWriter.cs` and `Templates/RunRecord.cs`: collinear, same-titled and blank-titled predictors, and repeated titles of principal component items, stay distinct in a replay. `Charting/ChartPreferences.cs` and `Charting/FontDescriptor.cs` read saved chart markers and fonts defensively (marker types in the invariant culture; a font whose size is not a positive finite number, or whose style is unknown, is refused). `UI/Settings.cs` and the csproj, which carries the version, are recorded in the manifest and are not compiled into the Mac's engine, which has its own `FullEngine/Settings.cs`, unchanged. The 37 changed recipes, their manifest and README are copied to `Content/R`, and six reference scripts (the five multiple comparisons and the regression analysis of variance) to `Tests/RScriptExamples`; the notebook copies hash as recorded. The shared report editor's `fragment.mjs` and `import.mjs` follow Windows and the three bundles are rebuilt: opening a report or notebook removes an external `url(…)` from the SVG presentation attributes fill, stroke, filter, clip-path, mask and marker, and a paste is cleaned of video and audio, poster and background, `animateColor` and `image-set()`. Help (`d59e49f1`), the menu, `test.xlsx` and Learning are unchanged.
- One Mac-owned source changes, `FullEngine/RScriptIO.cs`, and it now holds two rules. The first is the reader's rule of Windows's `UI/FrameReader.cs` (its lines 78 to 89, Windows commit `4722fd56`): a result of more than 5,000 values that 5.3.5 or 5.3.6 saved after padding unequal columns is recognised by its recorded hash, every padded column matching or none being accepted, and an edited column is still reported as changed. The second is not a port: each column of a category selection is read over its own recorded rows, which corrects an older Mac difference, so that such a column rereads at the length that Windows's per-column category reader gives (`UI/CellArrayProcessor.cs`). It is held by the mirror of the Windows test group "Saved frequency, longer range first", which `2365fe7b` added; that commit's own code change (`frmSpreadsheetGear.cs`) is for Windows alone and is not ported. That Windows reads a category column in this way rests on a reading of its source; Windows rereading a category record written by the Mac was not run. A differential probe of 54 script and notebook requests gave byte-identical answers for every record of the Mac's own shape, and differences only for the Windows-shaped records the two rules are for. Not mirrored: the Windows group "Saved paired t, padded and filtered", because the Mac worksheet has no hidden or filtered rows. Not yet in the suite, here or on Windows: two padded columns accepted together or not at all, and a column without a hash beside padded ones. The review checked both by hand on a one-way record of 3,000, 2,400 and 40 values (six checks: six pass on this engine, three on the 5.3.9 engine without the port); they are to be added to `test_padded_record_reread.py`.
- The Mac harness follows Windows's 5.3.9 tests, through the Mac host and R. New in `test.sh`: `test_models_539.py` (Models539, groups 1 to 13: 157 checks of the regression refusals, aliasing and exact fits, the logistic and Poisson corrections, the Cox plots and LOESS with two predictors of one title, each replayed in R); `test_meta_review_539.py` (MetaReview539: 2,552 checks over 854 replays in Windows's five parts, forest 18, bias 523, summary 49, empty 1,825 and limits 137, the part counts asserted); `test_recipes_539.py` (Recipes539, parts 1 to 9: 107 cases of goodness of fit, Kendall, Mann–Whitney, routing, agreement, the 95% fallback, the paired t test, principal components and K2; two paired cases, the shifts of 0.1 and 1.1, are left out on Apple silicon, where R 4.6.1 reads the script's 17-figure differences one unit in the last place away, and the test says so as it runs); `test_duplicate_predictor_replay.py` (DuplicatePredictorReplay); `test_padded_record_reread.py` (SavedRunRereads: 25 checks, on records made by hand in the form of 5.3.5 and 5.3.6) and `test_kappa_padded_raters.py` (11 checks against base R and the kappa of Fleiss and Cuzick; the Mac's host already padded ratings with missing values, so it passes on 5.3.8 as well); and `test_no_missing_identifiers.py` (ValidationPolicyChecks: 12 checks). Changed: `test_weighted_refit.py` takes the five fixtures of PosthocWeighted537 (60 checks), `test_meta_missing_studies.py` the replays from the record alone (280 checks), `test_run_record.py` the two continuity settings, and `test_recipe_by_record.py` the six follow-ons routed by their parent. `Tests/report-sanitizer-checks.swift`, compiled into the report export suite, runs Windows's nine sanitiser checks (ImportedUrlAttributes, ReportSanitizerParity) in the app's web view. Each mirror was written by one agent and verified by another, which reran it on the 5.3.8 and 5.3.9 engines, compared it with the Windows C# and mutated a copy of the engine or recipes; a mutant that escaped the meta-analysis mirror (limits the wrong way round in `meta-summary.R`) was reproduced and the mirror repaired until it failed on exactly those 20 replays.
- The tag's other Windows host changes and the Mac. Saved preferences and window state (`UI/Settings.cs`, `Program.cs`, `SDApplication.cs`, `frmMain.cs`): the Mac's own store is separate and keeps the analysis options. The Mac does not keep the window's place and size; its Graphics options (colour, box axes) last until the app is quit; it has no settings for markers, chart fonts or the worksheet font; and a saved analysis option that has been damaged stops the form with a message instead of falling back to the default. None of this is new (known issues, Iain's to decide). The reread of a category selection of more than 5,000 values after a longer earlier column (`frmSpreadsheetGear.cs`, `2365fe7b`): the Mac records one range for every column and never made the failing shape; a record that Windows writes with ranges of its own is read by the second rule above. Hidden and filtered rows, which Windows leaves out of a selection: the Mac worksheet has none and analyses every row, so a Windows result of more than 5,000 values saved with hidden rows is expected to reopen on the Mac as changed (by a reading of both sources; older than this pin; a known issue). Unequal columns: where Windows offers to pad shorter numeric columns with missing values, the Mac, whose worksheet gives every column of a selection the same rows, reads the empty cells below a shorter column as missing without a question (run on this engine with columns of 13 and 8 values in the worksheet's form: the paired t test, the Wilcoxon signed ranks test, Spearman's rank correlation and a bar chart took them, the paired t test with n = 8); groups chosen by an identifier are offered the same padding on both; category columns selected as one block are padded as missing without a question on both, and Windows asks only when separate ranges of different lengths are selected, which the Mac cannot select (Windows, and the form the worksheet sends, by a reading of the sources; older than this pin; a known issue). The R label by the record (`WebReports/ReportView.cs:423`, `RRecipes.Find(record) != null`) is the Mac's previous commit, now checked against the tag. A new result taking the focus for ? and F1 (PR #10): on the Mac, F1 in a report opens the help of the newest result, and the help contents when that result is a follow-on that is not in the menu; the ? button of each result opens that result's own help (a known issue, left for a later release). PR #9 changes a Windows test alone. Windows 5.3.9's report bundles carry DOMPurify 3.4.16 although its lock file, third-party notice and README say 3.4.17 (Windows commit `d6770822`); the Mac's bundles are built from the lock, as CI checks, and carry 3.4.17, as both did at 5.3.8. By a reading of the two versions, the difference is on the Windows side and should show only on hostile or malformed report HTML, where the Mac is the stricter. It is raised with the Windows session.
- The 18 shared findings of the earlier reviews (the 16 raised with Windows for 5.3.9 and the two that PR #8 fixed) were replayed before and after (`items539.py`, each probe running to the point where its signature would appear): all 18 were present at the 5.3.8 pin (`08bde60`) and none is on this tree.
- Checks: the offline build with SDK 10.0.403 and its 1,552 distribution regression checks, bundling runtime 10.0.14 alone; `test.sh` in full (4,106 checks: models 157, the meta-analysis review 2,552, missing studies 280, the post-release meta-analysis checks 215, the recipe review 107 cases, padded records 25, kappa 11, identifiers 12, run record 121, node 149 of 149); the 21 upstream calculation suites at the tag; under the UI lock, the saved-record checks 16, notebook import 5, the Learning workspace 6 and the beta privacy checks 6; and, with the screen unlocked, report export 94 (the nine sanitiser checks among them), paired workflow 37, follow-on workflow 104, the Learning workspace 6 again and the beta driver 107 (which runs the nine again); all green. One of the five full report export runs made for this pin stopped during a PDF export with a breakpoint trap (the print operation's completion ran off the main thread, `ReportPDFPrinter` in `Sources/ReportExport.swift`); released 1.1.0 has the same lines, no source was changed for it, and it is a known issue of 1.1.1. The review before the commit found that two of the new tests, `test_recipes_539.py` and `test_no_missing_identifiers.py`, looked for the engine's recipes and operation definitions only beside the engine library, where the source layout has them, so that they would have failed when the candidate's checks run them against the packaged app, whose library is alone in `Contents/Frameworks` with those files in `Contents/Resources/Engine`. Both now look in either place (test files only; no product change). Both, and `test_padded_record_reread.py`, were rerun in the two layouts (107 cases, 12 checks and 25 checks in each), and then `test.sh` in full in the source layout and against the packaged library (4,106 checks and node 149 of 149 in each).
- Review: six independent reviewers of this tree before the commit (the pin and its provenance; the port in `RScriptIO.cs`; the new tests; the release kit and CI; the Swift sanitiser checks and their compiling in CI; the Windows change list against the Mac), five of them followed by a second agent told to refute the findings (the sixth had nothing above a note). The first attempt was cut off overnight by the account's usage limit and was resumed in the morning; no agent failed. They found no defect in the pin, the port or the product. One finding would have blocked the candidate, the two tests named under Checks, and it was corrected and rerun before this commit. One confirmed finding is a gap in a test and is left open: no record in `test_padded_record_reread.py` has two shorter columns, so no check holds the rule that every padded column must match or none is taken; the reviewer ran the missing cases by hand and the port behaves. The other confirmed findings were of the record and are corrected in this commit: the provenance of the two rules in `RScriptIO.cs`, the engine version in `FullEngine/README.md`, and the wording of the known differences (preferences, F1, hidden rows). A check of this entry against the sources then found the review's account of unequal numeric columns wrong (it had the Mac refuse them), and the run described above replaced it. A reported difference in the cut of a blank last identifier was refuted: Windows's own reader does the same. The sanitiser checks ran in the app's web view in the report export suite on this tree; Swift 6.1, which CI uses, compiles them for the first time on this push. The shared findings and the questions for Windows go to the Windows session with this release. Evidence, on this Mac and not in the repository: `.build/rel-logs/pin-5.3.9` (the build, suite and recheck logs and the review reports).
- Mac version 1.1.1; the University signing candidate is built from this source. Full CI runs on this push.

## Shared Windows 5.3.10 engine

The Mac compiles the pinned Windows engine and mirrors the 5.3.10 R recipes and reference fixtures. The shared changes cover regression fits and follow-ons, meta-analysis and agreement results, recorded confidence levels, saved worksheet ranges, and exact numbers in R and notebook replay. The offline help and tutor publication remains pinned separately.

The Mac codes Cox predictors using rows with both a time and an event, while preserving row positions. An excluded text value in an otherwise numeric predictor is held as missing in a replay snapshot. The acquisition tests cover numeric worksheet pointers, text snapshots, and missing terminal identifiers and groups.

Report import and paste reject external SVG presentation references expressed with CSS escapes or image functions. Chart-local paint and clipping definitions still work. The report bundle build checks the installed DOMPurify version against its pin.

The rehearsal on Windows source e6a147fc verified 879 engine inputs, all 21 upstream calculation suites, 4,136 PASS lines in the Mac suite and 149 JavaScript tests. R 4.6.1 reproduced the two previously skipped paired cases at their original tolerances. Native WebKit import and paste checks exercised 64 external-reference cases on each path. Saved-record checks verify the full frequency tables for both columns and atomic recovery of older padded records. The focused tests also cover typed-table kappa simulation in the grouped form and replay of old simulation records.

## Update at start-up with verified installation — 13 November 2026

- Version 1.1.2. StatsDirect asks GitHub for the latest stable release at every start while StatsDirect → Automatically Check for Updates is ticked, and offers a newer one once per start, in the Windows program's words: "You are presently running StatsDirect version X. Version Y is available. Would you like to close StatsDirect and install the new version?", with Install Now, View Update, Later and a What's new link to the Revisions page. The once-a-day limit, the once-per-version memory and the hourly timer of earlier versions are gone; their saved settings are ignored.
- Install Now is offered when the release lists exactly one `StatsDirect-<version>-macOS-arm64.zip` with GitHub's size and SHA-256, and this copy is Developer ID signed and in a folder the user may change. Otherwise View Update opens the release page, as before.
- The download goes to a private temporary folder, follows redirects only to GitHub's release servers, and must match the size and SHA-256. The unpacked app must be the only item in the ZIP; carry no access control list, foreign extended attribute, group or other write permission, set-user bit, hard link or symbolic link; have a valid signature, including nested code, from the Developer ID team that signed the running app, with StatsDirect's bundle identifier; pass `syspolicy_check distribution` (notarised); have the offered version, strictly newer than the installed one; and need no later macOS than this Mac has.
- After the normal quit, which can be cancelled, the same executable in an installer mode waits for the app to exit, repeats every check, exchanges the two bundles in one atomic step, reopens StatsDirect and puts the old app back if reopening fails. A staging folder left beside the app by an interrupted update is removed at a later start once it is a day old.
- Checks: `update-service-test` (6 groups: discovery, fallback, version rules, download address, size, checksum and cancellation), `update-installer-test` (5 groups: archive paths; exchange and restore; permissions and attributes, also after extraction from a ZIP; minimum macOS; stale staging) and `Scripts/test-update-host.sh` (the sheets in an isolated AppKit process). On this Mac the notarisation check returns 0 for the University-signed and the StatsDirect Limited-signed 1.1.1 and 70 for an ad hoc build and for a copy with one byte changed.
- Reviewed against an independent design and two attack reviews (`.build/rel-logs/1.1.2-updater`). Changes made in review: the permission and attribute check (macOS's `tar` applies access control lists and attributes stored in a ZIP whatever flags it is given), the minimum macOS check, removal of stale staging folders, the Windows wording with the What's new link, and a 30-minute limit for the download in place of 10.
- Signed end-to-end test, 13 November 2026: a 1.1.2 build and the same build marked 1.1.3, both signed and notarised by StatsDirect Limited, with the updater pointed at a scratch repository holding the 1.1.3 ZIP as its latest release. Started from a folder the user may change, the 1.1.2 copy offered 1.1.3 at start, and Install Now downloaded and verified it, quit, exchanged the bundles, reopened as 1.1.3 (About: 1.1.3, engine 5.3.10) and left no staging folder, about twenty seconds in all. Not covered by that run: a standard user, /Applications itself, a slow connection, macOS 14 and 15.
- Releases from 1.1.2 are signed and notarised by StatsDirect Limited (Team ID 675296U8XP). Versions 1.1.0 and 1.1.1, signed by the University of Liverpool, show one notice for 1.1.2 and are replaced by hand.

## Engine pinned to Windows v5.3.11 — 16 November 2026

- The shared engine moves from v5.3.10 (`e6a147fc`) to the Windows tag v5.3.11 = `8cf76604`, the engine of Mac 1.1.3. `import_upstream.py` regenerated provenance for the same 879 files, of which one changed: `StatsDirectUI.csproj`, which carries the version and is not compiled into the Mac's engine. No calculation, recipe, reference script, report editor, menu, help or notebook source changed between the two tags; the two notebook copies hash as recorded and only their provenance commit moved.
- What 5.3.11 shares with the Mac arrived before the pin, in pull requests 8 and 9: the expanded biostatistics and epidemiology course (37 lessons and 108 practice questions, up from 12 and 35; bank `2026-11-15-biostatistics-cc2d92a4dc90`) and the shared Learning source `learning-v1.1.1` (`ac74ce88`), which puts the study context and R stage in Learning Options and lets a learner practise every built-in question. At the tag, `lessons.json`, `questions.json`, `tracks.json`, `bank.mjs`, the tutor manifest and its README are byte-identical to Windows's `Learning/AuthoredTutor`, the packaged `lessons.json` equals Windows's `Assets/Learn/lessons.json`, and the Learning pin is the same commit. The tutor publication is recorded at statisticalhelp `31972006`, whose tree equals that repository's master `9f9008ac`.
- The tutor's lesson context has the limits it had before (6,500 characters on the Mac, 10,000 on Windows). What is left out of a lesson over its limit is new with the larger course (pull request 9 on the Mac, 5.3.11 on Windows): the Mac leaves out the lesson's embedded practice questions and detailed review notes, then its suggested teaching prompts (17 of the 37 lessons are shortened, one of them of its prompts too, and the tutor is told what was left out); Windows leaves out the lesson's R code, then its review records (11 of the 37, by a replica of its rule run here). No lesson is refused on the Mac, and Windows's own test holds the same for Windows. `Tests/learning-library-test.swift` holds every one of the 37 lessons within the Mac's limit, and CI now runs it (it ran only in the manually started native-interface workflow before).
- Not on the Mac, by Iain's decision of 15 November 2026: the administrator policy for online AI that Windows 5.3.11 adds (`AISecurityLevel`, `DisableAIDataSharing` and `ChatGPTWorkspaceId` under `HKLM\Software\Policies\StatsDirect`: sharing restricted to the typed question, an organisation's ChatGPT workspace required, or online AI blocked). It serves NHS secure data environments, which run Windows; this is a deliberate platform difference. The Mac's existing preference `DisableOnlineTutor` is unchanged.
- The committed Grid, Report and Learning bundles rebuild to the same bytes from a lockfile install (`pnpm install --frozen-lockfile` in each of the three folders), which CI also checks on every run. The `// Learn/node_modules/.pnpm/...` path comments inside the Learning bundle are those a lockfile install gives, so a copied `node_modules` folder would change the bundle.
- Mac version 1.1.3. It is the first release that an installed copy (1.1.2) can download, verify and install by itself, where its user may change the folder it is in. The release procedure tests this twice before installed copies are offered it: the installer's own test on the packed ZIP as an update of the published 1.1.2 ZIP, and the released 1.1.2 update code run against the published pre-release (GitHub's record as an anonymous request sees it, the download by the updater's own rules, the unpacking and every installer check). Their results are recorded with the release, not here.
- `SIGNING.md` is rewritten for the release as it has been made since 1.1.2: built in a fresh clone, signed and notarised on the release Mac as StatsDirect Limited (675296U8XP), packed once with `ditto -c -k --norsrc --noextattr --keepParent`, tested with the installer's own checks as an update of the previous release, published as a pre-release, checked, then promoted. A published ZIP is never replaced: installed copies fetch it themselves, a copy part-way through an update would fail its size and digest check, and a copy that already has a version is never offered it again. `Scripts/package-release.sh` packs without resource forks or extended attributes too. `Learn/README.md` gives the course's present size and the present Learning Options layout.
- Checks, run on this tree's content with the engine at the head of Windows pull request 18 (`95e36cfb`), whose tree is that of the commit the tag names: the offline build with SDK 10.0.403 and its 1,552 distribution regression checks, bundling runtime 10.0.14 alone; the committed bundles rebuilt to the same bytes; packaged content; the lesson-context test; update service (7 groups) and installer (5 groups); R worker quit lifecycle (6); `test.sh` in full (4,136 checks; node 150 of 150); the 21 upstream calculation suites; and under the UI lock, with the screen unlocked: update sheets 11, saved records 16, notebook import 7, Learning workspace 6, provider learning 7, Learning recovery 5, report export 96, paired workflow 37, follow-on workflow 104, the beta driver 110 and its privacy checks 6. The six new lessons that open an analysis give the figures they quote through the Mac engine host (one-way F 10.79 on 2 and 21; two-way 22.2 on 2 and 14; Kaplan–Meier 4/9 at month 4, median 4; logistic odds ratio 0.50, 0.333 to 0.751; sample sizes 133 and 527; ROC cut-off 4 with 80% and 80%). After the pin was applied to the tag itself, the tree differed from the checked one only in the recorded engine commit (the four provenance files and the submodule), and the import check, the bundle rebuild, the build with its 1,552 checks, packaged content, the lesson-context test, the update service and installer tests, the R worker quit lifecycle and `test.sh` (4,136; node 150 of 150) were run again and passed.
- Review: three independent reviewers before the commit (the release scripts; the match with Windows 5.3.11 apart from the administrator policy; the statements in the signing instructions, the commit text and the release notes). No defect was found in the product. Their corrections are in `SIGNING.md`, `Scripts/package-release.sh`, `Learn/README.md` and the release kit. Two matters are left for later, neither new in behaviour that this release changes on purpose: the saved learning record grows by about 310 KB for each whole-bank practice attempt and cannot be saved beyond 10,000,000 bytes (a shared design, about 207 KB on Windows), and `Tests/test_learning_examples.py` covers only the first twelve lessons.

## Release follow-ups from Mac 1.1.3 — 16 November 2026

- Every account can read the whole app. `build.sh` took `Contents/Resources/content-build-input.json` from a `mktemp` file, so 1.1.2 and 1.1.3 shipped it readable by its owner alone (mode 0600): for any other account on the Mac a signature check of the app failed with "Permission denied". The file is now installed 0644, and `Scripts/check-app-bundle.py` ends every build and begins every packaging by refusing an app with a file not readable by all, a folder not open to all, anything group- or other-writable, a set-user bit, a symbolic or hard link (the in-app installer refuses those in an update), or a separate `.pdb`. `Tests/test_app_bundle_check.py` (34 cases, in CI) shows each rule refusing its fault; run on the released 1.1.3 app the check names that file.
- Install Now is offered only to an account that can exchange the app (`UpdateInstaller.accountMayExchange`): it must be able to change the folder the app is in and the app's own folder. The exchange moves the app into the staging folder beside it, and macOS refuses that move for an account that cannot write to the app's folder, such as an administrator using a copy another account put in Applications. Until now those accounts were stopped earlier, by the unreadable file; with the file readable they would have been offered an Install Now that fails after the download. They are shown View Update, as before. The installer test makes an app folder it may not change and shows both the rule and the refused exchange, which leaves the app as it was.
- A release no longer names the build Mac's folders or account. Swift and C++ are compiled with their paths mapped to the repository (`-file-prefix-map`, `-ffile-prefix-map`; Release only, Debug keeps full paths for the debugger), with the Swift module cache left under its own path so that the dSYM keeps the Apple frameworks' types; once a binary's dSYM is stored its linker debug map is stripped (`strip -S`; the UUID, and so the match with the dSYM, is unchanged); the relocation map dsymutil writes keeps the binary's name only; the engine assembly carries its symbols embedded with mapped source names, as the Windows project does (`DebugType` embedded, `PathMap`; Source Link is off because it wrote the folders back), so stack traces keep their line numbers and no separate `.pdb` is in the app (1.1.3 shipped `StatsDirect.Headless.pdb` and a package's `NPOI.Core.pdb`). The check script searches the app and the build's symbols for the repository's path, the build area and the build account's home folder, in five encodings and inside embedded symbols. On the released 1.1.3 app it names seven files of ours; on this build none. The app's dSYM holds the same 56 units as 1.1.3's (which held eleven of them twice). Other vendors' files that name their own build machines (the .NET runtime, MathJax) are not ours to change.
- The symbols ZIP is packed like the application ZIP (`ditto --norsrc --noextattr`): the 1.1.2 and 1.1.3 symbols ZIPs each carried 36 AppleDouble entries. `Scripts/package-release.sh` checks both ZIPs for such entries and refuses a symbols folder that holds anything but this build's dSYM bundles.
- The saved learning record is written compactly, as Windows writes it (`LearningRecordFile`): indented, the same record took about a third more room, so the 10,000,000-byte limit both platforms share came sooner on a Mac. Existing files open as before. Export and the review e-mail now measure the same compact form, so a record that can be saved can be exported, and a refusal says "The learning record is too large to export." instead of doing nothing. Not changed here, because it is the shared Learning source's design: every practice attempt that is started is kept with its own copy of the question snapshots and of the content publication (about 244 KB for a whole-bank attempt), so the limit is reached after about 40 such attempts. The Windows session has the measurements.
- The tutor is given every bundled lesson whole. The curated record's limit is 9,000 characters (was 6,500), so no lesson loses its embedded practice question or teaching prompts: at 6,500, 17 of the 37 lessons were shortened, where Windows (limit 10,000) drops neither. `LearnHost` reserves room for the learner's own text, the workspace summary and the method catalogue, and never gives a lesson less than 6,500, so the reference context still fits the 32,000 characters at which it is cut; course-pack excerpts take what is left under the same sum (15,840 characters today, where the fixed figure was 15,500), after the lesson, as on Windows. The lesson-context test checks all 37 lessons whole, the shortening order at the two smaller allowances, and the sums with the real method catalogue.
- The fixture tutor's check of a long lesson had never run: the Learning page puts `[Lesson context: …]` before the learner's words, and the fixture looked for its mark at the start of the message. It now finds the mark, checks the whole lesson and the complete method catalogue, has a second case in which long learner text forces the shortened lesson, and names the check it ran in its reply, which the provider-learning driver requires.
- `Tests/test_learning_examples.py` checks the "Try in StatsDirect" example of every lesson that names an analysis: 22 of the 37 (it covered the first 12), each against the figures the lesson states and, where base R computes the same quantity, against R. A lesson whose example has no check fails the test. It now runs in `test.sh`, and so in CI.
- Not here: the Window menu. Codex's branch `codex/native-window-menu` makes it the Mac's own Window menu.
- Checks on this tree (engine v5.3.11, SDK 10.0.403, offline content): a clean Release build with its 1,552 distribution regression checks and the new bundle check; packaging, with both ZIPs unpacked and compared with the build; the committed bundles rebuilt to the same bytes; packaged content; the five content-import checks; lesson context; update service (7 groups) and installer (6); the R worker's quit lifecycle, signing policy and integration; `test.sh` (4,159 PASS lines, 23 of them the lesson examples; 150 of 150 node tests; the engine's results file unchanged); the 21 Windows calculation suites; and the app-driving suites: update host, records, notebook import, script AI, report export (96), Mac parity, unified toolbar, Learning workspace, provider learning (8), Learning recovery, R console integration (140), paired and follow-on workflows, report AI and beta feedback (111).
- Review: two independent reviewers (build and packaging; app code and tests), then a second pass by two more on the corrections. The first pass found twelve points, among them the lost framework types in the dSYM, the export limit left on the indented form, gaps in the new check script and the fixture check that never ran; all are corrected above. The second pass confirmed them and asked for further tests, which are in.

## Engine pinned to Windows v5.3.12 — 17 November 2026

- The shared engine moves from v5.3.11 (`8cf76604`) to the Windows tag v5.3.12 = `c9c193db`, the engine of Mac 1.1.4. `import_upstream.py` regenerated provenance for the same 879 files, of which one changed: `StatsDirectUI.csproj`, which carries the version and now switches Source Link off; it is not compiled into the Mac's engine. No calculation, recipe, reference script, report editor, menu or notebook source changed between the two tags.
- The shared Learning source moves from learning-v1.1.2 (`e3cfcf7e`) to learning-v1.1.3 (`6594ff4b`), the source Windows 5.3.12 ships. The saved learning record now keeps each distinct practice question and each distinct content publication once (`sharedContent`), with every attempt referring to them, where each started attempt used to carry its own copy (about a quarter of a megabyte for a whole-bank attempt). In memory, and so for the tutor, the review record and the exports, nothing changes; a record in the earlier form opens as before; a page older than this source refuses a record in the new form without overwriting it. An attempt ended early is exported with the questions that were answered. The Mac host needed no change: it carries the record as it comes and reads only `schemaVersion`, `rContexts`, `quiz.mode`, `quiz.completedAt`, `conversation`, `lesson`, `training` and `diagnostics`. The provider-learning driver now checks the file on disk after a practice attempt: the saved form, the host's own copy equal to it, and the same after a restore and later saves.
- Each practice attempt on the Mac carried a 36,632-character record of the publication, because `Learn/bank.mjs` copied the publisher's whole manifest into it, with its lists of 98 reviewed items and 47 review notes (Windows records none). Nothing reads those lists there, every exported attempt repeated them, and they made the shared source's new export test fail on the Mac. The record now names the publication exactly (repository, commit, the manifests' hashes, bank version, counts, the outcome of the review gate and the two item counts) in 1,633 characters; the lists stay in the manifest those hashes identify. Records saved with the longer form open and export as before.
- Help publication `d05f868b` (statisticalhelp master, the one Windows 5.3.12 ships): the Script AI page gains the administrator AI policy text and the kappa page its example; 878 help files, the course unchanged (37 lessons, 108 questions, the same bank). The policy text describes Windows policy (registry values); by Iain's decision of 15 November 2026 the Mac has no such policy, and the page does not say it has.
- The content importers leave the modes a clone has. `git archive` marks files group-writable and `mkstemp` makes the manifest private, so a working tree straight after an import held 0664 help files and a 0600 `Content/help-manifest.json`; an app built from it failed the bundle check added on 16 November (a fresh clone, which releases are built from, never had them). `Scripts/import-desktop-help.py` and `Scripts/prepare-content-build.py` now write 0644 and 0755, with a check in the import test.
- Wording: Windows 5.3.12 took the Mac's StatsDirect AI sign-in sentences and the repeat-analysis wording word for word, so no Mac text changes. Kept apart on purpose: "this Mac" against "this PC", and the policy-restricted variants, which exist on Windows only.
- Mac version 1.1.4.
- Checks, run on exactly this tree's content before the commit (the branch's tree equals the tested one; engine at the tag's commit, SDK 10.0.403, offline content): a clean Release build with its 1,552 distribution regression checks and the bundle check; packaging, both ZIPs unpacked and compared with the build; the committed bundles rebuilt to the same bytes; packaged content; the five content-import checks; lesson context; update service (7 groups) and installer (6); the R worker's quit lifecycle, signing policy and integration; `test.sh` (4,159 PASS lines; 154 of 154 node tests, which include the shared source's own; the engine's results file unchanged); the 21 Windows calculation suites; and the app-driving suites: update host, records, notebook import, script AI (65), report export (96), Mac parity (21), unified toolbar (25), Learning workspace, provider learning (9, with the saved-form check), Learning recovery, R console integration (140), paired (37) and follow-on (104) workflows, report AI (59) and beta feedback (112). None failed. The release kit's candidate build (fresh clone, package, packaged-engine tests) was rehearsed on the same content with the engine at Windows main before the tag.

## Shared Learning learning-v1.1.4: the record export — 17 November 2026

- The shared Learning source moves from learning-v1.1.3 (`6594ff4b`) to learning-v1.1.4 (`0397dbae`, statisticalhelp pull request 12), the source Windows 5.3.13 is to ship. Only `portfolio.mjs`, `record-html.mjs` and the shared tests changed there; host contract 1, the saved record and both schema versions are unchanged, and no Mac source changes. The rebuilt `Content/Learn/app.js` is the only content change. The engine pin and the Mac version do not move here.
- The exported learning record gave every attempt its own copy of every question and of the publication, and the text and the formatted record (HTML, PDF, Word) printed stem, options and feedback under every attempt, so about 43 completed whole-bank attempts reached the 10,000,000 export limit. A question and a publication are now given in full the first time that exact content appears in the exported record and referred to afterwards (`{id, sameAsAttempt: n}` and `{sameAsAttempt: n}`); the learner's answer, key, confidence, assistance, reasoning and reflection are still given every time. The withheld form of an unfinished independent practice never equals a full one, so no key is reached through a reference. A record in which nothing repeats is exported exactly as before.
- A record that refers back numbers its attempts ("Attempt 3", with the start time in the formatted heading), heads every question with its id and version as well as its topic in the formatted record, as the text already did, says "Question, options and feedback as in attempt 1.", and carries a top-level `repeatedContent` sentence that explains the references. These came from the Mac review of the design: the formatted record printed no start time for an attempt, and in the Mac bank 7 topics head 2 to 4 questions each, so a repeated question could not have been matched to its full form.
- Measured with the Mac bank (108 questions in a whole-bank attempt): one attempt is 231,445 bytes of record, 94,269 of text and 87,437 of HTML, as before; each further attempt adds 27,729, 26,027 and 24,292. The record reaches its limit first, at about 353 attempts.
- Checks on this tree's content (engine v5.3.12, SDK 10.0.403, offline content): `Learn/import_upstream.py --verify` on the tagged pin; the shared and Mac Learning node tests (44); a Release build; `test.sh` (156 node tests); learning workspace (6 checks), provider learning (9) and learning recovery (5). Not covered: no Mac suite drives the Learning export through the app (save panel, PDF, Word, email); the host code for it is unchanged and never reads inside the record.

## Engine pinned to Windows v5.3.13 — 17 November 2026

- The shared engine moves from v5.3.12 (`c9c193db`) to the Windows tag v5.3.13 = `04f29750`, the engine of Mac 1.1.5. `import_upstream.py` regenerated provenance for the same 879 files, of which one changed: `StatsDirectUI.csproj`, which carries the version; it is not compiled into the Mac's engine. No calculation, recipe, reference script, report editor, menu, help or notebook source changed (the notebook provenance moves its commit only). Windows 5.3.13 differs from 5.3.12 by its Learning pin (learning-v1.1.4, which the Mac took in the entry above), its rebuilt Learning bundle, the version and the changelog.
- The row of menu buttons inside the window has gone (`503e9f3d`, pull request 16). It repeated the macOS menu bar; the document tabs now sit at the top of the window. The macOS menus, their keyboard shortcuts and the document toolbars are unchanged, and the status line is still hidden on the Learning tab. The script-ai and provider-learning drivers check the nine native menus (Window before Help), Command-W on Close Document, that the top row of the window holds the document tabs and no menu buttons, and the tab and status layout. A comment in `Sources/DocumentOpening.swift` that described the removed row is corrected here.
- Mac version 1.1.5.
- Checks on this tree's content (engine at the tag's commit, SDK 10.0.403, offline content): the engine provenance check (879 files); the committed bundles rebuilt to the same bytes; a clean Release build with its distribution regression checks and the bundle check; packaging, both ZIPs unpacked and compared with the build; packaged content; the content-import checks; lesson context; update service (7 groups) and installer (6); the R worker's quit lifecycle (6), signing (48) and integration (48); `test.sh` (156 node tests, no change to the engine results file); the 21 upstream suites; and, driving the app: update host (11), records (16), notebook import (5), learning workspace (6), beta privacy (6), script AI (68), Mac parity (21), paired workflow (37), analysis workflow (47), help pane (239) and beta (112). Before the pin, on the same sources: unified toolbar (25), provider learning (9), learning recovery (5), report export (96), calculator pane (64), grid selection (18), follow-on workflow (104), report AI (59) and R console integration (140).

## Script AI: Copy R code beside Open R code — 19 November 2026

- The Script AI pane gains **Copy R code**, to the left of **Open R code** under the conversation, as the Windows pane has had since 5.2 (`ba61512c`). The Mac port of 13 October brought over only Open R code, though the shared help page (`basics/script_ai.htm`) describes both. It copies what Windows copies: the completed R blocks of the latest reply alone, a blank line between them, to at most 100,000 UTF-16 units; no prose, no source snapshot and no earlier reply.
- One difference is kept: both buttons are unavailable while the latest reply has no completed R block, the Mac's existing rule for Open R code. Windows leaves them enabled and says "The last reply contains no R code block."; the Mac says the same only if the action is reached regardless.
- `ConversationRScript.blocks` now drops the opening fence's indent (up to three spaces) from each line of a block, as Windows' `CompletedCodeBlocks.Read` does, so code fenced under a numbered step is copied, and opened by Open R code, without that indent. A review of this change against the Windows source found the difference. Not changed: Windows also takes the first word of a fence's info string as its language (a fence opened as `r echo=FALSE`), which the Mac's parser and the conversation page both leave as not R.
- Checks: the conversation-r driver (17, 1 new: the indent); the script-ai driver (72, 4 new): the two buttons share one row under the conversation in the minimum docked window; after a two-block reply the clipboard holds exactly the two blocks with a blank line between; after a follow-up it holds the follow-up's block only; with no R code the button is unavailable and the clipboard is left alone. The driver puts the clipboard back as it found it. A clean build with its bundle check passed before the review's two corrections; every suite runs in CI.

## Mac 1.1.6: worksheet toolbar, Analyse outline and method help — 20 November 2026

- Mac version 1.1.6. The engine stays at the Windows tag v5.3.13 = `04f29750`, the newest Windows tag on this date, and Learning at learning-v1.1.4; no pin moves and the Windows installers are unchanged.
- It carries Copy R code in the Script AI pane (the entry above, pull request 18) and Codex's three worksheet commits (pull request 19). `79920ecb` adds **Analyse**, **Worksheet help** and **Open selected data in R** to the worksheet toolbar and moves **Add 100 rows** and **Add column** into More. `3a9ba271` makes Analyse a searchable, collapsible outline of the native Analysis, Data and Graphics menus that remembers its expanded branches; a command chosen there opens with the worksheet selection, as it does from the menu. `df9df878` ranks an exact match first, shows the menu path beside names that occur twice, adds **Analysis → Search Worksheet Commands…** (⇧⌘A), Help keywords, reviewed suggestions for paired designs and **Search Help**, and gives the analysis forms the shared **?** button with a Method help tooltip and accessibility label. Open selected data in R opens an editable script and runs nothing; a selection whose script would pass 8 MiB is refused with a pointer to File → Export.
- Checks. Codex reports, on its Mac, the unified-toolbar driver and the 92 grid tests passing (Paired t opening with the exact worksheet selection, both paired searches, the Help dock hand-over, the Method help topics for Sign and R × C, a generated script run in R on a 10,000 × 10 selection) and the bundles rebuilt byte for byte. On this Mac at `df9df878`: a clean build with its bundle check, the grid bundle rebuilt to the committed bytes, and the 92 grid tests. These three commits were not reviewed separately, at Iain's word (an interface change); every suite runs in CI on this tree.

## Shared Learning learning-v1.1.5: the first word of a fence names its language — 20 November 2026

- The Learning pin moves from learning-v1.1.4 (`0397dbae`) to the tag learning-v1.1.5 = `d72815cb` (statisticalhelp pull request 13). One file of the package changes, `Learning/rich-text.mjs`, with its test: a fenced block is R when the first word of its info string is `r` or `rscript`, whatever follows (`r echo=FALSE`, `R title="…"`), so the conversation page and the Learning page give such a block its R label and **Open in R**. `import_upstream.py --write` recorded the 29 files (host contract 1); the rebuilt bundles change `Content/AI/conversation.js` and `Content/Learn/app.js` and nothing else.
- The native parser follows in the same pull request (`ff2513ef`, Codex): `ConversationRScript.blocks` takes the first word of the info string as the language, as Windows' `CompletedCodeBlocks.Read` does, and a backtick fence is not opened by a line whose info string holds a backtick. The page and the parser choose the block to open by its place among the R blocks, so the two changes ship together. This closes the difference left open in the entry of 19 November.
- Unchanged: **Copy R code** and **Open R code** stay unavailable while the latest reply has no completed R block.
- Checks with the pin in place, on this Mac: `import_upstream.py --verify`; the three bundles rebuilt with each folder's dependencies installed from its lockfile; a clean build with its bundle check; the 48 shared and Mac Learning tests; the conversation-r driver (35 passes: the first language word, other languages and invalid backtick info excluded, mixed metadata with list indents, a fence not closed by the other fence character). The script-ai driver holds the three new checks for a reply with `r echo=FALSE`, Python and plain `r` blocks in that order (two Open in R controls, the second opening the last block as an editable script that is not run). It drives the app and this Mac's screen was locked, so it was not run here before this entry; Codex reports its 75 checks passing, and it runs in CI.

## Mac 1.1.7 — 20 November 2026

- Mac version 1.1.7. It carries the entry above: the Learning pin learning-v1.1.5 and the native parser's first-word rule for a fence's language, together. The engine stays at the Windows tag v5.3.13 = `04f29750`; the Windows installers are unchanged.
- After the entry above was written the screen of this Mac was unlocked and the script-ai driver was run on the pinned tree (`120bbc69`): 75 passes, none failing. With a reply holding `r echo=FALSE`, Python and plain `r` blocks in that order there are exactly two Open in R controls; the second click reaches the native host and selects the third fenced block, keeping the first R block as context and leaving the Python out; the script opens editable and nothing is run. Copy R code is unavailable, and the clipboard untouched, when the latest reply has no R code.
- The Windows session compared its reader (`CompletedCodeBlocks.cs`) with this parser rule by rule: the same, except that Windows does not yet accept a backtick in the label of a tilde fence, which it will correct when it adopts the tag. Four rare cases remain, on both platforms and untouched here, in which the page and a line reader count blocks differently: a fence indented four or more spaces inside a list item, a fence inside a block quote, a closing fence followed by a tab, and a closing line of three backticks followed by a tilde.

## Code blocks: one reader for the page and both apps (shared Learning learning-v1.1.6) — 20 November 2026

- The fault, present since the conversation page gained its block buttons: the page (marked) and the app's own reader could read a reply's code blocks differently, and a click on a block's own button then failed without a word. A block with a Tab-indented line (the page shows each leading tab as four spaces), or a block of several lines fenced under a list step, was not copied by its **Copy** button although the page said "Copied". A block fenced four or more spaces under a numbered step, or inside a quotation, was not read at all: **Open in R** on it went by position to another block or reported none, and **Copy R code** and **Open R code** left it out. The Windows session confirmed the same fault by running 5.3.13.
- The Learning pin moves from learning-v1.1.5 to the tag learning-v1.1.6 = `f5954e96` (statisticalhelp pull request 14, written by the Windows session; three corrections came from this one after running the page on twelve layouts). The package gains the reference reader and matcher `Learning/code-blocks.mjs`, 37 example replies and 9 clicks in `Learning/code-block-examples.json` (six of them recorded differences between the page and any line reader), "Copied" shown only when the host's copy callback does not report a failure, and an optional `code` field on `openRCode`. The host contract number stays 1. `import_upstream.py --write` recorded 32 files; the rebuilt bundles change `Content/AI/conversation.js` and `Content/Learn/app.js`.
- `ConversationRScript.readBlocks` mirrors the reference line for line, on UTF-16 units: leading tabs expanded as the page does; an opening fence after any block-quote markers and any indent, or on a list marker's own line; a line loses the opener's quote markers and its indent only when it begins with at least that many spaces; a closing fence is the opener's own fence, any further backticks or tildes and then only spaces, indented at most three more than the opener; a block with no closing fence is not returned. Each block carries the text as the page shows it, used to match a click, and the reply's own text with its tabs, which is what is opened or copied. `findBlock` takes the block at the page's position when its shown text is the text clicked, otherwise the first block with that text, otherwise none.
- Script AI pane: **Open in R** and **Copy** on a block send the block's text; the pane opens or copies its own reading of that block and never another. With no match it says "StatsDirect could not match that code block to the saved reply. Select the code in the conversation and copy it instead." Copy answers the page through a reply-style message handler, so the page says "Copied" only when something was copied. Learning tutor: **Open in R** uses the same check when the page sends the text, as it does from learning-v1.1.6; its Copy is unchanged. **Copy R code** and **Open R code** under the conversation use the same reader, so they now include a block under a numbered step or in a quotation.
- The check of 19 November for a block under a list item now expects a line indented less than its fence to stay as the page shows it; it used to lose its spaces.
- Checks on this Mac with the tagged pin: `import_upstream.py --verify`; the bundles rebuilt to the same bytes as with the branch commit that was tested first (the tag's tree equals it); a clean build with its bundle check; 55 shared and Mac Learning tests; the conversation-r driver (38: the reader returns the examples' blocks for all 37 replies, all 9 clicks match, the Tab case). The script-ai driver has four new checks: Copy on a block with a Tab-indented line copies the reply's text with its tab and the page says "Copied"; Copy on a block in another language; Open in R on a block fenced four spaces under a numbered step; Copy and Open in R on a block with no closing fence copy and open nothing, say so, and the page does not say "Copied". That driver drives the app, and this Mac's screen was locked when the branch was pushed, so it had not been run here; it runs in CI on the pull request.

## Engine pinned to Windows v5.3.14: Mac 1.1.8 — 20 November 2026

- The shared engine moves from v5.3.13 (`04f29750`) to the Windows tag v5.3.14 = `4ffceaeb` (tag object `76eb7a36`), the engine of Mac 1.1.8. `import_upstream.py` regenerated provenance for the same 879 files, of which one changed: `StatsDirectUI.csproj`, which carries the version; it is not compiled into the Mac's engine. No calculation, recipe, reference script, report editor, menu, help or notebook source changed (the notebook provenance moves its commit only). Windows 5.3.14 differs from 5.3.13 by its own side of the code block fix (its reader, the click matching, the notice), its Learning pin (learning-v1.1.6, which the Mac took in the entry above), the version and the changelog.
- Mac version 1.1.8. It pairs with Windows 5.3.14: both carry the fix of the entry above, on learning-v1.1.6.
- The script-ai driver, which the entry above could not report, was run on this Mac at 12:27 UTC once its screen was unlocked, on the tree of that entry (`34beb13e`): 80 passes, none failing. Its new checks: Copy on a block with a Tab-indented line copies the reply's own text, tab included, and the page then says "Copied"; Copy on a block in another language copies that block; Open in R on a block fenced four spaces under a numbered step opens that block for review and runs nothing; Copy and Open in R on a block with no closing fence copy and open nothing, say so, and the page does not say "Copied". CI passed on that commit too (run 44728978265).
- Checks on this tree's content. It was rehearsed against the same Windows commit before the tag was published, and the tree made from the tag is identical: the engine provenance check (879 files); a clean build with its 1,552 distribution regression checks and the bundle check; `test.sh` (4,159 passes; 180 node tests); the 55 shared and Mac Learning tests; the conversation-r driver (38). Every suite runs in CI on this commit.


## Mac 1.1.9 — 21 November 2026

- Mac version 1.1.9. It pairs with Windows 5.3.16: worksheet data sent to R from the worksheet toolbar, into StatsDirect's own R session (R) or into RStudio or R.app (R+), by the rules shared with Windows (`WorksheetR/RULES.md` with amendments 1 to 3 and its 60 examples, at learning-v1.1.10 = `dd06685d`). The engine stays at the Windows tag v5.3.14 = `4ffceaeb`: in the files the Mac compiles, v5.3.16 differs only in Windows' own R launcher.
- It carries pull requests 23 and 24 (main `3ff4a041`). Beside the import itself: array, spill and data-table results are read-only and are refused for R, the analyses and R data while they are out of date or were never saved; an edited workbook that holds formulas is saved with its formulas and without their results, which Excel recalculates, where ClosedXML's own results used to be saved as Excel's; a save with nothing edited copies the workbook as opened; the private copy and every saved workbook keep who may read them, and a save's intermediate files stay in a folder only the owner can open; R+ scripts are published without replacing a file, on any disk, and their leftovers are removed.
- Checks on this content: CI run 44954166536 passed all 44 steps on `1ef69e13`, whose tree is that of main `3ff4a041`. On the same tree, on this Mac: 132 grid tests; the worksheet R rules in R (43) and the shared and Mac examples through real workbooks, the loader, the grid, the prompt, the script and R (102 cases, 326 checks); the Excel suites, with the Save As, insert and permission cases; R+ delivery (119); the script (59) and prompt (27) checks; and report export on an app built from it (96). On FAT and exFAT disk images, workbook saves and R+ saves land where they should and a failed R+ write leaves nothing.
- Not tested: a workbook saved to a network share (SMB or NFS), where a save now fails if the access list of its staging folder cannot be cleared; R.app and RStudio themselves, which the R+ checks stand in for with Rscript; and a workbook saved by Excel itself in the new Save As cases, whose workbooks are written by openpyxl with Excel's results put in.


## Mac 1.1.10 — 22 November 2026

- Mac version 1.1.10. It is 1.1.9 with one correction: the prompt that R and R+ open from the worksheet toolbar ("Open in StatsDirect R" and "Open in R or RStudio") now shows its options whole. Everything else is as the 1.1.9 entry above says: it pairs with Windows 5.3.16, with the engine at the Windows tag v5.3.14 = `4ffceaeb` and Learning at learning-v1.1.10 = `dd06685d`.
- 1.1.9 was a pre-release only. It was signed, notarised and published as a pre-release on 22 November 2026 (tag v1.1.9 = `891e6b01`) and was never the current release: the click-through of the signed app found the prompt 260 points wide over options 540 points wide, on macOS 27.2.1. The radio buttons, the tick boxes and the start of every label were out of view, and "No data" could not be seen at all. The import itself worked.
- The cause: the alert was given its options without a size, and an alert takes its width from the size its options have at that moment. `Sources/WorksheetRImportPrompt.swift` now gives them their size first (`104a8eec`). The prompt driver has a new check, that the alert is wide enough to hold its options: it fails on the 1.1.9 source and passes with the change (28 checks).
- Checks on the change, on this Mac: the prompt driver; `./build.sh`; the unified toolbar suite on the built app (174 PASS lines); and the R prompt looked at on screen in the built app, every option whole (R+ opens the same prompt under its own title). CI runs the driver on macOS 15.
- Why no test found it before: the prompt driver builds the prompt without showing it and checked its labels and states, not its size, and the toolbar suite reads the controls' states, not where they are. From this release on, the click-through of a signed app opens each new piece of interface on screen.
- Not tested: the prompt on macOS 14 and 26; and what the 1.1.9 entry lists.


## Mac 1.1.11 — 24 November 2026

- Mac version 1.1.11. It pairs with Windows 5.3.19: **Learn** and read-only **AI Assist** on the worksheet toolbar, AI Assist following the workbook in front with its own conversation, draft and sharing confirmation for each workbook, **Run in this R session** in Script AI, and **Add output to report** for R run from an AI Assist suggestion. It also carries what was waiting on the release branch: an empty worksheet opens R and R+ without the import prompt (`1538e45f`), and the toolbar suite checks that the R and R+ prompts show their options whole (`3d156b98`). It is built on main `9ab4c633`, the merge of pull request 27, whose tree is that of `351e82ae`; this release adds only the version and this entry.
- Pins. The engine stays at the Windows tag v5.3.14 = `4ffceaeb`: v5.3.17 to v5.3.19 change no file the Mac compiles (the Windows updater, a Windows-only script fix and the Windows side of this work). Learning is at learning-v1.1.11 = `27bb0388`, which changes the wording of the shared worksheet R rules only. Windows keeps its own AI pane page, so no new Learning tag was needed.
- Help. The Mac imports help publication `b7016a5a` (statisticalhelp pull request 23, master `885bb244`): the new topic *Worksheet Learn and AI Assist* and the Learning, Script AI and Worksheet topics, 405 topics with no build warnings; the tutor course is unchanged (37 lessons, 108 questions). The publication was made on a Mac with the Help Editor's command-line builder compiled from the Help source `9047c88b`, not with the editor on Windows. As a check, the same builder compiled at `286f2368` rebuilt that Windows-made publication on the Mac with all 874 content files identical byte for byte. The imported Desktop Help is the published one byte for byte (879 files). The importer now reads a publication timestamp with any fraction the publisher writes (`386d41ae`): this one has five digits, which Python 3.9 refused.
- What AI Assist may read and send. Sharing is off for each workbook until its own tick and confirmation; an approval cannot reach another file, because every Open makes a new document and the approval is kept for that document. With sharing off, a question goes alone with the packaged Method Selection guide and the list of enabled methods: no workbook, no data tools and no earlier messages, and the pane says to include the full question each time. With sharing on, the assistant reads only the confirmed workbook, in bounded reads. A reply in progress keeps its workbook while another is brought to the front; Stop, or closing the pane, ends the reply and its reading. Choosing a method shows the method, its menu path, the worksheet, the selection and the report; Continue re-reads the sheet, the exact selection, the data revision and the report destination and opens the usual analysis only if none has changed, once. Output columns of an analysis opened this way go to a new worksheet, so AI Assist never writes to the source workbook. The Mac's managed AI-off setting disables all of it. Not on the Mac, as the entry of 15 November records: the Windows administrator sharing levels.
- Run in this R session runs the chosen block, or the reply's R blocks in order, in the R session the reply was written for, with the fixed worksheet values the assistant read for the conversation and nothing else: not the shared script and not earlier suggestions. It is refused while R is busy, for a stopped reply, and after the session has been restarted. The script editor's text is left as it is. Report AI, AI Assist and the Rscript fallback keep Open in R, which runs nothing until Run is chosen.
- Review. Codex wrote the change (`b1a95bee`). It was reviewed in a separate checkout with the suites below, and four findings were corrected in `fe5a56f3`: an existing R console check counted the new button, which is hidden in an ordinary console, so the full R console suite failed; closing AI Assist left a reply running; the confirmation sat below the conversation and showed no menu path; and question-only mode did not say that earlier messages are not sent. Two workbooks of the same name are now told apart by folder.
- Checks. CI run 45473884957 passed on `351e82ae` (44 steps, macOS 15), whose tree is this release's apart from the version and this entry. On a fresh clone of the same commit, on this Mac (macOS 27.2.1): a clean build with its 1,552 distribution regression checks; the committed bundles against their sources; 132 grid tests; the worksheet AI driver with two real workbooks and a stand-in AI server (27), in which a read of the other workbook is refused in both directions; Script AI with the Rscript fallback (80); Report AI (59); the sharing tests; the analysis workflow with the stale-confirmation cases (60); conversation R (43); the full R console suite with real R, including Run in this R session and two real charts with the same internal names added to a report and kept apart (152); the R pane (16); the unified toolbar (181); and the Help pane on the imported Help (239). The content checks pass: the five import tests, `check-content-imports` and the offline content check.
- Looked at on screen, in a build of `b1a95bee`: Learn and AI on the toolbar, the AI Assist pane whole, the sharing tick and its confirmation, Choose a method and the confirmation with Continue and Cancel. Nothing was typed in the question box and nothing was sent.
- A first build of this version (main `2137a793`) was signed and notarised on 25 November 2026 and walked through before anything was published. On screen in the signed app: Learn; AI Assist as `fe5a56f3` arranged it, with the folder shown for two workbooks of the same name; the sharing tick and a typed draft staying with their workbook; the confirmation above the conversation with its menu path; Continue opening the usual Paired t form, whose result matched the help example in a new report; the R and R+ prompts whole on a populated worksheet and absent on an empty one.
- Then, on Iain's word, the same signed app was tried with the real AI service, using only the bundled example workbook: five questions, one sharing the workbook. A question-only reply, its folded R code, Open in R, Run and Add output to report; a method suggested by a reply and its confirmation; a shared-workbook reply whose R paired t test agreed with StatsDirect's own (t = 4.9258, p = 0.001156); the pane staying with its workbook while a reply arrived and following the other workbook afterwards; Stop; and Run in this R session, which printed 42 from `print(x + 2)` after `x <- 40` in the same console.
- That trial found one defect, corrected in this release before publication: one reply ended a sentence with `[[method:TPaired]]`, which was shown as text and offered no method. A marker was recognised only on a line of its own, as the instructions ask and as the stand-in server always writes it. Markers are now read wherever they stand outside fenced code, also in a list item or in backticks, and taken out of what is shown; code keeps its text (`Sources/WorksheetAIMarkers.swift`). The worksheet AI driver has ten cases for the reader and a stand-in reply with markers after a sentence, in backticks and inside code (29 checks; the new ones fail under the old rule). The first signed build was never published.
- Not tested: macOS 14 and 26; the Add output to report button of the Rscript fallback on screen; RStudio (R.app was started by R+ from an empty worksheet); and what the 1.1.9 entry lists.

## AI Assist: Windows pull request 40 without the distribution cards — 27 November 2026

- An empty workbook shows "This workbook is empty." with **Open example workbook**, which opens `test.xlsx` as Help ▸ Example workbook does, and **Workbook help**. A workbook with data shows **Help me choose a method**, which sends "Help me choose a statistical method.", beside **Choose a method**. **Choose a method** keeps its Mac label: the shared Help (statisticalhelp pull request 24) keeps the Mac text, and the Windows label "Browse methods" waits for the Mac Help to be reconciled with Mac Codex.
- Clarifying card:
  - With the workbook shared and holding data, the assistant can ask for the goal, the outcome scale or the study design through the local tool `statsdirect_clarify_worksheet_analysis`. The question appears under its reply with the Windows answers, and choosing one sends its sentence with the conversation.
  - A click is accepted only while the live grid has the selection, workbook revision and sheet revision the card was drawn for. The selection is compared exactly, with whole rows and columns as compact slices: rows 2, 3, 6 and 2, 4, 6 differ although both read "2:6 (some rows)". The comparison includes the "First row has column names" setting, whose toggle advances no revision.
  - A click that arrives before the page reports a new selection, or after a change its short caption does not show, is refused, and the card is drawn again. Keyboard focus on an answer stays on it when the card is drawn again.
  - Question-only mode does not offer the tool: it sends no earlier messages, so an answer would arrive without its question.
- A label under the workbook name follows the selection, for example "Selection: Parametric!A2:B5" or "Current cell: Parametric!B3". The grid page reports it once the selection settles, without marking the workbook as edited.
- **Data used** under each reply lists the bounded reads whose results were sent: workbook, sheet and ranges. Row-1 headings sent as column titles are listed as their own "(headings)" range, and "(part of the worksheet’s used range)" marks a partial read. Which headings travelled comes from the read itself, which records the row-1 cells that hold text: a real heading that reads "Column C" is listed, and a blank one, sent only as the stand-in "Column C", is not. A reply that read nothing says "General guidance · No worksheet cells read for this reply".
- A read joins Data used and the reply's R data only after ChatGPTTutor's writer has written its result to the pipe, as Windows pull request 44 does. A result refused as larger than 200,000 bytes, held back because Stop came first, or whose queued write fails, adds neither.
  - A reply does not return while such a write is still queued: up to 5 seconds, then the connection is closed. A Stop that races a write therefore still lists a read that went out.
  - The tutor's pipe is set not to raise SIGPIPE, so a write after the runtime has stopped reading fails and closes the connection instead of ending the app.
  - A reply that stops or fails after a sent read keeps its receipt, as "[Reply stopped before any text.]" or "[No reply was received.]".
  - A failed reply now keeps any partial text, as on Windows and in Script AI.
  - Receipts are stored beside the message text, never in it, and the provider receives only role and text.
- **Reply in progress…** shows beside **Stop** while a reply runs, and reads "Stopping…" after Stop until the reply has ended.
- With sharing confirmed, the overview now gives the workbook's structure only, as Windows `LearningInfo` does: sheets, extents, column letters and the selection, with the flag on a heading that looks like a person identifier. Headings therefore travel only through the bounded read, whose receipt lists them. Script AI, Report AI and Learning keep their overview. Question-only mode is unchanged.
- The worksheet instructions carry the Windows guidance on goal, scale, design, sample size and distribution, the rules on the current selection and on reading in each turn, the clarification tool, and a question-only paragraph.
- Not here: the distribution cards, which wait for the Windows 5.3.22 tag (with `Parametric.ShapiroWilkDiagnostics` and `PairedOutlierFence.cs`) and the re-pin. They cover paired and independent samples, Wilcoxon above 100 pairs (Windows pull request 41) and the size-calibrated fence (pull request 42). A scratch build of the engine at Windows `34f61c44` compiled once `R/WorksheetRLauncher.cs` was excluded, and its Shapiro–Wilk agreed with R 4.6.1 within 4 ulps for W and 6.7e-15 for P.
- Review. Mac Codex reviewed the first commit, `8dbb3a46`, and reproduced two faults in native runs, both corrected in the second commit:
  - a read refused as too large still reached Open in R;
  - a click on the card was accepted before the selection report arrived.

  Codex's boundary case is now a check: two cells of 20,000 backslashes pass the grid's 50,000-character limit but come to 240,284 bytes with their R code.
- Mac Codex then rechecked `46d612ac`, confirming the oversized read and the rectangular stale click, and found two narrower faults, corrected in the fourth commit:
  - the read was reported sent when its write was only queued;
  - sparse whole rows were compared only by their ends and count.
- Codex's recheck of `59dbac4e` found a real heading reading "Column A" left out of Data used, corrected in the sixth commit. It also suggested keeping the header-row setting in the click comparison, now done.
- Codex also suggested a race: shutdown might clear the write tracking before a successful write's callback, if the runtime exits at once after reading. A probe, kept beside the handover notes, did not reproduce it in 300 replies (150 at 1 KB, 150 at 190 KB): every result the runtime read was reported sent before its reply returned. So that code is unchanged.
- A further review of the first commit, by four reviewers with different concerns, added these corrections in the third commit:
  - Stop leaves the question in the composer, as on Windows.
  - A send that cannot start keeps the clarifying card.
  - An emptied workbook drops its card and its suggested methods.
  - "(headings)" lists only real row-1 headings, not the "Column C" stand-in sent for a blank one.
  - A new worksheet counts as empty while it loads.
  - Only the receipt the app adds under a reply is styled and read as one, so a reply's own HTML cannot pass for a receipt.
  - The instructions keep the Windows guards: ask only for non-confidential details, never ask for pasted data, and the per-method conditions.
  - The checks now read each reply's own receipt and cover a stop after streamed text.
- Checks on this Mac (macOS 27.2.1), in suites that compile this branch into a build of `54fc2954` (main with Codex's console page):
  - the worksheet AI driver with its stand-in AI server, 72 checks (29 before);
  - the tutor protocol suite: a valid result is reported sent; a stopped tool, an oversized result and a queued write that then fails are not; a Stop waits for a large result still being written;
  - the real-R console suite, 152 checks;
  - Script AI 80 and Report AI 59;
  - on the first commit: Mac parity 21, analysis workflow 60, unified toolbar 181 and grid selection 18;
  - 229 JavaScript tests, 7 of them new, for the selection label, the empty-workbook test, the exact click fingerprint and the heading cells; the total also includes the 2 console tests from pull request 30.
- Not tested: the real AI service; the narrow dock and VoiceOver on screen; macOS 14 and 26.

## Engine pinned to Windows v5.3.22 — 27 November 2026

- The shared engine moves from v5.3.14 (`4ffceaeb`) to the Windows tag v5.3.22 = `16b65e3d` (tag object `d0cf8571`), Latest on GitHub since 20:47 UTC. It carries the engine code of the AI Assist distribution cards (Windows pull requests 40 to 42), which the Mac adds in a later pull request: `Parametric.ShapiroWilkDiagnostics` and the size-calibrated box-plot fence `UI/PairedOutlierFence.cs`. The Mac does not use either yet.
- The engine host compiles `UI/PairedOutlierFence.cs` with the other named UI files, and `import_upstream.py` records it. The host also excludes `R/WorksheetRLauncher.cs`, which starts RGui for the Windows worksheet R import through `RController` and `RInstallation`; both are already excluded.
- Provenance now covers 881 files (879 before):
  - `Builtins/Parametric.cs` gains the internal helper; nothing that existed changes.
  - `R/Interactive/RScriptSession.cs` is Windows R console plumbing, compiled and unused on the Mac.
  - `R/RController.cs` is hashed and still excluded.
  - `StatsDirectUI.csproj` carries the version.
  - The two new files are hashed; only the fence file is compiled.
- No recipe, reference script, report editor, menu or notebook source changed; the notebook provenance moves its commit only. Learning is learning-v1.1.11 on both sides.
- Not in this pin:
  - the Help publication Windows 5.3.22 ships (statisticalhelp pull request 24); the Mac keeps `b7016a5a`, whose Mac sentences describe the Mac as it ships;
  - a new Mac version (it stays 1.1.11). Windows 5.3.23 is expected soon.
- Checks on this Mac. The pin was rehearsed against the release candidate `16b65e3d` in a separate checkout before the tag was published. The tree made from the tag is identical apart from git's index lines. On this tree:
  - the provenance check (881 files);
  - a clean build with its 1,552 distribution regression checks and the bundle check;
  - `test.sh` (4,159 passes; 229 node tests);
  - the 55 shared and Mac Learning tests.
- The app-driving suites were not run here; they run in CI on this commit.

## Mac 1.1.12 — 28 November 2026

- Mac version 1.1.12. It pairs with Windows 5.3.22. In AI Assist on the worksheet:
  - the study-design question;
  - the paired and independent interval decision cards (Windows pull requests 40 to 42), whose local check of the two selected columns uses the pinned engine;
  - the clarifying question's answers;
  - Windows' rule for another document in front.

  It also carries Windows 5.3.21's R console fixes (Mac pull request 30: output tails kept, chart focus) and the engine-independent part of Windows pull request 40 (Mac pull request 31). Its tree is pull request 33's head `e4a141f4` with the Help import, the version, this entry and the two test corrections below.
- Pins. The engine moves from the Windows tag v5.3.14 to v5.3.22 = `16b65e3d` (Mac pull request 32). Windows 5.3.23 changes only Windows' reading of numbers stored as text, in code the Mac does not compile, so the pin stays at v5.3.22. Learning stays at learning-v1.1.11 = `27bb0388`.
- Help. The Mac imports Help publication `b13f423e` (statisticalhelp `5d96bccd`, pull request 26, made with Help Editor 1.0.7 on master `d6191d14`).
  - It also brings Windows' publication `50428c73` of 27 November, which 1.1.11 did not have.
  - Worksheet Learn and AI Assist now covers the cards on Mac.
  - Content: 879 desktop Help files; the tutor course is unchanged at 37 lessons and 108 questions.
  - Rebuild check. On this Mac, Help Editor 1.0.7's command-line builder rebuilt the previous source (`d6191d14`) and pull request 26's source, twice each. Apart from `build-info.json` and the builder's marker, which record the build, all 875 content files of the desktop Help and of the website came out identical byte for byte. The receipts, the manifest's 1,765 file entries and the tutor files check out. The previous publication's source digest includes a hash of the Windows builder, so it cannot be recomputed here.
- A selection of the column names alone. With First row has column names ticked, a rectangle wholly in row 1 contains no data.
  - The analysis form read the unselected row 2 (found by Codex at `1d4f9ed8`).
  - It now reads no row, and says: "The selection holds only the column names in row 1, so it contains no data. Select the data below them in the worksheet, then press Refresh worksheet."
  - The native test records the form's own requests to the grid. On the code before the fix the same test reads "columns [0, 1] rows 2–2".
- A choice made while the selection is being checked. Windows' rule for another document in front refuses a card's choice or an answer to a clarifying question with its notice and keeps the card. On the Mac a newly drawn card or question waits for the grid's page to report its selection, and a choice or answer made before that report, with another document in front, was dropped without the notice, because the pending report was checked first. The full CI run 46184243781 on `bca56567` failed this way at one check, an answer with the report in front; run 46184872281, on the same app and test code, passed it. Codex's `e4a141f4` checks the document in front first, in Windows' order: the card's token, then the window in front (ScriptAIPane.WorksheetAnalysis.cs:313, :331-335). The test now holds the page's report of the selection for three seconds, answers while it is pending, and checks the notice, the question kept with its token, and that nothing was sent.
- The sharing fixture of the worksheet AI suite. Full CI run 46192244818 on this release's earlier head `66dc014b` failed at one check, "The mock could not read its approved workbook B", as Codex's focused run 46182264364 had once for workbook A. Codex's diagnostic run 46196986899 repeated the sharing checks 18 times on the same sources and failed at the fourth: the other workbook's read was refused and B's approved read succeeded, but it returned the example's own A2 (312, under PEFR Before). The test writes two cells through the grid page's edit hook; written just after the file opened, they went to the sheet the page had shown before and never reached the opened one. Codex's `3dbf94ac` changes only the test: it writes once the hook reads the opened sheet's heading, and asks only once the assistant's read returns the written heading and value. The app's sharing and its isolation of one workbook from another are unchanged.
- A card test's intermediate selection. Codex's focused run 46197806540 then passed the sharing checks and failed at "A new selection did not ask again whether the columns are separate samples". The test selects A1 and then Y1:Z8 again, and waited only for A1's caption. The card reads a selection after its caption changes; when that read came after Y1:Z8 was selected again, it found the selection it had confirmed and kept the confirmation, as an interval card read for the live selection does. Codex's `1e194e30` changes only the test: it waits for the card to read A1 before selecting Y1:Z8. Both corrections are cherry-picked onto this release, in order; pull request 33 stays at `e4a141f4`. Codex's focused run 46198526399 on macOS 15, on this release's app sources, then passed the sharing checks 18 times in a row, each with the isolation of one workbook from the other, and the whole worksheet AI suite: 283 checks, with all 31 R fixture cases. Codex's local run of `1e194e30` passed the same 283.
- Authors and review. The Mac Claude session wrote the card port. Codex prepared the R fixtures it is checked against (R 4.6.1 tables, committed unchanged under `Tests/Fixtures/distribution/`), reviewed each round, found the heading-only fault, and found and fixed the causes of the worksheet AI suite's failures on the runner: the activation notice, the sharing fixture and the card test's intermediate selection. Claude's review passes checked the rounds as well, and the heading-only fix had a further three-reviewer pass, whose nine points were all corrected. Claude reviewed `e4a141f4`'s source against the pane's other refusals and Windows' order, and the test corrections `3dbf94ac` and `1e194e30` against the runs that failed and the code they wait for.
- The narrow pane on macOS 15. GitHub's runner has AppKit 15, which gives a push button a frame larger than its layout rectangle and measures a wrapping title with its bezel; this Mac does neither, so CI failed where every local run passed. Codex wrote the corrections and ran each first on the runner, in a workflow of its own on the branch `verify/mac-pr33-narrow-macos15`:
  - the layout checks compare layout rectangles (`7099ab7b`), and a title is measured against the button as AppKit 15 draws it (`06689804`). The runner's four overlaps (CI 46159367856) and its short wrapped title (CI 46173123575) came from the old checks;
  - **Help me choose a method** and **Choose a method** now stand one above the other: at the window's minimum size Choose a method was 119 points wide for its 127-point title (run 46179754695; `57b79a8d`);
  - a wrapped method or card button takes its height from the pane's width instead of its own frame, which fed each layout back into Auto Layout until AppKit 15 stopped the app (exit 133, run 46180792334; `732be797`);
  - the pane keeps room for a legacy scroll bar and its content takes the visible width. With legacy scroll bars the narrowest pane scrolled sideways, its content 339 points wide in 324 (run 46182264364; `bca56567`, with a check that forces legacy scroll bars at the minimum width).

  Claude checked each commit against the runner's logs, and the test changes with a simulation of AppKit 15's button frames on this Mac. The first simulation missed the bezel in the measure, so `7099ab7b` passed here and failed on the runner. The second reproduces that failure, passes `06689804`, and still catches a real overlap, a clipped card button and a title 10 points short.
- Checks. GitHub Actions runs the full build and tests on this commit, and on pull request 33's head `e4a141f4` (run 46192070143, which passed every step), whose tree is this release's apart from the Help import, the version, this entry and the two test corrections. Before: run 46184872281 passed every step on `57c90142`, and run 46192244818 on `66dc014b` failed at the sharing fixture above. Codex's focused macOS 15 runs of the worksheet AI suite passed 283 checks on the app and test sources of `e4a141f4` (run 46191045022, the held selection case among them) and of `bca56567` (run 46183223765, with all 31 R cases, the fixture after which the app had stopped, and the forced legacy scroll bar case). On this Mac (macOS 27.2.1): the worksheet AI suite at `1e194e30` (283, run by Codex), at `3dbf94ac` (283, run by Codex), at `e4a141f4` (283, run by Codex) and at `bca56567` (283, run by Codex); at `797a375e`, the grid's 158 tests, the analysis workflow (88) and the worksheet AI suite (282, also with AppKit 15-like button frames); and the content import checks on the imported publication.
- Not tested: macOS 14, 15 (other than through CI) and 26; legacy scroll bars on screen; a card's choice made with another document in front while its selection is being checked (the clarifying question's answer is tested so, and the card's choice has the same order of checks); Windows 5.3.23's change, which the Mac does not carry; and what the 1.1.11 entry lists.

## Mac 1.1.13 — 29 November 2026

- Mac version 1.1.13. It pairs with Windows 5.3.24 (tag v5.3.24 = `b35d80b3`), and one set of release notes covers both. In AI Assist on the worksheet:
  - **Help me choose a method** follows the Help's Statistical Method Selection: StatsDirect itself asks what sort of investigation you are tackling and then for a measurement scale, with the Help's definition or example under each answer; an interval or ratio scale leads at once to the size and distribution card; **I'm not sure** sends the assistant the relevant Help page;
  - the two cards offer the Help's three choices in its words, only those that fit the counts shown; two columns of the same size first ask whether they are independent groups or pairs; the cards give a one-sentence verdict and say to look at plots;
  - the workbook opened with Help > Example workbook is shared without asking while it is unchanged;
  - with workbook sharing on, the results in the report in front can be read, after StatsDirect's own question **May I read the report "<name>"?**;
  - the sharing notice and its boxes are shorter; a question sent is brought into view and its reply followed; the General guidance notice is gone; a message the assistant repeats is shown once; AI Assist shows that it is connecting to ChatGPT and keeps the draft.

  Elsewhere: in the R window, **Add output to report** adds the newest run or an earlier one chosen from a list, and `par()` alone no longer shows the previous chart; the worksheet toolbar labels **Assist** and **Help** (pull request 35); Copy R code and Open R code are greyed while a reply is written; a worksheet read leaves out the blank rows at its end.
- Mac only.
  - A question sent without the workbook now carries the recent conversation, as it always has on Windows; 1.1.12 sent the question alone. The box **Send only the current question** keeps the old behaviour, and after a workbook has been shared, turning sharing off also limits later sends to the current question.
  - Analysis forms hand over their data reader as they are drawn (pull request 38).
  - When a changed example workbook stops a reply, the notice that says why its sharing is off stays (below).
- Pins. The engine moves from the Windows tag v5.3.22 to v5.3.24 = `b35d80b3` (tag object `24117bfc`). Engine manifest: 881 files, 3 changed (`R/Interactive/RConsoleSession.cs`, `RScriptSession.cs`, `StatsDirectUI.csproj`). Learning stays at learning-v1.1.11 = `27bb0388`.
- Help. The Mac imports statisticalhelp `0a16fc40` (pull request 35, publication `ab8ef072`, manifest SHA-256 `e098645a…3276`), merged on Iain's word of 29 November. It is the publication Windows 5.3.24 delivers (`9668f63e`, pull requests 33 and 34) with one topic changed, Worksheet Learn and AI Assist, which now describes the Mac at 1.1.13: it no longer sets the Mac and Windows apart where they agree, names the cards' choices in the Help's words, and has a Mac paragraph for the example workbook and the question before a report is read. 879 desktop Help files; the tutor course is unchanged at 37 lessons and 108 questions.
  - Made on this Mac with the Help Editor's command-line builder compiled at the tag `help-editor-v1.0.7`, which the manifest records as its producer, as it does for the Windows-made publications. That builder first rebuilt `9668f63e`: every content file of the desktop Help came out identical byte for byte, and only the build receipts differ. A prepare-only run preceded the publication, and the repository's own checks (windows, browser) passed on the pull request.
  - The first import of this release (`a4ae1157`) took `9668f63e` itself, and `Content/Help` then equalled the Windows Help folder at the tag apart from the Mac's receipt and keyword index.
- The card code at the tag. `FullEngine/MeasurementChecks.cs` holds six blocks copied from Windows, and `Tests/test_measurement_check.py` holds them to the pinned source line for line. At v5.3.24 three had only moved and three had changed: the decision's header (the size the counts imply, the pairing question), its methods (the one-sentence verdicts, the verdict on normality in two columns, the plot advice) and the diagnostics records (the two reasons for a missing Shapiro–Wilk result). They are copied afresh. The Mac's own part follows Windows' reading of a selection: two columns of different sizes are the two samples at once. The test restates the tag's texts and rules, checks the reply's new fields, and holds the tag's lines for the eleven mirrored segments that changed. The pane's Swift still writes the verdict and pairing texts itself from the reply's values, as Codex's port did against the earlier pin; the texts are the same, and drawing the engine's own fields is left for later.
- The question before a report is read. Three rules were tried on Windows on 29 November: only the user's own confirmation; also the example's automatic sharing; then Iain's own, a question at the moment of need. The Mac had the first (Codex's port) and now has the third, as the tag does.
  - The tool is offered whenever the workbook is shared and a report is in front. Its first call for a report the user has not allowed reads nothing, answers `awaiting_permission` and ends the turn; StatsDirect shows a card, with no reply of its own, so the report's name is in nothing that is sent.
  - Yes is remembered for that report in the conversation and sends "Yes, read the report."; No is answered on the Mac and sends nothing. The answer is forgotten when sharing is turned off, when the confirmation is cleared and by New conversation.
  - Tested with a mock provider: the question under the example's automatic sharing and under the user's own confirmation; No, twice; Yes and the paged read; no request carrying the report's title or the unread report's content; another report asked about on its own; the line kept by a turn that had read worksheet cells; asking again after each of the three ways of forgetting.
- The notice when a changed example workbook stops a reply. The pane says "The example workbook has changed, so its sharing is off. Check its data and confirm sharing again." The stopped reply then put "Reply stopped. Your question is kept here." in its place, leaving the sharing boxes unticked with nothing to say why. The test of a sheet renamed during a reply read the pane once, straight after the new names reached the document, and passed or failed by the order of the two events. Changed to wait and to report what it saw, it reported: sharing off, notice "Reply stopped. Your question is kept here." The stopped reply now leaves the example notice alone. Windows' source sets the two notices in the same order; the finding has been sent to the Windows session, and Windows itself was not run.
- Blank rows at the end of a read. A selection of whole columns already read only as far as its longest requested column on the Mac. An explicit range, or a rectangle dragged below the data, brought rows of blanks, each NA in the R code written from the read. Those rows are now left out and named (`blankRowsOmitted`), the request is held to the sheet's used rows, and the limit of 4,000 cells applies to the cells returned.
- The R code buttons after a reply. Greying Copy R code and Open R code while a reply is written at first left them grey when the reply ended: the conversation is drawn for the last time while its reply still counts as being written. The Script AI and R console integration suites failed on it. The two buttons are now set in one place, when the conversation is drawn and whenever a reply starts or ends, and the Script AI suite checks both states.
- Authors and review. Codex wrote the worksheet AI port against the Windows candidates of 29 November (`00557c8b`, `a6f8ea14`, `a24f8ae9`: the method selection questions and cards, the example workbook rule, the first report rule, the R window's report picker and `par()`), with its evidence in a handover that named every Windows line it followed. Claude wrote the review fixes and the sharing wording before it (`afb60041`, `31e51ecc`), the two timing fixes (pull requests 38 and 39), the pin with the card code at the tag, the report question, the smaller changes of the tag and the Help import. Codex's commits are unchanged in this release.
- New conversation. Codex's port kept a workbook the user had confirmed shared across New conversation, where Windows turns its sharing off, and said so in its handover. On Iain's word of 29 November the Mac now does as Windows does: a new conversation starts with the workbook's sharing off, for a confirmed workbook as for the example, and the sharing options open to show it. The Mac then asks for the confirmation again when the workbook is shared, as it does whenever its Share box is ticked; Windows remembers a workbook's confirmation for the session.
- Not the same as Windows.
  - The Mac keeps **Send only the current question**.
  - The Mac asks for the workbook's confirmation each time its sharing is turned on; Windows remembers it for the session.
  - The Mac has one administrator setting, which turns online AI off; it has no policy levels.
  - The Mac grid has no command to rename a worksheet; a changed name still ends the example's sharing, and the test changes one through the page.
- Checks. On this Mac (macOS 27.2.1, Xcode 27.2), on `a4ae1157`, which is this release's tree before the two corrections named next, the version, the New conversation change, the second Help import and this entry: the build; `./test.sh` (4,283 checks and 253 JavaScript tests); the Learning tests (55); and every suite CI runs.
  - Passed: worksheet AI (378), AI sharing, Report AI (59), unified toolbar (186), grid selection (18), Mac parity (21), paired workflow (37), follow-on workflow (104), analysis workflow (88), calculator (64), Office SVG (64), R chart export lifetime (7), R integration (55), R pane (16), start-up R set-up (32), conversation R (43), Learning recovery (5), tutor runtime (37), protocol (3) and set-up (15), update host (11), Help pane (239), provider learning (9), R console termination (6) and R delivery (119).
  - Failed: Script AI and R console integration, on the R code buttons above; with the correction they pass (81 and 162). Report export stopped for want of the notebook Python in the local runner's environment; with it, it passes (96).
  - GitHub Actions run 46303522564 on `a4ae1157` failed at one step, Mac parity: a test clicked Cancel on the repeat form at once after the second repeat result, and on the runner the form had not drawn it. The test now waits for the button. The steps after that one did not run there.
  - After the New conversation change the worksheet AI suite passes (381), and the build, `./test.sh` and the Learning tests pass on the version commit `4f7f89cb`.
  - GitHub Actions runs the full build and tests on this commit, and every suite is run again on it on this Mac before the release is built; the release's build information names the runs.
- Not tested: a real ChatGPT account (the suites use a mock provider; Iain's trial of the pre-release covers it); macOS 14, 15 (other than through CI) and 26; two read columns with no usable observations on screen; Windows itself, for the notice order described above.

## Mac 1.1.14 — 30 November 2026

- Mac version 1.1.14. It pairs with Windows 5.3.24 (tag v5.3.24 = `b35d80b3`), on Iain's word of 30 November ("Go 1.1.14, paired with Windows 5.3.24"). The engine, Learning and Help are those of 1.1.13: nothing is pinned or imported afresh. The release is `main` after pull requests 40 and 41, which Codex wrote and Iain merged on 30 November, plus this version commit.
- In AI Assist on the worksheet (pull request 40).
  - The method choices and the other worksheet actions are drawn in the conversation, under the welcome text or the current reply; the earlier AppKit row stays as the fallback when the page cannot draw them. A choice left over from one conversation is retired when another conversation is shown.
  - A reply that discusses results in the report no longer ends with the method shortcuts again.
  - When the assistant offers an alternative in R, it reads the approved worksheet data afresh in that turn and prefers base R when base R gives the result asked for. An export says so when its reply captured no worksheet data, and a read that delivers no data greys both Open in R actions for that reply.
  - A requested range whose first row is the column headings (the PEFR example asked for as `A1:B11`) is read as titles and data: nine pairs from `A2:B10`, the blank row at the end left out. A request for the heading row alone is still refused.
  - The public Example workbook carries one sharing notice, in the Windows wording; the ordinary warning returns after an edit or when sharing is turned off, and the question before a report is read is unchanged.
- In the R window. The assistant now writes, for each extra package, a `requireNamespace` check followed by `install.packages` from CRAN as running code, where it used to leave the installation as a comment. When such a suggested script is run, StatsDirect prepares those packages in R's personal library first (`Content/R/script-packages.R`): it acts only on that exact guarded form in the parsed code, so nothing in a comment, a string or unevaluated code installs anything.
- Pull request 41. The AI conversation bundle is generated with repository-relative paths, so the bundle reproducibility check passes on any checkout; a test counted the sharing button's title twice on macOS 15, where AppKit puts a text field inside a push button.
- Checks.
  - GitHub Actions run 46393691448 passed on `9bf247a5` (macOS 15 runner): the build, `./test.sh`, bundle reproducibility and every suite CI runs. GitHub Actions runs them again on this commit, and the release's build information names the run.
  - Codex's record (its handover of 30 November): worksheet AI 382 assertions on `3e9b40df`; 12 public-sharing and 19 report-to-R assertions at the head of pull request 40; 163 grid checks and 20 focused native checks on `6e8500bd`, replaying the live PEFR request with the report in front and running the exported script in real R (the Bayesian intervals, the Bland–Altman plot, agreement limits of −10.87 to 123.09); Conversation R 44 checks with 10 real R runs; 52 R worker assertions and seven package set-up tests; a guarded script installing from CRAN twice.
  - On this Mac before this commit: none of the app-driving suites was run again on `9bf247a5`, and the ten commits were not reviewed line by line by the release session. The candidate's own build, package checks and the walkthrough of the signed app follow this commit.
- Not the same as Windows: as for 1.1.13. Windows 5.3.24 draws its method choices in its own pane; whether its next release moves them into the conversation is for the Windows session.
- Not tested: a real ChatGPT account in the release session's walkthroughs (the suites use a mock provider; Codex's notes record one live request, the PEFR range, which found the heading fault); macOS 14 on screen; a package installation from CRAN on a Mac without a compiler.

## Mac 1.1.15 — 2 December 2026

- Mac version 1.1.15, on Iain's word of 2 December ("do it all", in answer to the release session's list). It is released beside Windows 5.3.25 (tag v5.3.25 = `ab9218ba`), whose calculation engine, Learning code and R recipes are those of 5.3.24; the engine pin stays at the Windows tag v5.3.24 = `b35d80b3`, as the release session proposed and Iain accepted. Learning and Help are those of 1.1.14: nothing is pinned or imported afresh. The two Windows 5.3.25 fixes are in WinForms menu code that the Mac does not have; the corresponding Mac menus were tried on screen on the published 1.1.14 on 2 December and showed neither fault.
- The release is `main` after pull request 42, which Codex wrote and Iain merged on 2 December, plus this version commit.
- In AI Assist on the worksheet (pull request 42). The investigation goal, the measurement scale and the study design chosen with the worksheet buttons are kept through the guided follow-ups and given to the assistant as confirmed details. A request from the assistant to show a card that has already been answered, or that does not apply, shows no card: the assistant is told the answer and asks for the next specific detail in text, as on the paired nominal route (same categories, two or more than two) and the association route (the scale of the other variable). When the approved worksheet read shows that the chosen scale may not describe the measurements, the assistant says so and asks what is to be analysed.
- Checks.
  - GitHub Actions run 46922910488 passed on the pull request head `c18e232f` (macOS 15 runner), whose tree is the tree of the merge `7afbbbaf`. GitHub Actions runs the build and every suite again on this commit, and the release's build information names the run.
  - Codex's record (its handover of 2 December): the native worksheet AI suite passed 407 checks with a mock provider, including a replay that tries to reopen answered cards, and 163 grid tests passed. An earlier manual run passed the new regression and then met a fixture race in the existing Agreement Help test; the pull request's own run passed both.
  - On this Mac before this commit: none of the app-driving suites was run again on `7afbbbaf`, and the change was not reviewed line by line by the release session. The candidate's own build, package checks and the walkthrough of the signed app follow this commit.
- Not the same as Windows: as for 1.1.14.
- Not tested before this commit: the live ChatGPT service in the release session (the walkthrough of the signed build covers the two routes of Codex's handover with the Example workbook's data, on Iain's word); macOS 14 on screen.

## Mac 1.1.16 — 3 December 2026

- Mac version 1.1.16, on Iain's word of 3 December ("go 1.1.16", in answer to the release session's proposal). It goes with Windows 5.3.26 (tag v5.3.26 = `61d16dce`). The engine pin stays at the Windows tag v5.3.24 = `b35d80b3`: between the two tags no calculation file differs (the differences are the interface, the Help, the tests, the assistant's instruction files and the version number). Learning is learning-v1.1.11 as before. The Help is the shared Help Editor publication `732cc1c1-3198-4e6c-b4cb-ef975f915b18` at `43fae6fc`, which statisticalhelp master `d16daca4` holds with the same tree; it is the Help that Windows 5.3.26 ships.
- The release is `main` after pull request 43, which Codex wrote and Iain had merged on 3 December, and pull request 44, the release session's port of Windows 5.3.26, plus this version commit.
- AI Assist on the worksheet, layout (pull request 43, as Windows pull request 74). The header shows the workbook and the selection; **More** holds New conversation and ChatGPT connection…; the conversation scrolls above **Your reply**, which stays at the bottom with Send; the sharing control beside Send reads Workbook not shared, Confirm workbook sharing, Workbook shared, Question only or Sharing the public Example workbook, and opens the sharing options; Send gives way to Use my ChatGPT until ChatGPT is connected; a new conversation starts with sharing off and its options closed. A typed "interval or ratio" answers the scale card, and the scale card can carry a comparison the user has already stated.
- AI Assist on the worksheet, behaviour (pull request 44, from Windows v5.3.26).
  - After Continue the conversation says where the analysis went: "Continue to analysis." and "The <method> setup is open in its own tab. Check its options and choose Run. …". Before, it ended on "The card below follows…" with no card under it. Nothing is sent, and the lines are added only once the method has opened. They are part of the conversation, so they go with later questions when recent chat is sent, as on Windows; they name the method and nothing of the workbook.
  - Once that analysis has run, the line becomes "The <method> analysis has run. Its results are in the report." With ChatGPT connected, the workbook shared with its sharing confirmed and the report in front, StatsDirect then asks on its card "May I read the report “<name>” and interpret the results?": Yes allows that report and asks for the interpretation, No is answered on the Mac ("I have not read the report."). An offer, never an automatic read; the report's name is on the card only. Without those conditions the line ends "Ask here if you would like help with them." and no card is shown.
  - The scale card describes Interval or ratio as the choice for continuous measurements, in Windows' words (Iain's approved note of 3 December), and a typed "continuous", "interval" or "ratio" answers the scale question as that choice. When Interval or ratio is answered before any goal, the reply is "The measurement scale is set. What sort of investigation are you tackling?" (both platforms, Iain's ruling).
  - Guidance to the assistant, four sentences in Windows' words, and the card tool's result: continuous means interval or ratio; a named method on data the user identifies is staged without the questions; the card runs the normality check itself, so the assistant does not ask whether the data are normal; how to interpret an analysis that has just run.
- Help (statisticalhelp pull requests 36 and 37): the Worksheet AI Assist page for the new layout, and the measurement-scale wording in 25 topics with the keyword "Ratio scale".
- Checks.
  - GitHub Actions run 47098083561 passed on the head of pull request 43 (`2bbc0912`), and run 47168245236 passed at its second attempt on the head of pull request 44 (`76a0520d`), whose tree is the tree of the merge `3e96745a`; the first attempt was cancelled by GitHub before it started, for want of a macOS runner. GitHub Actions runs the build and every suite again on this commit, and the release's build information names the run.
  - On this Mac: the worksheet AI suite passed with a stand-in for ChatGPT, 431 checks, on the code of pull request 44 before its Help import, with new checks for the lines after Continue, the line after a run, the offer and its No for the shared example and a shared fixture workbook, the scale card's description and the typed answers. A test build of `3e96745a` passed the candidate's build and package checks.
  - Codex's record for pull request 43 (its handover of 3 December): 388 full and 50 focused native worksheet AI checks, 163 grid tests and the session consent suite.
- Not the same as Windows: the setup is "open in its own tab" where Windows says "at the top of the StatsDirect window"; Yes on the offer needs the report in front, as the Mac's question about a report already does; AI Assist opens only analyses on the Mac, so there is no calculator line; Windows also answers a typed investigation locally; the Mac keeps "Send only the current question" and asks for the sharing confirmation each time sharing is turned on.
- Not tested before this commit: the live ChatGPT service (the walkthrough of the signed build covers the offer to interpret and a typed "continuous" with the Example workbook's data, on Iain's word); a workbook that is not shared getting no offer after a run, on screen; macOS 14 on screen.

## Mac 1.1.17 — 4 December 2026

- Mac version 1.1.17, on Iain's words of 4 December: "go 1.1.17 now" (the version commit and a signed build; publication waits for Windows and his word) and then, when the walkthrough of that build failed, "fix everything and hold 1.1.17". It goes with Windows 5.3.28, which is Windows pull request 80 (`7977bab2`) as this is written and carries the question lines below word for word (each whole line compared with `StatsDirectUI/UI/Learning/QuestionLines.cs` at that commit). Windows 5.3.27 (tag v5.3.27 = `29259acb`, published 4 December 08:52 UTC) carries the guidance wording below and a menu change in Windows-only code (menus over a page close on Escape and on a click in the page). The engine pin stays at the Windows tag v5.3.24 = `b35d80b3`: no file the Mac compiles or ships from the engine differs between that tag and the Windows 5.3.28 branch at `7977bab2`. Learning (learning-v1.1.11) and the Help are those of 1.1.16.
- The release is `main` after pull request 45, which holds this version commit.
- What Iain found on the installed 1.1.16: after a paired t test with agreement analysis, "Show me a Bayesian alternative" in AI Assist gave R code for the posterior mean, the credible interval and the direction probability only, and covered agreement in one sentence, where the same request on Windows had drawn the agreement chart. The guidance was word for word the same on both platforms (same runtime, no model chosen by either program, the same result from reading a report) and only said what to use for the plot, so each reply, written afresh, could go either way.
- The assistant's guidance (pull request 45; `Content/Tutor/worksheet-instructions.txt`, `report-instructions.txt` and `script-instructions.txt`, in the words Windows 5.3.27 carries).
  - When the original analysis included agreement (its results give limits of agreement), the R code must, in the same script, draw the Bland–Altman plot of each within-pair difference against the mean of its pair with lines for the mean difference and the ordinary 95% limits of agreement (the mean difference plus and minus 1.96 standard deviations of the differences), print those limits and, for the worksheet assistant, give a posterior predictive interval for a future pair. The plot or the limits are not to be replaced by a sentence.
  - When it did not, the plot and the limits are left out unless the user asks for them (Iain to the Windows session: only show the agreement analysis if that option is selected).
  - The R script assistant follows the same rule (`script-instructions.txt`; Iain, 4 December: "port the Script AI passage"): if the script or its output included agreement, R code for an alternative to a paired analysis also draws the Bland–Altman plot and prints the limits, and otherwise leaves them out unless asked. The stand-in for ChatGPT in the Script AI suite requires the passage. This was committed after the version commit, on the same pull request.
- AI Assist on the worksheet no longer has an Open in R button below the conversation (Iain's decision for both platforms, 4 December). R code is opened or copied from its buttons under Suggested R code in the conversation, as on Windows, whose row of code buttons is hidden for a worksheet. The R script and report assistants keep their Copy R code and Open R code buttons.
- Checks.
  - The stand-in for ChatGPT requires the three guidance rules in the instructions it is sent, and the worksheet AI suite checks that the pane has no Open in R button below the conversation.
  - GitHub Actions run 47285360016 on the pull request's head before this commit (`b94e190d`): every suite passed, the worksheet AI suite with the new checks among them, except the last step, the WebKit integration driver, which timed out twice waiting for the native interface in the group-identifier form check (`StatsDirectFeedback/group-identifier.swift:15`), a check this change does not touch. GitHub Actions runs the build and every suite again on this commit, and the release's build information names the run.
  - On this Mac at the version commit: the worksheet AI test app compiled with the change; the suite was not run on screen then, because Iain was using StatsDirect. It has been run since, with the question lines (below).
  - GitHub Actions run 47298633843 on `43188c39` failed in the step "Interactive R console and vector charts", after 156 of its checks had passed, with "The file couldn't be opened because it isn't in the correct format." The fault was in the test, not the program: the shutdown checks waited for the held R-home probe's file to exist and then read the process number from it, and the shell creates the file before it writes the number, so a read between the two found the file empty. The check now waits for the number (`Tests/r-console-shutdown-checks.swift`, a commit of its own). The R console integration suite passes on this Mac with the change (162 checks).
- **What the walkthrough of the signed build found, and the lines the program now adds to each question (4 December, after the commits above; Iain: "fix everything and hold 1.1.17").** The signed 1.1.17 of `43188c39` was walked through with live ChatGPT on the Example workbook and failed three ways, so it was not published: (1) after a paired t test with agreement, "Show me a Bayesian alternative" still gave R code without the Bland–Altman plot or the limits, although the guidance above was in the instructions it was sent; (2) an interpretation said PEFR was higher after treatment, when the report's Before minus After was +56.1; (3) a reply asked for columns to be selected that were selected and shared. Guidance in the instructions is advice the assistant may or may not apply, so the program now states the facts of the question in hand.
  - The mechanism (`AIQuestionNotes` in `Sources/ChatGPTTutor.swift`). Sentences beginning "For this question:" are put in the first line of the question text, after "Respond to its final user message." and before the sentence that introduces the reference material, in the order agreement, direction, data. Nothing is added to the reference material.
  - Agreement. A report result whose displayed text gives limits of agreement: "the analysis in the report included agreement", with the requirement (plot of each within-pair difference against the mean of its pair, lines for the mean difference and the ordinary 95% limits, limits printed, not to be replaced by a sentence). A paired t result without them: "did not include agreement", with the instruction to leave the plot and the limits out of any R code unless asked. Any other result: nothing. The worksheet assistant looks at the four newest analysis results of the report (the first page it can read), newest first, and stops at the first that gives a line or is a StatsDirect analysis; it adds nothing about a report before the user's Yes to reading it, and from the worksheet tab it uses the allowed report it last read in the conversation. The report assistant uses the result in focus. The R script assistant goes by the script's own setting line (`agreement <- TRUE` or `FALSE`, which the engine's paired t script always carries), then by limits of agreement or Bland–Altman in the script or its output, then by the whole word "paired". These rules and the agreement words are those of Windows 5.3.28 (Windows pull request 80), compared word for word.
  - Direction (paired t results only). "StatsDirect's paired difference is the first-named measurement minus the second-named", followed by the direction worked out from the result's own "Mean of differences": above zero, the first-named is higher on average and a change from the first-named to the second-named is a decrease; below zero, the reverse; no readable mean or a zero mean, "State any increase or decrease from that."
  - Data. With every question that has a workbook shared: the workbook is shared, its current selection can be read with the two tools, and the user is not to be asked to select or share data unless a read in that turn shows what the question needs is missing.
  - Two wordings failed live before this one, and the record keeps them (`.build/rel-logs/1.1.17-question-notes/live/evidence/NOTES.md`): told only the definition of the difference, ChatGPT still wrote "PEFR increased after treatment" (so the direction is now stated as a fact); and with the agreement line as first agreed, two interpretations of two went on to offer R code nobody had asked for (so the line now begins "This line does not ask for R code or for an alternative: the user's message decides that.", and the data line no longer mentions R code).
- Checks of the lines.
  - `Scripts/test-tutor-protocol.sh`: where the lines sit in the question text; each rule above with the engine's own paired t script (`Content/R/recipes/paired-t.R`) in both settings; the Windows cases for several results in one report; the direction from a mean above zero, below zero, zero and absent; every line begins "For this question: " and ends with a full stop.
  - The stand-ins for ChatGPT in the worksheet, report and R script assistant suites require the lines question by question: none without sharing; the data line once when a workbook is shared; nothing about a report before the Yes; the report's lines after it, and again with the worksheet in front (a new question in the worksheet suite); the lines of the result in focus in the report assistant; the script's lines in the R script assistant. On this Mac on the final wording: worksheet 433 checks, report 59, R script 81, all passed.
  - Live ChatGPT, 4 December, Example workbook (PEFR Before and After, 9 pairs), the 1.1.17 app of `43188c39` with its executable rebuilt from this commit's sources (ad-hoc signed, used for this only), new conversation each time, every script copied from its block and run in R 4.6.1. In the worksheet assistant:
    - with agreement, R code asked for ("Show me a Bayesian alternative", after the card route or with the report in front): Bland–Altman plot and printed limits in 5 of 5 scripts, and R printed the report's own limits (−10.8699 to 123.0921) each time;
    - without agreement (a second paired t result without the option, newest in the same report): plot and limits left out in 2 of 2;
    - direction of the difference right in 12 of 12 replies;
    - interpretations with no unrequested R code: 5 of 5;
    - asked to select or share data that was shared: 0 of 12.
  - The report assistant (AI on the report toolbar) and the R script assistant (AI on the R console that the report's R button opens), the same day, one request each for a Bayesian alternative to the paired t test with agreement: the Bland–Altman plot and the printed limits were in both scripts, R printed the report's limits from both, the direction was right in both replies, and both read the shared data without asking for it.
  - StatsDirect's own app data was saved before each run and compared identical after it (after the R script assistant's run, once the session folder its R console had made was moved out).
- **Found in the same trials and NOT fixed in this release: ChatGPT's own Bayesian arithmetic.** Of the worksheet assistant's 7 scripts above, R gave a sensible posterior for 3 (for example 29.84 to 82.38 under the reference prior), a wrong one for 3 (95% intervals of −187 to 196, −260 to 371 and −23 to 135 for a mean whose confidence interval is 29.8 to 82.4: a grid likelihood that recycles the data against the grid, and two invented scale formulae) and NA for 1 (it addressed the columns by their headings, where the instructions say `column_N`). The agreement part of each script was right. The shared guidance says a paired Bayesian alternative "with a stated prior can give the mean's credible interval and direction probability in base R with qt and pt", which is exact only for the reference prior (or a conjugate one); the wrong scripts paired a normal prior on the mean with qt and pt. The report and R script assistants' two scripts were right (conjugate updates that matched the priors they stated). A change of that sentence is shared content and Iain's decision for both platforms.
- Not the same as Windows: as for 1.1.16.
- Not tested: the signed build of the release commit with live ChatGPT (the trials above used the unsigned 1.1.17 app with its executable rebuilt from these sources; the signed build is walked through before publication); the question lines on Windows (the Windows session's record); macOS 14 on screen.

## AI Assist agreement limits, report source and Bayesian default — 4 December 2026

- The 1.1.17 trial scripts that printed −10.8699 to 123.0921 used the
  rounded multiplier 1.96. The native PEFR report's exact 95% agreement
  limits are −10.868665 to 123.090887. Use the analysis confidence level
  and the exact normal quantile for the ordinary limits.
- When an approved analysis record points to a single existing sheet in
  the approved workbook, the assistant can read its recorded columns and
  data rows even if the worksheet selection has changed. An unapproved
  report contributes no source hint.
- The worksheet assistant's default paired Bayesian model uses the
  reference prior proportional to 1/sigma with unknown sigma. Under that
  model the 95% credible interval for the PEFR mean difference is
  29.842662 to 82.379560, the posterior probability of a positive mean is
  0.9994222135, and the 95% predictive interval is −26.957017 to
  139.179240. These are R reference figures for the nine complete pairs.

## Mac 1.1.18 — 4 December 2026

- Mac version 1.1.18, on Iain's words of 4 December: "talk to Codex and coordinate to iron out the faults and release the next version". This commit is the version and its record. It is on pull request 49, which is open on top of pull request 48; merging the two, the engine pin (below), the walkthrough of the signed build with live ChatGPT and publication each wait for his word. It goes with Windows 5.3.29 (tag v5.3.29 = `9b33ec0f`, published 4 December 22:44 UTC). The release will be `main` once pull requests 48 and 49 are merged; pull requests 46 and 47 are in `main` already (`e763f0b0`).
- What is new since 1.1.17, as the shared revisions page has it for Windows 5.3.29:
  - R code from AI Assist for the agreement analysis takes its limits of agreement from the confidence level of the analysis, with a titled plot and no legend (pull requests 46 and 47; the entry above this one).
  - With a question about an analysis in a report, AI Assist is told which worksheet, columns and rows the analysis read its data from (pull request 47; the entry above).
  - The stated default for a Bayesian alternative to a paired analysis: the reference prior (pull request 47; the entry above).
  - In the R window, AI Assist is told that the script included the agreement analysis, or did not, only when the script and its output show which (pull requests 48 and 49; below).
  - The Help page for AI Assist in the worksheet says that, after you run a method opened through AI Assist, the assistant may ask for permission to read the report and offer to interpret the results (statisticalhelp pull request 38, master `47d684d7`). The Mac already did this (`interpretationOffer` in `Sources/WorksheetAIPane.swift`).
- The R script assistant's agreement line (`AIQuestionNotes.forScript` in `Sources/ChatGPTTutor.swift`).
  - Before: a paired t script that worked out its limits of agreement in its own way (a terse script, `stats::sd`, limits written as one vector) was told "did not include agreement", which was false.
  - Now (pull request 48, Codex's port with `stats::sd` added in review; pull request 49, the rule Windows 5.3.29 carries in `StatsDirectUI/UI/Learning/QuestionLines.cs`, written there first): "included agreement" when the output gives limits of agreement, when the script is the engine's own with agreement on, calls an agreement function or titles a plot for agreement, or when its top level holds the ordinary two-sided limits (the mean difference plus and minus a normal quantile times the standard deviation of the differences) of a difference whose last assignment is a plain paired subtraction. "Did not include agreement" only for a paired analysis read whole, when the script's code shows no sign of a spread calculation (an `sd`, `var`, `abline` or `geom_hline` call) and neither the script nor its output has the words agreement, Bland and Altman or LoA. Otherwise no line.
  - A limits statement, or the assignment of the difference, that follows unfinished code (an operator, a comma, `else`, or an `if`, `for`, `while` or `function` header) does not count.
  - A limit of the rule that both platforms accept: a standard deviation worked out by hand, with none of those signs, still gives "did not include agreement" (case E8 of the shared case file).
- The assistant's instructions (`Content/Tutor/report-instructions.txt`, `script-instructions.txt` and `worksheet-instructions.txt`; pull requests 46 to 48) hold each of the five sentences Windows 5.3.29 added to its own (the confidence level, the quantile formula, asking for the level, the plot title without a legend, asking whether to include agreement) and no longer say 1.96.
- The engine pin moves from the Windows tag v5.3.24 = `b35d80b3` to v5.3.29 = `9b33ec0f`, by Iain's standing rule that the pin moves at a tag that changes the engine. The move is a commit and a pull request of its own on top of pull request 49, merged only on his word.
  - Of the 881 engine files the Mac compiles, two change: the version line of `StatsDirectUI/StatsDirectUI.csproj`, and `StatsDirectUI/Templates/RunRecord.cs`, which now writes `contiguousSource` on each frame column pointer of a run record (true when the column was read from the saved workbook as one unbroken run of rows). `Sources/RunRecordR.swift` accepts the field: its check of a saved record does not refuse a property it does not know. No hash covers the field and the record version is still 1.
  - The recipe `Content/R/recipes/paired-t.R` takes the Windows comment line, which names the selected confidence level where the old one said 1.96 standard deviations. Its code is unchanged.
  - Nothing else the Mac ships from the engine changes: the reference scripts, the shared report editor, the notebook copies (their provenance commit moves), the menu and the Example workbook are the same at both tags. The Windows changes to its report view and report host between the tags are Windows-only (the context menu's lifetime; result identifiers for its own source line).
  - The Windows code the Mac rewrote and watches (`MIRRORS` in `Tests/test_measurement_check.py`): 11 of 61 segments differ between the two tags, all in AI Assist on the worksheet and all from Windows 5.3.26 to 5.3.28, which the Mac had ported at the old pin. Each was read against the Mac code it names and the new Windows lines copied in; three copied blocks in `FullEngine/MeasurementChecks.cs` had only moved and are cited at their new lines. That reading found the last two differences listed under "Not the same as Windows".
  - On this Mac on the pinned tree: the build, `test.sh` (4,283 checks) and the Learning node tests (55) passed. GitHub Actions runs every suite on the pull request.
- Checks.
  - One case file of 136 cases (88 from the reviews, the 36 `ForScript` calls of the Windows tests at lines 182 to 221, 12 for the last three Windows changes) read by the Mac rule and by the committed Windows file compiled under .NET 10 on this Mac: no platform difference, no answer other than the expected one.
  - The 75 older Windows test calls (lines 75 to 177): 74 the same on the Mac; the one difference is under "Not the same as Windows".
  - `Scripts/test-tutor-protocol.sh` passes on this Mac at `7f54a69a`, with native checks of the two cases Codex's probe found (a nested `{ d <- before }`, and `/ sqrt(2e0)`).
  - GitHub Actions run 47429065870 on pull request 48's head `36be6cc7` and run 47433260023 on pull request 49's first head `7f54a69a`: every step passed in both. GitHub Actions runs the build and every suite again on this commit, and the release's build information names the run.
  - Help: the publication of statisticalhelp `e742bf48` (pull request 38), imported with `Scripts/prepare-content-build.py --mode pinned`. Its receipt is byte for byte the one in Windows at `9b33ec0f`. statisticalhelp master `47d684d7` (the merge of pull request 38, 4 December 22:24 UTC) has the same tree as `e742bf48`, its second parent, and the manifests name `e742bf48`, as the last adoption named the pull request's head `43fae6fc` for master `d16daca4`.
- Not the same as Windows: as for 1.1.17, and:
  - Output that is HTML. Windows test line 104 expects "included agreement" from limits printed in an HTML table; the Mac reads the script's printed text and gives no line.
  - The line saying where the analysis read its data (`AIQuestionNotes.dataSource`). The Mac does not read the record's new `contiguousSource` field. Windows gives the line only when every column of the record carries it true, for one saved workbook, the same rows in every column, no other kind of input, at most 32 columns and visible rows. The Mac gives a line per column for unequal row ranges and passes over other inputs. The Mac grid cannot filter rows, and no case was found where the Mac's line is false.
  - The scale card of the clarifying question. The assistant passes an optional `goal` (within or independent) on the Mac and an optional `design` (paired or independent) on Windows, with the same effect: the comparison the user already described is used once an interval or ratio scale is chosen. The tool's description and the instructions are worded to match.
  - The two starter choices (Help me choose a method, Browse methods). Windows shows them only while the conversation is empty; the Mac also brings them back after a local choice is cancelled or refused.
  - The last two were found in the reading of the mirrored Windows code for the pin; both have been so since Mac 1.1.16.
- Not tested: the signed build (it is built from `main` after the merge and walked through before publication, and the release text says what was checked in it); live ChatGPT with this version; macOS 14 on screen; the rule on Windows, which is the Windows session's record.

## Mac 1.1.19 — 5 December 2026

- Mac version 1.1.19, on Iain's requests of 5 December, relayed from Mac Codex and the Windows session into the Mac session: "bring the Windows 5.3.32 guidance into Mac 1.1.19, rerun CI and the live 95% and 99% walkthroughs, and recheck the 90% override. Keep both live releases unchanged", then the engine pin to Windows v5.3.32 in the same candidate. The words, their tests, the pin and this record are on one tree, checked on this Mac before its one full GitHub Actions run. Merging and publication each wait for his word.
- It goes with Windows 5.3.32: tag v5.3.32 (tag object `a5393c64`) = `b07435c5`, the head of Windows pull request 93, whose two CI jobs passed (run 47513780232). Windows merged it as `e77b76d4` and published 5.3.32 as its Latest release at 13:50 UTC. Its Learning package is learning-v1.1.13 (fifth commit), which Windows pull request 99 (5.3.34) also pins.
- What is new since 1.1.18, as Windows' changelog has it for 5.3.30 to 5.3.32:
  - For a Bayesian alternative to a paired t test, AI Assist uses the confidence level of that analysis's interval for the mean difference, or a level the user gives, and asks which level to use when it cannot tell. The level goes with the paired t results it is allowed to read. Nothing of a report goes before the user's Yes, or after No. A level the user asks for leaves the limits of agreement at the analysis's level (pull request 52, Windows 5.3.31).
  - In the worksheet, for an alternative to an analysis, AI Assist reads the report in front first, as it already did for a question about the results, and StatsDirect asks before the first read (pull request 52, 5.3.31).
  - With no earlier result to match, it says in its reply that it uses 95% (5.3.32).
  - Its reply quotes figures only from results it was allowed to read, shared output or details the user gave, and leaves new figures to its R code (5.3.32).
  - When the analysis included agreement, its R code in the worksheet prints the credible interval for the mean, the posterior probability that the mean is above zero, the ordinary limits of agreement and the predictive interval for a future pair (5.3.32).
  - In a report and in the R window, it says that the credible interval matches the paired t interval only with at least two pairs whose differences vary. In the R window it compares with the original result in the shared output or script, and takes a `t.test` call without `conf.level` to use R's default 95% (5.3.32).
  - In the R code StatsDirect gives for a paired t test, a comment no longer calls the limits of agreement 95% limits (5.3.30, with the pin).
- Also new, with Learning learning-v1.1.13 (fifth commit, below): Open in R and Run in this R session act on a code block only when StatsDirect reads that block, and the R blocks before it, as the page shows them; otherwise they open or run nothing and say so. Learning and AI Assist's transcript render replies with marked 18.
- The words. `Content/Tutor/worksheet-instructions.txt`, `report-instructions.txt` and `script-instructions.txt` change as Windows' three texts change between v5.3.31 and v5.3.32, sentence for sentence, with white space ignored: in three places in the worksheet text, two in the report text and three in the script text. Each Mac text now differs from the tag's only where it differed from v5.3.31's, word for word: the Mac's own sharing and consent wording, its R package and Run wording, and the worksheet passages the Mac words or orders in its own way. The worksheet's four-results sentence is wrapped as the Mac's agreement passage is.
- The tests. The three mock ChatGPT servers pin Windows' sentences as `tests/Learning/WorksheetAnalysis.cs` does at v5.3.32:
  - `BayesianIntervalRules` in all three texts;
  - `ReportMatchRule` in the worksheet's and Report AI's;
  - `ScriptMatchRule` in Script AI's, which no longer says "Claim a match to the report";
  - `DefinedPosteriorRules` in Report AI's and Script AI's;
  - R's default level in Script AI's;
  - the four-results sentence inside the worksheet's agreement passage, with the widened form ("For a paired Bayesian alternative, the script must print") absent.
  - Each pin of a new or changed sentence fails on the texts before this commit. Two pins hold on both: the split-off sentence "Otherwise state the equivalence conditionally." and the absence of the widened form. (The first commit's message says every new pin fails on the old texts; the independent review corrected that.)
  - All six of Windows' `AgreementPlotRules` sentences, in full, in all three mocks, as Windows checks them in all three texts. Before this, the mocks pinned only some of them, some only in part.
- The engine pin moves from v5.3.29 = `9b33ec0f` to v5.3.32 = `b07435c5`, on Iain's request for this candidate.
  - Of the 881 engine files the Mac compiles, one changes: the version line of `StatsDirectUI/StatsDirectUI.csproj`.
  - The recipe `Content/R/recipes/paired-t.R` takes Windows 5.3.30's comment line. Its code is unchanged.
  - Nothing else the Mac ships from the engine changes. The other recipes, `analysis-recipes.json`, the R README and data-files script, the reference scripts, the Example workbook, the shared report editor, the menu, the templates and the layout are the same at both tags. The notebook copies' hashes match the tag; only their provenance commit moves. Windows 5.3.32 uses Learning learning-v1.1.11; this release moves to learning-v1.1.12 in the fourth commit and to learning-v1.1.13 in the fifth (below).
  - `Content/Examples/README.md` now names tag v5.3.32 and the workbook's SHA-256 (`8878b9c9…`); it had still named commit `c956b122`'s file, from before Windows corrected the GMAT heading on 9 October.
  - The Windows code the Mac rewrote and watches (`MIRRORS` in `Tests/test_measurement_check.py`): no segment differs between the two tags, and the check passes.
- Dependency updates, in a second commit, on Iain's instruction of 5 December typed in the Mac session: "Always check for dependency updates before making releases, and include them in the release."
  - The rule, agreed with the Windows session: every security fix, and updates within the same major version. Packages shared with Windows take the versions both platforms take. This commit also took new major versions that the rule did not cover, with no security reason: `Microsoft.IO.RecyclableMemoryStream` 4.0.1 and TypeScript 7.0.2, both Mac only, esbuild 0.28, which Windows also took, and the CI actions' new major versions, which move them off Node 20. Iain's later word for all updates (fourth commit) covers them.
  - The check is read-only. It queried NuGet (with its vulnerability feed), the .NET release metadata, npm (with its advisories), PyPI and GitHub directly, and R's current release through r-hub's rversions service. The script is kept with the release logs.
  - .NET. The app is built with SDK 10.0.404 and carries runtime 10.0.15; it carried 10.0.12, and 10.0.13 to 10.0.15 are security releases. Roslyn (`Microsoft.CodeAnalysis.CSharp` and `.VisualBasic`) moves from 5.9.0 to 5.12.0, as in Windows 5.3.33 (5.3.32 has 5.9.0), and `System.Drawing.Common` from 10.0.0 to 10.0.15, the .NET runtime's version.
  - The Excel stack, Mac only:
    - NPOI 2.7.4 → 2.8.1. The second commit took 2.7.6, after the licence and dependency review that `Docs/cross-platform-acceptance-2026-10-12.md` asks for; the third took 2.8.1 on Iain's acceptance of its licence (below). Both are recorded there. 2.7.6 removed `POIFSFileSystem.HasPOIFSHeader`, so `FullEngine/WorkbookImport.cs` compares the eight-byte OLE2 signature itself. The times-of-day assertions on the legacy `.xls` in `Tests/test_excel_compatibility.py` depend on that path, and they pass.
    - `Microsoft.IO.RecyclableMemoryStream` 3.0.1 → 4.0.1 (no API NPOI uses changed) and `BouncyCastle.Cryptography` 2.6.2 → 2.7.0.
    - ClosedXML's own dependencies are pinned at their newest releases within its ranges: `DocumentFormat.OpenXml` and its Framework 3.1.1 → 3.5.1, `System.IO.Packaging` 8.0.1 → 10.0.15 and `ExcelNumberFormat` 1.1.0 → 1.2.0, under the same licences, and `SixLabors.Fonts` 1.0.0 → 2.1.3 (below).
    - Licences Iain accepted, in a third commit. He typed in the Mac session on 5 December: "I have viewed and accept the licenses for NPOI 2.8 and SixLabors.Fonts 2".
      - NPOI 2.8.1: its NuGet binaries carry the OSMF EULA beside the Apache-2.0 source licence, and `AcceptNPOIOSMFLicense` in the project file records his acceptance. 2.8 replaced the SixLabors libraries in NPOI's own dependencies with SkiaSharp, and dropped NSax. SkiaSharp, SixLabors.ImageSharp and NSax are not shipped, and the BIFF8 writer and number reader use none of them; NPOI.Core 2.8.1 references no SixLabors assembly, and SixLabors.Fonts ships only for ClosedXML (below).
      - SixLabors.Fonts 2.1.3, which only ClosedXML uses: the Six Labors Split License licenses it to open source software such as StatsDirect under Apache-2.0. 2.2.0 and later stop the build without a Six Labors licence key, so the pin is 2.1.3, the last 2.x release without that check.
    - The notices: the three `Content/Licenses` files are renamed for their new versions. BouncyCastle 2.7.0's text adds an MIT heading and the year 2026, and NPOI 2.8.1's notice adds the OSMF EULA after the unchanged Apache-2.0 text. `Content/EXCEL-THIRD-PARTY-LICENSES.txt` names the new versions and their source commits. Its SixLabors.Fonts entry gives only the licence granted, Apache-2.0, with its text, as the Split License asks; ExcelNumberFormat's source is now named by its commit. The other licence texts are unchanged.
  - The R installer moves from R 4.6.1 to 4.6.2 (CRAN, 29 October 2026; Windows moved on 31 October). The download matched CRAN's published SHA-1. It is signed by "Developer ID Installer: Simon Urbanek (VZLD955F6P)" and notarised. Its SHA-256 is pinned in `Sources/RInstallation.swift`, and `Tests/r-installation-test.swift --fetch` passed on a real download.
  - Web packages:
    - Grid, Mac only: lodash 4.17.21 → 4.18.1 (GHSA-r5fr-rjxr-66jc, high, and GHSA-xxjr-mmjv-4gpg); esbuild 0.25.10 → 0.28.2; @types/react 18.3.24 → 18.3.32; TypeScript 5.9.2 → 7.0.2, which nothing runs (esbuild strips the types). Also a pnpm override of minimatch to 11.0.10, for GHSA-g3hv-75wg-m249 and GHSA-c859-jr93-m5j4. Minimatch reaches Grid at build time only, through the grid's CSS library, and is not in the bundles.
    - The report editor updates docx 9.7.2 → 9.16.2, DOMPurify 3.4.17 → 3.5.1 (GHSA-hrxw-jjj6-2g2j, high, and GHSA-qm7q-q8h9-jg8q), emf-converter 4.18.1 → 4.29.1 and esbuild 0.25.10 → 0.28.2. Windows 5.3.33 matches this commit's `package.json`, lockfile, workspace file and licence notice byte for byte. Five of its editor source files are older Mac versions. The fourth commit takes marked and emf-converter to their new major versions. The release-age exception for emf-converter 4.18.1 goes. The editor's licence notice is 1,012 lines shorter: docx 9.16.2 no longer brings jszip, xml, xml-js or hash.js, nor the 14 packages they depended on, and brings fflate 0.8.3 instead. emf-converter 4.29.1's notice adds libwebp's BSD-3 licence, for its new WebP decoder.
    - Both DOMPurify advisories concern `SAFE_FOR_TEMPLATES`. No StatsDirect call sets it, on either platform.
    - Learning: its bundles are rebuilt with esbuild 0.28.2. Its DOMPurify and KaTeX move only with the shared statisticalhelp Learning tag, in the fourth commit, because `Learn/import_upstream.py --verify` requires Learn's manifest to equal the tag's.
    - pnpm 11.19.0 → 11.29.0 in Grid and the report editor (12.26.0 in the fourth commit). The bundles rebuild unchanged from the lockfiles.
  - CI: actions/checkout v7.0.1, setup-dotnet v6.1.0, setup-node v7.2.0, setup-python v7.1.0 and cache v6.1.0, each pinned by its commit. All run on Node 24 (the fourth commit moves CI to Node 26); the v4 and v5 pins ran on Node 20 under GitHub's deprecation notice. nbformat 5.10.4 → 5.11.1 in CI. The local notebook environment stays at 5.10.4, because it has Python 3.9 and 5.11 needs 3.10.
  - Locally, Node 24.23.0 (security releases since 24.21.0), then Node 26.14.0 with the fourth commit.
  - `build.sh` now replaces the app's Content folder as a unit, as it does the engine. A local rebuild had kept the three old licence file names beside the new ones, which `Tests/test_packaged_content.py` caught. CI and release candidates build from a fresh checkout and were not affected.
  - What this commit left out is in the fourth commit, apart from the items that commit still leaves out (below).
- All dependencies, in a fourth commit, on Iain's word of 5 December typed in the Mac session: "you may as well update all dependencies so that the windows version can update all of its dependencies too". The Windows session had the same word from him at 17:12 UTC; Windows takes the shared major versions in 5.3.34.
  - The report editor, shared with Windows, which re-imports this commit: marked 4.3.0 → 18.4.0 and emf-converter 4.29.1 → 5.0.8.
    - marked: the editor uses it only for notebook Markdown cells, through `marked.parse` with the default renderer, and sanitises the result with DOMPurify. `Report/import.mjs` no longer passes `mangle` and `headerIds`, which marked removed in 8.0.0; their 4.x effect (no heading ids, no address mangling) has been the default since 7.0.0. Notebook Markdown now follows CommonMark 0.31.2.
    - emf-converter: 5.0 splits its browser build into chunks loaded with `import()`. esbuild inlines them, so `Content/Report/import.js` has no dynamic import. `convertMetafileToSvg` and every option StatsDirect passes are unchanged.
    - The licence notice changes only in the two version headings.
  - pnpm 11.29.0 → 12.26.0 in Grid and the report editor. pnpm 12 pins itself: each lockfile now begins with a document naming pnpm 12.26.0 and the integrity of its native binary for each platform. The Grid bundles do not change.
  - Learning moves to learning-v1.1.12 (statisticalhelp `0c8f40a6`, tag object `b9cf0f30`, tagged at 16:20 UTC on 5 December). It changes only Learning's `package.json` and lockfile: DOMPurify 3.4.17 → 3.5.1 (the two advisories above; `SAFE_FOR_TEMPLATES` is not set here either) and KaTeX 0.19.0 → 0.19.1. Both bundles built from Learn, `Content/Learn/app.js` and AI Assist's transcript `Content/AI/conversation.js` (used by the worksheet, report and script assistants), now carry DOMPurify 3.5.1 and KaTeX 0.19.1; the KaTeX stylesheet and the notice are rebuilt too.
  - OpenAI's Codex app-server 0.157.1 → 0.174.0 (`rust-v0.174.0`, 4 December 2026, the newest stable release), which the Windows session reports for 5.3.33:
    - The archive is 132,787,030 bytes with SHA-256 `6ec329efb81f4e95b0f235413fc1051bacf5bd048dcfed27bc539751fc454fa0`, as GitHub's release lists it. `bin/codex-app-server` passes the app's publisher requirement (OpenAI OpCo, team 2DC432GLL2).
    - The package no longer carries zsh (since 0.163.0) and adds `bin/codex-exec-server` (since 0.166.0), which the app-server never starts: the local environment runs inside the app-server process, and the host passes no environments. `Content/Tutor/runtime.json` pins the five files' sizes and hashes, and `maximumBytes` rises from 120 to 160 MiB. The first AI use after updating downloads the component again (about 127 MB).
    - The real 0.174.0 runtime, signed out, passed `Tests/probe-chatgpt-runtime.py` with the new config under `--strict-config`.
  - The tutor config, on Iain's choice in the Mac session ("Add both"): `goals = false` under `[features]`, and `[agents] enabled = false`, because `multi_agent = false` alone does not remove the sub-agent tools when the model catalog names a multi-agent version. The file is now identical to Windows 5.3.33's (`release/5.3.33` at `076bd952`, which has both on Iain's word in the Windows session) apart from line endings. Strict config accepts both keys at 0.157.1 and 0.174.0.
  - Two licence notices that the Mac app has lacked since its first release, found by the independent review of the earlier commits: `Content/Licenses/Antlr4.Runtime-4.6.6.txt` (the ANTLR runtime the engine ships: its BSD licence and its package's third-party notices) and `Content/Licenses/StatsDirect-engine-BSD-notices.txt` (the Mersenne Twister and the CSV grammar compiled into the engine, items 7 and 8 of Windows' own notices, word for word).
  - CI moves to Node 26 (26.14.0 LTS, as Windows' CI) and installs corepack 0.37.0 from npm, because Node 25 and later no longer include it. Locally, Node 26.14.0 and corepack 0.37.0. Every bundle rebuilds byte for byte from clean offline installs.
  - Left out, with reasons:
    - In Grid, React 19 (with its types) and marked 18: the grid library's newest release, Glide 6.0.3, accepts only React 16 to 18 and marked 4. Its prerelease 6.0.4-alpha24 accepts React 19 but needs marked 16.
    - SixLabors.Fonts 2.2.0 and later: 2.2.0 needs a Six Labors licence key in every build, and 3.x is outside ClosedXML 0.105.1's range.
    - `System.Drawing.Common` and `System.IO.Packaging` 11.0.0: they belong to .NET 11, and both platforms ship the .NET 10 runtime (10.0.15).
    - npm 12: Node 26.14.0 brings npm 11.21.3, which CI uses too.
- Learning learning-v1.1.13, in a fifth commit. Iain chose it in the Mac session ("Take it in 1.1.19"). Mac Codex then relayed his request: "Please ask the Windows session to merge StatisticalHelp PR #40 and tag learning-v1.1.13, then have Claude run CI and repeat the live checks on Mac 1.1.19, including the 90% follow-up."
  - The Windows session merged statisticalhelp pull request 40 and tagged the merge, as Mac Codex relayed: `7617bceb` (tag object `357066be`, tagged at 20:31 UTC on 5 December). Its tree is that of the reviewed head `38f318c3`. Windows pull request 99 (5.3.34, not yet merged) pins the same tag.
  - Learning renders with marked 18.4.0 (4.3.0 before). Learn's `package.json` and lockfile take the package's pins, and both bundles built from Learn are rebuilt. DOMPurify, KaTeX and highlight.js are unchanged.
  - The page keeps the text marked 4 gave each block in the layouts that `code-blocks.test.mjs` pins. The shared examples grow from 37 replies and 9 clicks to 55 and 28. Of the 55, 25 are recorded as layouts where the page differs from the readers.
  - The Mac session's review of the tag found a new way for the page and the readers to differ. Under a tight numbered step, marked 18 ends a fence early, at a code line nearer the margin than the step. It does so when that line starts with `>` (an R console prompt) or an HTML block tag such as `<div>`, or follows a line that looks like a heading, fence or rule relative to the step. Marked 4 did not. The step's closing fence then opens a block that swallows the next one.
  - With the earlier click rule (the block at the position when it shows the clicked code, else the first block that shows it), Open in R on a later block could then open a script without the code between an earlier copy of its code and itself. Released apps on both platforms could do the same in rarer layouts.
  - The click rule, agreed with the Windows session and written into the tag's `HOST-CONTRACT.md` and its reference matcher, `code-blocks.mjs`:
    - Open in R and Run in this R session send `before`, the code the page shows in each of the message's R blocks before the clicked one.
    - The host uses its own R block at the clicked position only when that block shows the clicked code and its R blocks before it show `before`. It never looks for the code elsewhere. Otherwise it opens or runs nothing and shows its notice.
    - Copy goes by the text alone. It copies only when every block that shows the text holds the same code.
    - In the reference, a `before` that is not a list of strings, one for each earlier R block, matches nothing.
  - The Mac:
    - `ConversationRScript.findBlock` follows the reference. Its callers refuse a `before` that is not a list of strings, which the reference does inside its matcher.
    - Open in R in Learning, Script AI and Worksheet AI, and Run in this R session in Script AI, pass `before`. Copy in the two panes goes by the text alone, with the same-code rule.
    - For Open in R and Run, a `code` that is not a string matches nothing too, and the pane says so. The page always sends a string; this covers a malformed post.
    - The transcript page forwards `before`. It offers Run in this R session only where the pane's R blocks up to the block show the page's code.
    - Worksheet AI's Copy now shows the notice when it cannot match the block, as Script AI's does and as the contract has said since learning-v1.1.6. It had been silent.
  - An adversarial review of the Mac's changes had three reviewers, then a verifier for each of their six main findings. It confirmed four things, fixed here:
    - AI Assist's transcript page keeps the code buttons' attribute (`data-code`) only on buttons placed as the shared renderer places them, in a code block's bar beside its code. Raw HTML that marked passes through in a reply's text, after an inline tag such as `<code>` in the same paragraph, can carry the attribute. The page now removes it from such elements when it renders. Before, such a reply made the whole conversation fall back to plain text, with no code buttons. That happened in Run and Suggested R code modes before this commit, and in every mode with this commit's first version, which read every R button's block for the Run check. Raw HTML that copies the whole structure of a code block is still counted; the host then refuses the clicks after it, with the notice.
    - The reader finds line breaks unit by unit, as the reference does. Foundation's replacing and splitting compare characters, so they misread a line break that a combining mark such as U+0301 follows. In any reply, a lone CR was no break and a CR LF was read wrongly. In the Foundation-backed strings of a saved Learning record, an LF was no break either. Such a reply was read with blocks the page does not show. This is older than this commit. Under the click rule it could refuse a click, or let the pane's Copy R code, Open R code and Run in this R session, or a later message's script, take fence and prose lines as code.
    - The new UI checks did not depend on `before`: position and text alone decided all their clicks. The tests below now include clicks that only `before` decides.
    - The R console's Run check could not tell the rule from a check of the block alone or of the whole message.
  - The review's findings that were not verified led to more checks and to the refusal of a `code` that is not a string.
  - Tests:
    - The conversation-R driver reads all 55 replies and matches all 28 shared clicks, 16 of them with `before`. A `before` with one entry too few or too many matches nothing. Two replies with a combining mark after an LF, a CR and a CR LF read as the reference reads them, as Swift strings and as Foundation strings.
    - The Script AI suite clicks Open in R on each R block of the review's reply. Each shows the notice and opens nothing. With the earlier rule, on the same page, Open in R on its second R block opened a script whose earlier blocks held the cut block's console lines (`> mean(x)`, `[1] 2`) and the swallowed `mean(x)`. The page shows none of them as R code before that block.
    - Open in R on the second R block of the shared reply "a closing fence followed by a tab, then two blocks with the same code" opens nothing and says so. Only `before` tells that block from the pane's.
    - A reply that repeats `mean(x)` opens the clicked block with each R block before it.
    - A reply whose text carries `data-code=r` in raw HTML renders, and its R block opens.
    - Open in R posted as the page posts it, with a `before` that is not a list or a `code` that is not text, opens nothing and says so. With no `before`, as an older page sends it, it opens by position and text.
    - The R console suite expects Run on five replies as `---|RRRR|---|RRR-|R`: the review's reply, the repeating reply, the fence-and-tab reply, the shared reply with a quoted block that shows an earlier block's code, and the raw-HTML reply. A check of the block alone would give `-R-` for the third, and one of the whole message `----` for the fourth. Asked to run the review's last block, the pane runs nothing. Run posted for the fence-and-tab reply's second block runs nothing. Both say so.
    - The Worksheet AI suite posts Open in R on a Suggested R code block with a `before` one entry too long, then with one that is not a list. Each opens nothing and says so. Copy and Open in R on a block the page shows with an extra line copy and open nothing, and say so; the page does not say Copied.
    - The WebKit integration suite clicks Open in R in Learning on the fence-and-tab reply's second R block. It opens nothing, and the page shows the notice.
    - Each fix was taken out in turn, and its new checks failed:
      - without the page's removal of the stray attribute, the Script AI suite fails where it reads the page's R blocks: the raw-HTML reply has two R buttons with no code block before its own;
      - with `before` dropped in AI Assist's transcript, the Script AI suite fails at the fence-and-tab block (it opens a script whose first R block holds fence lines and the next block's code), the R console suite at the posted Run, and the Worksheet AI suite at the first posted click;
      - with `before` dropped in the Learning host, the WebKit integration suite fails at its Learning click, which opens a document and shows no notice;
      - with Foundation's splitting back, the conversation-R driver fails on the combining-mark replies;
      - with the earlier matcher, the Script AI suite fails as described above.
  - For the next Learning tag, agreed with the Windows session:
    - The shared `bindRichText` binds any element that carries `data-code` and counts any that carries `data-code=r`. So on the Learning page, Open in R on an R block after such an element does nothing and shows no notice. With learning-v1.1.12 it opened the block by its text. Windows' AI page will also bind only the renderer's own buttons.
    - The shared examples gain replies with a line break before a combining mark. Windows' reader and the reference already read them as the Mac now does.
  - Left out: emf-converter 5.0.9, published at 20:13 UTC on 5 December with one fix (a line of EMF+ text made only of spaces). pnpm holds a package for a day after its release unless it is excluded by name, and the report package is shared with Windows, whose pull request 99 (5.3.34) also has 5.0.8. It goes in with Windows at the check before release.
- Checks before the one full GitHub Actions run, all on the fifth commit's tree, with their results in the pull request:
  - the build and its bundle checks, `test.sh`, the CI's Excel and data file tests, the help and tutor import checks, the update checks and `Scripts/test-tutor-protocol.sh`;
  - eleven suites, with both app data folders compared before and after. Nine drive a window, eight in StatsDirect and one in the grid selection harness. AI sharing and conversation R run at the command line. The other window suites cover worksheet, report and script AI, report export, tutor setup, Learning recovery, WebKit integration and the R console;
  - live ChatGPT on this build with the public Example workbook (PEFR), checked for:
    - paired t with agreement at 99% and at 95%: nothing of the report sent before Yes or after No; the level sent only after Yes; an R script that draws the agreement chart and prints the four results; R's figures;
    - after a first answer at the report's level, a 90% follow-up on each report: 90% credible and predictive intervals; the limits of agreement and their chart at the report's level; new figures left to R;
    - a question with no report: 95% said and used.
- Not the same as Windows: as for 1.1.18, and:
  - Edited levels in forms the engine never prints (it writes the level with "0.##"). A trailing zero such as "95.0" is sent as 95, the same value, where Windows writes 95.0. A level with more digits than .NET's decimal holds is kept here, where Windows rounds it (pull request 52).
  - The Learning tutor. Windows 5.3.31 also gives its Learning tutor the paired level field. The Mac's Learning tutor reads reports in its own way and does not get it. Both sessions record this.
  - The shared report editor's packages. Windows 5.3.32 has docx 9.7.2, DOMPurify 3.4.17 and emf-converter 4.18.1, built with esbuild 0.25.10 and pnpm 11.19.0, so its Word export zips with jszip where the Mac's uses fflate, and its importer has no WebP decoder. Its DOMPurify is within both advisories, which concern `SAFE_FOR_TEMPLATES`. Neither platform sets it. Windows 5.3.33 matches the second commit's `package.json`, lockfile, workspace file and licence notice byte for byte. Five of its editor source files are older Mac versions. Until Windows 5.3.34 re-imports the fourth commit's, the Mac alone has marked 18, emf-converter 5 and pnpm 12 there.
  - The click rule: until Windows 5.3.34, Windows' hosts use the earlier rule (above).
  - Run in this R session on one block: the Mac's page greys the button wherever the pane would refuse the block. Windows offers it, and a refused click shows the notice and runs nothing. With the same rule, from Windows 5.3.34, both run the same blocks.
  - Raw HTML with `data-code` in a reply: the Mac's AI Assist page ignores it (above). Windows' AI page binds and counts any raw button that carries it. In 5.3.33 the host then finds the clicked code by its text. In 5.3.34, with the click rule, Open in R and Run on the blocks after such a button do nothing and show no notice. Windows will bind only the renderer's own buttons in a later release.
  - A click posted with a `code` that is not a string: the Mac opens and runs nothing and shows the notice. Windows reads it as empty text: its AI page then does nothing and says nothing, and its Learning host goes by position alone. The page never sends one. Windows will refuse it in its next release.
  - Learning and AI Assist's transcript: Windows 5.3.32 has learning-v1.1.11 and 5.3.33 learning-v1.1.12, both with marked 4. Until Windows 5.3.34, the Mac alone renders them with marked 18, which shows some layouts' code blocks differently (the shared examples' layouts marked `page`).
  - AI Assist's transcript: Windows builds its conversation page with marked's `breaks` option (pull request 99 keeps it for 5.3.34), so a single line break in a reply's text shows as a break. The Mac builds the shared module as it is, so it shows such a break as a space. The option does not change code blocks.
- Not tested: the signed build (it is built from `main` after the merge and walked through before publication); macOS 14 on screen; the words and the click rule on Windows, which are the Windows session's record.

## Mac 1.1.19 — 6 December 2026

- The follow-up fixes two failures in the 5 December live walkthrough. Approving a report read could prompt an interpretation while a Bayesian question was waiting. A 90% follow-up after a script with one shared level could also move the report's agreement limits and chart to 90%. The live build used product commit `66f85261`. The local test tree `eac5be54` adds a worksheet harness change only.
- The report read card is tied to the original question and the report revision. Yes resumes that exact question while keeping the acknowledgment and any Data used receipt in the local transcript. The separate interpretation offer still starts an interpretation. No and a stale Yes send no new turn. An allowed paired t result supplies its displayed mean and agreement confidence levels separately. The advice about `agreement_level` is conditional on providing R code.
- The Bayesian R guidance calls for separate `bayesian_level` and `agreement_level` assignments even when the values are equal. For a Bayesian-only override it says to change the credible and predictive intervals and keep the original displayed agreement limits and chart level. With no result to match, the draft answer uses 95% and left-minus-right differences by default. An explicit requested level or subtraction order takes precedence.
- Local checks on the `66f85261` product code and `eac5be54` test tree passed. Evidence is in `.build/followup-logs`. Worksheet AI recorded 490 passes, Report AI recorded 77 and the tutor protocol suite passed on the final product code. Script AI recorded 96 passes on the earlier combined patch `442590e2`. The local Release app passed the strict ad-hoc signature check and its bundled tutor instructions matched the source. GitHub Actions run 47583447359 was green on the earlier `ba04aa8d` tree.
  - The native worksheet tests check the exact resumed question with and without a prior worksheet receipt, a second click, a stale report revision, refusal and withheld pre-approval traffic. They opened and ran the original and 90% follow-up scripts with the 95% and 99% reports, including the follow-ups after a legacy one-variable script. R ran the scripts unchanged and returned the expected levels, figures and chart.
  - The native report tests check the displayed mean and agreement levels in permitted focused and paged results, including a result whose mean interval is 99% and agreement limits are 95%. The paged test also checks that the conditional R note is attached to the result with a valid agreement level.
- The independent live walkthrough used only the bundled public Example workbook and reports made from it, with a copy of the local Release app. At both 95% and 99%, Yes answered the pending Bayesian question. The 90% follow-up retained the report's ordinary limits of agreement and chart title after both a two-variable script and a legacy one-variable script. The 12 generated scripts were saved unchanged and run with `Rscript --vanilla`. Printed results matched the R reference to the displayed precision. The plain interpretations and plain-words questions gave no R code. The standalone analysis at a 99% app setting said and used 95%, and honoured an explicit reversal of the paired difference.
  - Each live route ran once per applicable level. No and stale Yes were checked live at 95% only. The stale check changed the report's alignment. One reply referred to a requested plot without a specific plot request. The app data and preferences were restored. The walkthrough exercised the local app copy before release signing and notarisation.
- In release preparation, the report and script instructions' 11-line block was matched byte for byte to Windows `94dde201`, and the worksheet's subtraction sentence was moved to the same position without changing its words. The mock prompt smoke checks and tutor protocol passed on that preparation tree. The live walkthrough above used the earlier `66f85261` product build.
- Typing `yes` or `no` answers the report permission or interpretation card that is showing. StatsDirect trims surrounding whitespace and newlines, removes trailing full stops, and matches the whole remaining text without regard to case. A report card covered by an analysis offer receives no answer. If a connection or a pending example save blocks a typed Yes, the card and draft stay available. No is handled locally. Windows 5.3.35 uses the same full-stop rule (`1b180769`, integrated at `37f4d66d`).
  - The native worksheet suite checks that ` YES. ` resumes the original question, typed Yes starts an offered interpretation, and No with or without full stops sends nothing. Near misses, including `Yes please.`, and exact answers with a hidden report card, a scale card or no card go through as ordinary chat. The hidden card grants no report access. The mock returns a response to ordinary answers only when the driver expects one.
  - The suite also checks that an unavailable mock account leaves the card and draft ready for reconnection, a second typed Yes stays in the reply field while the first reply runs, and only the button's acknowledgement appears in the transcript. Typed and clicked Yes both refuse a changed report. The inline No button remains covered.
  - Known differences from Windows, identified in source review. On Mac, a clicked Yes while signed out retires the card and places the original question in the reply field. Mac refuses a Yes on a revised interpretation offer, retains the card when AI Assist is hidden, returns silently from Send when online AI is disabled by policy, and answers the card as drawn. Windows keeps the card for sign-in, accepts Yes on a revised interpretation offer, clears the card when AI Assist is hidden, shows the policy message on Send, and refreshes guidance before answering, dropping the answer if the card changed.
- Regression selections are now checked against the rows of the selection they are matched to, following Windows `69d0f55c` and `03af52b6`. This covers multiple linear, logistic, Poisson, Cox and conditional logistic regression. Each predictor column chosen on a worksheet must give the same number of data rows as the outcome, the Cox times or the matched sets, and come from the same worksheet rows. StatsDirect checks the number first, then the rows, one column at a time, before it reads any column, so before any reference-category question. If a column fails, the form shows Windows' message and asks for the predictors again. The weights, exposure, totals, events, strata and case-control columns of those regressions get the same check after their count, with Windows' message for a selected column. Typed or pasted data have no worksheet rows, so only their number of rows is checked. The form now keeps the blank line between such a message and its advice, as Windows' message box does.
  - `Tests/test_predictor_rows.py`, run by `test.sh`, records 90 checks, all passing. 39 of them fail with the `4cf156ed` engine, where misaligned predictors ran to completion.
    - Predictors: a row lower, a row higher, a row short, a row long, the header row read as data, two columns, a one-cell area (Windows' original case), one-row ranges for the singular words, an outcome from another workbook, typed predictors, and the other four regressions.
    - Other columns: each is refused when chosen a row lower and accepted on the rows it is matched to. Also checked: the number of rows is reported before the rows, a column from another workbook is refused, a column on another sheet is accepted, typed outcomes and weights are accepted, and simple linear regression is not checked.
    - A refusal must come before any reference-category question, with Windows' exact words. An accepted selection must lead to the next question, without an error, or to a completed analysis.
  - Known differences from Windows:
    - The Mac's worksheet answer gives one row range for all its columns and never contains hidden rows. So the heading the message names is the header row when the data start directly under it.
    - The message texts were copies of Windows' `Formatting.cs` until the engine was pinned to 5.3.35. The Mac now calls Windows' own members (see the pin below).
- An allowed report is now read before the user is asked for anything it shows, following Windows `00acfb39` (5.3.35). In the live walkthrough of 6 December, one resumed turn in three asked for the confidence level of the limits of agreement instead of reading the report the user had just allowed.
  - The agreement guidance now ends: "If you cannot determine the confidence level, read it from the report with statsdirect_read_report_results when that tool is available, and ask for it only if the report does not show it." It replaces "ask for it" in the worksheet, report and script instructions and in the question's agreement line, in Windows' words.
  - With the allowed report in front, a worksheet question now carries Windows' line that the user has allowed StatsDirect to read the report in front and that its results are to be read in this turn before the user is asked for anything they show. It follows the report's own lines and comes before the data line. It is not sent before the user's Yes or with the worksheet in front.
  - The displayed level of the limits of agreement ("For this result: …", the note the report tool already gave with each paired result) now also goes in the question, after the agreement and direction lines and before the source line, where Windows has put it since 5.3.34. Worksheet AI Assist reads it from the allowed report's displayed results, the text `statsdirect_read_report_results` gives, just before the question is sent, as Windows does; with the worksheet in front it reads the report last read in the conversation. Report AI Assist takes it from the shared focused result.
  - Checks: the tutor protocol test pins both new lines in Windows' words and the level at 90, 95, 99, 99.9 and 95.5%. The worksheet mock pins the whole first line of every question in Windows' order (agreement, direction, level, source, report in front, data) at the level of the report the lines come from, 95% or 99%. With the worksheet in front, that is the report the conversation last read: after the 99% report A3 was allowed, the next question asked with the worksheet in front carried A3's 99%, read while A3 was not in front. The report mock pins the level line after the direction line.
  - Local results on this change, before the pin: build; `test.sh` (4,283 passes, JavaScript 257 of 257); the tutor protocol test; and the app suites worksheet AI (520), report AI (77), script AI (96) and AI sharing (1), with the app data unchanged afterwards. Logs are in `.build/rel-logs/mac-1.1.19-item3`.
  - An independent review of this change (two readers against Windows `v5.3.35`, each finding checked by another) confirmed the words and their order and found one fault. A report is drawn again each time a result is added to it, and StatsDirect's offer to interpret the new result can be answered Yes before that has finished. The read for the level then failed and the level line was left out. The worksheet suite met this once on the pinned tree, at the interpretation step. The Mac now waits for the report to finish drawing, for two seconds at most, before it reads the level. Stop ends the wait.
  - Checks added after the review. The worksheet driver sends a question while the allowed 99% report is being drawn again and requires its level line; without the wait the read fails there. The worksheet mock now refuses a first line it does not recognise. The report driver checks the whole order of the question's lines with the workbook shared too (agreement, direction, level, any source, data). The script mock requires that no level line is sent, since no report is shared there.
  - Known differences from Windows:
    - If the report cannot be read for the level (still being drawn after the two seconds, or changed or moved from the front during the read), Windows leaves out all of the report's lines. The Mac leaves out the level line only, because its other lines come from the results' own HTML.
    - The Mac reads the level only from a limits of agreement row in the form the engine writes. Windows' pattern for that row is looser, so the two can differ for a result edited by hand. This is older than this change.
- The engine pin moves from v5.3.32 = `b07435c5` to v5.3.35 = `e841d0d1` (tag object `b1fe468e`), on Iain's request of 6 December in the Mac session: "re-pin on v5.3.35". Windows 5.3.35 was published that morning.
  - Of the 881 recorded engine files, two change: `StatsDirectUI/Utilities/Formatting.cs` and `StatsDirectUI/StatsDirectUI.csproj`. None is added or removed. The recipes, the reference scripts and the shared report editor are unchanged, so no bundle was rebuilt.
  - Learning moves to `learning-v1.1.14` = `b2698e7b` (tag object `8d190bb6`), the package Windows 5.3.35 ships: 32 files, host contract 1, no change to the Mac host.
  - `FullEngine/HostParameters.cs` now calls Windows' `Formatting.PredictorRowCountMessage`, `PredictorRowsMessage` and `SelectedRowsMessage` and keeps no copy of their words. `Tests/test_predictor_rows.py` checks that the pinned `Formatting.cs` has each member and now records 97 checks, all passing.
  - Two records of Windows' source moved with the pin: the line numbers cited in `FullEngine/MeasurementChecks.cs`, and the three report-card lines `Tests/test_measurement_check.py` mirrors, which Windows renamed.
  - The pin was rehearsed first on the same commit, before the tag existed. The candidate's tree is the rehearsed tree plus the report-reading change above.
  - Local results on the pinned tree with the review's fix: build; `test.sh` (4,283 passes, JavaScript 260 of 260); the tutor protocol test; worksheet AI (521), report AI (78), script AI (96) and AI sharing (1), with the app data unchanged afterwards. On the pinned tree before that fix: Learning's own tests (60 of 60), report export (96), grid selection (18), tutor setup (15), learning recovery (5), conversation R (47), beta feedback (113) and the R console integration (165). The fix touches only the reading of the level and the AI Assist tests. Logs are in `.build/rel-logs/pin-5.3.35`.
  - GitHub Actions run 47635771836 on `793cdf38` passed every step except the last, the WebKit integration driver, which timed out on both attempts waiting for the native interface (`StatsDirectFeedback/group-identifier.swift:15`, then `form-contract.swift:18`). The fault was in the tests, not the program, and is the one that failed run 47285360016 on 4 December. The grid publishes its commands anew after the render that follows a load, and Select All takes the extent of the worksheet its commands were published for. The two checks sent Select All straight after loading a workbook, so one that arrived before the render selected the previous worksheet's extent and the check then waited for a selection that never came. Both now wait for the new commands before selecting, as the large-table check has since October. The Mac parity driver, which selects all after File ▸ Open, now sends Select All again until the opened file's columns are selected. On this Mac with the change: the WebKit integration suite (113) and the Mac parity suite (21), with the app data unchanged afterwards.
- The signed 1.1.19 candidate built from `692931e5` failed its click-through on 6 December and was not published. The fault was in the Mac's analysis form, not in the engine's check.
  - In the Example workbook, multiple regression with the outcome in rows 2 to 16 and the predictors in rows 3 to 17 was refused with the engine's message about matching rows. The predictors step then came back under "Enter / paste data" with the refused values in the entry table. Continue, with nothing changed, ran the regression: entered data have no worksheet rows, so the engine could go only by their count.
  - `Grid/operation.tsx` gave any refused answer that was not long data to the entry table. A refused answer read from a worksheet now comes back as the same choice of worksheet columns and rows (`Grid/operation-data.mjs` `refusedWorksheetAnswer`), so Continue sends the same rows and is refused again until they are corrected, and the entry table starts empty. An answer from another worksheet, or whose columns have gone, starts again from the current selection. Entered and prepared data, screen forms and the instant editor are unchanged.
  - Tests: a unit test of the rule in `Grid/operation-data.test.mjs`, and a multiple regression in `Tests/form-contract-driver.swift` that is refused, continued unchanged (refused again), corrected and run. That driver fails on the signed candidate's resources and passes on the fix.
  - Iain asked on 6 December for targeted tests, not another wait for the whole of CI before the merge. Local results on `f520d5e2`: build; committed bundles match their sources; packaged content check; Grid tests (164 of 164); the WebKit integration driver (114 passes); the paired t-test (37), analysis (88) and follow-on (104) workflow suites, with the app data unchanged afterwards. The engine and its recipes are unchanged from `692931e5`, whose candidate passed `test.sh` (4,283 passes). CI runs on the pull request alongside the release build, and publication waits for it.

## Mac 1.1.20 (for Windows 5.3.36) — 6 December 2026

Branch `mac-1.1.20-engine-5.3.36`, from `ca80b7f2` (1.1.19), on Iain's word in the Mac session.

- The level of a paired t result's mean interval is named in the question (`46e0c12a`, the Mac port of Windows `e8ab4490`).
  - In the signed 1.1.19, a Bayesian alternative asked straight after an interpretation used a 95% credible interval for a 99% report in one reply of three. The app had given 99% as a field of the result it read. The agreement level, which already had a line in the question, was right every time.
  - A paired t result that displays one interval for the mean now gets a line naming its level and the value for `bayesian_level`, after the direction line and before the agreement-level line, in Windows' words. Two displayed intervals, a shortened result or another analysis give none.
  - Run on that tree: the tutor protocol test, and the report AI (81), Script AI (96) and worksheet AI (523) suites. Both app data folders and the preferences were identical afterwards.
- The shared report editor moves from emf-converter 5.0.8 to 5.0.9. The Mac commits it first and Windows 5.3.36 re-imports this commit.
  - 5.0.9 was published at 20:13:56 UTC on 5 December, so pnpm's one-day hold ran until 20:13:56 UTC on 6 December. Iain asked for it sooner and typed "override the age rule for emf-converter 5.0.9" at about 19:03 UTC, after being told what the hold is for.
  - In place of the last 70 minutes of the hold, both packages were fetched from the registry and compared, with nothing installed or run. Both match the registry's checksums, were published by the package's GitHub Actions with provenance, and have no dependencies and no install scripts. Of 107 files, seven differ: the version in `package.json`, and six characters in each of the six built files, which turn `u=l` into `u=l>u?l:a` in the loop that wraps a line of text, so that it always moves forward. The installed package equals the one inspected.
  - pnpm 12.26.0 makes the exception by adding `emf-converter@5.0.9` to `minimumReleaseAgeExclude` in `Report/pnpm-workspace.yaml`. That line was taken out again after the install and is not committed: from 20:14 UTC the lock file passes the hold without it.
  - Changed files: `Report/package.json`, `Report/pnpm-lock.yaml`, `Content/Report/import.js` (the same six characters) and the version line of `Content/Report/THIRD-PARTY-LICENSES.txt`. The licence is still Apache-2.0.
  - Run on that tree: the report JavaScript tests (8 of 8) and the report export suite (96 passes, including the EMF and WMF charts of the legacy RTF fixtures), with both app data folders and the preferences identical afterwards.
  - After the hold had ended (20:18 UTC), a clean copy of the committed `Report` folder was installed with `pnpm install --frozen-lockfile` and no exception: pnpm reported that the lock file passes its supply-chain policies and left `pnpm-workspace.yaml` unchanged. A rebuild there gave `export.js`, `import.js`, `editor.js` and the licence notice identical to the committed ones.
  - Windows imported this commit at 20:16 UTC with a frozen install and no override: its `Report/package.json` and `Report/pnpm-lock.yaml` have the same SHA-256 values, and its import bundle changes by the same six characters.
- The engine is pinned to Windows `v5.3.36` (tag object `c9200fa7`, commit `22bc01af`), on Iain's word typed in the Mac session at about 20:30 UTC: "the windows session will have a tag for you around 21:00 UTC, then please build and release the new version". The tag was read from GitHub here at 20:54 UTC and is the commit rehearsed before it existed.
  - Of the 881 recorded engine files two change from `v5.3.35`: `StatsDirectUI/Data/WorksheetOrigin.cs` (`FirstDataRow`) and the project file's version. The recipes, the reference scripts and the shared report editor's sources are unchanged (the editor's package and lock files already equalled Windows'); the notebook copies' provenance moves to the tag commit.
  - Windows' other changes in the tag are in its own host: the row check below, the mean-level note above, and its port of the Mac's wait for a report still being drawn (`793cdf38`, in 1.1.19).
- Every selection that an analysis matches row by row to an earlier one must come from that selection's worksheet rows (the Mac port of Windows `ca83bf01`).
  - In 1.1.19 this held for five regressions. Now `HostParameters.CheckSelectedRows` goes by the template alone, as Windows' `MatchesWorksheetRows` does: a selection whose template names the selection whose length it must have, other than the predictors that may be coded, which are still checked as they are read. That is 144 selections of 67 analyses.
  - `WorksheetDataRows` follows Windows': a column read without keeping its rows aligned (`NumericReplaceMissing`, `Variant`) is placed by the first data row recorded with its origin, which on the Mac is the first row of the answer's range; the row-aligned numeric readers and the category and text readers by their range; the rows of any other reader are not known, and then the count decides as before.
  - Not the same as Windows, as in 1.1.19: one Mac answer has one row range for all its columns, the heading is always the worksheet's header row, and no row is hidden. A category column ends at its last value, so a category range with a blank last cell fails the count first.
  - `Tests/test_predictor_rows.py` (146 checks) counts 144 and 67 and the five coded predictors in the pinned templates, as Windows' `PairedColumnRows` does, and refuses a range one row lower, and accepts the matched rows, in simple linear regression (x), Kaplan-Meier (deaths, groups), the scatter plot (x), the bar plot (labels) and crosstabs (second classifier). The count still comes first; rows are compared by number in another workbook or sheet; typed data go by count.
  - Run on that tree at the tag's commit: `./build.sh`; `./test.sh` (4,283 passes; the node tests 261 of 261) and the Learning node tests (60 of 60).
- Version 1.1.20 (`Info.plist`).
- Dependency check (read-only, 6 December about 21:00 UTC): nothing new to take. emf-converter 5.0.9 is in; the .NET runtime 10.0.15, pnpm 12.26.0, the Codex app-server 0.174.0 and the GitHub Actions are at their latest releases; no NuGet package and no npm lock file has an advisory. Left out for the reasons recorded for 1.1.19: SixLabors.Fonts 2.2 and later (a licence-key build step), the .NET 11 packages, and React 19 with marked 18 in the worksheet grid.

## The form offers the rows of the selection it is matched to — 7 December 2026

- Found in the click-through of the signed 1.1.20: after the times of a Kaplan-Meier analysis were read from rows 3 to 42, the form offered rows 2 to 41 for the deaths and for the group identifiers (as many rows from the first data row). Since 1.1.20 the engine refuses those rows, correctly, so the user had to correct what the form itself had offered. Windows offers nothing (each range is selected on its worksheet), so this is the Mac form's own fault. Iain, 7 December, relaying the Windows session: "The Mac's form suggestion of rows 2 to 41 for a 3 to 42 selection is the thing to fix".
- The prompt for a selection that must match an earlier one now carries that selection's worksheet rows as `matchedRows` (`HostParameters.Describe`: only when they are known, as for the row check, and run without a gap), and the form offers those rows (`Grid/operation-data.mjs` `worksheetRows`), saying under the row fields that they are the earlier selection's.
  - The rule itself is unchanged: a matched selection must come from the rows of the selection it is matched to, compared by number, where both are known. No other rows are accepted, so the rows offered cannot pair a value with the wrong row.
  - A rectangle the user selected on the worksheet with exactly the number of rows asked for is kept as it is; if it is misplaced the answer is refused, naming its rows, as before. Rows that are not known (typed or pasted data) are not offered, and the form offers as before.
- Tests: `Grid/operation-data.test.mjs` (the Grid node tests, 165 of 165); `Tests/test_predictor_rows.py` (162 checks: the rows offered in Kaplan-Meier, simple and multiple linear regression, the bar plot and crosstabs, in another workbook, and none for typed data); `Tests/form-contract-driver.swift` in the forms suite (in the app: predictors after an outcome in rows 2 to 8 are offered rows 2 to 8 and the regression runs with them unchanged), with both app data folders and the preferences identical afterwards.

## Worksheet editing and analysis selection on Mac — 7 December 2026

- `Scripts/test-grid-selection.sh` exercises the grid in WebKit. It covers committing a typed cell on blur or export, Escape and Undo, copying or clearing with no selection, keyboard paste from the event clipboard, read-only Excel formulas and keyboard Find.
- `Scripts/test-analysis-workflow.sh` opens the Example workbook, uses the native worksheet context menu by right-click, Control-click and Shift-F10, checks that a second Control-click keeps the cell editor closed, interrupts a renderer during Save, reopens the saved workbook, and checks a dirty worksheet's Close and Save panels. Three actual Excel files distinguish the saved snapshot from a later edit. A desktop walkthrough can pass the app path and `--worksheet-save-only --exercise-save-panel` to confirm the system Save button.
- The same suite picks worksheet cells from the paired t-test and weighted summary forms and checks the values the engine accepted. It exercises range errors, Escape and focus restoration, switching sheets, the minimum window size and two independent fields on a combined form. Existing preselection, grouped inputs and unequal-pair confirmation tests run alongside it.

## Mac 1.1.21 (for Windows 5.3.39) — 8 December 2026

Branch `mac-1.1.21-engine-5.3.39`, from `dd48a6f6` (main: pull requests 56 and 57, the worksheet selection and editing work above), on Iain's word typed in the Mac session: "release 1.1.21".

- The engine is pinned to Windows `v5.3.39` (tag object `95c5fdd2`, commit `93b6fa9f`), read from GitHub here.
  - Of the 881 recorded engine files one changes from `v5.3.38`: the project file's version. The recipes, the reference scripts and the shared report editor are unchanged; the notebook copies' provenance moves to the tag commit.
  - Windows' other changes in the tag are in its own worksheet host: Undo and Redo after results are written into a worksheet, and after its Insert and Delete commands. The Mac worksheet writes results as one Undo step that moves the columns to the right along and back, and Redo writes them again (`Grid/write-back.test.mjs`).
  - Since 1.1.20 (`v5.3.36`) one shared engine source has changed, in `v5.3.38`: `Builtins/Parametric.cs`, where the paired t test refuses when fewer than two rows have a number in both columns.
- Version 1.1.21 (`Info.plist`).
- Run on this tree: `./build.sh`; `./test.sh` (4,304 passes; the node tests 285 of 285).
- Dependency check (read-only, 8 December about 09:40 UTC): nothing taken. The .NET runtime 10.0.15, pnpm, the Codex app-server 0.174.0 and the GitHub Actions are at their latest releases; no NuGet package and no npm lock file has an advisory.
  - Left out: marked 18.4.1 and emf-converter 5.0.14, both published on 8 December 2026, inside the one-day age hold, and both shared with Windows, which carries marked 18.4.0 and emf-converter 5.0.9 in `v5.3.39`. They move with Windows.
  - Left out for the reasons recorded for 1.1.19: SixLabors.Fonts 2.2 and later (a licence-key build step), the .NET 11 packages, and React 19 in the worksheet grid.
- Not the same as Windows: Undo acts on the worksheet shown, so results written into another worksheet are undone from that worksheet; a column with no title is labelled "Column A" where Windows shows "A"; the worksheet's right-click menu has five commands where Windows has 14.
- The first hosted run on this branch (48033533607, on `76a5ef36`) failed at one step of 44, "Analysis selection and forms": a wait in `Tests/worksheet-ux-driver.swift` for the range picker's "only column names" message timed out. The app is not at fault. The picker clears its message when the label of the selection changes, and the test sent Return before the label had caught up with the cells it had just selected, so the message could be shown and cleared at once. The test's `select` now waits for the picker to show the selected cells. Run locally with the corrected test: `Scripts/test-analysis-workflow.sh` (179 passes).

## Mac 1.1.22 (on Windows 5.3.39) — 8 December 2026

Branch `ai-assist-answer-needs-chatgpt`, from `683aaac1` (main, `v1.1.21`), on Iain's words typed in the Mac session: his report ("If I use the AI side bar and select "Help Me Choose" -> "I'm not sure", I just get asked the questions again"), then "do it" for the connection dialog, then "release".

- The fault, reproduced in the released 1.1.21 with the Example workbook: with no ChatGPT account connected, a card answer that the assistant must take further ("I'm not sure", association, agreement, the non-interval scales) left the question card as it was and showed only the small notice under the conversation. "Help me choose a method" then began the same questions again. Nothing was sent.
- The change (`Sources/WorksheetAIPane.swift`): the clicked answer appears in the conversation with a local reply beside the card, "Choose Use my ChatGPT to connect your account first. Then choose your answer again.", and the dialog that Use my ChatGPT opens then opens by itself. The card and its token are kept, no draft is filled, nothing is sent, and a repeated click does not repeat the reply. A typed message without an account behaves as before.
- The engine pin is unchanged: Windows `v5.3.39`, the latest Windows tag when read from GitHub here.
- Version 1.1.22 (`Info.plist`).
- Run on this tree before the version line: `./build.sh`; `Scripts/test-worksheet-ai.sh` on the built app, 527 passes, the three new checks among them.
- Dependency check (read-only, 8 December about 17:35 UTC): the same as for 1.1.21 that morning, nothing taken. marked 18.4.1 and emf-converter 5.0.14 still move with Windows.
- Not the same as Windows: in this case Windows (read from its code at `90b75487` by the Windows session, not run) clears the card, leaves the answer as a draft and starts its connection set-up. The Mac keeps the card and asks for the answer to be chosen again once connected.
- Not changed, on either platform: with an account connected, nothing in the host stops the assistant from showing the same card again after "I'm not sure". Not seen in use.

## Mac 1.1.23 (on Windows 5.3.40) — 9 December 2026

Branch `mac-1.1.23-method-guide`, from `896a0de8` (main, `v1.1.22`), on Iain's words typed in the Mac session: "1.1.23" for the review of Codex's method-guide topic, "Fold, align", and, on going to bed on 8 December, "you have my permission to do all that is needed to get the next version published".

- **"I'm not sure" in Help me choose a method** (Codex's four commits, then `37c05b9a`). The fault in 1.1.22, seen with a live ChatGPT account and the Example workbook: "I'm not sure" on the first question went to the assistant, which showed the same card again. Now StatsDirect asks on this Mac, "What did you measure, and what would you like to find out?", the card is retired, and the description the user sends is what the assistant works from. "I'm not sure" on the measurement scale or the study design is answered by a plain question about the study; the clarify tool answers `user_unsure` and no card is shown. The answers last only while a question about the method selection is open: once a method has been offered, a new typed question starts afresh.
- **Suggested R code.** In the worksheet, script and report assistants a reply's R code follows the explanation in one closed section, with Copy on each block. Several blocks are numbered and, in the script and report assistants, followed by Copy all R code and Run all blocks or Open all in R. The row of R buttons under the conversation (Copy R code, Open R code) is removed; the entry "Script AI: Copy R code beside Open R code" of 19 November no longer describes the pane. A reply stopped before it was complete keeps Copy and Open in R on its completed code; asking to run it says "This reply was stopped before it was complete. Copy the code you need, or ask again."
- **Instructions** (`Content/Tutor`). The worksheet instructions take Windows' paragraph for a detail answered with I'm not sure, word for word but for one sentence: Windows' "When methodSelectionHelp is supplied, it holds the relevant page…" reads here "The packaged guides in the reference hold the relevant pages of the bundled Statistical Method Selection Help.", because the Mac's reference names its Help pages that way. The script and report instructions take Windows' sentence that the R code is shown after the explanation in a closed section.
- **Engine pin**: Windows `v5.3.40` = `3500eefb` (tag object `de7ee477`), read from GitHub here. Of the 881 files the Mac takes, only the version line of `StatsDirectUI.csproj` changes. `FullEngine/MeasurementChecks.cs` cites the moved Windows lines, and the two mirrored segments that changed (the clarify case, the pane's layout rows) were reviewed against the Mac code and recorded again in `Tests/test_measurement_check.py`.
- **Shared dependencies, at the versions Windows 5.3.40 takes**: Learning `learning-v1.1.15` = `c3d95d07` (marked 18.4.1; package files only); the report editor's emf-converter 5.0.14 and marked 18.4.1, with `Report/package.json` and its lock file the same as Windows'. Both lock-file installs passed pnpm's supply-chain policy with no exclusion, the bundles were rebuilt, and the third-party notices change only in the version numbers. The Help publication is the one Windows ships (source `24b51f81`, snapshot `b015cf75`), with the corrected `basics/script_ai.htm`.
- **The Mac's own dependencies**: the bundled .NET runtime is 10.0.16, Microsoft's security release of 8 December (SDK 10.0.405 on the release Mac, its archive checked against the SHA-512 in Microsoft's release metadata), and `System.Drawing.Common` and `System.IO.Packaging` move to 10.0.16 with it.
- **Dependency check** (read-only, 9 December about 04:50 UTC). Left out: the ChatGPT connection component 0.175.0, published at 01:53 UTC that day, and pnpm 12.28.0, which both move with Windows; SixLabors.Fonts 2.2.0, which stops a build without a licence key; the 11.x packages, which need .NET 11.
- Version 1.1.23 (`Info.plist`).
- Run on this tree on the release Mac: `./build.sh`; `./test.sh`; the committed bundles rebuilt identical; the content import checks; and the suites `test-help-pane` 239, `test-ai-sharing`, `test-script-ai` 98, `test-report-ai` 82, `test-worksheet-ai` 534, `test-conversation-r` 47, `test-learning-recovery`, `test-report-export` 102 and `test-r-console-integration` 170, all passing. The hosted run on `37c05b9a`, before the pin, passed (run 48187303952).
- Not the same as Windows: the Mac's script instructions do not describe Run in this R session and Run all blocks as Windows' do. After the investigation is answered in a way that settles the design, the Mac stops listing design as unsure where Windows still lists it; both answer `already_answered` first, so nothing differs for the user.
- Tried with live ChatGPT before the alignment (Codex's topic, 8 December); the aligned build is tried in the signed walkthrough.

## Worksheet AI Assist after 1.1.23 — local candidate, 9 December 2026

Based on `3090a6e1` with the same Windows v5.3.40 engine and Learning v1.1.15. The signed 1.1.23 walkthrough found that a reply could use the first five of the nine PEFR pairs without mentioning the other four. In the Example workbook the same paired t test gives different results.

| Parametric rows, Before minus After | Complete pairs | Mean | Two-sided P |
| --- | ---: | ---: | ---: |
| A2:B6 | 5 | 62.6 | 0.019216 |
| A2:B10 | 9 | 56.111111 | 0.001156 |

The grid reports coverage for the requested columns without reading more values into the reply. AI Assist checks the worksheet snapshots used in the completed R blocks. It lists all delivered reads in Data used, including discovery reads. A subset is labelled above the folded code and in the exported script. An unverified partial binding requires confirmation before Open in R, with Cancel selected by default. An exact user selection or the recorded rows and ordered columns of the approved report in front need no second confirmation. A dynamic lookup retains all candidate snapshots and warnings. Independent code with no binding keeps the scope label without a dialog.

- The Release build, packaged content checks and offline bundle comparison passed. The grid passed 191 tests and Learning passed 60. The worksheet R examples passed 102 cases with 326 checks and 105 R runs. The measurement check passed 123 checks.
- The native Release Worksheet AI suite passed 553 checks, including consent, failed and stopped reads, and both new instructions. The focused run passed 45 checks. It used a local provider fixture with the bundled Example, the real grid and WebKit, and executed the exported code in R. It covered a preview used after a full read, a corrected full read, whole columns, selected rows, mismatched and matching report ranges, ambiguous access, comments and strings, and cancelling or accepting a subset.
- The native Script AI (98), Report AI (82) and interactive console (170) checks passed. They verified folded controls, Run all blocks, preservation of the editor and current R workspace, and copying a completed block without running a stopped reply. The consent, tutor protocol and 46 conversation R checks also passed.
- The Windows session independently passed 2,341 native checks on `4cbfc7e4` and four real R replays. The public Mac 1.1.23 release notes now describe the signed-out behaviour without the historical comparison with Windows. In Windows v5.3.40 the corresponding card retains the question and draft as well (`tests/Learning/WorksheetUnsure.cs`).
- The fixture checked the instruction to mention R code only if a complete block is supplied. Live model wording and the next Developer ID signed package remain to be checked in the [signed-app walkthrough](signed-ai-walkthrough.md).

## Mac 1.1.24 (on Windows 5.3.41) — 9 December 2026

Branch `mac-next-worksheet-ai-complete-data`, from `3090a6e1` (main, `v1.1.23`), on Iain's word typed in the Mac session on 9 December at about 14:40 UTC: "go", in answer to "pin to v5.3.41, build Mac 1.1.24, and publish it when every check is green, including the signed click-through with live ChatGPT (nine pairs, never a silent five)".

- **Worksheet AI Assist and the data rows** (`215d32b5`). Codex's change of the section above, applied unchanged on `3090a6e1` (the tree is the tested `8b6e257f`). A read's result tells the assistant which rows of the requested columns hold data. When a reply's R code uses a snapshot that covers only part of those rows, a note above Suggested R code names the cells in the snapshot and the rows that hold data, the exported script carries the same sentence as a comment, and Open in R asks first, with Cancel as the default. It does not ask when the snapshot is the user's exact selection, or the recorded range of the allowed report that is in front and unchanged.
- **Instructions** (`Content/Tutor/worksheet-instructions.txt`). The two new paragraphs (check `rowCoverage` and read the intended rows before analysing; mention R code only in a reply that holds a complete R block) are word for word those of Windows `v5.3.41` (`StatsDirectUI/UI/Learning/ChatGPTTutor.cs`).
- **The note's look** (`27843096`). The note takes the amber left rule that Windows gives its note (`#ad6300`), with a lighter amber in dark mode.
- **Engine pin**: Windows `v5.3.41` = `d4c270ec` (tag object `722cc256`), read from GitHub here. Of the 881 files the Mac takes, only the version line of `StatsDirectUI.csproj` changes. The Windows lines that `FullEngine/MeasurementChecks.cs` cites and the mirrored segments of `Tests/test_measurement_check.py` are unchanged.
- **Shared dependencies, at the versions Windows 5.3.41 takes**: the ChatGPT connection component 0.175.0 (OpenAI's release of 9 December, 01:53 UTC; the Apple silicon archive is 133,518,953 bytes with SHA-256 `99455054…`, equal to the digest GitHub publishes for the asset, and its four programs are signed by OpenAI OpCo, LLC, team `2DC432GLL2`); pnpm 12.28.0 for the report editor, whose `package.json` and lock file are the same as Windows'. Learning stays at `learning-v1.1.15`. The Help publication is the one Windows ships (source `56b335b8`, snapshot `67388f93`): `basics/worksheet_ai.htm` describes the note and the question, in wording the Mac session checked against this build before Windows merged it.
- **The Mac's own**: the worksheet grid builds with pnpm 12.28.0 too; only its lock file's first document changes, and it equals the report editor's. Both lock-file installs passed pnpm's supply-chain policy with no exclusion, and the committed bundles rebuild identical.
- **Dependency check** (read-only, 9 December about 15:00 UTC): nothing new since 1.1.23 apart from the two above. Still left out: SixLabors.Fonts 2.2.0, which stops a build without a licence key; the 11.x packages, which need .NET 11.
- Version 1.1.24 (`Info.plist`).
- Run on this tree on the release Mac: `./build.sh`; `./test.sh` (4304); the committed bundles rebuilt identical; the content import checks; and the suites `test-worksheet-ai` 553, `test-conversation-r` 47, `test-script-ai` 98, `test-report-ai` 82, `test-r-console-integration` 170, `test-help-pane` 239, `test-ai-sharing`, `test-learning-recovery` and `test-report-export` 102, all passing.
- Not the same as Windows: the question before Open in R. Windows shows a message titled "Check the data rows" with Yes and No, No being the default. The Mac shows a sheet, "Open R code for only these rows?", with Cancel and Open subset in R. On both, nothing opens unless the user chooses to open the code with only the rows read. (Corrected 9 December 2026: this line first said "Cancel (the default)". The signed 1.1.24 walkthrough found no default button: NSAlert gives a button titled Cancel the Escape key instead of Return, so Escape cancelled and Return did nothing. 1.1.25 makes Cancel the highlighted default for both keys.)
- Live ChatGPT replies are tried in the [signed-app walkthrough](signed-ai-walkthrough.md) before promotion: with nothing selected, and with A:B selected, the paired t test of PEFR Before and After must use all nine pairs (mean difference 56.111111, two-sided P 0.001156).

## Worksheet AI Assist after 1.1.24 · 9 December 2026

Base `d6538125`, Windows engine `v5.3.41`, Learning `learning-v1.1.15`. The signed 1.1.24 walkthrough found that a second read could replace the selected five PEFR pairs with all nine. The released grid returned five rows for the default read and nine for the explicit second request. The regression now forces that sequence even when a live assistant would stop after the first read.

The grid checks the selected rows and columns before reading values, even when the question does not mention the selection. The native host captures the selection at Send and checks it again with each read. A refused read returns guidance to the provider and supplies no data, receipt entry or R input. Headings can still accompany the selected rows. A new question asking for all rows and an authorised report with its own exact source range are separate cases.

| Example workbook, Parametric, Before minus After | Pairs | Mean | df | Two-sided P |
| --- | ---: | ---: | ---: | ---: |
| A2:B6 selected, then an unwanted A2:B10 request | 5 | 62.6 | 4 | 0.01921627 |
| A2:B6 still selected, user explicitly asks for all nine | 9 | 56.111111 | 8 | 0.00115557 |

Local Release build and bundle checks passed. The grid suite passed 194 tests, native grid selection 76, Worksheet AI 568, the focused worksheet and report run 61, Script AI 98 and Report AI 82. These suites overlap. The native fixture used a mock provider, the bundled public workbook, WebKit and real R 4.6.1. Both exported scripts ran unchanged. A separate calculation from paired differences agreed with R's paired t test. The live check for a future signed candidate is in [the signed-app walkthrough](signed-ai-walkthrough.md).

## Mac 1.1.25 (on Windows 5.3.41, beside Windows 5.3.42) — 9 December 2026

Branch `mac-next-selected-rows`, from `d6538125` (main, `v1.1.24`). It follows Iain's instruction, relayed by Mac Codex and pasted into the Mac session on 9 December 2026: "Please ask Claude to fix the Mac Cancel button, then build and release both the Mac and Windows updates once all checks pass."

- **Worksheet AI Assist keeps to the selected rows** (`398d72ac`). This is Codex's change from the section above, applied unchanged; the tree is the verified `29720c37`. A live walkthrough of the local build on 9 December (19:36–19:59 UTC, ChatGPT, the bundled Example workbook) passed:
  - With A2:B6 selected and only those rows asked for: five pairs (R: mean 62.6, df 4, P 0.01922).
  - Then asked for all nine pairs: nine (56.11111, df 8, P 0.001156).
  - Then the selection again: five.
  - With A:B selected: nine. With the selection cleared, the first reply gave no code and asked for the columns to be selected; nothing wrong was supplied, and a retry gave nine.
- **Cancel is the default of the question before Open in R** (`5d8e1533`). "Open R code for only these rows?" had no default button: NSAlert gives a button titled Cancel the Escape key in place of Return, so Escape cancelled and Return did nothing. Cancel now takes Return and is drawn as the highlighted default. A key monitor keeps Escape for it, but only for this alert's own window while that window is a sheet, and the monitor is removed when the sheet ends. Open subset in R has no key. Windows' "Check the data rows" has No as its default in the same way.
  - The native worksheet AI test presses Return, then Escape, on the question. It posts both through the app's event queue, so the default button and the monitor meet them as a person's keys. Each closes the question with the workbook in front and nothing opened or run. The suite still opens the subset with Open subset in R. The code opens for review only, with the scope comment and the five pairs, and R gives mean 62.6 with df 4.
- **The record of 1.1.24 is corrected.** Its line "Cancel (the default)" is amended above.
- **Engine pin**: unchanged at Windows `v5.3.41` = `d4c270ec`. Windows `v5.3.42` (source `b414c831`) carries the same AI Assist fix for Windows' own interface (`StatsDirectUI/UI/Learning`, which the Mac does not take). Of the files the Mac takes, it changes only the version line of `StatsDirectUI.csproj`. So, by Iain's ruling of 1 November 2026, the pin does not move.
- **Dependency check** (read-only, 9 December about 20:20 UTC): nothing new since 1.1.24, and no advisory or vulnerability is reported for any locked package. Still left out: SixLabors.Fonts 2.2.0, which stops a build without a licence key; the 11.x packages, which need .NET 11.
- Version 1.1.25 (`Info.plist`).
- Run on this tree on the release Mac: `./build.sh`; `./test.sh` (4304); the committed bundles rebuilt identical; and these suites, all passing: `test-worksheet-ai` 572, `test-grid-selection` 76, `test-conversation-r` 47, `test-script-ai` 98, `test-report-ai` 82, `test-ai-sharing`, `test-learning-recovery`, `test-r-console-integration` 170, `test-help-pane` 239 and `test-report-export` 102.
- Not the same as Windows: the wording of the question before Open in R. Windows asks "Check the data rows" with Yes and No, No being the default. The Mac asks "Open R code for only these rows?" with Cancel, the default, and Open subset in R. They behave the same: nothing opens unless the user chooses to open the code with only the rows read.
- Live ChatGPT replies are tried in the [signed-app walkthrough](signed-ai-walkthrough.md) before promotion. The selection must give five, then nine when all nine pairs are asked for, then five again. Return and Escape must each cancel the question. Open subset in R must open the code for review without running it.

## Mac 1.1.26 (on Windows 5.3.41, beside Windows 5.3.43) — 11 December 2026

Branch `mac-next-date-heading-padding-reason`, from `03134db6` (main, `v1.1.25`). Iain approved the push and the pull request, relayed by Mac Codex on 11 December 2026. In the Mac session he then typed "yes" to pushing the font fix to the pull request, and "yes" again to the dependency check and this version change.

- **A date typed as text above another is the first date, not the column's name** (`3afc0bd0`). This is the 5.3.38 Windows behaviour. Signed 1.1.25 read ten ISO dates opened without a heading as a heading and nine dates, so Frequencies gave a total of 9. Mac Codex reproduced it independently. A text cell in row 1 now stays data when it is a date that the date selections read (yyyy-MM-dd, optionally with a time) and another such date is below it. "Date" over dates, a row of dates over numbers, an impossible date such as 2026-02-30 and a date over other text are still headings. The CSV tests cover each case.
- **The paired form's earlier reason clears once its data change** (`27c9601d`). After Cancel on the padding question, the form showed the engine's reason for asking again even after the user changed a range. The reason now hides as soon as the form's data change, and stays hidden until the engine gives another. The same applies to the general form. The native paired workflow suite changes the last row in both selection orders and checks this.
- **R-drawn charts keep Arial with svglite 2.3.0** (`72a28343`). svglite 2.3.0 was published on CRAN on 10 December 2026. On macOS it writes Helvetica for R's default sans family, where 2.2.2 wrote Arial. CI run 48728531491 installed it, and the existing report-export check "New engine SVG charts must use Arial" failed on the LOESS chart. The engine's `svg()` shim (`FullEngine/RController.cs`) and the R console's plot copy (`Content/R/console-bootstrap.R`) now pass `system_fonts = list(sans = "Arial")`. Mac Codex drew the LOESS data in R with each version, and all 15 labels were Arial with 2.2.2, Helvetica with 2.3.0 and Arial with 2.3.0 plus the setting. CI run 48735763675 installed 2.3.0 and passed. Windows draws R charts with R's own `svg` device, not svglite; the Windows session confirmed on its main `58003093` that nothing there opens svglite.
- **Engine pin**: unchanged at Windows `v5.3.41` = `d4c270ec`, as for 1.1.25.
- **Shared dependencies, at the versions Windows 5.3.43 takes** (Windows released 5.3.43 at 11:00 UTC on 11 December; Iain then typed "yes" to taking its shared updates into 1.1.26):
  - **The ChatGPT connection component 0.177.1** (`1f4954d1`; OpenAI's release of 11 December, 05:52 UTC). The Apple silicon archive is 135,247,605 bytes with SHA-256 `8cbf761f…`, equal to the digest GitHub publishes for the asset. Its four programs are signed by OpenAI OpCo, LLC, team `2DC432GLL2`, and verify. Its LICENSE and NOTICE equal the copies shipped. `test-tutor-runtime` 37, its real GitHub download through the installer 39 and `test-tutor-protocol` 8 pass, and so does the signed-out probe of the real program. StatsDirect sets the component up again at the first use of ChatGPT after the update.
  - **pnpm 12.29.0** for the report editor (`2d27a3b3`) and the worksheet grid (`226937f6`). Each lock file's first document is Windows 5.3.43's, and both installs pass pnpm's supply-chain policy with no exclusion.
- **Not the same as Windows: emf-converter stays at 5.0.14.** Windows 5.3.43 takes 5.0.15, which was published at 00:11 UTC on 11 December. pnpm's one-day minimum release age refuses it on this Mac and in CI until the 12th. Its registry tarball differs from 5.0.14 only in the version line of its `package.json`, so the bundles are unchanged either way. On Iain's choice of 11 December, 1.1.26 ships without an exclusion, and 5.0.15 follows in a later Mac release. The report editor's `package.json` and lock file differ from Windows' in that package alone.
- **Not taken**: Windows 5.3.43's Help publication (statisticalhelp `f3be3a2e`), which adds two paragraphs to `basics/worksheet_ai.htm` that both begin "On Windows". It follows in a later Mac release with the next Help publication.
- **Dependency check** (read-only, 11 December about 09:00 UTC): no advisory or vulnerability is reported for any locked package, and the bundled .NET runtime 10.0.16 is the latest. Still left out: SixLabors.Fonts 2.2.0, which stops a build without a licence key; the 11.x packages, which need .NET 11. svglite is not bundled: the app installs it from CRAN when R first draws a chart, and the R console accepts 2.2.2 up to, but not including, 3.0.0.
- Version 1.1.26 (`Info.plist`).
- Run on the release Mac: on `72a28343`, `./build.sh`; `./test.sh` (4304, and 292 Node tests); the committed bundles rebuilt identical; and these suites, all passing: `test-paired-workflow` 62, `test-grid-selection` 76, `test-report-export` 102 and `test-r-console-integration` 170. This Mac's R library holds svglite 2.2.2; svglite 2.3.0 was tested by CI. Then on `2d27a3b3`, after the shared updates: `./build.sh`; `./test.sh` (4304, and 292 Node tests); the committed bundles rebuilt identical; and `test-tutor-setup` 15, `test-ai-sharing`, `test-worksheet-ai` 572 and the component checks above, all passing.
- Not the same as Windows: Windows 5.3.43 adds Plot paired differences to the paired card. Iain deferred it on the Mac to a later Mac and Windows release pair.
- Before promotion, the signed app is checked as follows:
  - Ten ISO dates opened with no heading give a Frequencies total of 10.
  - In the Example workbook, choose a paired test with A2:A6 and B2:B5, cancel the padding, then extend B to B2:B6. The earlier reason clears at once, and Run gives 5 pairs, a mean difference of 62.6 and a 95% CI of 16.779402 to 108.420598.

## Mac 1.1.27 (on Windows 5.3.41, beside Windows 5.3.44) — 12 December 2026

Branch `mac-ai-model-allowance`, from `2da7f4ae` (main, after `v1.1.26`). Iain's words, typed in the Mac session on 12 December 2026: "wait for the help page and my windows test, then release"; then "windows test passed, go ahead"; then "yes" to "shall I push the Mac branch, merge it and release Mac 1.1.27 now, or wait until you have tested the model choice in the third Windows test version?". The Windows session reported that his test of the third Windows test version (`61704fdf`, the first with the model choice and the allowance, against a real ChatGPT account) passed at about 22:08 UTC, and Windows `v5.3.44` was tagged on that commit at 22:10 UTC, before this record was written.

- **Use my AI** (`346c446c` to `9f61012a`). This is the Mac side of the shared change in Windows 5.3.44. Every assistant uses one AI connection. Help → AI Options… names the provider and the ChatGPT account, and is where you sign in, switch account and sign out; Use my ChatGPT is now Use my AI… and opens it. The saved sign-in is checked first. A question is bound to the account shown: Send names the account on hover and on keyboard focus, a question written for one account is not sent to another, and after a change of account nothing said or shared before it is sent and each document is asked about again. Signing out takes away any waiting question card or permission and ends sharing in every assistant, the public Example's included. When ChatGPT cannot be reached, Send becomes Retry and the draft is kept. In the native question boxes Tab and Shift-Tab now move on, as on Windows and in Learning, and Option-Tab types a tab; Script AI and Report AI are in the Tab order.
- **Learning host contract 2, at `learning-v2.0.0`** (`18c917c0`, `3a250079`, `e8675b21`). The shared Learning page is statisticalhelp `af4879d4`, as Windows 5.3.44 pins it.
- **Model choice and allowance** (`285bb334`, `b45c3740`). AI Options has a Model row (ChatGPT's default, or a model by name, remembered on this Mac for every assistant and across accounts) and an Allowance row (the percentage used for each period and any reset time). Each reply names the model that answered. At 90% a line says that a smaller model may use less. The rules for the model list, the allowance and failures follow the Windows code at `61704fdf`: a used-up allowance and a busy service are told from the typed failure kind, never from words in the message; a model ChatGPT no longer offers returns the choice to the default and says so.
- **Help** (`dd85f763`): statisticalhelp `5bc20638` (pull request 48), which adds the Model and Allowance paragraphs to `basics/script_ai.htm`. The 879 Help files equal `StatsDirectUI/Assets/Help` of Windows `v5.3.44` byte for byte. This also takes the 5.3.43 Help publication that 1.1.26 left out.
- **Engine pin**: unchanged at Windows `v5.3.41` = `d4c270ec`. Of the 881 engine files the Mac imports, `v5.3.41..v5.3.44` changes only the version line of `StatsDirectUI.csproj`; the R recipes, the reference scripts and the Example data do not change.
- **Dependency check** (read-only, 12 December): unchanged since 1.1.26 except emf-converter 5.0.16 and the ChatGPT connection component 0.177.3, both published since. Both apps stay at component 0.177.1 for this version; the Mac stays at emf-converter 5.0.14 and Windows 5.3.44 at 5.0.15. No vulnerable NuGet package is reported, and the workflow actions are pinned at their tags' present commits.
- Version 1.1.27 (`Info.plist`).
- Run on the release Mac, on `dd85f763` (this version change touches only `Info.plist` and this record): `./build.sh`; `./test.sh` (4304, and 301 Node tests); the committed bundles rebuilt identical; the Learning page tests (69); and these suites, all passing: `test-tutor-protocol` 8, `test-tutor-runtime` 37, `test-ai-sharing` 1, `test-use-my-ai` 286, `test-script-ai` 98, `test-report-ai` 82, `test-worksheet-ai` 575, `test-conversation-r` 47, `test-learning-workspace` 6, `test-learning-recovery` 5, `test-provider-learning` 9, `test-tutor-setup` 16, `test-mac-parity` 21 and `test-help-pane` 239.
- **CI**: the first run on the pull request (49035030891, on `d5788780`) failed in `test-worksheet-ai` at "The live inline button worksheet-ai-choice-interval did not appear". The cause was in the test, not the app. On the runner AI Options was still open when the saved test account came back, so the app read the model list and the allowance, as it should. The suite's stand-in server (`Tests/mock-worksheet-ai-server.py`) stops at any request it does not know, so the next question went unanswered. On the release Mac the window had always closed first. The stand-in now answers both reads, and the suite waits for them before it closes AI Options, so that order is always run: against the old stand-in the suite fails at that wait, and with the new one it passes (576). The app's code is unchanged from `d5788780`.
- Not the same as Windows:
  - The AI Options captions are "Model:" and "Allowance:", with a colon, as the Mac's other captions have. The 90% line appears in each pane's existing status line.
  - For a failure with no typed kind, the Mac keeps its sentence about access or the plan for 403, access and plan words, and its general sentence "ChatGPT could not complete the reply. Check your connection and try again." Windows agreed to leave both apps as they are for this version.
  - The Mac has no administrator AI policy, by Iain's standing ruling, so nothing on the Mac explains an organisation's restriction on sharing.
  - Windows 5.3.43's Plot paired differences is still deferred on the Mac.
- Not checked on the Mac before the release candidate: any real ChatGPT account (the fixtures speak the protocol; the signed-app check below is the Mac's first with a real account); VoiceOver by ear. The Use my AI suites run on the release Mac, not in CI.
- Before promotion, the signed app is checked as follows, with real clicks and keys and the ChatGPT account signed in on the release Mac (Done only, never Sign Out):
  - Help → AI Options… names ChatGPT and the account, and shows a Model row and an Allowance row.
  - With ChatGPT's default, a question about the public Example workbook is answered and the reply names the model that answered.
  - With a model chosen by name, the next reply names that model. The choice is then put back to ChatGPT's default.
  - Send names the account on hover.
  - Help → Script AI shows the Model and Allowance paragraphs.

## Mac 1.1.28 (on Windows 5.3.41, beside Windows 5.3.48) — 13 December 2026

Branch `mac-remove-old-components`, from `2fcf16f5` (main, `v1.1.27`), with main `06fdcc6c` (pull request 65) merged in as `e9fc3a5c`. Iain's words, typed in the Mac session: "yes" (12 December, about 22:50 UTC) to "shall I add the same clean-up of old ChatGPT components to the next Mac version, the one that pairs with Windows 5.3.45?"; "no - codex is sorting the AI Options loading fix" (13 December, to releasing it then), so it was held; then "yes" (13 December, about 14:26 UTC) to "Shall I go ahead with Mac 1.1.28: take the new Help page, build and test it, push it, merge it when its checks pass, and release it as Latest?"; then, with Windows 5.3.48 out and this version waiting for its hosted run, "Can you just add the spinner without more hosted checks as it changes very little?" (about 16:27 UTC). Windows `v5.3.45` (`58271064`), `v5.3.46` (`e9f426a1`), `v5.3.47` (`f32ea195`) and `v5.3.48` (`f75c3d36`) were released on 13 December at 06:49, 12:03, 14:24 and 15:37 UTC, on his words in the Windows session.

- **Earlier versions of the ChatGPT component are removed** (`a8903e30`, `d25c111a`, `b8a74750`). At each start of the component, after the pinned version passes its integrity check, once per app start and in the background, StatsDirect removes from its component store the folders it installed under an earlier version, and its own leftover staging folders. The rules are those of Windows 5.3.45: only versions earlier than the pinned one, by numbers; a version folder is exactly three numbers, a hyphen and twelve lower-case hexadecimal digits, with StatsDirect's marker inside naming that version and hash; a leftover is exactly `.staging-` or `.removing-` and an upper-case UUID. Kept: the current version, later versions, anything without the marker or with another name, links (neither removed nor followed), a component with a program still running, and everything while another copy holds the installation lock. A folder is renamed first, then deleted. It never waits and never shows an error.
- **Sign in again only when ChatGPT refuses the sign-in** (`1b813365`, `d25c111a`). A refused sign-in is the component's relogin action or a message beginning with one of its five sentences. For every other failure with no typed kind the app now says "ChatGPT could not complete the reply. Check your connection and account access, then try again.", as Windows does. The Mac's two sentences guessed from words in the message (401, login, authentication; 403, access, plan) are gone, and so is that difference from Windows.
- **AI Options says what it is doing, and Reasoning effort** (Codex's pull request 65: `e36e2c7c`, `468b7c3a`; the Mac side of Windows 5.3.46). While it starts, AI Options shows "Connecting to ChatGPT…", then "Loading available models…" in place of the Model list, then "Checking allowance…"; a failure shows "Unable to connect" and Retry. Under Advanced, "Reasoning effort:" offers "Model default (<level>)" and the levels the model offers. A chosen level is kept for that model and account; changing the model, switching account or workspace, signing out, or a level the model no longer offers returns it to the model default.
- **Reply spinner** (Codex's pull request 67, `e6ab4824`, merged here as `a6a313b2`; the Mac side of Windows 5.3.48). A small spinner beside "Reply in progress…" shows while AI Assist, Script AI or Report AI is responding. In Script AI and Report AI the words and the spinner sit in the Conversation heading, above the transcript. The spinner is still under Reduce Motion (the words stay), stops while the pane or window is hidden or minimised, and is not read by VoiceOver; the words are. In AI Assist, Stop ends the animation at once and the words change to "Stopping…". The worksheet's Stop button is now the small size. Learning keeps its own states.
- **Help** (`112e792b`): statisticalhelp `80968e3f` (pull request 49), which adds the progress sentence and the Reasoning effort paragraph to `basics/script_ai.htm`. The 879 Help files equal `StatsDirectUI/Assets/Help` of Windows `v5.3.47` byte for byte. The Learning package stays at `learning-v2.0.0` (`af4879d4`).
- **emf-converter 5.0.15** (`d0574b41`): the report editor's package files are Windows `v5.3.45`'s, unchanged to `v5.3.47`. The rebuilt bundles are unchanged; the third-party notice changes in the version number only. This ends the difference recorded for 1.1.26.
- **Engine pin**: unchanged at Windows `v5.3.41` = `d4c270ec`. Of the engine files the Mac imports, `v5.3.41..v5.3.47` changes only the version line of `StatsDirectUI.csproj`. The component stays at 0.177.1.
- **Dependency check** (read-only, 13 December): emf-converter taken as above (5.0.16 is out; it moves with Windows). The ChatGPT connection component 0.177.3 is out; both apps stay at 0.177.1.
- Version 1.1.28 (`Info.plist`).
- Run on the release Mac, on `112e792b` (this version change touches only `Info.plist` and this record): `./build.sh`; `./test.sh` (4304, and 301 Node tests); the committed bundles rebuilt identical; the Learning page tests (69); and these suites, all passing: `test-tutor-protocol` 8, `test-tutor-runtime` 64, `test-ai-sharing` 1, `test-use-my-ai` 378, `test-script-ai` 98, `test-report-ai` 82, `test-worksheet-ai` 576, `test-conversation-r` 47, `test-learning-workspace` 6, `test-learning-recovery` 5, `test-provider-learning` 9, `test-tutor-setup` 16, `test-mac-parity` 21 and `test-help-pane` 239. Codex's rehearsal of the same source before the Help pin had "Tab to Send and account note" in `test-script-ai` fail once and then pass twice; it passed in this run.
- **Hosted checks and the spinner.** The hosted run on `940d6f01` (everything above except the spinner) was in its last steps, with nothing failed, when the spinner was added. On Iain's words above, the commit released was not put through the hosted checks before publication: the run started by its push is the check for the merge to main, which waits for it. Codex's runs on `e6ab4824` (on main `06fdcc6c`): a Release build, `./test.sh`, `test-worksheet-ai` 581, `test-script-ai` 110, `test-report-ai` 86 and `test-use-my-ai`. On the release Mac, on `a6a313b2` (this record is the only later change): the candidate's own checks, with `./test.sh` in the packaged app, and `test-worksheet-ai`, `test-script-ai`, `test-report-ai`, `test-use-my-ai` and `test-ai-sharing`; their results are recorded in pull request 66. One finding of the review, in the tests only: the new spinner checks need the app's window to be visible on screen, so these suites can now fail when it is covered or the screen is locked.
- A trial on a copy of the release Mac's component store, with the app's pinned package (on `b8a74750`): `0.157.1-9a6033c9fe30` (241 MB) was removed, `0.177.1-8cbf761f395e` was kept unchanged, and a second run removed nothing. The real store was not touched.
- Not the same as Windows:
  - The AI Options captions have a colon ("Reasoning effort:"). The Mac shows a spinner and Done where Windows shows a progress bar and Close.
  - The reply indicator is the system's small spinner on the Mac and a small rotating arc on Windows.
  - Windows 5.3.47 fixes a description that stayed on screen after the Model or Reasoning effort menu closed. That fault was in Windows Forms. The Mac's menus use the system's menu tooltips; the signed-app check below looks for the same fault.
  - The Mac has no administrator AI policy, by Iain's standing ruling.
  - Windows 5.3.43's Plot paired differences is still deferred on the Mac.
- Not checked: with a real account, a refused sign-in, a used-up allowance, Switch Account and Sign Out; VoiceOver by ear. The Use my AI suites run on the release Mac, not in CI.
- Before promotion, the signed app is checked as follows, with real clicks and keys and the ChatGPT account signed in on the release Mac (Done only, never Sign Out):
  - Help → AI Options… shows its progress words while it starts, then the account, the Model list and the Allowance.
  - Under Advanced, Reasoning effort names the model's recommended level. A level chosen by name is still chosen after StatsDirect restarts. It is then put back to Model default.
  - After the pointer rests on a choice, closing the Model menu and the Reasoning effort menu leaves no description on screen.
  - A question about the public Example workbook is answered.
  - Help shows the Script AI page with its Reasoning effort paragraph.
  - Afterwards the component store holds only the current version's folder (the release Mac's store held `0.157.1` beside `0.177.1` before).
  - All of the above passed on the signed build of `940d6f01` (15:11 to 15:22 UTC). On the signed build of the commit released, the question, the component store and AI Options are checked again, and the spinner is seen beside "Reply in progress…" while ChatGPT answers.

## Mac 1.1.29 (on Windows 5.3.41, beside Windows 5.3.49) — 13 December 2026

Branch `mac-add-output-second-click`, from `717a5228` (main, the merge of pull request 66; `v1.1.28` is `df4a83dc`). Iain's words, typed in the Mac session on 13 December (about 17:55 UTC): "yes to all", to "shall I go ahead with Mac 1.1.29 for the Add output to report fix, and shall I delete the merged branch codex/mac-ai-reply-progress on GitHub?".

- **Add output to report waits for the report** (`53149fb8`; the Mac side of Windows 5.3.49). In an R window opened from AI Assist's Suggested R code (the only R window with this button; wording corrected in 1.1.30), the console page left "Add output to report" and the run picker enabled after a click, and the host returned silently while an addition was in progress, so a quick second click was dropped without a sign. The page now takes one request at a time: it dims the button and the picker on the click (the button carries `aria-busy`), and the host tells it when the addition has finished, has failed or was declined (`StatsDirectRConsole.reportAddFinished()`). A console restarted or reloaded while an addition is in progress stays dimmed until it ends: the session event carries `addingOutput`. The fault was found by reading the code after the Windows notice; it was not reproduced by hand. The older fallback R pane already dimmed its button.
- **Worksheet range picker timing** (`e5a1b7d5`). The hosted run on the 1.1.28 commit (`df4a83dc`, run 49134756656) failed at 17:18 UTC in "Analysis selection and forms": `Tests/worksheet-ux-driver.swift` waited for "This selection contains only column names" after Enter, and it never appeared. Cause: the "Select cells in worksheet…" bar cleared its message in an effect and re-attached its key listener in an effect, and both run a moment after the new selection is drawn. A key sent in that gap acted through the previous render, and a message raised in it was cleared at once. No person could press a key in that gap; the test did. The message is now kept with the selection it was raised for and dropped while rendering, and the key listener is attached once and reads the latest render. `Content/Grid/grid.js` is the rebuilt bundle. The test is unchanged.
- **Engine pin**: unchanged at Windows `v5.3.41` = `d4c270ec`. Windows `v5.3.49` (`65685672`) changes its console page and host, a test, the changelog and the version line of `StatsDirectUI.csproj`: no engine file, Help or Learning source. Help stays at statisticalhelp `80968e3f`, Learning at `learning-v2.0.0` (`af4879d4`), the component at 0.177.1.
- **Dependency check** (read-only, 13 December, about 18:15 UTC): nothing to take. The bundled .NET runtime 10.0.16 is the latest; no npm or NuGet advisories. The ChatGPT connection component 0.177.4 is out; both apps stay at 0.177.1, and it moves with Windows. emf-converter 5.0.16 is out and also moves with Windows.
- Version 1.1.29 (`Info.plist`).
- Run on the release Mac, on the tree of this version: `./build.sh`; `./test.sh` (4304, and 302 Node tests, one of them new: "Add output to report takes one request at a time and waits for the host to finish"); the Grid, Report and Learning bundles rebuilt identical to those committed; the worksheet page tests (195); `Scripts/test-analysis-workflow.sh` three times (179 each); `Scripts/test-r-console-integration.sh` (179), whose every "Add output to report" now clicks twice at once and checks that the button and the picker are dimmed on the first click, that only one entry reaches the report, and that both come back afterwards. On the unchanged 1.1.28 source the worksheet suite had also passed three times out of three on this Mac, so the failure above was the hosted runner's timing.
- Not the same as Windows: Windows' console page is its own file (`windows-host.js`); the Mac's change is in the shared-shape model of `Content/RConsole/console.js` and in `Sources/RConsolePane.swift`. The differences recorded for 1.1.28 remain.
- Not checked: the lost second click was never seen on the Mac before the fix; VoiceOver by ear.

## Mac 1.1.30 (on Windows 5.3.41, beside Windows 5.3.49) — 13 December 2026

Branch `mac-paired-plot-emf`, from `d31d419d` (main, the merge of pull request 68; `v1.1.29` is `59e0d47d`). Iain's words, typed in the Mac session on 13 December: about 20:10 UTC, "do the EMF converter upgrade and add the Windows version style plot of paired differences - that is not disclosive information so there is no privacy issue"; about 21:09 UTC, "yes, release it as 1.1.30 when the checks pass".

- **Report editor: emf-converter 5.0.16** (`0606a6d5`). The newest release (12 December, 10:11 UTC), past pnpm's one-day minimum release age: the install passed the supply-chain policy with no exclusion. The two packages, 5.0.15 and 5.0.16, were downloaded and compared file by file: they differ only in the version line of `package.json`. The rebuilt bundles are unchanged; the third-party notice changes in the version number. The Mac changes the shared Report first; Windows follows from this commit.
- **Plot paired differences** (`488af9d2`; the Mac side of Windows 5.3.43). A paired card that has counted its pairs offers "Plot paired differences" as its first button, in place of the line "Also look at a plot of the differences." Pressed, the card shows the first-minus-second difference of each complete pair under its results and above its choices, and the button reads "Hide paired differences". Up to 100 pairs are points, with ties stacked; above 100 pairs, or when the points would stack more than 12 high, the plot is a histogram of 16 equal bins. The drawing is Windows' own module, `Learning/paired-difference-plot.mjs` at `v5.3.49`, copied whole with its tests into `Learn/`. The card keeps no differences, so the grid reads them again for the plot with the click fingerprint of the same call (`Grid/measurement-columns.mjs`, `pairedDifferencePlot`): a selection that is no longer the card's refuses the press, and a card read for a new selection starts without a plot. Nothing is sent. When the conversation page cannot be shown, the pane's own controls give the plot in words.
- **The record after Continue to analysis** (same commit). Under the line that says where the method opened, the conversation keeps the method, the worksheet and selection at Continue and, after a sample card, its counts and the reason for the choice. It is a field of the row beside its text. Only a row's role and text travel with a later question (`ChatGPTTutor.prompt`), so the record stays on this Mac, as it stays on Windows.
- **Engine pin**: unchanged at Windows `v5.3.41` = `d4c270ec`, which predates the plot. The card's texts copied from the pinned Windows page are unchanged and are still compared with it line for line (`Tests/test_measurement_check.py`). Help stays at statisticalhelp `80968e3f`, Learning at `learning-v2.0.0` (`af4879d4`), the component at 0.177.1.
- Version 1.1.30 (`Info.plist`).
- Run on the release Mac, on the tree of this version (21:10 to 21:23 UTC): `./build.sh`; `./test.sh` (4304, and 312 Node tests: ten new, four for the grid's reader and six of Windows' for the plot's layout); the Grid, Report and Learning bundles rebuilt identical to those committed; `Scripts/test-worksheet-ai.sh` (596 checks, none failing); `Scripts/test-analysis-workflow.sh` (179). The AI Assist suite's new checks:
  - In the conversation page, for the Example workbook's nine pairs: the button first and collapsed; the plot of PEFR Before − PEFR After with nine points, the two 76s stacked, under the card's results and above its choices; R's differences (12, 41, 108, 76, 76, -2, 63, 72, 59) read; the description in words; Hide takes it away.
  - With the pane's own controls: four pairs read and shown in words; a press on the card as it stood before is refused; a new selection closes the plot; at 101 pairs, 16 bins holding all 101 and no values; Space on the button shows and hides the plot with the keyboard focus kept.
  - The record after Continue for the paired t test (suggested branch: the card's verdict, then the branch's advice) and for Wilcoxon signed ranks in a question-only conversation (the other branch: the advice alone); the next question carries none of the record.
- Seen by eye, 13 December: the conversation page drawn with a sample paired card and a sample record, in the light and the dark appearance, in a browser. The built app is walked through on the signed candidate.
- An earlier run of the AI Assist suite on this tree stopped once at "No reviewable R code for PEFR_PREVIEW" (a wait for an R session to start, in a part this change does not touch); it passed on each of the four runs after it.
- Not the same as Windows:
  - On the Mac the plot's colour has a second value for the dark appearance.
  - The selection in the record is worded as the Mac words a selection (for whole columns, "Columns A:B").
  - The shared Help page `basics/worksheet_ai.htm` still says "On Windows" of the plot and of the record. That is a Help publication, for a later pair.
  - The differences recorded for 1.1.28 and 1.1.29 remain.
- Not checked: VoiceOver by ear; the plot on macOS 14 and 15 other than through the hosted checks.
- Correction to the 1.1.29 entry above: its fault was in an R window opened from AI Assist's Suggested R code, the only R window with "Add output to report". The entry said "In the R window".

## Mac 1.1.31 (on Windows 5.3.41, beside Windows 5.3.49) — 14 December 2026

Branch `mac-loose-ends`, from `60c9611c` (main, the merge of pull request 69; `v1.1.30` is `1dc5f46d`). Iain's words, typed in the Mac session on 14 December: "I do not want loose ends"; about 06:32 UTC, "yes, release it as 1.1.31 when the checks pass". This release closes what the entries for 1.1.28 to 1.1.30 left open. Nothing in what the app does changes; one Help page is corrected.

- **A held report addition, tested** (`50b14597`; the Mac's form of the tests in Windows 5.3.49). The Mac has no acknowledgement message from its report editor: its host waits for the console's output and for the conversion, then adds the entry. `ReportImporter.holdForTesting` lets a test hold the conversion. `Tests/r-console-integration-driver.swift` now checks that, while one is held, "Add output to report" and the run picker are dimmed and the report still has two entries; a second request starts nothing; the console page, reloaded, comes back dimmed; released, the report has exactly three entries and the controls return; an addition that is refused ("The chosen R run has no output left in the console.") brings the controls back with the report unchanged and the console in front.
- **The reply spinner's checks no longer depend on the screen** (same commit; the finding from the review of pull request 67). `AIReplyActivity.windowIsVisible` can be replaced, and the Script, Report and worksheet AI drivers replace it, so a covered window, another Space or a locked screen does not change what they find. New checks: a window that cannot be seen rests the spinner and keeps the words; the spinner resumes when the window is seen again.
- **Plot paired differences in both appearances** (same commit). `Tests/worksheet-ai-driver.swift` sets its window light, then dark, and reads the plot: the figure's colour `rgb(23, 94, 121)` then `rgb(124, 196, 221)`, the dots filled with it, the text and the page ground changing with the appearance.
- **Three more suites on the hosted runner** (same commit, `.github/workflows/ci.yml`): `Scripts/test-r-chart-export-render.sh`, `Scripts/test-use-my-ai.sh` and `Scripts/test-learning-workspace.sh`, which until now ran only on the release Mac.
- **Help: the worksheet AI page** (`44db0e50`). statisticalhelp `5f32c759` (pull request 50, merged 06:36 UTC on Iain's "yes, merge it when the checks pass"; publication `a520b0b0`, source `56283c5`; its `browser` and `windows` checks passed): `basics/worksheet_ai.htm` no longer says "On Windows" of Plot paired differences and of the record kept after Continue. Imported with `Scripts/prepare-content-build.py --mode latest`: 879 help files, and the tutor's 37 lessons and 108 questions unchanged; `Scripts/check-content-imports.py` passes.
- **Engine pin**: unchanged at Windows `v5.3.41` = `d4c270ec`. Help moves from statisticalhelp `80968e3f` to `5f32c759`; Learning stays at `learning-v2.0.0` (`af4879d4`), the component at 0.177.1.
- **Dependency check** (read-only, 14 December): nothing to take. Against the check of 13 December only emf-converter differs (5.0.16, taken in 1.1.30). The bundled .NET runtime 10.0.16 is the latest; no npm or NuGet advisories. Held as before, moving with Windows: the ChatGPT connection component (0.177.1; 0.177.4 is out), System.Drawing.Common and System.IO.Packaging 11, SixLabors.Fonts 2.1.3, React 18 and marked 4.
- Version 1.1.31 (`Info.plist`).
- Run on the release Mac on `44db0e50`, the tree before the version line (06:58 to 07:21 UTC): `./build.sh`; `./test.sh` (4304, and 312 Node tests); the Grid, Report and Learning bundles rebuilt identical to those committed; `Scripts/test-script-ai.sh` (112 checks), `test-report-ai.sh` (86), `test-r-console-integration.sh` (185), `test-worksheet-ai.sh` (597), `test-use-my-ai.sh` (378), `test-learning-workspace.sh` (6), `test-r-chart-export-render.sh` (5), `test-help-pane.sh` (239), `test-provider-learning.sh` (9) and `test-analysis-workflow.sh` (179), none failing. The same run on the version commit, and the hosted run, are part of the release.
- **VoiceOver, by ear** (14 December, on Iain's "yes, turn VoiceOver on and check it"; the built app of `44db0e50`, the Example workbook's PEFR columns; read from VoiceOver's caption panel). Spoken:
  - "Plot paired differences, collapsed, button, Paired interval measurements, group"; after Control-Option-Space, "Hide paired differences, expanded, button".
  - The plot: "PEFR Before − PEFR After · 9 complete pairs. Paired differences, in ascending order: -2, 12, 41, 59, 63, 72, 76, 76, 108., image", then its caption.
  - The card's lines ("Local check found 9 complete pairs. Shapiro–Wilk W = 0.9393, P = 0.5746."; "Suggested branch"; "No evidence against a normal distribution of the differences.") and each choice as a button.
  - After the suggested branch and Continue, pressed with VoiceOver: the record, "Paired Student t test"; "Selection at Continue · Parametric · Columns A:B · 9 complete pairs"; "No evidence against a normal distribution of the differences. The paired t test addresses the mean difference. This branch assumes approximately normal differences."
  - A first attempt was cut short because the Mac was in use; the second, with the Mac idle, is the one recorded.
- Seen by eye, 14 December: the paired card and its plot in the built app, light appearance. The dark appearance, the histogram above 100 pairs and the Help page are looked at on the signed candidate.
- Not the same as Windows:
  - Windows holds its report editor's acknowledgement in its test; the Mac holds the conversion, the step its host waits for.
  - The Help page difference recorded for 1.1.30 is closed. The other differences recorded for 1.1.28 to 1.1.30 remain.
- Not checked: VoiceOver on the histogram shown above 100 pairs (the same image element; its description is checked by the worksheet AI suite and read through accessibility on the signed candidate); the plot on macOS 14 and 15 other than through the hosted checks.

## Microsoft Copilot and Claude in AI Options · local Mac preview · 16 December 2026

Base `87774d0a`, Mac 1.1.31. The Windows engine stays at `d4c270ec` and Learning stays at `learning-v2.0.0` (`af4879d4`). The Mac bundle supplies temporary provider-specific Learning labels until the shared package adopts them. [Managed settings and setup](../Docs/AI-ADMINISTRATION.md) describe the preview and its deployment limits.

- Built offline in Release configuration. The app, native worker and engine passed the bundle and symbol checks. The local build uses ad hoc signing.
- The first combined native provider run passed **97 Copilot checks and 97 Claude checks** in Release configuration with `STATSDIRECT_TEST_PROVIDER_KEYCHAIN=1`. That count includes three optional Keychain checks. A second process read both synthetic entries, and removing the Claude key left the Microsoft entry intact. The test removed both entries. The default run uses only in-memory stores.
- Real AppKit and WebKit views exercised the provider picker, locked and malformed settings, the separate Microsoft browser callback on localhost, the empty masked Claude setup sheet, model choice, replacement, cancellation, sign-out and removal. The HTTP responses and identities were simulated. The controls were inspected in the Mac view captures.
- Requests captured for Worksheet, Script, Report and Learning verified that changing recipient clears consent. A late verification or failed restore cannot replace a key changed in another window. Tests covered an interrupted request, truncated R suggestions, suppressed provider errors, disabled AI and no background Claude requests with Copilot required.
- The declined and dismissed report test failed before the privacy correction. The later request now excludes the original unsent question and permission exchange. Turning sharing off and back on excludes earlier quotations. Unchanged scope retains ordinary history. Switching Learning to lessons only excludes previous document answers.
- Real R ran the generated bindings. The synthetic age mean was 49 for both providers. For Copilot the public PEFR means were 62.6 for five pairs and 56.111111 for nine. The tests checked the rendered Data used details. Grid and Excel tests exercised hidden rows, filtered rows, hidden columns and headings.
- The next run passed 99 Copilot and 100 Claude checks. The request now omits both the extent of unselected rows and the R comment that disclosed it. The local Data used detail and selected data binding remain intact. The Learning replay takes only the focused document.
- The cross-account R test failed before the correction. All 53 replay checks passed afterwards, including 12 executions in R. Open in R stops at the account boundary even after a switch back. Run in this R session restores no earlier account's bindings. The user's existing R workspace stays in place.
- A separate synthetic Keychain run exercised two processes and stale operations. The Keychain rejected the obsolete update, deletion and duplicate creation. A stale Sign Out left a newer Microsoft account in place. A stale Change or Remove left the newer Claude key in place.
- No live Mac API calls, delegated organisational login, paid usage or MDM profile installation. Test on a managed Mac with the target tenant and an approved workspace before deployment. Provider tests used public or synthetic material only.

## Claude and Copilot brought into line with Windows 5.4.0 · 17 December 2026

Compared with the Windows branch `release/5.4.0` at `7ae541f7`. The engine, Windows reference and Learning pins are unchanged. This supersedes three points in the section above: the registration limited to StatsDirect Ltd, the refusal to replace a withdrawn Claude model, and the earlier limits on Claude's replies.

- Microsoft Copilot is listed only where an organisation has deployed its own IDs. Without them a saved Copilot choice asks for another provider, and the test recorded no request to Microsoft and no start of ChatGPT until one was chosen.
- Claude: up to 16,000 tokens and ten minutes for a reply, the two-button set-up, the order of models, a withdrawn model replaced for now with a notice, and a separate message for each kind of failure. When a saved key is checked and Claude is out of reach, busy or failing (HTTP 429 or a server error), AI Options offers Retry. A refused key offers a change of key.
- Selections shared with Claude or Copilot: whole columns run to the last used row, and a refusal says whether the shape, the number of cells or hidden cells caused it.
- Set-up, consent, AI Options and error wording match Windows. Three differences are particular to the Mac: the sentence saying that macOS may ask before StatsDirect reads the clipboard, the message shown when that is refused, and the name of the Mac keychain.
- The report editor takes the same component versions as Windows 5.4.0. The Markdown reader stays at 18.4.1: 18.4.2 ends a code block early in some numbered lists, and a test now fails if that version is taken.
- Local checks, Apple silicon, 17 December 2026. Provider replies and identities were simulated throughout.
  - At `103a6fd9`: the engine, worksheet and JavaScript checks (`test.sh`) passed, with 315 JavaScript tests, and rebuilding the web bundles changed nothing. These 19 suites passed with no failure: copilot, script-ai, report-ai, worksheet-ai (597), use-my-ai, ai-sharing, learning-workspace, learning-recovery, conversation-r, tutor-protocol, tutor-setup, unified-toolbar, grid-selection, mac-parity, r-console-integration, r-chart-export-render, help-pane, provider-learning and analysis-workflow.
  - At `3ebf6946`, which adds Retry for a busy service: copilot, use-my-ai, worksheet-ai, script-ai, report-ai, ai-sharing and provider-learning passed again. The provider run gave 104 Copilot and 146 Claude checks, six of them with two synthetic entries in the real Keychain across two processes. Both entries were removed.
- Same as Windows, by design: with one filled cell in a column, choosing the whole column sends that one cell, although the sharing text speaks of 2 to 4,000 cells. A click on a single cell sends none.
- The hosted check of `2dbc7dba` failed in one keyboard test: Option-Tab in the Script AI question box. A longer wait did not cure it, and the check of `65427200` failed in the same place. The fault was in the app: a new script page asked for the keyboard when it finished loading, even when someone was already typing in Script AI. An invisible copy of the app with a deliberately slow page reproduced it. The page now leaves the keyboard with whoever is typing, and the R console suite tests both cases.
- The hosted check of `efd04b92` failed in one worksheet write-back test: "refusal leaves the source and worksheet count intact". The test took its copy of the original cells as soon as the workbook had its new name, which can be before the page shows the new sheet. It now waits for the last cell, and prints both copies if they ever differ.
- The full Mac run passed at `16342f9e`: the engine, worksheet and JavaScript checks and 20 app suites.

### Real Claude and Microsoft Copilot · 17 December 2026

`Scripts/test-live-ai.sh` builds a separate copy of the app with its own Keychain entries. Iain connected both services in AI Options. The copy asked six questions about nine made-up pairs in the worksheet pane, opened each reply with Open in R and ran the script in R 4.6.1.

- Claude (Sonnet 5.5): six replies, and all six scripts ran. Microsoft Copilot, with the StatsDirect Ltd registration supplied at run time: six replies, and all six scripts ran. The paired t test (t = 4.4235, 95% CI 26.86 to 85.36) and the Wilcoxon test (V = 45, P = 0.0039) from both agreed with a separate calculation in R.
- The first attempt found a fault that the simulated tests had missed. With AI Options or the Claude set-up in front, Command-V pasted the copied key into the workbook behind. Edit commands now go to the window that has the keyboard, and a test covers Cut and Paste for both windows. Iain then pasted the key with Command-V, and macOS asked nothing.
- The real Copilot had split the two opening brackets of a data lookup in the Windows test. The Mac now joins them, as Windows 5.4.1 does. Copilot split none in these six replies, so only the simulated reply has exercised the repair on the Mac.
- The key and the sign-in were removed from the copy afterwards. No key, token or account was found in the saved results.
- ChatGPT, with the installed app's sign-in and the instructions of 1.1.31: four of the six scripts ran. For the paired t test it offered the decision card and said that R code would follow the card. For the long format its own `reshape` call was wrong, and R stopped. Neither comes from this change. Its Wilcoxon P (0.0092) used the normal approximation; the exact value is 0.0039.
- Not checked with the real Claude or Copilot: the Script, Report and Learning assistants. Not checked at all: the message shown when macOS refuses a paste, and a managed Mac.

## Asking IT for Microsoft Copilot · 17 December 2026

Where nobody has set up Copilot and the choice of provider is the user's, AI Options now shows how to ask for it: Email IT…, Copy request and IT setup guide. Incomplete or invalid settings offer the guide only. The contents of the window scroll on a short screen, with Done always in view.

- Simulated settings, email app, clipboard and Microsoft service, in a copy of the app that is not shown on the screen: 77 checks. They cover 16 states applied while the window is open, a button pressed before the window has caught up, the decoded draft against the copied words, no email app, no clipboard, four widths, a window too short for its contents, the order of the Tab key, and markers in a script, its name and an unsent question that must not reach the request. No provider was called, and the provider, question and sharing choices were unchanged. The 114 earlier Copilot checks passed in the same run.
- With a stand-in ChatGPT account signed in and unsent questions in Worksheet AI Assist, Script AI, Report AI and Learning: the three buttons, worked by the Space bar in a window in front, opened one draft, made one copy and opened the guide. No workbook, cell, report, script, question or account was in them. ChatGPT was asked nothing beyond what opening AI Options asks, and the account, the sharing choices and all four questions were kept.
- Where online AI is turned off, AI Options now says so even if the Copilot settings are incomplete, as on Windows. Before, it reported the incomplete settings and offered the guide.
- The corrected Help topic (statisticalhelp `0d364a94`) was placed in a test copy built at `42f5019e`: **IT setup guide** opened it from the app's own Help, and all 9 files the page uses are in the app. Version 1.2.0 adopts it (below).
- The request's subject, body, encoded email draft, notices, button names and button hints are the same, character for character, as those in Windows' review branch `release/5.4.2` at `8da0165d`.
- Five cases found in the review of Windows 5.4.1 were checked on the Mac. A question stopped before it was sent now leaves the conversation in AI Assist, Script AI and Report AI, and waits in its box; with ChatGPT it used to go with the next question. Learning keeps an unanswered question, and a stopped reply that could quote a document no longer shared, on this Mac, also after a restart. A check of Copilot's saved sign-in that times out offers Retry, and a refused sign-in ends only itself. A Claude key box holding only spaces no longer reads the clipboard. After workbook sharing is turned off, each question goes alone, as before. Stand-in accounts only: the real providers have not been asked anything with these changes.
- At `42f5019e` with that draft Help, with simulated providers, in a window in front: copilot (376), help-pane (239), use-my-ai in the app (103), script-ai (112), report-ai (86), worksheet-ai (597), conversation-r (54), unified-toolbar (186), tutor-runtime (64), mac-parity (21), tutor-setup (16), provider-learning (9), tutor-protocol (8), learning-workspace (6), learning-recovery (5) and ai-sharing (1) all passed, as did `test.sh` (4,304 checks and 315 JavaScript tests).
- Not checked: VoiceOver itself, a real email app, a managed Mac, and an administrator following the guide.
- Recent chat sent to Claude or Copilot now stops at 60,000 characters with the question, as on Windows. Before, only the length of each message and the whole request were limited. The Copilot suite covers it: 193 checks passed, with simulated replies.

## Mac 1.2.0 (on Windows 5.3.41, with the calculations of Windows 5.4.1) · 17 December 2026

Branch `mac-copilot-request`, from `4c6e6143` (main, the merge of pull request 71; `v1.1.31` is `57279945`). Iain's words, typed in the Mac session on 17 December about 21:17 UTC, in answer to a plan that named 1.2.0 and its steps: "i need you to finish this work while I sleep - I want a release by morning". This is the first public Mac version with Claude and Microsoft Copilot. It holds the three sections above and these changes.

- **Engine pin**: unchanged at Windows `v5.3.41` = `d4c270ec`. Of the files the Mac imports, none of the calculation files differ in `v5.4.1` or in Windows' review branch `release/5.4.2` (`8da0165d`). Windows 5.4.2 was not released when this was built, so the request to IT and the five AI corrections reach the Mac first.
- **Learning**: `learning-v2.1.0` (`d9c81976`), as Windows 5.4.1. The shared page now has the providers' own sentences, so the Mac's temporary replacements in `Learn/host-imports.mjs` are removed.
- **Help**: publication `0d364a94` (statisticalhelp master `437ed94e`, pull request 52, merged on Iain's word in the Windows session). New topic **Set up Microsoft Copilot for your organisation**; the Script AI, Learning and Worksheet AI pages say what each provider receives. 880 help files; the tutor's 37 lessons and 108 questions are unchanged.
- **Dependency check** (read-only, 17 December): taken, Microsoft.CodeAnalysis 5.13.0 (as Windows 5.4.0), `@types/react` 18.3.33 and `semver` 6.3.2 (advisory GHSA-rfgr-cjwv-66j6; used only to build the grid). Left out: TypeScript 7.1.2, published that evening and still inside the package manager's waiting period. Held, moving with Windows: emf-converter 5.0.18, docx 9.17.0, highlight.js 11.13.0, the ChatGPT connection component (0.177.1; 0.178.0 is out), System.Drawing.Common and System.IO.Packaging 11, SixLabors.Fonts 2.1.3, React 18 and marked. The bundled .NET runtime 10.0.16 is the latest.
- **Real AI** (17 December, 21:29 to 21:42 UTC, Iain connected each service himself; made-up figures only). `Tests/live-ai-driver.swift` now also asks Script AI, Report AI and Learning, and asks the service what it can see of questions that were stopped or no longer shared. The first round found two faults in the app, both corrected here and asked again:

  | Service | First round | After the corrections |
  | --- | --- | --- |
  | ChatGPT | 6 of 6 R scripts ran; 7 of 8 other checks | the eighth passed, with Stop pressed after 204 characters of the reply |
  | Claude (Sonnet 5.5) | 4 of 8 other checks | the app did as it should in 9 of 9; one reply was wrong (below) |
  | Microsoft Copilot | 7 of 8 other checks | the app did as it should in 9 of 9 |

  - *Connection*: opening an AI pane checked a connected Claude key again and took the connection away meanwhile, so a question sent as the pane opened came back as "Claude is no longer connected". A key that is connected and still the saved one is no longer checked again, as on Windows (`RestoreClaudeAsync`). In 1.1.31 there is no Claude connection.
  - *Headings*: with **First row has column names** not ticked, Claude and Copilot were given "Column A" and "Column B" as if they were headings, and Copilot took the wrong one for "After" and answered 401 instead of 371. The selection now says that these are positions and that the assistant must ask. Both then asked which column was meant. Windows has no such tick box and sends the text in row 1 as the headings.
  - *Not faults of the app*: ChatGPT and Claude each finished one lesson reply before the test pressed Stop (the test now stops sooner). Claude gave 11, twice, as the median of 3, 9, 4, 28 and 11, asked for the number only; the question had gone as typed. The first form of the headings check refused Claude's and Copilot's correct replies because they named both columns; it now looks for the question back.
  - The six R questions were put to ChatGPT only in this round; Claude's and Copilot's are in the section on pull request 71. The Claude key and the Copilot sign-in were removed from the test copies afterwards.
- Version 1.2.0 (`Info.plist`).
- **Tests on this tree**: the Claude and Copilot suite passes (381 checks, 151 of them Claude's), with three steps changed that had waited for the removed key check. One now sends a question the moment the pane opens. AI sharing passes. The other suites passed at `42f5019e`; their repeat on this tree and the signed app's check are reported in pull request 72 and the release.

## Answers from Claude and Microsoft Copilot as they are written · 18 December 2026

Branch `mac-ai-streaming`, from `39891fc0` (main; `v1.2.0` is `86602421`). Iain's request of 18 December, pasted in the Mac session: implement and test streaming for Copilot and Claude, make the Mac scrolling match Windows, and keep the live releases unchanged. The work is in `fbcb5916` and `6623794a`. It was compared with Windows' branch `feature/ai-streaming` at `7bc42369`. The engine, Windows reference and Learning pins are unchanged, and so are Help and version 1.2.0.

- Claude is asked with Messages streaming and Copilot with Work IQ `chatOverStream`. The answer so far is shown in Worksheet AI Assist, Script AI, Report AI and Learning, in the progress display that ChatGPT answers already use. Claude's reasoning, raw events, the question that Copilot sends back and any part of the key are never shown. In the three dock panes, suggested R code stays folded with its buttons off until the answer is complete. In Learning, Open in R on an answer that is still arriving opens nothing and asks the reader to wait, as on Windows.
- Stop ends an answer at once, and events that come afterwards are ignored. A change of account, key, policy or shared document ends it too. An answer that was stopped, cut off by the network or ended at Claude's output limit is kept as incomplete, and its R code cannot be run from the conversation. An answer that Claude declined is withdrawn from view.
- The two streams are read by Windows' rules, rule for rule, with Windows' sentence for each failure: strict UTF-8, the three kinds of line end, an event given out only at its blank line, and the same limits (Claude 16 MiB a stream and 1 MiB an event; Copilot 1 GiB and 4 MiB).
- The dock conversation scrolls as Windows' `Learning/conversation.mjs` does. It follows while the reader is within 4 pixels of the end and on a new question, keeps following across a change of size if the reader stayed put, and keeps the reading position and selected text after a deliberate scroll back. Before, it followed within 80 pixels. Learning keeps the shared page's own rule of 80 pixels on both platforms.
- Changed for ChatGPT as well: a reply stopped by opening another document is kept in neither conversation, as on Windows. Before, the Mac kept the part that had come. Claude's answers are no longer trimmed at their ends. The limit of 1,000,000 bytes on an answer from either service gives way to Windows' limits on the stream.
- Three differences from Windows, each for a Mac reason. The dock page records the end of the conversation again when it hears a scroll or a change of size, because WebKit can finish laying out the pane after the page has drawn. The Mac checks the account, key, policy and shared documents before every piece it reads; Windows checks before every update it shows. The Mac accepts the content type `text/event-stream` in any letter case.
- Simulated tests at `6623794a`, Apple silicon, 18 December 2026, in a window in front. No live service was asked.
  - `Scripts/test-copilot.sh`: 847 passes and no failure: 228 Copilot checks, 151 Claude checks and the 465 new streaming checks (`Tests/ai-streaming-checks.swift`).
  - The streaming checks give both services' answers as paced synthetic streams through the app's own network layer, the two clients and the rendered pages. Text is on the page while the rest has not been sent: the first text is shown at piece 13 of 342 for Claude and piece 6 of 1,015 for Copilot. They cover long replies, characters and events split at every byte, Stop (51 to 54 ms in the dock, 5 to 6 ms in Learning) with late events, failures and early ends, unfinished R fences, the saved reply against the stream's text, and the scrolling rules at 4 and 5 pixels and after a scroll back of 40 pixels. In all four places a new question and the first words of its reply were followed to the end.
  - `Tests/Fixtures/Streams/streams.json` is Windows' file, byte for byte (SHA-256 `ec350d325b3d911a5b76e4bd92ac04eff7c7aacf9a35fbbc7b63dc60c4204317`). All 25 of its cases give Windows' results at read sizes of 1, 2, 3, 5, 7, 13, 64 and 1,000 bytes and all at once.
  - `Scripts/test-use-my-ai.sh`, which the hosted checks run and which ends with the suite above: 1,240 passes and no failure.
  - ChatGPT and the rest, with no failure, on the same sources just before they were committed (only the provider suite's test files changed afterwards): worksheet-ai (597), script-ai (112), report-ai (86), tutor-runtime (64), conversation-r (54), tutor-setup (16), provider-learning (9), tutor-protocol (8), learning-workspace (6), learning-recovery (5) and ai-sharing (1). `test.sh` passed with 4,304 checks and 317 JavaScript tests, and rebuilding the web bundles changed nothing.
- Found in the shared Learning page, which this work does not change and Windows uses too. It follows only within 80 pixels of the end, and sending a question does not bring the view to the end. In a page 723 pixels wide, with a provider connected while Learning was open, the conversation's box had become shorter by the time the first question was sent, and the view stood 95 pixels from the end without anyone having scrolled. The question was not followed, and the first words of the reply came 330 pixels below the view. Asked from the end, the question was followed. While an answer arrives, the Learning page shows its R code unfolded with Copy and Open in R, as it always has for ChatGPT: Open in R is refused until the answer is complete, and nothing in the page or the app holds Copy back (read in the code, not tried). Both were reported to Iain and the Windows session; any change belongs in the shared page.
- Not checked: the real Claude and the real Copilot with these changes on the Mac (the Windows session reports one made-up question to each at `7bc42369`, with R code that ran); the hosted runner, whose older WebKit has no scroll anchoring; VoiceOver with an answer that is arriving; and the app suites that this change does not touch.

## Mac 1.2.1 (on Windows 5.3.41, beside Windows 5.4.3) · 18 December 2026

Branch `mac-ai-streaming`, from `39891fc0` (main; `v1.2.0` is `86602421`), pull request 73. Iain's words, typed in the Mac session on 18 December after the report of the streaming work: "yes" to pushing the branch and opening a draft pull request, then at 14:39 UTC "please progress to build" and "I want to release a new version today". At 16:12 UTC he typed "please build and release" and, a minute later, "I approve of your plan", answering the plan put to him in the Mac session: move the Mac to `learning-v2.1.1` and push that to pull request 73; then, once the hosted checks pass on that commit and the final signed build passes its checks and the real Claude and Copilot round, merge pull request 73 into main, publish 1.2.1 as the Latest release, update Homebrew and send the release note to the Website session. This version holds the section above and these changes.

- **Engine pin**: unchanged at Windows `v5.3.41` = `d4c270ec`. Windows' branch for 5.4.3 (`5528aaa9`) changes no calculation file, recipe, menu or tutor instruction since `v5.4.2`: only its own AI clients, its dock page, the Learning pin, their tests and documents.
- **Learning**: `learning-v2.1.1` (`5cd491cb`, tag object `d92f6f5e`), as Windows 5.4.3. It is the Windows session's shared change: statisticalhelp pull request 53, merged to master as `90a11357` and tagged at 15:36 UTC on Iain's "yes" in the Windows session (that session's report; the tag and the merge were read on GitHub from here). It answers what the section above found in the shared page and adds a rule for a reply that stops inside R code.
  - In Learning, sending a question brings the conversation to its end from wherever the view stood, and the view goes on following the answer when its box changes size. Before, a box that had become shorter left the view 95 pixels from the end, and the question was not followed.
  - In Learning, Copy and Open in R are off on an answer that is still arriving.
  - A reply that stopped inside R code has that block closed before the line "[Reply stopped before completion.]", so the line is shown after the code and not inside it. The page, Windows and the Mac add the same characters (`closingFence`, with 18 shared examples in `code-block-examples.json`). The block that was cut off then counts as code of an incomplete reply: it can be copied or opened in R for review, and it cannot be run from the conversation.
  - highlight.js 11.13.0 comes with the tag (11.12.0 before). Its licence is BSD-3-Clause as before, and its entry in the lock file equals Windows'.
- **The Mac's part of it**:
  - `ConversationRScript.closingFence` gives the shared function's characters, and the program adds them where it keeps a reply that did not finish: in Worksheet AI Assist, Script AI and Report AI after Stop, a failure or an early end, and in Learning for a reply that was arriving when its page failed and its tab was then closed (the page itself closes the block after Stop or a failure) (`WorksheetAIPane.swift`, `ScriptAIPane.swift`, `LearningRecovery.swift`). Windows' `5528aaa9` has the same two expressions (`ScriptAIPane.cs`, `LearningReplay.cs`).
  - The dock page (`Learn/ai-conversation.mjs`) now has its own code for keeping the reading place and the selected text when it draws the conversation again: the four functions of the shared `conversation-view.mjs` as they stood at `learning-v2.1.0`. From `learning-v2.1.1` that module also follows the box it is given, by Learning's rule of 80 pixels, and in the dock it moved a reader who had scrolled back 5 pixels after the view got shorter. The dock keeps Windows' dock rule of 4 pixels. Windows' dock page does not use the module, so nothing changes there. The Windows session was told, and will say in the shared package's documents with its next change that the module is the Learning page's own.
- **Help**: unchanged at publication `0d364a94`. The Windows session reports that no Help publication is planned for this pair.
- **Dependency check** (read-only, 18 December): highlight.js 11.13.0 is taken with the Learning tag, as on Windows. No advisory applies, and the bundled .NET runtime 10.0.16 is the latest. Left out: TypeScript 7.1.2, published on 17 December at 21:07 UTC and still inside the package manager's waiting period. Held, moving with Windows, which moves none of them in 5.4.3: emf-converter 5.0.18 and docx 9.18.0 (both for the next pair), marked (18.4.1 stays: the Windows session found that 18.4.2 cuts an R block that follows a numbered step), the ChatGPT connection component (0.177.1; 0.179.0 is out), System.Drawing.Common and System.IO.Packaging 11, SixLabors.Fonts 2.1.3 and React 18.
- Version 1.2.1 (`Info.plist`).
- **Tests on these sources**, just before they were committed: Apple silicon, 18 December 2026, in a window in front. No live service was asked.
  - `Scripts/test-use-my-ai.sh`, which the hosted checks run: 1,300 passes and no failure, with 228 Copilot checks, 151 Claude checks and 525 streaming checks (465 in the section above). The 60 new ones, for both services: in all four places a reply that is stopped (with and without late events), fails or ends early inside R code is saved as the shared rule says, the program's reader returns the block that was cut off, and the line that says the reply stopped is a paragraph outside any code; in the three dock panes that block is folded with Copy on and cannot be run; in Learning a question sent from the top of a long conversation brings the view to the end, and Copy and Open in R are off in a reply that is still arriving. The app's own refusal of Open in R on such a reply is still tested, with the button switched on by the test.
  - `Scripts/test-conversation-r.sh`: 56 passes (54 before). The Swift reader is given all 18 shared examples of a stopped reply: the characters to add, the blocks read before and after, and nothing left to close.
  - The Learning recovery suite (5 passes) now keeps a reply that was cut inside R code and reads what was saved: the block closed, then the line.
  - The rest, with no failure: worksheet-ai (597), script-ai (112), report-ai (86), tutor-runtime (64), tutor-setup (16), provider-learning (9), tutor-protocol (8), learning-workspace (6) and ai-sharing (1). `test.sh` passed with 4,304 checks and 328 JavaScript tests (317 before; the shared package brings the rest), and rebuilding the web bundles changed nothing.
- **The hosted run on `90f7888c`** (run 50318007959, on the macOS 15.8.3 runner) failed at 16:17 UTC in the provider suite, at one new check of the app's network layer: "a stream that fails part-way (-1005) is interrupted, after the part that came". Every step before it had passed. The test's stand-in for the network sent the failure 20 milliseconds after the data, and on the runner the system's own layer then handed over the failure without the data; on this Mac the data always came first. The app is as it was. The check now sends the failure once the part has reached the reader (`heldEnd` in `Tests/ai-streaming-checks.swift`), which is what it is about: the name a failure is given after text has come. After `909a29a1` only that test file, the workflow and this record changed, and the streaming suite passed again here (525).
- **Hosted workflow**: the provider suite, with the streamed answers, and the conversation and recovery suites now run before the long suites. They hold the checks that change most often, and a failure in them is then known about 20 minutes into a run and not 90. Nothing else in the workflow changed.
- A first build of this version, from `be1dc7cc` and so before the Learning change, was signed and notarised for Iain to try (Apple submission `2d72a693-8dcc-46a7-a12e-155b42ca20ae`). It is not the release.
- Not checked here: the real Claude and the real Copilot with these changes, the hosted runner and the signed app. They are reported in pull request 73 and the release.

## A stopped reply's mark on a paragraph of its own; the which-column live check in a new conversation · 18 December 2026

Branch `mac-stop-line-paragraph`, from `7984b8f7` (main; `v1.2.1` is `5b2605b5`). Iain's words, typed in the Mac session on 18 December at about 22:00 UTC: "go ahead with the next release changes". Both changes were agreed with the Windows session at 20:19 UTC (its notice, not Iain's word): each platform makes them in its own code, and nothing shared changes. Windows main is `7610e1f6`, without its side yet.

- In Worksheet AI Assist, Script AI and Report AI a reply that was stopped, failed or ended early is kept with a blank line before "[Reply stopped before completion.]", as Learning already does (`WorksheetAIPane.swift`, `ScriptAIPane.swift`). The line is now a paragraph of its own. Before, it followed a single line break, so it was drawn at the end of the last paragraph or list item; a reply stopped inside R code already showed it after the closed block.
- New checks in `Tests/ai-streaming-checks.swift`, for Claude and Copilot in all four places: a reply stopped part-way through a paragraph, and one stopped part-way through a list item, is kept as the text that came, a blank line and the line. On the page the line is the paragraph right after that paragraph or list, and it is in no list item. The check of a reply stopped inside R code now expects the blank line in the dock panes too.
- The live check "without headings it asks which column is meant" (`Tests/live-ai-driver.swift`) first starts a new conversation from the pane's More menu, then turns sharing on and confirms it, as at the start. In the 1.2.1 round Copilot did not ask in the same conversation: an earlier answer there had already said it took column B. Windows' live checks do the same. The driver compiles; it has not been run against a real service with this change.
- Tests on these sources, Apple silicon, 18 December 2026, in a window in front. No live service was asked.
  - `Scripts/test-copilot.sh --streaming-only`: 557 streaming checks and no failure (525 before; the 32 new ones are above).

## Claude's reasoning effort in AI Options, as on Windows 5.4.4 · 18 December 2026

The same branch. Windows 5.4.4 adds the choice, on its branch `release/5.4.4` at `856d1b21` (from main `7610e1f6`): `ClaudeClient.cs`, `ChatGPTTutor.Models.cs`, `ChatGPTTutor.Claude.cs` and `frmAIOptions.cs`, with the tests `ClaudeEffort.cs` and `ClaudeTransportChecks.cs`. The Mac follows that revision under Iain's rule of 17 December, "always have parity with the Windows version unless you are dealing with Mac-specific issues", and his "go ahead with the next release changes" above.

- The model list is read by Windows' rules. A level is offered when `capabilities.effort` and that level are each marked `"supported": true` (JSON true, nothing else). Of low, medium, high, xhigh and max, a model has a choice only when two or more are offered; a level StatsDirect does not know is ignored. A malformed level drops only that level. A `max_tokens` that is not a whole number from 1 that fits 32 bits means no limit. Nothing there fails the list (`ClaudeClient.reasoning`).
- AI Options shows Reasoning effort under Advanced for such a model, collapsed at first, with Model default and Windows' names and descriptions (Low, Medium, High, Extra high, Max). Model default is described as "Use the level Claude sets for this model, even if it changes." A model with no choice has no Advanced row. Copilot has none, and ChatGPT's row is unchanged.
- A chosen level is sent as `output_config` `{"effort": level}`, taken with the model at the moment the question is sent. Model default sends none and keeps `max_tokens` 16,000. Extra high and Max use 64,000, or the model's own limit when that is smaller.
- The level is kept in the Keychain entry with the key and the model; an entry saved before this version opens at Model default. Choosing another model starts it at its own default. Choosing the same model again keeps the level while the model still offers it. A level the model no longer offers gives way to Model default with no notice and is not sent. Another key starts at its own model's default, and Remove key forgets the level, as on Windows.
- Remove key now keeps the model chosen for that key, as Windows does with `claude-model.json`. Before, the Mac forgot it, because the model is kept with the key in the Keychain. Each time a model or a level is chosen, the model is also kept in preferences (`claudeModel`), under the key's opaque recipient key and nothing of the key itself. The same key added again opens at that model, or at the first model with "Your previous Claude model is unavailable. The current choice is …" when the list no longer offers it. Another key opens at its first model.
- New checks in `Tests/claude-fixture.swift` use Windows' own test lists from `ClaudeEffort.cs` and `ClaudeTransportChecks.cs`. They cover the parsing, the limits, what is sent at each level, the saving and forgetting rules, the old Keychain form and the AI Options row: 23 new checks. The check of a replaced key now also expects its level to go, and the check after Remove key expects the model to stay.
- Tests on these sources, Apple silicon, 18 December 2026, in a window in front. No live service was asked.
  - `Scripts/test-use-my-ai.sh` (what GitHub's `mac` check runs), before the same-model rule above was made exact: 1,353 checks and no failure (1,300 at 1.2.1, 32 streaming checks above and 21 of these).
  - `Scripts/test-copilot.sh` after it: 961 checks and no failure, among them "choosing the same model again does not keep a level it no longer offers".
  - `Scripts/test-copilot.sh` after the model was kept past Remove key: 962 checks and no failure, among them "removing the key keeps its model, under the key's opaque recipient alone, but not its level, as on Windows" and "a key added again whose model is no longer offered opens at the first model, and says so".

## Every worksheet read says when its titles are only column positions; two real-AI parts, as on Windows 5.4.4 · 18 December 2026

The same branch. Windows pushed release/5.4.4 at `293714d4`; the rule is its commit `64ba2c31` (`WorksheetContext.cs` PositionTitles and the "Column <letter>" title, `ChatGPTTutor.Snapshots.cs`), and the live parts are `ca165b10` (`tests/Learning/LiveAI.cs`). Windows' changelog line: "A worksheet column without a text heading in row 1 is named to the AI by its letter, such as Column C, and the AI asks which column is meant instead of guessing."

- Before, the Mac added `columnTitles` only to the selection sent to Claude and Copilot, and only when "First row has column names" was not ticked. ChatGPT's own reads did not carry it.
- Now one rule, `ScriptAIContext.titleNote`, applies to every worksheet read for an AI: ChatGPT's `statsdirect_read_data` in Script AI, Report AI and Worksheet AI Assist (`ScriptAIContext.call`, which the Claude and Copilot selection also goes through, Learning's included), and Learning's own read (`LearningWorkspace`).
- With the box not ticked, every title is a position, and the read carries the Mac's own sentence, which names the box (unchanged). With the box ticked, a column whose heading cell is empty is titled "Column" and its letter, as before; the read now carries Windows' sentence word for word (`ScriptAIContext.emptyHeadingTitles`), because row 1 is then the heading row, as it always is on Windows. A read in which every column has a heading carries neither.
- A Mac detail: the Mac knows a title is a position when it is "Column " and that column's own letter. A heading typed as exactly that would be taken for a position.
- `Tests/live-ai-driver.swift` gains Windows' two parts. `STATSDIRECT_LIVE_PART=effort` (Claude) asks the first question at the lowest and then the highest level the model offers, then returns the test connection to Model default. `columns` asks "Is the After measurement lower on average? Give me R code for a paired t test of After minus Before." about made-up numbers from row 1 of a new worksheet, in a new conversation; the reply should name Column A and Column B and ask. The driver compiles; neither part has been run against a real service yet.
- Tests on these sources, Apple silicon, 18 December 2026, in a window in front. No live service was asked.
  - `Scripts/test-learning-workspace.sh`, `Scripts/test-worksheet-ai.sh` and `Scripts/test-copilot.sh`: no failure. New: "Learning's worksheet read says when its titles are only column positions, as the AI panes do" and "a Worksheet AI Assist read whose columns all have headings has no sentence about titles".
  - `Scripts/test-script-ai.sh`: 116 checks and no failure, four of them new: the rule itself, and a ChatGPT read of a worksheet of its own without headings, with one heading cell empty, and with both headings. The new worksheet is made last, because it changes the documents that the accepted sharing covered.
  - The real-AI driver compiles (`STATSDIRECT_TEST_BUILD_ONLY=1`).

## Learning learning-v2.1.2 and Help publication 767414e7, as Windows 5.4.4 · 18 December 2026

The same branch. Iain's word in the Mac session, 18 December 2026 at about 23:05 UTC: "yes", to moving the Mac to Learning 2.1.2 and the latest shared Help, testing them here and pushing them to the pull request. statisticalhelp pull requests 54 and 55 were merged on his word in the Windows session (master `341f1d5c`); I checked the tag, the merges and master on GitHub.

- Learning: `learning-v2.1.2` = statisticalhelp `676f4442` (tag object `5c5b1f5b`), imported with `Learn/import_upstream.py --write` and `--verify`. The Mac's own rule in `learn.css` is unchanged (`.host-mac .study-mode .messages{contain:size}`, now shared with Windows); the other new rules name only `.host-windows`, so the Mac's computed styles do not change. `HOST-CONTRACT.md`: wording.
- Help: `Scripts/prepare-content-build.py --mode latest` resolved master `341f1d5c`, publication `767414e7`: 406 topics, 405 contexts, 880 desktop help files. Only `basics/script_ai.htm` changes in what a reader sees: its Reasoning effort paragraph now covers Claude, and says what returns a level to Model default, which matches the Mac. Tutor content is unchanged (37 lessons, 108 questions); its publication records move, and so does the Learning bundle's record of them (`Content/Learn/app.js`).
- Tests on these sources, Apple silicon, 18 December 2026, with the app rebuilt (`build.sh`, content mode offline) and in a window in front:
  - `Scripts/check-content-imports.py`: verified, 767414e7.
  - `Scripts/test-help-pane.sh`, `Scripts/test-provider-learning.sh` and `Scripts/test-learning-workspace.sh`: 255 checks and no failure.

## The real Claude, Microsoft Copilot and ChatGPT · 18 December 2026

The same branch at `ade6dcdd`, on Iain's "ready for the real AI test" (typed in the Mac session at about 23:15 UTC). Two test copies were built from this branch (`Scripts/test-live-ai.sh build`). Iain connected Claude, with his API key, and Microsoft Copilot in them himself. ChatGPT used the installed app's sign-in, whose folder the test saved and put back. Made-up figures only. The new parts `effort` and `columns` are Windows' (ca165b10).

- **Claude** (Claude Sonnet 5.5, which offers Low, Medium, High, Extra high and Max): one question at Low and one at Max both answered, and both scripts ran in R. Whole round: 6 questions and 9 checks of the other assistants, none failed. Columns without headings: the reply named Column A and Column B, asked which is After and which Before, and said that ticking First row has column names supplies the headings.
- **Microsoft Copilot**: whole round, 6 questions and 9 checks, none failed. Columns: the check passed, but the reply stated "Column A is Before and Column B is After" as its assumption, asked for the mapping to be checked, and gave the R code. Its only question mark was in its own heading. Windows saw the same twice, and adding the rule to the instructions made no difference. For Windows 5.4.4 neither the instruction nor the check changes, and the Mac keeps both identical.
- **ChatGPT**: whole round, 6 questions and 8 checks, none failed. Columns: the check reported that the reply does not ask, but it did. It asked "Which column is After, and which is Before?", gave no R code and named the First row has column names box. It wrote "columns A and B", which the check's exact "Column A" does not match. This is the check's wording, not the app. ChatGPT reads the worksheet through the `statsdirect_read_data` tool, so this also shows the new note reaching it by that route.
- For the next release, on both platforms, as agreed with the Windows session (test only): the columns are named case-insensitively ("Column A" and "Column B", or "columns A and B"). A reply passes if it asks outside a heading (a bold line counts) and gives no R code, or if it states its assumption about which column is which and asks for it to be checked. A reply that maps the columns without saying so fails.

## Script AI and Report AI: the status line after Stop, as on Windows · 19 December 2026

Found in the walkthrough of the signed candidate `cd6fe1e`, 19 December at 00:08 UTC. A long answer from the real ChatGPT in Script AI was stopped part-way. The kept text was right: the cut text, then "[Reply stopped before completion.]" as a paragraph of its own. But the status line went on saying "Sending your question and conversation only…". The Stop routine cleared the request before the cancelled task ended, so the task never said that the reply had stopped. This was already so in 1.2.1. Windows (`ScriptAIPane.cs` at `v5.4.4`) says "Reply stopped. Your question is kept here." and puts the question back in the box when the box is empty. The Mac's Worksheet AI Assist already does the same.

- `Sources/ScriptAIPane.swift`: the person's Stop records the request it ends. When that request's task ends, the question waits in its box unless something else was typed since, and the status line says "Reply stopped. Your question is kept here." or "Reply stopped.". It says nothing if a newer question is already on its way. Hiding the pane, a new conversation and withdrawn sharing end a reply as before, with their own notices.
- `Tests/ai-streaming-checks.swift`: after Stop part-way through a reply, the status line must say that the reply stopped, for Claude and Microsoft Copilot in Worksheet AI Assist, Script AI and Report AI (6 new checks). Before the fix it said "Sending…" in Script AI and Report AI.
- Tests on these sources, Apple silicon, 19 December 2026, app rebuilt: `Scripts/test-script-ai.sh` and `Scripts/test-copilot.sh`, 1,084 checks and no failure.

## The hosted check's sheet-tab race, and R's home folder probe · 19 December 2026

The hosted check on `4236c3ea` (run 50416879057) failed at 01:15 UTC in "Analysis selection and forms". `Tests/analysis-workflow-driver.swift` clicked the Example workbook's first sheet tab as soon as the page reported the workbook's sheets, before React had drawn the tab bar. The page state printed just after the failure shows all eleven tabs. The follow-on driver already waits for the tab for this reason, and this driver now does the same. The app is unchanged by this.

Two local runs of the suite after that fix: the first passed (179 checks). In the second, the R console said "The installed R runtime did not provide a usable R home directory." and ended. Before it starts, the console asks R for its home folder and allowed 8 seconds. Timed by hand straight after that run, R took 8.5 seconds to answer the first time and 2.3 seconds afterwards. So on this Mac, R's first start can be cut short, and the person sees a misleading message. This has been so since the console's first version. `Sources/RConsoleSession.swift` now allows 30 seconds; an R that hangs still ends there. Mac only: Windows finds R another way.

- Tests on these sources, Apple silicon, 19 December 2026, 01:26 to 01:31 UTC, app rebuilt: `Scripts/test-analysis-workflow.sh` twice, 179 checks each, and `Scripts/test-r-console-integration.sh`, 187 checks; no failure.

## Mac 1.2.2 (on Windows 5.3.41, beside Windows 5.4.4) · 18 December 2026

Branch `mac-stop-line-paragraph`, from `7984b8f7` (main; `v1.2.1` is `5b2605b5`), pull request 74. Iain's words, typed in the Mac session on 18 December: "go ahead with the next release changes" (about 22:00 UTC); "Yes" to pushing the branch and opening a draft pull request (about 22:58); "yes" to Learning 2.1.2 and the new Help (about 23:05); "ready for the real AI test" (about 23:15); "yes, release it as 1.2.2" (23:44), answering a question that named merging into main, publishing as the Latest release, Homebrew and the Website session; and "i am going to bed - do everything needed to publish without me" (23:45). This version holds the sections from "AI panes: a stopped reply's mark" above and these changes.

- **Engine pin**: unchanged at Windows `v5.3.41` = `d4c270ec`. Windows' release/5.4.4 (`a113e6e1`) changes no calculation file, recipe, menu or tutor instruction since `v5.4.3`. It changes only its AI clients and AI Options, its Help and Learning pins, their tests and its change list.
- **Learning** and **Help**: `learning-v2.1.2` (`676f4442`) and publication `767414e7`, as Windows 5.4.4 (section above).
- **Dependency check** (read-only, 18 December at 23:45 UTC):
  - Taken: TypeScript 7.1.2 in the worksheet (`Grid`). It is Mac-only and used only for type-checking in an editor, not by the build, the tests or the hosted checks. It was left out of 1.2.1 because it was still inside the package manager's waiting period. The worksheet's tests: 201, none failed.
  - Nothing else taken: no advisory applies, and the bundled .NET runtime 10.0.16 is the latest.
  - Held, moving with Windows, which moves none of them in 5.4.4: NPOI 2.8.2 (published on 18 December) and marked 18.4.2 (Learning and the report editor), emf-converter 5.0.18, docx 9.18.0, the ChatGPT connection component (0.177.1; 0.179.0 is out), System.Drawing.Common and System.IO.Packaging 11, SixLabors.Fonts (kept at 2.1.3; later versions need a licence key), and React 18 and marked 4 in the worksheet. WebView2 belongs to the Windows Help Editor inside the Learning submodule and is not built on the Mac.
- Version 1.2.2 (`Info.plist`).

## R session data is temporary; NPOI 2.8.2; the untitled-columns check · 19 December 2026

Branch `mac-r-session-cleanup`, from `bfe022fa` (main; `v1.2.2` is `d67922db`). Iain's words, typed in the Mac session on 19 December: "StatsDirect should not be cluttering storage with R sessions - if the user choses to save an R session or fold it into a Jupyter notebook save then this is a legitimate save, otherwise R session information should be cleared out just like any other temporary file when the StatsDirect session closes" (about 06:15 UTC); "yes" to starting the next release with the R session clean-up, NPOI 2.8.2 and the columns check; and, asked where R should work, "Home folder (Recommended)" (07:20 UTC). Before this, R's working folders in Application Support (`StatsDirect Viewer/R Sessions`) were never removed: 5,911 of them (129 MB) were deleted on his word that morning.

- **Where R works**: the user's home folder (`RSessionFolders.workingDirectory`), as in R.app and RStudio, so a file written from R without a folder is the user's and stays. The script window's **Output folder** opens it. Windows keeps one working folder, My StatsDirect/R; on the Mac a folder in Documents would bring a permission prompt. This is a deliberate Mac difference, told to Iain.
- **StatsDirect's own files** for a console or script window go in a private folder in the user's temporary folder, `StatsDirect-RSession-<UUID>` (`RSessionFolders.make`, mode 700), with a hidden owner record naming this StatsDirect (process id and start time). Inside it, each R process has its own `R-<id>` folder, because each R numbers its chart files from 1 and an R that is stopping must not overwrite the next one's. The console's chart files (`--plots` to the worker, `STATSDIRECT_CONSOLE_PLOTS`) and the script window's automatic charts and run scripts (`STATSDIRECT_R_PLOTS`) go there; so does the script window's R temporary folder (`TMPDIR`), which a stopped R cannot remove itself. The console's R temporary folder was already inside its private IPC folder.
- **When they go**: when the console or script window closes (`RConsoleSession.close`, `RPane.close`); at quit, this StatsDirect's own; at the next start, those whose StatsDirect has gone, and unrecorded ones an hour old (`RSessionFolders.removeLeftovers`). Nothing a running StatsDirect owns is touched. The folders for R data file exchanges (`StatsDirect-R-data-<UUID>`) now carry the same record, still go when the exchange ends, and leftovers go at start and quit.
- **R.app and RStudio**: R works in the home folder (R.app is opened with it, and the start-up file's `.First` sets it). StatsDirect's copy of the script, the start-up file and the launch record stay in `R Sessions/External R-<UUID>` in Application Support; R removes them when it ends, then the folder once it is empty. The leftover clean-up does the same, and removes empty launch folders ten minutes old. A copy opened in RStudio now has a launch record too, so the unchanged copy goes after RStudio ends; a copy the user changed stays.
- **What earlier versions left**: at start, while no other StatsDirect or R console runs, StatsDirect's own files are removed from the old `R Sessions/Session-<UUID>` and `R Sessions/<UUID>` folders (console charts `console-plot-NNNNNN.svg` and `.console-device-NNNNNN.pdf`; script-window charts `plots-NNNN-NNN.pdf` and run scripts `run-<UUID>.R`; `.DS_Store`), then any folder left empty. Every other file, and so the folder holding it, stays (`RSessionFolders.removeLegacySessionFiles`).
- **Tests never write in the home folder**: `STATSDIRECT_R_WORKING_FOLDER` moves R's working folder. `Scripts/native-build-flags.sh` sets a stand-in in the build area for every test host, `Tests/run_beta_feedback.py` does the same, and the R drivers set their own temporary one.
- **NPOI 2.8.1 → 2.8.2** (Mac only; published on NuGet at 23:25 UTC on 18 December). Its `LICENSE` and `OSMFEULA.txt` are byte-identical to 2.8.1's, which Iain accepted on 5 December, and NPOI.Core 2.8.2 references the same assemblies at the same versions. The notice is renamed `Content/Licenses/NPOI-2.8.2.txt`, and `Docs/cross-platform-acceptance-2026-10-12.md` records the review.
- **The untitled-columns check of the live AI test** (test only), as agreed with the Windows session on 18 December (`Tests/live-ai-columns.swift`). The reply names Column A and Column B, whatever the case of "column" ("Column A" and "Column B", or "columns A and B"). It passes if it asks outside a heading (a bold line counts) and gives no R code, or if it says which column it took for which and asks for that to be checked; a reply that maps the columns without saying so fails. `Tests/live-ai-columns-checks.swift` runs it on 13 replies, in the hosted check. On the three real replies saved from the 1.2.2 round it passes Claude's and ChatGPT's (they ask, with no code; the old check failed ChatGPT's "columns A and B"), and Copilot's because it states its assumption and asks for it to be checked (the old check passed it on the question mark in its heading). Windows' `LiveAI.cs` has not changed yet (`ca165b10`).
- **Dependency check** (read-only, 19 December at 07:54 UTC; `rel-logs/dependency-check/2026-12-19-mac-1.2.3`): nothing else to take. NPOI was the only change from the 1.2.2 check; no advisory applies, the bundled .NET runtime 10.0.16 is the latest, and R 4.6.2 is current. Held as before: System.Drawing.Common and System.IO.Packaging 11 (a major version), SixLabors.Fonts 3 (its licence), marked 18.4.2 (rejected on both platforms), and what moves with Windows, which moves none of it in 5.4.5: emf-converter 5.0.18, docx 9.18.0 and the ChatGPT connection component (0.179.0 is out; 0.177.1 is pinned).
- **Help**: the R script window topic said that on Mac R works in a folder of its own for each window under Application Support. Its Mac sentence now says R works in the home folder and that the window's own files go when it closes (statisticalhelp pull request 56: source `997fea7`, publication `e9d9b43f`, made on this Mac with the Help Editor's builder 1.0.7, 406 topics, tutor unchanged). It is adopted here with `Scripts/prepare-content-build.py --mode pinned`; the hosted check's Help and tutor import tests pass.
- Version 1.2.3 (`Info.plist`). The engine pin is unchanged at Windows `v5.3.41` = `d4c270ec`: Windows 5.4.5 (`33410bfe`) changes only `StatsDirectUI/R/RInstallation.cs`, which the Mac engine does not compile.
- **Tests on this Mac, 19 December** (the branch's Release build with the workspace .NET SDK; logs in `.build`). `build.sh`: the bundle checks pass; the app is 1.2.3, and its `NPOI.Core.dll` is byte-identical to the NuGet 2.8.2 package's (SHA-256 `6f36bb76…`). `Scripts/test-r-delivery.sh`: 130 checks, after its exact-removal checks were made to name the launch folder's files by full path, since R no longer works there. The hosted check's Excel and data file tests: `test_excel.py` 8, `test_excel_edges.py` 367, `test_excel_inserts.py` 10, `test_excel_structures.py` 12, `test_excel_compatibility.py` 10, `test_data_files.py` 5; `test_xls_export.py` needs xlrd, which this Mac does not have, and runs in the hosted check. The app-driving suites, under the UI lock, with both app data folders saved first and identical after every run: `test-r-pane.sh` 17, `test-r-integration.sh` 58, `test-r-console-integration.sh` 191, `test-report-export.sh` 102 (its notebook checks with the workspace's nbformat), `test-r-console-termination.sh` 6, `test_interactive_r_worker.py` 52, `test-r-chart-export-lifetime.sh` 7, `test-r-chart-export-render.sh` 5, `test-startup-r-setup.sh` 32. Three tests had looked for files where R used to work: the console's run-clear and chart checks, and the report suite's Copy Chart check, which had been overwriting a file R never wrote; each now looks where R and the console put them. `Tests/live-ai-columns-checks.swift`: 13 of 13. No test left a file in the temporary folder or the stand-in working folder.

## Reliability audit: 30 findings fixed and tested; Learning learning-v3.0.0 · 19 December 2026

Branch `mac-reliability-fixes`, from `65205d66` (main then; `v1.2.3` is `ce1ff521`). Iain's words, pasted from Codex in the Mac session on 19 December: "Please ask Claude to fix and test all 30 findings, prioritising anything that could cause wrong results or lost data. Coordinate with the Windows session on the shared issues. Keep the live releases unchanged." Later that day he said "Yes" to moving the Learning pin to `learning-v3.0.0` on this branch, and "Yes" to pushing it and opening a pull request once round 9 passed. Codex's findings and independent retests, and this Mac's record of each fix with its test, result and log, are in `rel-logs/handover-to-codex-2026-12-09` (`RESULTS-FROM-CLAUDE-2026-12-19-RELIABILITY-FIXES.md`).

- **Worksheet and AI reads (A1–A10)**: a write-back goes only to the sheet read, while it is unchanged; a formula result that may be out of date, or was never saved, is refused for CSV, a new worksheet, AI reads and R data; categories, workbook identity, long identifiers, escape-like text and pastes are kept as they are; a CSV too large to reopen is refused before the old file is touched; discarded redo steps leave the undo budget.
- **R (R1–R7)**: Save and Close read the editor afresh; a command's completion names it by ID only, as on Windows; explicit row names, factor missingness and category order are kept (`Content/R/data-files.R` is byte-identical with Windows release/5.4.7); replacing a private RDS file keeps its permissions; the worker stops with its host and has 25 seconds to start.
- **Reports (D1–D6)**: a report replaces its file only as this window last read or wrote it, under a folder lock, and otherwise offers Save As; a report holds 10,000 sections, as on Windows, with saving and reopening now linear and the shared editor's `replaceEntries` from Windows `f7995dbe`; a full report refuses a further result or Add Text without being marked changed, with Windows' sentence (`4f303b25`); Undo and Redo are checked before the step, counting by ID what the step would remove and bring back, and one that would go past 10,000 changes nothing and says why, with Windows' sentence (`6b0f75f7`); an HTML save or notebook export of more than 10,000 sections is refused before anything is written, and counts in these messages have a separator (`dc510bdd`); a result a full report refuses ends Start another run there, and the worksheet keeps its selection (Codex's retest of `690c4451`); the stored results match the page written; a stale Learning window keeps another window's record; Script and Report AI keep what was typed after Send; closing a calculating contingency table asks about unsaved counts.
- **Connections, operations, updater and tests (C1–C4, U1, T1, T2)**: nothing reaches ChatGPT after Sign Out starts; a change of workbook ends a Learning reply at once and for good; an operation cancelled at its start closes; a stopped grid upload leaves no file; a failed rollback's recovery copy is kept; tests cannot reach the account's R library; report checks wait for the editor.
- **Learning `learning-v3.0.0`** (`764c0d47`, statisticalhelp pull request 57, merged on Iain's word as `d0ff3d49`), host contract 3, as Windows 5.4.7 pins it (`0f73214f`). The page's only changes are to saving: `saveFailed` with the reason inside it, save revisions from the time the page opened, and the save status beside the record. The host already echoed revisions, saved no timestamp-only change and kept the validated record in memory before writing.
- **Notebook capacity** (recorded, separate from the audit): the Mac's notebook writer and reader are Windows' at the engine pin (`d4c270ec`), with 1,000 sections and 20,000 cells; Windows 5.4.7 allows 10,000 and 40,000. A Windows 5.4.7 notebook of more than 1,000 sections is therefore refused on the Mac, cleanly and with nothing lost. The two files move with the next engine pin, to the Windows tag that carries them, on Iain's word.
- **Mac differences**: the report lock is a folder `flock` where Windows uses a named mutex per file; Redo is checked as well as Undo, because on the Mac a Redo can bring back a text section after results were added (results are outside the edit history), which Windows' Redo never does.
- **Tests on this Mac, 19 December** (logs in `rel-logs/handover-to-codex-2026-12-09/reliability-fixes-1219`). Round 8 (unit steps, build, updater and report-export on `8765387f`, the rest on `a90c46a9`): 216 grid tests, Excel edges 370, Excel inserts 10, Excel 8, data files 10, updater 8, report-export 108, script-ai 127, report-ai 90, learning-workspace 8, provider-learning 9, R console integration 193, analysis workflow 196, beta feedback 131, R termination 10, `test.sh` 4,305. Two of my own checks failed and were corrected: a C2 check that expected the kept event after the page had saved, and an R delivery check that looked for a command's source in the event log. Round 9 on `690c4451`: report-export 109, learning-workspace 8, provider-learning 9, R console integration 193, analysis workflow 196, worksheet AI 604, tutor setup 16, report AI 90, Help pane 239, beta feedback 132, R delivery 130. Learning recovery and Use my AI stopped at two checks of my own that could not pass, both corrected: D4 read a copy after later saves had rewritten and removed it, and a wait looked for the classic script editor while the interactive R console was in use. Round 10 on `3e09aae0`: report-export 110, learning recovery 12, Use my AI 1,361, beta feedback 133, `test.sh` 4,305. Analysis workflow stopped in the accepted half of the new Start another run check: the grid draws again after a selection and installs `statsDirectGrid` afresh, so the test's wrapper on `clearSelection` was lost (Codex reproduced this in WebKit). The check now reads the grid's own selection (`a76d0814`), and the suite passed with 199 checks. Codex's independent checks agreed on all 30 findings at `3e09aae0`. The 101 shared and Mac Learning tests pass. `test_xls_export.py` needs xlrd, which this Mac does not have; Codex ran it with a test-local xlrd, and it passed, and the hosted check runs it.
- **Pull request 77's reviews (R5, Codex and Windows)**: exFAT and FAT drives (USB sticks, memory cards) have no exclusive move, so a new file there is created exclusively and written in place, and never replaces a file saved there meanwhile; and whether a save may replace a file is settled as its name is accepted, as the save panel closes, so a name that was free then is only ever added, however long the file takes to produce (Codex lost a competing R data file 3/3 on APFS this way, Windows 20/20 on NTFS). That covers R data, CSV, the chi-square counts, workbooks, Excel 97-2003 copies and report copies (HTML, PDF, Word, Jupyter notebook); the report copies are now written as the data files are, keeping a replaced file's access, as Windows' are. A save over a file keeps refusing when that file's access cannot be kept, on any drive. Tests: `Tests/test_data_files.py` and `Tests/test_excel_edges.py` stop one save at three points (`STATSDIRECT_SAVE_PAUSE`: just after its name is accepted, just before the move, and, on a drive that cannot move a file exclusively, once the new file is created) while a second save takes the name, on this Mac's disk and on exFAT and FAT disk images, and fill such a drive's image so that a write fails part-way. `Tests/save_volumes.py` asks each drive which way it places a new file, as that differs between macOS versions (macOS 27 cannot move exclusively on exFAT or FAT; the hosted runner can on FAT), and a new file must take that way; `Tests/report-saving-checks.swift` and `Tests/report-notebook-checks.swift` save a file at a report copy's new name while the report is captured.
