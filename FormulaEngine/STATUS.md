# The C# formula engine: status, limits and differences from Excel

Updated 1 January 2027. The worksheet comparisons use Excel for Mac 16.118 (including 16.118.1) and, where stated, Excel for Windows 16.
The numerical checks of statistical functions use R or exact arithmetic. The [Mac test record](../Tests/verification.md)
also covers what happens when a statistical command reads the worksheet.

## What may enter an analysis

A result may be used when it was worked out here by functions on the checked list, from typed data or from other
results that may be used. Everything else is shown for viewing only (≈), and so is every result that reads it:

- a result saved in a file, until it has been worked out here and agrees (to a share of 1E-11, or by rounding alone).
  The number that then counts is the one worked out here, not the file's;
- a result on hold, because the file's value and the value worked out here differ;
- a result of a function for viewing only (below);
- a choice that the last figure of a calculated number decides, where Excel may have another one (below);
- a formula that is not calculated (`#UNSUPPORTED!`), reads itself (`#CIRCULAR!`) or has no room (`#SPILL!`);
- a result that rests on an empty cell which an array formula without a result, or without room, could still fill;
- an array that fills cells which another array formula wants as well, and what reads it: which of the two has them turns on
  the order in which they were entered. Undo, Redo, a save and a recovery keep to it (below), and neither is for use then;
- an array that fills cells which another array formula, whose size is not known here, could need.

An error value is never used either.

**Review results…** compares a saved answer with the result calculated here. A missing answer elsewhere in the
workbook does not cancel the comparison. For example, if A1 is `=1+1` with no saved answer and B1 is `=A1*2`
saved as 901, B1 still needs review. Taking the local answer settles the disagreement with the file. It cannot
make an uncertain calculation fit for analysis. Wrapping a formula in IFERROR does not remove that restriction.

If a formula in A5 may fill B and C below their last entries, an analysis of those whole columns must wait.
Otherwise it could leave observations out of the analysis. This applies even when column A is visible and the
selection starts in B. A reply from the calculation of a previous workbook cannot settle the new one.

An empty cell is a missing value only where no array formula may still fill it. The cells that an array without room wants,
and those that one without a result to rely on could fill, are refused by name. How far such an array could reach turns only
on what is entered in the worksheet: a value or a formula is in its way, and what another array formula fills is not, for the
one in doubt could have had those cells had it been entered first. So the array that fills them is for viewing only as well,
and the empty cells behind it are refused too. (The reach used to end at an array that can be relied on, and then what was
for use could turn on the order of the edits; found by the random edits of 30 December.) Doubts can rest on one another, so
they are taken back and worked out again until they come out the same twice.

An array whose size its ranges alone decide, such as `=TEXT(A1:A5,"0")`, puts nothing beside it in doubt once it has been
worked out here: only its values are for viewing only. `CertainSize` in `Doubts.cs` says which formulas those are; the 1,387
among the arrays recorded from Excel have the same size there.

While results are awaited, and once the calculation has stopped, every empty cell to the right of an array formula and below
it is refused, for its size may have changed. Whether a formula may fill several cells is decided by what Excel does with it (`Shape` in
`Doubts.cs`): COUNTIF, SUMIF, RANK, SUBTOTAL, the database functions and their kin give one answer for a range, and an error for
each value of a list. The tests go through arrays of Excel's 42,526 times, typed and from a file: whatever of them stays empty here
is refused, and so is every formula that reads it (`Tests/FootprintTests.cs`).

Every reader looks at each cell that it is asked for before it leaves out blanks: the analyses with their forms and cards,
the import into R, AI Assist, Learning, the summaries and graphs. Of selected cells it looks at all, also below their last
value. Whole columns are looked at from row 1 to their last value, and whole rows from column A to theirs, where a cell that
an array without room wants counts as a value; while results are awaited, or once the calculation has stopped, nothing says
where they end, and they are refused if any of their empty cells is in doubt, also in columns and rows that the worksheet
does not have yet. Hidden rows and columns are not read, and are no reason to refuse; an array formula in one of them is,
where it may still fill cells in view. Results taken from hold count as a change: whatever was looked up before is refused,
or looked up again.

## Where the last figure of a calculated number decides

Put 10, 20, 30, 40 and 50 in B1:B5. Put `=INDEX(LINEST(B1:B5,B1:B5),1,1)` in C1. The exact slope
is 1 and can be used. Excel calculated just below 1, so `=OFFSET(A1,C1,0)` chose A1 in Excel and A2 here.
The selection, any cells that either result could fill and the formulas that read them are for viewing only.
In this example `=OFFSET(A1,ROUND(C1,8),0)` selects A2 in both. Rounding the answer after a choice
cannot undo the choice.

Other examples include IF, CHOOSE, MID, MATCH, RANK, MOD, COUNTIF and ROUND at a halfway point.
Even `=IF(SUM(A1:A3)-1=0,1,2)` can depend on the order of addition with 0.7, 0.2 and 0.1 in A1:A3.

Whether something is a number or an error is such a choice as well. A list that holds 0.1 three times has no correlation with another one, and
`=IFERROR(CORREL(A1:A3,B1:B3),"none")` is "none" here. Excel's mean of the list is 0.10000000000000002, by which the list has a spread, and its
correlation is 0. CORREL alone is an error here, as it should be; what hides that is for viewing only.

