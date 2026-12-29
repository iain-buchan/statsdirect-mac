# The formula engine (C#)

This is the calculation behind StatsDirect's worksheets: a class library for .NET 10, written in C#, with no package
references. It works out every formula that the worksheet shows, saves or hands to an analysis. The worksheet page
draws the grid and takes the typing; it calculates nothing itself. The engine runs inside the app on the Mac and
holds nothing that belongs to one system, so the Windows version can use the same source.

Excel is the reference for what a formula means. For the numbers of statistical functions R is, or exact arithmetic.
[STATUS.md](STATUS.md) says how the engine stands: what may enter an analysis, which functions are for viewing only
and why, every limit, and every known difference from Excel. Read that first; this page is for whoever works on the
code.

## What is here

| Folder or file | What it is |
| --- | --- |
| `StatsDirect.Formulas` | The engine. `Workbook.cs`, `Calculator.cs`: cells, what depends on what, the calculation. `Tokenizer.cs`, `Parser.cs`, `Nodes.cs`: reading a formula and working it out. `Functions*.cs`: the functions, by subject; `Functions.Checked.cs` lists those whose results may be used. `Structure*.cs`: rows, columns and worksheets. `Limits.cs`: what no formula may use up. `Session.cs`: a workbook held open for the app. `Bridge.cs`: the reader's JSON. |
| `Numerics` | A project file that compiles StatsDirect's own numerics from source, for the probability functions. |
| `Tests` | A console program that runs every test and prints what failed. |
| `Bench` | A console program that times the engine; the workloads are in `Bench/Cases.cs`. |
| `THIRD-PARTY-NOTICES.txt` | The licences of the open source from which many of the functions were translated. |
| `../FullEngine/WorkbookFormulaSession.cs` | The app's side: makes a session from the cells that the workbook reader found, and answers the page. |
| `../Sources/FormulaHost.swift` | The channel between the page and that session. |
| `../Grid/formula-session.mjs`, `../Grid/engine-calculation.mjs` | The page's side: tells the session every change, and checks and shows its answers. |

## Build and run

The build needs a .NET 10 SDK and no network. `test.sh` builds the tests and runs them all, in several programs beside one
another (about a minute on an M5 Pro), and then the tests of the writer that puts typed formulas into a workbook, which
need the app's engine library. GitHub runs it for every pull request, and `../test.sh` runs it here.

```sh
DOTNET=/path/to/dotnet FormulaEngine/test.sh
```

One test program alone, or the timings: `FORMULA_DOTNET` names the `dotnet` executable and `FORMULA_HOME` a folder for the
files the SDK keeps. `NumericsDir` names the folder of the numerics source when the Windows engine is not checked out
under `FullEngine/Upstream`.

```sh
export FORMULA_DOTNET=/path/to/dotnet FORMULA_HOME=/path/to/a/folder
FormulaEngine/build.sh Tests
"$FORMULA_DOTNET" FormulaEngine/Tests/bin/Release/net10.0/StatsDirect.Formulas.Tests.dll
FormulaEngine/build.sh Bench
"$FORMULA_DOTNET" FormulaEngine/Bench/bin/Release/net10.0/StatsDirect.Formulas.Bench.dll --list
```

What the tests read from the environment, all of it optional:

| Variable | What it does |
| --- | --- |
| `FORMULA_TEST_ONLY` | Only the tests whose names hold this text |
| `FORMULA_TEST_PART` | `2/6` runs the second of six parts, so that six runs side by side are the whole |
| `FORMULA_TEST_EVERY` | Goes on after a comparison that failed, and prints each |
| `FORMULA_TEST_REGION` | Runs under another region (`de-DE`, `tr-TR`): every result must stay the same |
| `FORMULA_TEST_FILES` | A folder of the workbook reader's replies: each is loaded and every saved result checked |
| `FORMULA_TEST_ASK` | A text file worked out in place of the tests: a cell, a tab, its content; `ordinary`, `dynamic` or `fixed 3x1` before a formula; `saved 12` after it for the file's result; a line `?` calculates and prints |
| `FORMULA_TEST_SLOWER` | `8` gives the tests that watch the time eight times as long, for a slow or busy computer |
| `FORMULA_TEST_STOP` | Stops at the first test that fails, the long ones last |
| `FORMULA_TEST_MORE`, `FORMULA_TEST_SEED` | That many times as many random workbooks; one of them, to look into a failure |
| `EDGE_DIFFERENCES`, `LIST_DIFFERENCES` | A file that receives every answer that is not Excel's |
| `FORMULA_SHOW_EACH` | Prints how far each result is from its reference value |

