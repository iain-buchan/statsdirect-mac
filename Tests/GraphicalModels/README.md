# Mac graphical models checks

Use the repository root on a Mac with its usual build dependencies. Run `node Grid/build.mjs` and build the application with its normal engine first. The worksheet importer, grid and native host must be from the same revision. The editor itself needs no R installation or network.

```sh
node --test Tests/GraphicalModels/model.test.mjs
(cd Grid && node --test *.test.mjs)
bash Scripts/test-graphical-models.sh "$PWD/StatsDirect.app"
```

The native driver compiles the application sources with a test entry point, copies a local app bundle and opens real AppKit and WebKit windows in a disposable profile. It needs an interactive Mac desktop. It disables online AI and update checks. An optional `STATSDIRECT_GRAPH_RESULTS` can point to a new, empty directory for PNGs, JSON and an SVG. Use a fresh directory for each run because the driver checks for concurrent file creation.

The fixtures are synthetic. `Headings.xlsx` covers rejected columns and unapproved sentinel cells. `Coaching study.xlsx` contains only the five names in Study A1:E1. The JSON files are exact version 1 exchange documents, without a terminal newline. The app finds the columns of an opened diagram by their headings and asks nothing. The driver waits for its answer, tests edit and Undo, then checks all serialized fields. `link-checks.swift` moves, deletes and renames columns, worksheets and workbooks under an open diagram. It uses the editor's native read and write functions directly.

A diagram is a file of its own (Windows 5.4.17). `file-checks.swift` saves, saves under another name and opens diagram files through the page, the File menu and File ▸ Open, with the refusals of files that are no diagram. It answers the editor's file panels in their place (`panelAnswer`) and records how each was set up; it does not automate the system file panels. The same file checks the headings that Graphics → Graphical models and Refresh list for the columns selected in the worksheet, and that the cell where the cursor stood when columns were added is left out by that list, an analysis, AI Assist and the data for R.

To test by hand, choose Graphics → Graphical Model Designer → Example → With sample workbook. For the total effect of coaching on exam score, select Prior score. Check Practice and Survey reply separately. Adding Exam score → Coaching should explain the cycle through Practice and leave the diagram unchanged. To test a saved document, reopen it with its workbook open: the links find their columns by themselves, also after a column has moved. Where a heading is gone, Workbook links on the Total effect tab names the variable: choose Read headings and drag the right heading onto it. Use row 0 when only the column letters are wanted. Some compatibility imports contain values alone and permit only row 0.

See [the independent R comparison](benchmark.md) for the DAGitty fixture generator and the direct path checks. The benchmark uses no workbook or AI data.

## Diagrams in Excel workbooks

The Workbooks folder contains synthetic desktop interchange fixtures. Windows saved the second leg of the Mac example as `windows-return.xlsx`. Windows also supplied `windows-origin.xlsx` and the two-diagram `trial.xlsx`. The Windows author fields were anonymised before exchange. The test driver writes only under a new result directory. The test inputs contain no user documents.

After building the app and the repository's workbook driver, run the following from the Mac repository root.

```sh
set -e
tests=Tests/GraphicalModels
python3 "$tests/workbook-engine.py" .build/workbook-driver
(cd "$tests/Workbooks" && shasum -a 256 -c SHA256SUMS)
work="$(mktemp -d)"
python3 "$tests/workbook-check.py" --fixtures "$work"
cp "$tests"/Workbooks/*.xlsx "$tests/Workbooks/cases.txt" "$work/"
cp "$work/broken.xlsx" "$work/Coaching study.xlsx"
STATSDIRECT_DAG_BOOK_TESTS="$work" bash Scripts/test-graphical-models.sh "$PWD/StatsDirect.app"
python3 "$tests/workbook-check.py" --exchange "$work/windows-return.xlsx" --origin "$work/mac-origin.xlsx"
python3 "$tests/workbook-check.py" --exchange "$work"/result-*/saved-windows-origin.xlsx --kept "$work/windows-origin.xlsx"
```