A formula that has met such a number and made a choice is worked out again (`Weighing.cs`): with totals and percentiles as Excel's own
steps have them, which are known to the last figure, and with the answers of the other functions as far away as Excel's may lie, up, down,
every two of them apart, and together, on the short number too that is typed beside them. Where a choice comes out otherwise, and the
result with it, nobody can tell which of them is Excel's. How far away they may lie is told for each function by what it is given: a
constant of a line by the size and the spread of its numbers, a payment by its rate. Of 59,499 answers of Excel all but 13 lie within that.

The following counts are from the checks recorded on 30 December 2026.

- Of 1,424 formulas with totals, roots and slopes that chose otherwise in Excel all are for viewing only but eight, such as
  `=MOD(SUM(1.1,1.3,0.6),1)`: 0 here, and a rest of 1E-15 in Excel. 1,837 formulas of the same kinds, whose choice is the same in both, are
  for use. (`Tests/excel-whole-steps.txt`, `Tests/excel-whole-numbers.txt`)
- 27,500 formulas have Excel's answers to all 17 figures (`Tests/excel-last-figures.txt`, `Tests/excel-more-figures.txt`). Put where only the
  last figure decides, in 431,273 uses, they choose otherwise in 70,816. Of these fewer than 30 are for use here: what is left over of a net present
  value of 0, made large afterwards.
- 6,673 formulas that choose otherwise in Excel were made for it on Windows with numbers that the engine had not seen
  (`Tests/excel-choices.txt`). All are for viewing only but one, which shows what is left over of a MOD. Of 7,663 formulas beside them whose choice
  turns on no last figure 11 are for viewing only without need.
- A search outside these tests put the recorded answers to all kinds of use, 3.4 million with one of them and 18.2 million with two. In nine
  of the last a choice was for use that is another in Excel: the same rest of two covariances by chance, mostly.
- Of 10,000 ranks of averages 4,183 are marked, as many as Excel ranks otherwise.

The engine checks the address chosen by OFFSET even when two answers look alike. For times a fraction of a second apart,
`=(OFFSET(A1,C1,0)-A1)*86400` can make the difference visible. Similar checks cover small remainders
magnified after products cancel, including through SUMPRODUCT, MMULT and helper cells. A small difference
can still matter. On `3f7267ab`, `=(2-8^(1/3))*1E14` gave 0 here and about 0.0222 in Excel.
The comparison with 0.1 agreed. The decision at 0.02 was for viewing only.

A condition such as `">="&D1` turns a number into text. The last digit can change which rows qualify, even
when the sum or mean stays the same. The engine checks that conversion in a formula or a separate cell.
A subtraction may leave a nonzero residue a few binary steps from zero on the scale of the
operands. If that residue can supply a sign to a signed-rank test, it remains visible but cannot
enter an analysis. This can also exclude a genuine tiny calculated difference. The rule concerns
the calculation. It does not change the input cells or exclude a directly entered measurement
because it is small. A direct ROUND that removes the uncertainty can still be used.

The engine also checks the first matching row in a lookup and the size of a UNIQUE result. Where the size is in doubt,
the cells that the longer result could fill stay unavailable.

On a 20,000-row sheet with `=STDEV.S(A1:C1)` filled down D, many standard deviations tied. On the earlier Mac build
`3f7267ab`, 1,562 results of `=MATCH(D1,D$1:D$20000,0)` qualified for analysis. With distinct inputs 19,996 qualified.
In a separate control, explicitly rounding the standard deviations to eight places gave 20,000 usable positions.
That precision separated all distinct standard deviations in the test data. Other data may need a different
precision. Rounding can itself create ties.

Worksheet RANK and the statistical Rank command run at different stages. On the earlier Mac build
`3f7267ab` with shared code from 5.4.36, RANK ordered six times correctly but the statistical input
step combined two of them. The [Mac checks](../Tests/verification.md) record the separate results
of a private rehearsal with shared revision `c465b17e`.

### Earlier measurements of time and memory

In the earlier tests recorded on 30 December, checking choices took 0.7 seconds instead of 0.3 for a
100,000-row sheet with LN, IF and ROUND. Costs were greatest when each row tested the full column
of calculated numbers. The table shows those earlier timings for 5,000 formulas beside 5,000 such numbers.

| In every row | Without checks (s) | With checks (s) |
|---|---:|---:|
| RANK, PERCENTRANK, COUNTIF, MATCH, XLOOKUP, LARGE | 0.04 | 0.3 to 0.4 |
| SUMIF, COUNTIFS, AVERAGEIFS, MAXIFS of another column | 0.1 to 0.5 | 0.4 to 1.0 |
| `=SUM(IF(D$1:D$5000>D1,B$1:B$5000,0))`, SUMPRODUCT with such a test | 0.6 to 0.8 | 2.3 to 2.5 |
| `=AVERAGEIF(D:D,">"&D1)`, the mean of the column itself | 0.5 to 0.6 | 2.8 to 5.2 |

In a comparison with checking every cell each time, results and marks agreed in 40,800 random worksheets
with many equal numbers.

Searches and filters can reuse positions in the original data. An offset in a range of up to 65,536 rows
fits in two bytes. A complete first-match index can be reused for the same comparison. A changed range or
comparison requires a fresh check. Growing sums can resume from a checked partial sum.

On that earlier build (`3f7267ab`), the MATCH sheets above also had ten summaries. Over 32 changes to A10001 the
median time to read D10001 and E10001 after starting the edit was 62 ms with repeated keys and 67 ms with
distinct keys. The first changes took 200 and 207 ms. The measurements included the worksheet and packaged engine.
They excluded opening the workbook, checking saved values and drawing the screen. In a separate test with six
workbooks, none of 114 tracked objects remained live after clearing and garbage collection.