In the app the engine is always at work. `STATSDIRECT_FORMULA_ENGINE=off` starts the app without it: formulas are then
neither calculated nor typed. `STATSDIRECT_FORMULA_LOG` names a file that receives one line for each thing the page
notes (the opening, each edit with its times, and the reason when the page stops asking).

## Which result may be used

A result may enter an analysis only when it was worked out here by functions on the checked list, from typed data and
from other results that may be used. Everything else is shown with ≈, and so is every result that reads it. STATUS.md
has the list. Three rules in the code keep this true:

- **"Not calculated" is said of the whole formula, and nothing turns it into a value.** A function that cannot answer
  declines (`ctx.Decline`, with the reason), and the formula is `#UNSUPPORTED!` whatever the rest of it would have
  made of that part: IFERROR does not put its second argument in its place. An array with one such value is not
  calculated as a whole. A branch that is never worked out raises no doubt.
- **A function whose answer is not vouched for says so** by not standing on the checked list, or for one call by
  raising `Value.Unsure`.
- **A result saved in a file is checked against the engine's own.** It is confirmed where the two agree to a share of
  1E-11, or differ by rounding alone; else it goes on hold, with the file's value still in the cell. To judge
  rounding, each step inside the formula that two correct programs may round differently is moved by a hair and the
  formula worked out again; where the answer follows evenly and the file's value lies within that, it is rounding.

## Three kinds of formula

A file holds three kinds, and the same text means different things in each (`FormulaKind`). The reader says which is
which, the page keeps the kind with each formula, and for a formula typed in the page the page decides it.

- **Dynamic** array formulas answer for every value and fill the cells below and beside.
- **Old array formulas** (`Fixed`, entered with Ctrl+Shift+Enter) are worked out much the same way and fill exactly the
  range the file names; a cell beyond the result shows `#N/A`.
- **Ordinary** formulas read a range where one value belongs at the formula's own row or column (`=A1:A10*2` in row 4
  is `A4*2`), and wait for that cell alone. Inside a function that works through arrays (SUMPRODUCT, MMULT, LOOKUP
  and others) ranges are read whole. The parser marks the places (`Zone`), and `Node.As(ctx, use)` works an argument
  out for the place it stands in: whole, as a reference, or as one value.

A formula of any other kind (a data table, a kind the reader could not name) is never calculated and shows the file's
result for viewing only.

**What is typed and works with a function** (a LAMBDA, a name that stands for one, or a function handed on, as in
`BYROW(A1:C3,SUM)`) always goes into the file as a dynamic formula (`withFunction` in `Grid/formula-entry.mjs`). Excel for
Windows closes when it calculates an ordinary formula that calls a LAMBDA with ROW, COLUMN or IFNA inside, such as
`LAMBDA(x,ROW(x))(A4)`. As a dynamic formula it works.

**A list where a function takes one value** (`Functions.Lists.cs`): `=SUM(LARGE(A1:A10,{1,2,3}))` and
`=SUM(COUNTIF(A1:A10,{1,4,9}))` answer once for each value, in the shape that covers all the lists; a place that a
shorter list does not reach is `#N/A`. `MarkLists` says for each function which arguments this holds for. The lookups
and INDEX take only the first value of a list in old and ordinary formulas unless the list went through N or T, as in
Excel. Where Excel's reading is not known the formula is not calculated.

**A function inside another** is read by the place it stands in: where one value belongs a range inside it gives the cell
at the formula's own row, and inside an argument that is worked through whole it stays whole. The comment on `Zone` in
`Nodes.cs` has the rules, and the test `ThreeWays` one formula for each.

**Whole columns** (`WholeColumns.cs`): arithmetic such as `=SUM((A:A="x")*B:B)` is worked out for the rows in use and one
more, which stands for all the empty ones below. The functions that may be read this way are listed there.

**An argument left empty between commas** is not the same as an argument that is not there, nor as an empty cell; what
each function makes of the three is in the code beside it, and in the tests as Excel answered.

## Text that a region's rules decide

Excel reads text as numbers and dates by the rules of the user's region: `"1,234"` is 1234 in London and 1.234 in
Berlin, and 5/6/2020 is in June or in May. Dates in a text file (CSV) are such text. Whoever opens a session gives the region
(`new Session.Builder(new Region(...))`): the order of day, month and year, the marks, the money and the names of the months.
`Region.cs` reads a text by them as Excel does, wherever a formula wants a number and in the tests of COUNTIF and its kin; the
app takes them from the Mac's settings (`WorksheetRegion.formulas`). The rules are Excel's answers to 865 texts in twenty-two
regions (`Tests/excel-regions.txt`), not a description of them, and what is not settled there is not calculated.