The diagrams that an earlier version saved in a workbook are shown and never written (Windows 5.4.17). The native suite exercises automatic reopen without reading headings, the active diagram, choosing among the workbook's diagrams, Undo, the workbook's own Save and Save As after an edit in the editor, moved and missing names, explicit repair for the session and recovery from invalid model collections. After each save it reopens the workbook and checks that the stored diagram, not the edit, is there. The OOXML checker compares worksheet cells, the active ID, the link identities and every diagram of the saved workbook with the original, independently of the desktop code.

The switching checks include the one question about unsaved changes (Cancel and Discard), simulated loss of the workbook during that question and direct AppKit key events sent only to the test window. With the stored diagram selector focused, typing 2 selects the second diagram. Escape cancels a pending switch.

To try this manually, open a copy of `Workbooks/trial.xlsx` from StatsDirect. The active diagram should be **Coaching and exam scores**. Select **Coaching – progrès** under **Diagrams in this workbook**. It opens immediately. Both diagrams should have five links. The second also has an unmeasured variable named Motivation.

Move Practice, then select the first diagram. StatsDirect asks **Discard unsaved changes?** **Cancel** or Escape keeps the edit and its Undo history. **Discard** opens the diagram you chose; the stored diagram is unchanged either way. Switching between unedited diagrams needs no confirmation. To keep an edit, choose **Save diagram**: the diagram becomes a file of its own, and the workbook keeps the diagram it had. Saving the workbook writes its cells and keeps its diagrams as they were. CSV and R exports contain only the data.

### Reopening after Microsoft Excel saves the file

The same native test command above runs five Excel paths, each followed by an edit in the editor, the workbook's own save and a reopen: the edit is not written, and both diagrams and their links are as Excel left them. These are synthetic copies of the two-model trial. Office identity and directory metadata have been removed from the Mac fixtures. The Windows exchange copy came with that metadata anonymised.

| File in Workbooks | Action in desktop Excel | Expected when reopened |
| --- | --- | --- |
| `excel-cell.xlsx` | Excel for Mac 16.118 saved C3 as 187.25 | Both sets of five links refer to Study A through E. |
| `excel-mac.xlsx` | Excel for Mac inserted C and renamed the sheet Study amended | Both sets refer to A, B, D, E and F. Practice is at D1. |
| `excel-win.xlsx` | Windows Excel 16.0 build 20625 set A2 to 43, inserted C and renamed the sheet Study revised | Both sets refer to A, B, D, E and F. |
| `excel-heading.xlsx` | Mac StatsDirect edited the first diagram in that Windows file. Excel for Mac then renamed D1 to Practice hours. | The original saved headings and both distinct display labels survive. The two Practice links still point to D1. |
| `excel-deleted.xlsx` | Excel for Mac deleted D in the amended sheet, inserted a new D, then restored only the text Practice at D1. | Excel left two broken names. Eight other links remain confirmed. Both broken links need explicit repair even after a heading read. |

Use the first three files to exercise the lower-level bridge with real, unedited diagram payloads.

```sh
tests=Tests/GraphicalModels
python3 "$tests/workbook-engine.py" .build/workbook-driver \
  "$tests/Workbooks/excel-cell.xlsx" "$tests/Workbooks/excel-mac.xlsx" "$tests/Workbooks/excel-win.xlsx"
```

To repeat by hand, use separate fresh copies of `trial.xlsx` in desktop Excel. Choose ordinary Save, close, then open each from StatsDirect. Check both models and their links, save the workbook again from StatsDirect and reopen it in Excel and StatsDirect. Both Excel versions above put the diagram library in `customXml/item1.xml`. The reader follows the internal workbook relationship and checks the namespace. An item number alone cannot identify the model library.

A sixth fixture, `excel-stripped.xlsx`, is a simulated removal of the custom XML from the Mac structural save. It retains the ten reserved names. The reader must warn that the diagrams are missing, avoid opening the editor and retain worksheet access. The application cannot reconstruct a deleted model. If a third-party tool strips both the model data and all identifying names, the resulting workbook cannot be distinguished from one that never contained a model.