## How it agrees with Excel

Excel was given made-up formulas in made-up workbooks and its saved answers are kept as tests. "Alike" is the same to
fifteen figures, or to a share of 1E-11. Every answer that is for use here and is not Excel's stands in the test with its
reason, and the reasons are listed further down.

| What was asked | Formulas | Excel's answers | Alike | Not calculated here | For use and not alike |
| --- | --- | --- | --- | --- | --- |
| The edges of each function's rules, in ordinary, old array and dynamic formulas | 26,040 | 78,114 | 76,086 | 1,207 | 82 formulas |
| Lists, ranges, logical values, texts, empty cells and empty arguments, in all three | 19,195 | 57,545 | 56,996 | 430 | 7 formulas |
| Functions inside functions, in all three | 36,543 | 109,584 | 108,861 | 668 | 22 formulas |
| Odd numbers in every argument | 38,144 | 35,052 | 34,649 | 89 | 284 |
| Everyday formulas with made-up numbers: loans, securities, dates, rounding, statistics, distributions | 30,449 | 30,449 | 30,301 | 13 | 34 |
| What IF, IFERROR, LET, LAMBDA and their kin hand on, as ordinary and as old array formulas (Windows) | 33,927 | 60,844 | 55,865 | 4,979 | 0 |
| Typed formulas in the form in which Excel stores them, and the ordinary ones as array formulas too (Windows) | 43,409 | 62,566 | 48,835 | 13,719 | 7 formulas |
| Names that stand for calculations, INDEX of one value, and lists where a function needs cells (Windows) | 17,765 | 28,649 | 20,043 | 8,606 | 0 |
| Lists of 30 December: formulas inside others, with parts taken out, with errors beside lists, `ROW()` in arrays, LET and LAMBDA with lists and empty cells, numbers beside whole ones (Windows) | 45,807 | 72,489 | 60,633 | 11,821 | 35 |

In the last four rows "not calculated" counts also what is for viewing only and not alike. The remainder in the others are answers
for viewing only, or another error value than Excel's. Text that is a date or a number was asked
apart: 865 texts in twenty-two regions, each in five formulas, and 253 formulas with such text in seven regions. What is
calculated here is as in Excel, but for the decimal point (below). The everyday formulas are a sample of 97,000 that were
compared once. SUBTOTAL and AGGREGATE were asked apart, with rows hidden by hand and by filters: 11,936
formulas, all as in Excel. So were 46,148 formulas that compare texts; all of the 39,177 for use are as in Excel.

The page is held to Excel's answers as well (`Tests/formula-entries.mjs`): 43,000 of the recorded formulas are typed there, and all
of the 24,624 results for use are Excel's. 111,278 of them are held against the form in which Excel stores them (below).

## Checking sensitive regressions