Two rules are StatsDirect's own. A date without its year is not calculated, because it is another day next year. And a text
with a decimal point is that number in every region, because StatsDirect writes numbers so.

Without a region the engine never guesses (`RegionText.cs`): arithmetic on text with a digit in it that is not a plain number is
not calculated, and neither is a test of COUNTIF or SUMIF whose answer such text could change. A result may enter an analysis when
it comes from reading text (VALUE, DATEVALUE, TIMEVALUE, arithmetic). What TEXT, FIXED and their kin write is for viewing only.

Text is ordered as a dictionary orders it, capitals counting for nothing (`TextOrder.cs`). An order that turns on a
hyphen or an apostrophe is for viewing only. Two texts are the same to `=`, COUNTIF, UNIQUE and XMATCH when that order
has them equal: x² and x2, µ and μ, a wide Ａ and A, a space that does not break and a space. MATCH and VLOOKUP ask for
as many characters as well.

This order is one for the Mac and for Windows. Excel for Windows has the micro sign (µ, U+00B5) and the space that does not
break (U+00A0) elsewhere: each is the same as no other character there, and µ comes before the digits and letters. Where that changes
an answer, the result is for viewing only. A column of units with one spelling of µg stays for use in COUNTIF, UNIQUE and lookups;
sorting it with mg does not (`Tests/WindowsTextTests.cs`).

## What may be typed

A typed formula is checked twice: by the page as it is typed (`Grid/formula-entry.mjs`), which also decides whether it is an
ordinary formula or one that may fill cells, and by the engine's own reader before it goes into a file (`FormulaEntry.cs`),
which puts in the marks a file has before newer functions. One rule holds the two together: **what the page takes the writer
takes, and what the writer takes Excel loads.** One formula that Excel does not take makes the whole workbook damaged to it.

The page knows the functions from `Grid/formula-functions.json`, which the engine writes (`FunctionTable.PageTable`): the
numbers of arguments, the file's mark, which arguments must be references and which take one value, and when the result is
one value. A test fails when the file is not the engine's; `FORMULA_TEST_TABLE=path` before the tests' program writes it
anew. The session's first reply tells the page of the workbook's names. STATUS.md says what is not taken.

An ordinary formula is shown with `@` where it takes one cell of a range, as in Excel, and entered as it is shown it is
the same formula again. Where `@` could not say what it does, it cannot be edited.

## Rows, columns and worksheets

`Workbook.InsertRows`, `DeleteRows`, `InsertColumns`, `DeleteColumns`, `RenameSheet`, `InsertSheet`, `DeleteSheet`,
`TakeOutSheet` and `PutBackSheet` change the workbook in place (`Structure.cs`, `StructureSheets.cs`). Each answers with
nothing when it is done, or with the reason it was refused, and then nothing has changed. `UndoStructure` and
`RedoStructure` take a worksheet's last change back and make it again.

- References follow the cells they name (`StructureText.cs`): one before the line stays, one after it moves, a range
  across it grows or shrinks, and one whose cells are all taken out reads `#REF!`. An edge without a dollar sign inside
  a name is a distance from the cell that uses the name.
- A change taken back leaves every formula as it was, to the letter, though the user reads `#REF!` in between: a
  reference that the opposite change would not write back is remembered inside the formula's text, between control
  characters that never leave the engine.
- A column of 100,000 cells with one formula is one formula and a run of rows, before and after.
- A change that would split the results of an array formula, or push cells off the worksheet, is refused.
- A worksheet that is taken out (the Undo of one that was added) keeps its cells and waits; one that is deleted leaves
  `#REF!` in the formulas that read it.

## How the page and the engine talk

Opening an `.xlsx` file makes a session from the cells that the reader found (`FormulaSession`). Any other worksheet (a new
one, a text or R file, a copy of an older Excel file) has none until the first formula is typed: the page then sends its values,
the app makes a session of them, and the formula follows as an ordinary edit (`FormulaSession.begin` in the page, the action
`session` in `WorkbookIO`). The page sends one JSON request for each step the user takes, its Undo and its Redo, and gets
back the results that changed.

| Request | What it says |
| --- | --- |
| `edit` | The present content of every cell a step touched, each formula with its kind; which rows are hidden now, where that changed |
| `lines` | Rows or columns put in or taken out: `how` is `new`, `undo` or `redo`, and an Undo that is not the engine's next is refused |
| `sheets` | The worksheets as the page has them, in order, each with a number it keeps; the session works out what was renamed, added or taken out |
| `formulas` | Asks for the text of every formula as it reads now, or of the formulas in the `cells` it names |
| `all`, `window` | Asks for every result; for those of a part of a worksheet |
| `holds`, `release` | Asks which results are on hold; takes them off for this session |
| `counts` | Asks for the numbers of cells, formulas and results of each kind |

