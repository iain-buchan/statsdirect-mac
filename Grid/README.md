# Glide data-grid tab

This prototype uses Glide Data Grid 6.0.3 and React 18 inside the application's existing WKWebView. JavaScript, CSS and required libraries are bundled into `Content/Grid`; the grid does not require a server, CDN or internet connection. Runtime dependency licenses are included beside the bundle.

Each new worksheet starts empty with 100 rows and eight columns. File → New Data Workbook creates another independent tab. It supports cell editing, range/column/row selection, a cell-value field, clipboard buttons, tab-delimited paste, undo/redo, adding rows/columns, and CSV opening/saving through native Mac dialogs. RDS and RData table import/export use the installed R runtime. Excel import accepts `.xlsx`, `.xls`, `.xlsb`, `.xlsm`, `.xlt`, `.xltx` and `.xltm`, including Strict OOXML and supported Excel password encryption. Worksheet names, cell coordinates and data types are retained.

Analysis controls belong to the Analysis menu and its separate forms. The worksheet contains only editing controls and the first-row-header option. The general paired-test form retains the agreement statistics and SVG chart question. File → Open accepts supported Excel, CSV, R and HTML files; File → Export groups output formats. Help → Example workbook opens the bundled StatsDirect workbook.

Native Edit commands call `statsDirectGrid.editCommand` for cell selections, falling back to the normal responder chain when an input field has focus. Undo and Redo use worksheet history; Copy/Cut/Paste use the native clipboard. A blank workbook uses physical worksheet coordinates for all exports, without inserting an implicit header or demo observations.

`store.mjs` uses sparse typed columns behind the grid callbacks, with a typed snapshot bridge for file import and engine transfers. Logical dimensions are bounded by Excel's 1,048,576 rows and 16,384 columns; the grid expands for pasted or generated data. Import has no million-cell cutoff. The compatibility regression reads 1,048,577 populated cells including the last row and column; this is not a claim that a densely populated sheet of every possible cell will fit in memory.

Data are held in the open tab until saved. Excel and RData save all worksheets; CSV and RDS save the current worksheet. Saving CSV does not clear unsaved workbook/R metadata, and saving one RDS does not mark a multiple-table document saved. Closing an edited grid or quitting prompts before discarding unsaved data. R sessions are independent and start with an empty script editor.

Drag across the column headings to select adjacent whole columns, including by dragging beyond the visible edge to scroll. Shift-click extends a selection; Command-click toggles individual columns. Dragging a heading's right edge resizes it. Dragging within cells selects a rectangle.

For a paired t test, select the two measurement columns and choose Analysis → Parametric → Paired t. The form uses that selection immediately, with an Agreement analysis checkbox and one Run button. The engine uses the saved confidence level and produces its original SVG chart when agreement is selected. Change data is optional; one differences column, manual entry and groups by identifier remain supported. `Scripts/test-paired-workflow.sh` exercises the menu, worksheet bridge, form, engine and active report together.

Other analysis forms also use a compatible highlighted worksheet selection automatically. Controls in the same engine parameter group share one Run form, including conditional options such as Fisher’s exact test. Distinct-role prompts (for example, weights) request their own columns, and a wider selection is never silently cropped. The engine retains validation, cancellation and saved confidence defaults.

## Build and checks

With Node.js and pnpm available, run these commands in this directory:

```
pnpm install --frozen-lockfile
pnpm test
pnpm build
```

Then run `../build.sh` to rebuild the Mac application. The generated browser bundle is checked in, so the Mac build can use it without Node.js. Regenerate it whenever Grid source changes. From the repository root, `Scripts/test-grid-selection.sh` checks the actual column selection and resizing gestures in WKWebView, including edge scrolling and Excel-sized sparse worksheets.

The native bridge is `Sources/GridHost.swift`. Only the bundled grid's main frame has access to its clipboard and document message handler. The underlying statistical algorithms remain unchanged.

