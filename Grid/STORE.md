# Typed columnar worksheet store

`store.mjs` holds each worksheet column in 4,096-row chunks: a `Float64Array` of values (NaN
where the cell holds no canonical number), a `Uint8Array` of kinds (blank, number, text,
datetime, timespan, boolean, error) and a `Uint8Array` of flags (loaded from a file, modified
since loading). Text that is not the shortest round-trip form of a number lives in a sparse
`Map` per column, formulas in another, and any extra fields a loader attaches (the R data
`rMissing`/`rRaw` markers) in a third. A numeric cell costs about ten bytes, so a worksheet of
Excel's dimensions (1,048,576 rows by 16,384 columns) is bounded only by the data in it.

Measured in Node on an Apple Silicon Mac (`node --test Grid/store-scale.test.mjs`, with
`STATSDIRECT_SCALE_FULL=1` for the 16-column run):

| Paste | Time | Memory, including the undo snapshot |
|---|---|---|
| 1,048,576 rows × 4 columns (one text column) | 2.5 s | 58 bytes per cell |
| 1,048,576 rows × 16 columns | 5.6 s | 44 bytes per cell |

In the grid page itself, a 1,048,576-row CSV loads in 4.5 s and the sheet scrolls to its last
row; exporting it back to CSV takes 0.6 s.

## What stays the same

The public surface the grid, workbook, CSV, R data and tutor code use: `columns`, `rows`,
`get`, `apply`, `paste`, `undo`/`redo`, `paired`, `columnTitle`, `csv`, `usedRows`,
`headerRow`, `excelRows`, `csvRows`, `formulasStale`. Cell text is returned exactly as entered
or imported: a number is stored as a double only when its text is the shortest round-trip
form, so `1.50`, `0012` and `1e21` keep their text. The kind rules are unchanged (they were
`cellKind` in `workbook.mjs` and are now `deriveKind` in the store).

## What changed

- Per-cell metadata is read through `kind(c, r)`, `formula(c, r)` and `loaded(c, r)` instead
  of a `metadata` Map; `count()`, `usedColumns()`, `columnUsedRows(c)`, `forEachCell(fn)` and
  the `canUndo`/`canRedo` getters replace walks over a `cells` Map.
- `formulaUnavailable(c, r)` is true for a formula cell whose value cannot be used: the workbook has been edited
  since it was opened (`formulasStale`), or the cell has no saved result. A formula whose saved result is empty
  text carries the loader extra `savedEmpty: true`; it is a blank cell, not an unavailable one.
  An empty cell that an array formula may still fill is unavailable too (`blankInDoubt`, `doubtfulRow`, `array-rooms.mjs`): the
  array has no room for its results, or none to rely on, or is still being worked out. An analysis would take it for a missing value.
- Loaders call `setLoaded(cells)` (the existing per-cell JSON) or `setLoadedBatches(batches,
  kindOf)` (per-column `{col, rows, nums, texts}` as the CSV loader now produces).
- Undo steps are per-column typed patches with a 50-step, 256 MB budget.
- `paste` scans the clipboard text once (`scanDelimited`) without building rows of strings.
- A single plain-text paste can exceed 100,000 cells. Copy and repeated Paste each allow up to
  100,000 cells. Fill and Paste can write up to 100,000 formulas per edit, subject to the
  worksheet dimensions and the memory limits for that edit.

## Excel files: streaming open and save

`FullEngine/WorkbookIO.cs` reads each worksheet part of an .xlsx package with `XmlReader`,
so memory is spent only on the cells a sheet holds (shared strings and cell styles are read
once per workbook; shared formulas are expanded for their dependant cells). The reply lists
the cells as JSON, or, when the request names a `snapshot` directory, writes one typed
columnar file per sheet (`snapshot.mjs` documents the format) that the grid fetches into
typed arrays. A new workbook is written by a streaming XML writer with inline strings.
A workbook saved with no edited cell and no inserted column is copied as opened, with
the results and calculation settings Excel saved. For an edited workbook without
worksheet formulas, a small package that ClosedXML can load and preserve is patched
through ClosedXML. Other edits stream, including any workbook with worksheet formulas,
any save requested to stream, or a large workbook. Streaming merges the changed cells
with each worksheet part, preserves formula expressions and clears formula results so
Excel calculates them on open. The save reply reports the invalidated results in
`uncachedFormulas`. After reopening a saved workbook in StatsDirect, analyses and R
refuse those cells until Excel has saved fresh results. A match between ClosedXML
and the old Excel results cannot establish a correct answer for an edited input.
For an unedited save, the copy, like the private copy taken at open, is a new file with the same bytes, not a copy
that carries the original's date, read-only permission or Finder lock. The private copy and every saved workbook can
be read and written by those who could read and write the workbook as opened, and always by its owner.