A request that is refused changes nothing. A reply with `"lost": true` says that a change failed after its first step:
the session no longer holds the page's workbook, and the page puts every formula result on hold.

- The page checks an answer before it shows any of it: the ranges of arrays do not overlap, every result belongs to a
  formula, the numbers of formulas agree, and the cells that an edit typed are in the session as they are on the page.
  One failure puts every formula result on hold until the workbook is saved and opened again.
- An answer for an earlier state of the workbook is never shown. While an answer is awaited nothing may read the old
  results: no analysis, no copy, no save of values.
- Eight or more results one below another go as one block, their numbers as bytes in base64 (`ReaderJson.WriteBlock`),
  because writing numbers as text took more time than working them out.
- What the page cannot tell the session puts every formula result on hold until the workbook is saved and opened again,
  and the page says so: cells moved within part of a row or column, and a formula that a table fills in by itself after
  rows, columns or worksheets changed. Once a formula has been typed the page refuses such a move instead, because the
  typed formula could not follow it into the file.
- **The text of a formula.** The page keeps a formula of the file's as the file has it, and a formula typed here as it reads
  now. After every change to rows, columns or worksheets it asks for the texts (`formulas`), for its Undo and Redo as well.
  Until the answer is there a typed formula cannot be edited, and a save waits for it. The writer makes the changes to the file
  first and then writes the typed formulas where they stand.
- Hidden rows and filters, which SUBTOTAL and AGGREGATE ask about, come from the file at opening and from the page at
  every change.

## The tests

Every function on the checked list has a test, and a test fails when the list and the tests differ. Reference values
come from outside the engine:

| File in `Tests` | What it holds |
| --- | --- |
| `excel-edges.txt` | Excel's own answers for 26,040 formulas at the edges of each function's rules, in all three kinds of formula (`EdgeTests.cs`) |
| `excel-lists.txt` | The same for 19,195 formulas with lists, ranges, logical values, texts, empty cells and empty arguments (`ListTests.cs`) |
| `excel-nested.txt` | The same for 36,543 formulas with functions inside functions |
| `excel-numbers.txt` | Excel's answers for 38,144 formulas with odd numbers in every argument (`NumberTests.cs`) |
| `excel-everyday.txt` | Excel's answers for 30,449 everyday formulas with made-up numbers |
| `excel-everyday.json`, `excel-clinic.json` | Two small workbooks as Excel saved them |
| `reference.tsv` | R's values for the numerical functions, written by `reference.R` from `reference-data.tsv` |
| `reference-structure.txt` | 4,036 formulas and names under 33 changes to rows, columns and worksheets |
| `excel-text.txt` | Excel's answers about 451 texts, each against each and in the functions that compare texts, about 2,162 characters beside the one they are a form of, and the capitals of 2,795 letters (`TextOrderTests.cs`) |
| `excel-subtotal.txt` | Excel's answers for 11,936 formulas with SUBTOTAL and AGGREGATE where rows are hidden by hand, by a filter or by both (`SubtotalTests.cs`) |
| `entry-cases.txt`, `entry-refused.txt` | What may be typed and what a file then holds, how a file's formula is shown, and what is refused, by Excel or here. The page's tests read the same two files (`EntryTests.cs`, `Grid/formula-entry.test.mjs`) |
| `reference-dates.txt`, `-regex`, `-xml`, `-ets` | Recorded answers for dates, patterns, XPath and forecasts. These have not all been confirmed in Excel (STATUS.md) |

An answer that is for use and is not Excel's fails the test unless it is listed there with its reason. Answers that are
not for use may differ, but not more of them than there are now.

`Tests/typed-formulas.mjs` of the repository goes through the whole way of a typed formula with the page's own model, this
engine, and the app's writer and reader: in a new worksheet, a text file, a copy of an older file and an Excel workbook, while
rows, columns and worksheets change, with Undo and Redo, saved and opened again.

Beside these there are random tests against a plain model: workbooks edited step by step must equal the workbook built
afresh, after every step, in every cell and mark. `faults.py` breaks a copy of the source at places drawn by lot, one at
a time, and reports the faults that no test notices.

**To add a function:** write it in the file of its subject and register it with `Reg`; add it to `MarkLists` if it takes
one value where a list may stand; ask Excel for its answers at the edges and R for its numbers; put it on the
checked list in `Functions.Checked.cs` once a test covers it; and write the page's table anew (`FORMULA_TEST_TABLE`).