References: [Glide's setup guide](https://docs.grid.glideapps.com/extended-quickstart-guide), [editing callbacks](https://docs.grid.glideapps.com/api/dataeditor/editing), [selection API](https://docs.grid.glideapps.com/api/dataeditor/selection-handling).

## Copying and filling formulas

Type `=A2*$F$1` in B2. Select B2:B10 and choose **Worksheet → Fill → Fill Down**. B3 now contains `=A3*$F$1`. Select B2:C10 and choose **Fill Right** to copy each formula one column across. C3 now contains `=B3*$F$1`. A dollar sign fixes the column or row that follows it. There is no drag handle.

**Copy** (⌘C) and **Paste** (⌘V) also adjust references within the same open workbook. Select one continuous block. To copy an array formula, select the cell containing the formula and leave room for its results. If the worksheet layout changes before you paste, copy the cells again.

Choose **Worksheet → Paste Special…** to control what you paste from that copy.

- **Formulas** works like ordinary Paste. It copies editable formulas and constant values, keeping the destination formats and comments.
- **All** also copies the supported formats and comments.
- **Values** keeps the results as constants. **Formats** changes only the formatting.

Use Copy to keep formulas. Ordinary Paste after Cut or from another workbook brings values. Cells copied from Excel can also bring their number formats. Plain text beginning with `=` stays text when pasted into the grid.

## Excel boundary

`workbook.mjs` tracks worksheets, original cell types and changed cells. It sends changes for ordinary XLSX imports and all populated cells for new worksheets or compatibility imports. Header detection affects analysis, not physical cell coordinates. Existing text identifiers stay text. Formulas can be typed in every worksheet and are worked out by the C# engine (`FormulaEngine/README.md`): `formula-entry.mjs` reads what is typed, `formula-session.mjs` tells the engine of every change, and `engine-calculation.mjs` takes the results in. An analysis takes only results worked out here by checked functions; a cell that it cannot use is refused by its address, with the reason (`GridStore.whyUnusable`).

`Sources/ExcelHost.swift` owns native open/save dialogs and calls `WorkbookIO` through the existing in-process .NET bridge. Ordinary XLSX files use the streaming XML reader and an immutable source snapshot, released when the document closes. Existing workbooks are patched by streaming, which writes the formulas typed here, leaves out results that an edit may have changed so that Excel works them out when it opens the file, or, when they hold no formulas and are small, through ClosedXML 0.105.1; an unedited save copies the workbook as opened; new workbooks use a streaming writer. Saving is atomic and checks the document revision before clearing its dirty state.

`FullEngine/WorkbookImport.cs` uses ExcelDataReader 3.9.0 (MIT) for legacy BIFF, binary, macro-enabled, template, Strict and encrypted workbooks. These open as data copies: cached formula values are available for analysis; formula expressions, formatting, macros and charts are not copied to the grid/export. A persistent note explains this. Export writes all worksheet values to a new `.xlsx` and prevents replacement of the source. Macros are never executed. Opening passwords are requested in a native secure field, used for that request only, and not saved; cancel creates no partial document. Worksheet protection does not block reading. Unrecognised, corrupt or unsupported encrypted files report an error.

Analysis output can insert columns before or after the selection, or at the start, including in large workbooks and before formula cells. The grid moves column objects (values, types, formula flags, R metadata and display widths) with one undo step; exported patches contain only new or edited values. `WorkbookInsert.cs` streams the original package into a structurally adjusted copy before applying those patches. It updates formulas across sheets, shared formulas, defined names, validation, conditional formatting, filters, hyperlinks, frozen panes, print ranges and drawing anchors. `WorkbookStructures.cs` handles table expansion, stable field identities, linked query fields, pivot sources and whole reports, slicers, legacy controls, threaded comments and Excel extension references. Interior table insertions create unique header strings and unbound query fields; merged headings expand. New cells and columns inherit the adjacent formatting. Original style IDs, cache field IDs, metadata indices and unrelated package parts are retained.

The native host checks insertions against the source package before changing the grid, then checks the grid revision before committing. It refuses to split an array formula, PivotTable report or what-if data table, exceed XFD, or violate worksheet protection. Malformed or ambiguous references still need correction before structural editing. Partial-sheet changes leave divergent 3-D references unchanged, following Excel. Every refusal leaves both the grid and existing destination file intact; results can open separately. The formula bar shows each formula as it reads after the change. Large or feature-rich workbooks use the streaming save path and need Excel recalculation; pivots retain their snapshot until refreshed in Excel. Excel controls and slicers are preserved for Excel rather than rendered by the StatsDirect data grid. No original numerical source was modified.

`Grid/workbook.test.mjs` checks multiple sheets, header handling, changed-cell export, text identifiers, undo and formula safeguards. `Tests/test_excel.py` exercises the native C ABI plus this actual grid model, then uses an independent reader to compare the bundled StatsDirect workbook before/after an edit. Compile `Tests/workbook-driver.cpp`, then run the Python test with the driver path and Node path as arguments (Python requires openpyxl). Formula results are checked separately from retained formula expressions.

`Tests/test_excel_compatibility.py` exercises format detection, legacy versions, password variants, failed-open cleanup, source preservation, complex worksheets and full-height import. `Tests/run_beta_feedback.py --excel-only` verifies the native password/cancel/retry flow, snapshot loading, all-cell export and persistent notice in WKWebView. Both run in CI.

## Embedded contingency form

`chi-square.tsx` is a separate offline entry point for the screen-data form. `contingency.mjs` owns counts, labels, resize/paste and atomic history. The form's seven checkbox names, labels and defaults in `chi-options.json` match the original ExactChiRbyCScreen XML and are checked by a regression test. The original engine validates parameters again in `AnalysisIO`; the form does not calculate test statistics. Native menu, cancellation, report tabs and CSV saving are in `Sources/AnalysisHost.swift`.


## CSV and R data files

`csv.mjs` parses quoted comma-separated records strictly, preserves field text and bounds the rectangular table size. `CSVFileIO.swift` handles UTF-8/UTF-16/Windows-1252 decoding and atomic UTF-8 output. Native CSV import/export is in `GridHost.swift`; CSV document saves participate in dirty-state and revision checks.

`r-data.mjs` snapshots table data and R column metadata. `RDataHost.swift` owns the dialogs; `RDataFileIO.swift` invokes the bundled `Content/R/data-files.R` using `Rscript --vanilla` and isolated temporary files. No shell interpolation or extra R package is used. Base R reads/writes RDS and RData; a quoted text exchange carries values, explicit missingness, factor levels and date/time raw values. A successfully written temporary R file atomically replaces the requested destination. The existing interactive R sessions and the calculation engine are untouched.

Run `node --test Grid/*.test.mjs` from the repository root for model tests. To verify the actual native file boundary, compile `Sources/CSVFileIO.swift Sources/RDataFileIO.swift Tests/data-file-driver.swift` with `swiftc -o /tmp/statsdirect-data-file-driver`, then run `python3 Tests/test_data_files.py /tmp/statsdirect-data-file-driver /path/to/node`. The test uses base R for independent equality checks, including empty/all-missing tables, exact column types, ordered factors, row names, Date/POSIXct values, edits and failed-write preservation. Native open/save dialogs are checked separately in the app.