The prototype's 500,000-cell, 50 MB, 256 MB and 128-sheet limits are gone. Measured through
the native driver on the 1,048,576-row × 4-column probe workbook (35 MB):

| Step | Time | Engine memory |
|---|---|---|
| Open with a typed snapshot (4,194,304 cells; 55 MB snapshot file) | 2.1 s | 162 MB |
| Save every cell as a new workbook (streaming writer; 34.5 MB file) | 3.9 s | 240 MB |
| Reopen that workbook | 1.4 s | |
| Streaming patch of two cells in the opened workbook | 4.0 s | 155 MB |

(`Tests/probe_big_workbook.py` produced these on a 1,048,576 × 4 workbook written by openpyxl; `Tests/test_excel.py` covers the same
paths on the example workbook, including the streaming patch forced with `stream: true`, and
`Tests/test_excel_edges.py` covers indented and oddly addressed worksheet parts, the 1904 date
system, chart sheets, percent-encoded part names, shared-formula ranges, characters XML cannot
hold, duplicate sheet names and cleanup after a failed open.)

## Moving cells between the engine, the grid and the forms

- `Sources/SnapshotStore.swift` serves snapshot files to pages through the `sdsnapshot://`
  scheme (GET by id) and stores a page's snapshot (POST). Opening an Excel file, saving one
  (`excelSnapshot` in `main.tsx` posts the edited cells as typed columns) and building a
  derived worksheet from an analysis (`snapshotColumns`) and R data files all go through it,
  so cell data is never serialised to JSON or passed through a JavaScript string.
- Analysis forms receive metadata only (`analysis-source.mjs` `analysisMetadata`: column
  titles, the last used row of each column, the selection, and small highlighted rectangles).
  Rectangles above 65,536 cells are deferred until a screen form needs them; this is a
  transfer optimisation, not an input limit. When a step is submitted the form asks for chosen
  columns (`columnValues`), which match `FullEngine/HostParameters.cs` `ReadFrame`'s
  `{columns: [{title, values}]}`. A lesson's fictional data still travels with `cells`.
- AI Assist's distribution card reads the two selected columns by the analysis's rules
  (`measurement-columns.mjs`, the bridge member `aiMeasurementColumns`). Its paired differences
  are posted as a one-column typed snapshot for the engine; its independent samples travel
  inline, as counts with at most 100 values a column.