In the [NIST linear regression suite](https://www.itl.nist.gov/div898/strd/lls/lls.shtml) the high powers in Filip can
lead a rank test to omit a term. For a small full-rank polynomial refused by the usual test, LINEST and TREND can
show a separate exact-arithmetic calculation. It is for viewing only, as are results that depend on it. A saved
answer cannot override that restriction. A direct column raised to the consecutive powers 1 through k, or the
same expressions in HSTACK, keeps the powers in full. When supplied separately, the columns are used as stored.
Those two designs can differ measurably in an ill-conditioned fit.

The preview requires an intercept, column observations, more observations than parameters, 2 to 11 predictors,
and bounded integer sizes and work. It checks the rank and the separation of each predictor from the others.
It declines lost powers, unresolved perfect fits, and very close dependencies. It does not change the general rank
test. Exact-fit statistics such as Wampler1 and the round-trip decimal interpretation for Wampler2 remain for
viewing only. An infinite F is shown as #NUM!. For a constant predictor only the mean at the observed point
is identified. Matching cached answers cannot qualify the slope or extrapolations.

## What may be typed

Every function that the engine has, with cells, ranges, whole rows and columns, the workbook's worksheets and names, lists
in `{ }`, `#`, `@`, LET and LAMBDA. The page and the writer of the file both decide this, and they go through the same lists of
formulas in the tests: of 110,696 formulas that Excel took 110,218 may be typed; the other 478 stand in
`Tests/entry-refused.txt` with 2,427 that Excel refuses. That matters, because Excel calls a workbook damaged when one formula in
it is not one it would take. 8,142 formulas, many of them altered by lot, were
typed, saved by the app's own writer and worked out by Excel. It refused one, `{- 6}`, and further questions found two more
kinds (SORTBY and AGGREGATE); none of them can be entered now.

- A formula goes into the file in the form in which Excel stores it: as an ordinary one, or as one that may fill cells. Excel goes by the
  text alone, by the kind of each part and by what each place of each function takes, and never by the values. `Tests/excel-places.txt`
  has that rule in words and a table of 505 functions, from 92,000 formulas typed into Excel for Windows, and `Grid/formula-entry.mjs`
  follows it. Each of the 111,278 recorded formulas that may be typed gets Excel's form, but for 252. In the file of an ordinary formula
  Excel leaves out an `@` before eight functions (ROW, COLUMN, CELL, FORMULATEXT, ISFORMULA, FILTERXML, IFERROR and IFNA), and where
  such a call is the whole calculation of a LAMBDA, as in `=1+LAMBDA(x,@ROW(x))(A5)`, Excel for Windows closes when it opens the file that
  it has saved. Typed here, such a formula goes into the file as an array formula, in which each `@` stays: that is safe and reads the same.
- `@` means what it means in Excel, before a sign too (`=ABS(@-A1:A3)`). An ordinary formula from a file is shown with `@` where Excel
  shows it: 29,979 recorded ones are, and 54 more cannot be edited here (numbers of 17 figures, links to other places and the like).
  Entered again as it is shown an older formula stays as it was; changed, it takes Excel's form for its new text. A file holds no `@`
  that Excel shows there by itself.
- Not taken: references to tables and to other workbooks, unions, a range made of two calls (`A1:INDEX(A1:A9,3)`), optional
  names in LAMBDA, INFO, USDOLLAR, functions that ask a service, links out of the workbook in
  HYPERLINK, what CELL knows of the computer, numbers of more than fifteen figures and texts of more than 255 characters.
  A file that holds one of these keeps it. So it does with a formula written over several lines: it is worked out, and cannot be edited here.

In the Mac 1.4.0 source build, Fill Down, Fill Right and Copy followed by Paste within one workbook can enter
several editable formulas in one step. Each translated formula goes through the entry checks. The usual checks on
results and their dependants still apply. See [Copying and filling formulas](../Grid/README.md#copying-and-filling-formulas).

## Functions

503 functions can be typed. 40 of them are for viewing only (below); the others are on the checked list. ECMA.CEILING, which
only files hold, is worked out as well.

| Functions | Why |
| --- | --- |
| RAND, RANDBETWEEN, RANDARRAY, NOW, TODAY | Another answer each time |
| TEXT, FIXED, DOLLAR, NUMBERVALUE, BAHTTEXT | A region's rules decide what they write. In English-speaking regions they write as Excel does, dates and times included; DOLLAR in the United Kingdom and the United States only. What is not known is not calculated |
| CHAR, CODE, ASC, DBCS, JIS, PHONETIC, LEFTB, RIGHTB, MIDB, LENB, FINDB, SEARCHB, REPLACEB | They turn on the computer's character set |
| CELL, FORMULATEXT, FILTERXML, ENCODEURL | Rules not confirmed in Excel. The last two need Excel for Windows |
| GROUPBY, PIVOTBY | New in Excel; confirmed in part |
| REGEXTEST, REGEXEXTRACT, REGEXREPLACE | Excel was asked 56,858 formulas: 37,952 are the same here, 16,841 are not calculated, 2,065 differ in rare patterns |
| FORECAST.ETS and its three companions | Excel does not say how it fits the model, and R has no function that does the same |
| BESSELI, BESSELJ, BESSELK, BESSELY | Excel's own approximations, right to six or seven figures. Still to be decided: Excel's values or accurate ones |

19 are left alone on purpose and never calculated: the seven CUBE functions, RTD, WEBSERVICE, IMAGE, STOCKHISTORY,
TRANSLATE, DETECTLANGUAGE, CALL, REGISTER.ID, EUROCONVERT, GETPIVOTDATA, NUMBERSTRING and INFO.

### Whose statistics

No accuracy was given up for speed anywhere. The differences are the largest that the tests found, as a share of the
reference value.

| Worksheet functions | Whose code | Largest difference |
| --- | --- | --- |
| Tails and inverses: normal, t, F, chi-square, beta, gamma, binomial, the error function | StatsDirect's own numerics, compiled from their source (`Numerics`) | 7.4E-15 against R |
| GAMMALN, and the logarithm of the gamma function inside others | StatsDirect's `MathSupport.LogGamma`, as its t, F and beta distributions use it. The older `PDF.alogam` and R's `lgamma` lose figures next to 1 and 2 | 1.1E-15 against exact values |
| Tests of significance | The statistic here, its tail StatsDirect's | 9.5E-14 against R for a z test twenty standard errors out; the rest 4E-15 |
| Densities, and the chance of one count | Here (`PointProbability.cs`), by Loader's method, which R uses | 5.3E-15 against R; with scales from 1E-300 to 1E+300 2E-12 against exact decimals (LOGNORM.DIST and WEIBULL.DIST 1E-10) |
| Mean, median, percentiles, ranks | Here: one pass over a column, without loss | 1.0E-14 against R |
| Spread, skewness, correlation, slope, and the statistics of the t, F and z tests | Here (`Middle.cs`), with 32 figures: distances from the mean; very large and very small numbers are divided by a power of two first | The last figure against exact fractions, also for numbers of 16 figures and from 1E-300 to 1E+300 (kurtosis 1.8E-14) |
| LINEST, LOGEST, TREND, GROWTH | Here (`Functions.Matrices.cs`), with 32 figures, each list in units of a power of two of its own; in whole numbers where the points lie on a line or one variable nearly follows from the others (`Exact.cs`) | The last figure (3.2E-16) against exact fractions, for lists from 1E-270 to 1E+300; 5E-14 against the certified values of all eleven NIST sets; LOGEST and GROWTH 1.3E-14 against R |
| MINVERSE, MDETERM | Here (`Inverse.cs`): taken apart with 32 figures, held to the matrix in exact arithmetic, and corrected | The last figure against exact fractions |

## Limits

None of these ends in a wrong number: the formula is not calculated, and the workbook says why.

| Limit | Value | Where to change it |
| --- | --- | --- |
| Values in one array | 16 whole columns (16,777,216). `=A:A*2` and `=SUM(A:A*B:B)` are calculated | `RangeArea.MostAsArray` |
| Cells that one formula fills | One whole column (1,048,576) | `RangeArea.MostToFill` |
| Memory that one formula's arrays may take | 400 MB | `Workbook.FormulaMemoryLimit` |
| Time for one formula | 30 seconds. Formulas that are given up share twice that in one calculation | `Workbook.FormulaTimeLimit` |
| Characters in a text | 32,767, as in Excel | `Value.MostText` |
| Parts of a formula inside one another | 256 | `Parser.MostNesting` |
| Names read for one formula | 20,000, and 32 deep | `Workbook.MostNamesInFormula` |
| Rows of a matrix for MINVERSE and MDETERM | 256 | `Inverse.cs` |
| A text pattern | 200 groups inside one another, and half a second for one text | `ExcelPattern.cs` |
| Memory for answers kept about ranges | 64 MB, or four numbers for each cell in use | `RangeCache.cs` |

What the results of many formulas hold together has no limit of its own. A calculation can be stopped from another
thread (`Workbook.Stop`); the app does not call it yet.

## How Excel reads a formula, and what is kept of it

The same text means different things in an ordinary formula, an old array formula (Ctrl+Shift+Enter) and a dynamic one.
All three were put to Excel, and these are the rules that the engine follows:

- **A range where one value belongs** is read at the formula's own row or column in an ordinary formula, and value by
  value in the others.
- **A list where one value belongs** (`=SUM(COUNTIF(A1:A9,{1,4}))`, `=SUM(LARGE(A1:A9,{1,2,3}))`) gives an answer for each
  value. In ordinary formulas, and in old array formulas of one cell, the lookups and INDEX take the first value alone,
  unless the list went through N, T or a function of the former Analysis ToolPak.
- **Dates** go by whole days, times by the nearest second. A number that should be whole is cut off after a tolerance of
  2E-7, as Excel does it, in most places and not in all.
- **Search texts** of more than 255 characters are refused by MATCH, VLOOKUP, HLOOKUP, LOOKUP, SEARCH, COUNTIF and their
  kin, and not by XLOOKUP, XMATCH and FIND.
- **What IF, CHOOSE, IFS, SWITCH, IFERROR and IFNA hand on** was measured in Excel for Windows (`Functions.HandedOn.cs`,
  `excel-handed-on.txt`). An argument left empty stays one on its way through IF, CHOOSE, IFERROR, IFNA, LET, a LAMBDA, `+` and `@`:
  `=LEN(IF(TRUE,,5))` is 0. IFS and SWITCH make the number 0 of it: `=LEN(IFS(TRUE,))` is 1. IF and CHOOSE hand on the cells themselves,
  and IFERROR and IFNA their values. Only as the whole formula of a name do these two give the cells, in an ordinary formula. In an array
  formula, and as the calculation of a LAMBDA, they are values in Excel for Windows and the cells in Excel for Mac, and a result is for
  use only where that makes no difference (`excel-mac-differs.txt`, 732 formulas with both answers).
- **Emoji** count as one character in LEN, MID, FIND, SEARCH and REPLACE, as this year's Excel counts them. Older ones
  count two, so these results are for viewing only.

Files of other programs may spell a formula as Excel never writes it: `SUM(A : A)`, `Data !A01`, `@Data!A1`. The reader
gives everything after it Excel's spelling (`PlainSpelling` in `FullEngine/WorkbookIO.cs`): the engine, the formulas that
cells share, and the parser that rewrites formulas for a save. Otherwise one of them would see a name where another one
sees a cell. `Tests/formula-spellings.mjs` puts such workbooks beside the same ones in Excel's spelling.

Excel offers to repair a workbook, and takes formulas out of it, for spellings that it never writes itself. So a saved file holds:

- `#REF!` alone where a reference was lost. The page shows `#REF!A1`, which says what the reference was;
- a formula of its own in each cell where a formula that cells share names another worksheet;
- no white space before `!` or round the `:` of whole rows and columns, and apostrophes round a worksheet called TRUE or FALSE;
- the marks of the names in LET and LAMBDA, of newer functions, and of a function that is handed over (`_xlpm.x`, `_xlfn.SORT`,
  `_xleta.SUM`), which other programs leave out.

Two worksheets whose names are one name to Excel are not given and not saved: Excel would rename one of them, and a formula that reads
it would read the other. Which these are the two Excels do not agree on: Maße and Masse are one to both, S and ſ, m2 and m² to Excel for
Mac, æ and ae to Excel for Windows, for which signs newer than its own table are all one sign too (Team ⚽ and Team ⚾, Kurs ₽ and Kurs ₿).
What either takes for one name is refused, with a message that names both. Both were asked about 65 pairs, Excel for Windows about more
(`Tests/Fixtures/worksheet-names.json`). Some rare pairs that Windows takes for one are not known here: Greek letters with two accents, medieval
letters, letters added to Unicode in later years.

A workbook may already hold a formula that takes the IRR of several ranges at once, such as `=SUM(IRR(OFFSET(A1:A9,{0,1},0)))`. Excel for Mac
16.118 closes when it works that out, and it works out every formula of a file that was changed elsewhere. Such a formula cannot be typed here. One
that a file brought stays as it is, no result of it is for use, and each save says in which cell it stands. So it is with a formula whose range has
become several: in `=IRR(OFFSET(A1,0,0,INDEX(B1:B9,C1)))` that happens once C1 is 0 or empty.

Typed formulas get this spelling from the engine (`FormulaEntry.cs`), and those that a file brought from
`FullEngine/WorkbookSpelling.cs`. Each workbook that the tests of the page save is read once more by a checker that shares no code
with either (`Tests/check_saved_formulas.py`).

Names of worksheets, functions and workbook names are the same name in capitals or none, letter by letter, and no letter
beyond ASCII is one of ASCII: `ſtudy` with a long s is not `Study` (`Capitals` in `Tokenizer.cs`, `capitals` in
`Grid/formula-entry.mjs`). A formula typed again over a reviewed one is that formula only while its names still stand for
the same worksheets.

## Not calculated, on purpose

- A date without its year (`"5/6"`, `"25 Dec"`), wherever a number is wanted, and a test that such a text could change: Excel takes
  the year in which it happens to calculate. So are `"29/2"`, a date behind a time that ends with a colon (`"10:30: 25/12/1979"`), and
  dates in Chinese, Japanese and Korean writing.
- Any text that only a region's rules turn into a number or a date, when whoever opens the workbook does not give the region. The app
  always gives it.
- A function that would answer once for each of several ranges: `SUBTOTAL(9,OFFSET(A1,{0;1;2},0))`,
  `SUM(COUNTIF(INDIRECT({"Jan!A:A","Feb!A:A"}),3))`.
- The union of two ranges, `(A1:A3,C1:C3)`, and the space that asks for the cells two ranges share.
- `INDIRECT` of text that names another workbook, a table or cells in R1C1 style.
- A list where Excel's reading is not known: the sizes of TAKE and DROP for a range, some orders of SORT and SORTBY,
  XLOOKUP with a reference as its answer for "not found".
- MINVERSE of a matrix without an inverse, or of one so close to such a matrix that its cells do not tell the inverse; the same for
  MDETERM.
- LINEST, LOGEST, TREND and GROWTH where one variable follows from the others, or nearly does: where all the others together leave less
  than a ten-millionth of it, the share that R takes, in whatever order the columns stand. The constant counts as one of them.
- A function of the former Analysis ToolPak that is given a range of several cells beside a list: `=QUOTIENT(A1:A2,{2;3;4})`, where Excel
  hands the cells' values on, one place late.
- BETA.DIST and WEIBULL.DIST for a density at an end that is not 0, where Excel shows 0.
- A LAMBDA shown in a cell.
- Some forms in which several cells or values are handed on, which hardly anybody types: `@` before an IFERROR or IFNA that gives
  several cells; a LAMBDA that ends in IF, CHOOSE, IFERROR or IFNA and gives several cells inside another calculation; what a LAMBDA leaves
  empty in MAP or MAKEARRAY inside another function; INDIRECT with an empty second argument. An optional name in a LAMBDA of another
  program's file that lacks the marks stays without them, and is not read.
- The Mac reader declines calculation for workbooks using the 1904 date system, iterative calculation,
  R1C1 references or precision as displayed. It also declines calculation for query tables, more than 4,096
  workbook and worksheet names, and names or table definitions it cannot read reliably. In those workbooks
  formula results are on hold from opening and excluded from analyses. Entered values remain available.

## Stricter than Excel, on purpose

- Whatever reads a blocked array, or an empty cell of the range it wants, is for viewing only. So is what reads an
  empty cell beside an array formula that is not calculated. Two array formulas without a result that each read a
  blank the other could fill can stay in doubt after the cause has gone; working everything out, or opening the
  workbook again, clears it.
- An error that this engine does not know (`#PYTHON!`, `#BUSY!` and Excel's other new ones) leaves its readers not
  calculated. IFERROR does not turn "not calculated" into a value.
- An array formula whose range in the file overlaps another's, holds another formula, or is not given, is not read.
  Where the file gives no range at all, everything to the right of the formula and below it is for viewing only.
- LCM is `#NUM!` from 2^53, where whole numbers are no longer exact.
- BINOM.INV and CRITBINOM with a limit that is itself the chance of so many or fewer: the count is for viewing only. Of 1,540 such formulas
  Excel for Windows gives the next count in 279.
- LINEST, LOGEST, TREND and GROWTH where x is the same in every row: the mean of y is known at that x and nothing anywhere else, so TREND
  at another x, the slope and the constant are for viewing only.
- For viewing only: securities with a date before March 1901, DATEDIF "YD" from before March 1900, the order of text that
  turns on a hyphen, an apostrophe or an accent written as a character of its own, two texts that are the same but for
  a soft hyphen or a character of no width, what µ or a no-break space changes in Excel for Windows, and the capitals of
  small Greek letters with an accent and of rare alphabets.
- An answer that is not 0 and is less than any number (2.2E-308) shows as 0, as in Excel, and is for viewing only with all that reads
  it, however large the numbers after it are: `=1E-300*1E-20=0`. So is what reads a number of that size in a file, and an answer that a
  function makes of one on its way, such as x / scale in `=GAMMA.DIST(1E-200,0.5,1E120,TRUE)`.
- Depreciation, bonds, bills, RATE, IRR and XIRR with an amount below 1E-60 or above 1E60 are for viewing only, and so are distributions
  with a shape, a mean or a count above ten thousand million, where the routines lose figures.
- What is left of parts that have roundings of their own behind them, and is less than a millionth of them, may be nothing: a quantile
  next to 0 of a normal curve about 1, the price of a bill that is discounted to nearly nothing, a rate of return that a search finds next
  to 0. It is for viewing only. So are payments at a rate that takes all but a millionth in a period, which has lost its figures.
- An element of an inverse that comes to nothing is given where it is proved to be 0, and otherwise the inverse is refused.
- PERCENTRANK where the numbers as they are written cut down to another place than doubles do: 0.3, and 0.299 in Excel.
- Rows of height nothing in a file that does not mark them as hidden: StatsDirect's reader takes them as hidden, Excel
  shows them. Excel itself marks every row it hides, so its own files read alike.

## More accurate than Excel, on purpose

Each was held to exact arithmetic or to R before it was listed.

- Totals, means and sums of products (SUM, SUMIF, SUBTOTAL, SUMPRODUCT, MMULT, AVERAGE, VAR and their kin) are exact: the
  numbers as they are held, added without loss and rounded once, whatever their order (`Totals.cs`). Excel adds one number
  after another and loses what is small beside the largest of them: `=SUM(1E16,1,-1E16)` is 0 there and 1 here. A saved total
  that lost its figures goes on hold with everything that reads it. One that differs from ours in rounding alone does not.
- A total no larger than what the numbers themselves were rounded by is 0 where they cancel out as decimals: `=SUM(0.1,0.2,-0.3)`,
  for which Excel gives 0 or 2.8E-17, as the order has it. Where they leave something as decimals it is what they leave as they are
  held. Where they are not decimals nobody can tell whether it is 0, and it is 0 for viewing only: thirds and
  `=SUM(A1:A3,-1)`, or the distances of measurements from their mean. A number is a decimal here where it is the double nearest to one of
  up to fifteen figures.
- PV, FV, PMT, IPMT, CUMIPMT, NPER, EFFECT, NOMINAL, PDURATION, RRI and their kin keep their figures at rates close to nothing, over
  very many periods, and for amounts and growths beyond the range of a double. RRI over 1E15 periods is 0 in Excel. NPER is `#NUM!` where
  the payment only covers the interest: Excel gives 143.88 periods for `=NPER(0.29,-29,100)`.
- FV, PV, PMT, IPMT, PPMT, NPV, XNPV and SERIESSUM where their parts nearly cancel out: what is left is worked out with nothing
  rounded on the way. `=NPV(0.1,-100,230,-132)` is 0, where Excel shows -1.42E-14, and `=SERIESSUM(100000001,0,1,{1E16,-2E8,1})`
  is 1, where it shows 0. That takes whole powers. Without them (XNPV over days that are no whole years) an answer that may be out
  in the ninth figure is for viewing only.
- SLN, SYD, DB, DDB, VDB, AMORLINC, DISC, INTRATE, YIELDDISC, TBILLYIELD, and YIELDMAT without interest, where two amounts are nearly
  equal: their difference is that of the numbers as they are written. `=SLN(1000,999.999999,4)` is 2.5E-7, and 2.499999993688E-7 in Excel,
  and `=DDB(1000,512,10,4,2)` is 0. AMORDEGRC rounds each amount to a whole number, and does so only where exact arithmetic agrees.
- Temperatures (CONVERT) are rounded once: `=CONVERT(-218.52,"Reau","K")` is 0.
- RATE, IRR and XIRR are 0 where the payments add up to nothing. Excel shows how far off its search ended, as -4.3E-10.
- PERCENTILE, QUARTILE and MEDIAN place a share as it is written: 0.29 of the way from 1 to 101 is 30, and 29.999999999999996 in Excel.
  TRIMMEAN takes away as many numbers as the share says: 58 of 100 for 0.58, where Excel multiplies to 57.99999999999999 and takes 56.
- GAMMA is right to the last figure or two at every size.
- T.INV, F.INV and BETA.INV for very many degrees of freedom; T.INV.2T of a probability above 1, where Excel shows a
  number and there is none; WEIBULL.DIST, NPV and XNPV of numbers next to nothing or very large.
- CHISQ.INV.RT and CHIINV of very small chances. For 1E-15 and one degree of freedom the answer is 64.43046352012366,
  and Excel for Windows gives 64.43203896936353. From 5E-17 down it gives #NUM!; here 1E-300 is still right.
- ERF between two limits far out or close together; FISHER, FISHERINV, GAUSS and ASINH next to nothing; CONFIDENCE next to 0 and 1.
- YIELD, ODDFYIELD, XIRR and RATE where Excel gives its search up, and the first three also where it stops a little
  before the answer. Where Excel’s first step in a multi-coupon YIELD leaves the discount domain,
  the computed yield and its dependants are for viewing only. This also covers IFERROR choosing a different result.
  RATE and IRR take Excel's own steps and end where Excel ends: within 1E-7 of the rate, and mostly
  within 1E-10.
- Complex numbers: each part of a product, a quotient or a whole power is exact and rounded once, so that a part which cancels out
  is 0 and not what rounding leaves. (Before that 937 of 989 answers of all functions were right to the fifteenth figure here, and
  883 in Excel.) Powers above 64 that are no whole ones, or that are too long to be multiplied out, are for viewing only.
- LINEST's r squared, and slopes and correlations of nothing, where Excel shows what its rounding leaves.
- MINVERSE and MDETERM give the exact answer rounded once, whatever the order and the size of the rows and columns, or none.

## Different from Excel, or not yet known

- Which of two arrays gets cells that both want depends on the order they were entered or worked out in, as in Excel. Both are
  for viewing only until one of them has gone or moved. Undo and Redo give the cells to the array that had them in the state
  they come back to, and a recovery goes through the steps in their order. (Every array is remembered; of more than 2,000 in a
  workbook, only those whose cells another one wants.) A saved file names the range that each array fills, also where the
  calculation had stopped before the save, so the same one has the cells when the file is opened again, here and in Excel.
  Where a file of another program gives both arrays their own cell only, the first to be worked out has them.
- A formula that reads cells it does not name (SUMIF with a smaller sum range, LOOKUP with a shorter result range) is
  worked out at every calculation.
- Taking a worksheet out, or putting it back, works out every formula that uses a name.
- Names given after formulas exist are not followed by those formulas. The app opens names first.
- A running window of MEDIAN, LARGE, SMALL, PERCENTILE or PERCENTRANK puts each range in order: 20,000 rows take 8.5 seconds.
- Random numbers are drawn once for each formula and calculation.
- TEXTBEFORE and TEXTAFTER say `#N/A` where Excel says `#VALUE!` to an instance beyond the last place where the delimiter
  could stand. PRICE, DURATION and MDURATION give a number where Excel's powers run over (`#NUM!`): yields of a million per
  cent, or a bond of centuries.
- A cell confirmed at opening shows this engine's last digits, not the file's.
- A date or a time is a number, and the number format of its cell alone says how it reads, for values and results alike. A cell that takes
  another format is read again at once, as it would be in the saved file, and so is whatever R or an analysis takes from it. The number keeps
  every digit. The worksheet's text of a date or a time, which is what an analysis takes from it, goes to the millisecond.
- A formula that adds to a date shows a number: Excel gives the cell the format of a date as well.
- **A decimal point is a decimal point in every region.** StatsDirect writes numbers so, also where Excel would write a comma. In Germany
  Excel reads the text `"1.234"` as 1234 and `"25.12"` as a day; here they are 1.234 and 25.12 (161 of the 19,030 readings asked).
  `=1234.5&""` gives 1234.5 everywhere. `"1,5"` is 1.5 where the region writes a comma.
- A Mac whose region belongs to another language than the country (German in the United Kingdom, de_GB) is read by Excel as the
  country's own language. Here the months have the names of the Mac's language. English in Germany, Sweden, the Netherlands and France
  was asked and is alike.
- Once a formula has been typed, single cells cannot be shifted ("Insert Cells", "Delete Cells") until the workbook has been saved
  and opened again. Whole rows and columns can.

## Excel for Windows

The answers in the older tests are Excel for Mac's, and those in the tests of 30 December Excel for Windows's. On these two days the
engine was also run on Windows and compared with Excel 16 for Windows (build 20625, United Kingdom):

- The engine's own tests passed there, from the same source: all 254 that there were on 29 December, all 356 that there were on the
  evening of 30 December, and all 372 of the morning after.
- 148,780 formulas of the tests were put into workbooks as this app writes them. Excel opened every file. Where Excel for Mac's answer is
  known too, the two Excels agree in 145,648 of 146,103.
- Of the 99,136 results that are for use, 140 are Excel for Mac's and not Excel for Windows's. In about 110 only the last figures differ
  (functions of complex numbers, `SIN(PI())`, `COS(PI()/2)`); about a dozen are texts; the others are `IRR({-1,1})`, one RATE, AMORDEGRC
  with next to nothing left at the end, MID from character 2^31 and `EDATE(@range,1)`.
- **The workbooks that the app's page saves** were opened in Excel for Windows on 30 December, as many as the tests of the page make
  in one run. Of a first set of 659 Excel opened 607 as they were and offered to repair 52; what it did not take is listed above and no
  longer goes into a file. Of a second set of 745 it opened every one. Of the 16,277 results for use in them 14,708 were Excel's to the
  last figure and 1,382 within 1E-13 of it; 182 more are differences that this document names, such as exact sums, payments and yields.
  Five were wrong: an `@` before a range in a function of the former Analysis ToolPak, and names that stand for several cells. Both are put
  right. Of a third set of 850, with many more rare formulas, it repaired none, but it closed while it worked out seven: they held
  formulas with an `@` in a LAMBDA as named above. Of the 28,150 results for use in this set 26,068 were Excel's to the last figure, 1,895 within
  1E-13 of it and 181 differences that this document names. Of the other six, three stand in those seven workbooks; in three an `@` before a LET
  that ends in a choice by a list was missing from the file. It stays there now. Of a fourth set of 1,028, with every formula of the tests of
  typing, it repaired none either and closed at one, of the kind that is an array formula now. Of the 54,401 results for use 51,432 were
  Excel's to the last figure, 2,834 within 1E-9 of it and 135 differences that this document names. A fifth set of 1,107 opened without a
  repair, and Excel stayed open. Of its 59,807 results for use 56,850 were Excel's to the last figure, 2,826 but for the last figures, and 131
  differences that this document names.
- **Excel for Mac** (16.118.1) was given the same fourth set. It opened and saved 1,025 as they were, with all of their 75,086 formulas. It
  closed at two, which hold an IRR over a list of ranges that it cannot work out itself, and repaired the one with two worksheets called S
  and ſ. Where it gave another answer than Excel for Windows to a result for use, names and LAMBDAs in which IFERROR or IFNA hands on
  cells were the cause. Such results are not for use now.
- **Texts that are compared or put in order.** Excel for Mac and Excel for Windows can group the same labels
  differently. A separate check for alternative groups can make a result available for viewing only. It leaves
  the displayed answer and the lookup order unchanged. Excel for Mac treats the micro sign (µ, U+00B5)
  in units such as µmol/L as Greek μ (U+03BC), and a no-break space as an ordinary space. Excel for
  Windows distinguishes both pairs. In the earlier 121-formula comparison, 50 results differed and were
  for viewing only. Of the results that agreed, 36 were available for analysis. The Mac review also
  checked full-width letters, circled digits, superscripts and long ſ. A simple change of case from
  a to A remained usable.
- In the Example workbook, with some 200,000 formulas, rows or columns were put in or taken out 70 times. The text of every formula was
  Excel's each time.

## Not done yet

- The Windows checks of calculations, workbook files and worksheet readers cover only part of a Windows application.