Reviewed behaviour worth knowing: a form's lazy request names the sheet its metadata came
from and is refused if that sheet is gone or renamed; a step cannot be submitted twice while
its columns are being read; the ChatGPT tutor's view of a form's worksheet input is the chosen
columns and row range (it reads cell values through the grid's own bounded tutor path).

## Embedded entry tables

`entry-table.mjs` uses the same typed store for the analysis forms. There is no one-million-cell
limit on entry or selected-range prefill. Excel's row and column dimensions and each method's
requirements still apply (for example, a 2 × 2 table requires exactly four cells). A paste is
validated before any values change, including quoted tabs/newlines and fixed-table bounds.
Editing a cell changes its column storage; it does not clone the whole table. Column arrays
are built when submitting an answer to the engine. The separate exact r × c prototype's
existing 2,500-cell restriction remains.

`Grid/entry-table.test.mjs` exercises a 1,048,576 × 2 populated table, all 16,384 columns,
large selected ranges, exact text and atomic rejection at the bounds. The native integration
suite (`Tests/run_beta_feedback.py`) pastes 1,048,576 observations into a real analysis form
and verifies the engine's count, mean and sum; it also prefills a 500,001 × 2 highlighted
rectangle through the worksheet bridge. The Excel queue helper is explicitly nonisolated:
it uses supplied function pointers and JSON, while library lookup and completion remain on
the main actor. The Swift host builds with `-warnings-as-errors`.

## R data files

R data files (.rds, .RData) go through base R (`Content/R/data-files.R`) as before, but no
cell is serialised one at a time any more. Opening: R writes one file per column (percent-
escaped text lines, flag bytes, little-endian doubles) and `Sources/RDataFileIO.swift`
turns each table into a typed snapshot file (the snapshot format gained an optional `extras`
group, a JSON object per cell, which carries the R markers `rMissing` and `rRaw`; the engine
skips it). Saving: `r-data.mjs` builds typed column records and a table manifest, the grid
posts the snapshot, and the application writes R's exchange files, formatting numbers as
JavaScript does (`Snapshot.jsNumber`, checked against Node in `Tests/test_data_files.py`).
The 500,000-cell and 50 MB caps are gone; the Excel dimensions remain the bound. Run
`STATSDIRECT_SCALE=1 python3 Tests/test_data_files.py …` for the 1,048,575-row round trip.

## Still to do

1. The values a form sends to the engine for a very large column selection still pass
   through JSON (bounded by the selection, not the sheet).

## Physical rows and reversible edits

A sheet object keeps its identity across a rename or a tab move. Each sheet has a reversible ordered list of shifts in the physical coordinates of each edit. A cell belongs either to the original sheet or to the particular operation that inserted it. Reverse the shifts to find that origin, then replay forward to find its current address. A deleted address is missing, even if the same position is filled again. Undo restores it. A cell shift affects only the appropriate band. No row-sized identity table. The same shifts go to the Excel writer in order, with the final physical coordinates for edited values. The backing file stays immutable. Refuse an unsafe shift before editing. Undo retains displaced data and metadata within the history budget. Deleting a sheet requires confirmation and resets worksheet history.

Hidden spans use current zero-based physical coordinates. Glide maps a compact visible axis to the physical address and displays original Excel numbers and letters. The 1-based list of visible rows belongs to acquisition and write-back only. Keep the Windows version 1 run record unchanged. It holds physical bounds, contiguousSource, a value hash and (within its limit) the acquired values. An unembedded reread checks the ordered values. As on Windows, a changed hash after relocation and padding puts the ordinary changed-data warning in the script with the current visible values. The record cannot identify different rows containing identical values.

## Copying formulas

`WorksheetClipboard` keeps the formulas in the source workbook. The system pasteboard receives the values as text. A formula paste requires the same workbook, the matching copy and the pasteboard change count confirmed by the host. Cut, external text and a later copy of identical text cannot reuse the formulas. A change to the worksheet layout or a gap in the source left by filtering requires a fresh, continuous copy.

Fill and Paste move each relative reference from its original cell. Both ends of a range keep their own fixed coordinates. The store checks each translated formula before committing the block as one Undo step. It preserves dynamic formulas and recalculates their spills. A copy that includes the formula and its spill leaves room for the new results.

## Hidden cells in editing commands

Analysis, R export, AI and printing use visible cells. The editing clipboard uses physical cells, including manually hidden rows and columns. It excludes filter-hidden rows. For a filter created in StatsDirect, subtract the verified manual exclusions stored in `previousSpans` from the current gaps. Imported Excel filters without that information keep all hidden rows out. A whole-column Copy and Select All use the worksheet's last populated row after filter exclusions. An explicit rectangle keeps its selected bounds. Refuse a copy beyond 100,000 cells or 50 MiB of delimited text before writing the clipboard. Cut needs approval over hidden positions and clears the same projected cells only after the pasteboard accepts the copy.

A percentage typed or pasted in a cell that shows percentages is stored as its number (6% as 0.06), and so is 1,234.5 in a cell that groups thousands. The same entry in any other cell stays text.

Paste uses physical positions. Confirm before writing across a hidden gap, including one from a filter. A rectangular source repeats only across exact multiples of its size in a selected rectangle. A sort moves only rows in view, so neither it nor its Undo or Redo changes which observations are visible. Without a filter it refuses a block that holds a hidden row and names the row (`sortBlocked`). While a filter is at work every hidden row stays where it is. Hidden columns inside the block follow each record.
