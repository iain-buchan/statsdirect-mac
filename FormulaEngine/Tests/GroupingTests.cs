using System;
using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// GROUPBY and PIVOTBY.
///
/// Excel's own answers to some 220 such formulas are in excel-edges.txt (EdgeTests). Here are sums worked out by hand
/// on a small made-up table, three fields, the forms a file holds (_xlfn.GROUPBY, _xleta.SUM), what is not calculated,
/// cells that change, and that every result is for viewing only.
/// </summary>
static class GroupingTests
{
    public static void All()
    {
        T.Run("GROUPBY and PIVOTBY: sums worked out by hand", ByHand);
        T.Run("GROUPBY and PIVOTBY as a file writes them, and inside other formulas", FileForms);
        T.Run("GROUPBY and PIVOTBY: what is not calculated, cells that change, results for viewing only", Limits);
    }

    /// <summary>Six made-up sales in A1:E7: Region, Kind, Year, Sales, Costs. North is spelt north once.</summary>
    static Book Sales()
    {
        var b = new Book();
        string[] head = ["Region", "Kind", "Year", "Sales", "Costs"];
        for (int c = 0; c < head.Length; c++) b.Set((char)('A' + c) + "1", head[c]);
        (string Region, string Kind, int Year, int Sales, int Costs)[] rows =
            [("North", "x", 2023, 10, 1), ("South", "x", 2023, 20, 2), ("North", "y", 2024, 30, 3), ("East", "y", 2024, 40, 4), ("South", "x", 2023, 50, 5), ("north", "y", 2024, 60, 6)];
        for (int i = 0; i < rows.Length; i++)
        {
            int r = i + 2;
            b.Set("A" + r, rows[i].Region).Set("B" + r, rows[i].Kind).Set("C" + r, rows[i].Year).Set("D" + r, rows[i].Sales).Set("E" + r, rows[i].Costs);
        }
        return b;
    }

    static void Ordinary(Book b, string at, string formula)
    {
        var (r, c) = Book.At(at);
        b.S.LoadFormula(r, c, formula, default, hasSaved: false, held: false, FormulaKind.Ordinary);
    }

    /// <summary>The cells a formula fills, row by row: texts and numbers.</summary>
    static void Block(Book b, string at, string what, params object[][] rows)
    {
        var (r0, c0) = Book.At(at);
        var size = b.S.GetSpillSize(r0, c0);
        T.True(size is { } s && s.Rows == rows.Length && s.Cols == rows[0].Length,
            $"{what}: fills {rows.Length}x{rows[0].Length}" + (size is { } got ? $", not {got.Rows}x{got.Cols}" : $", but {at} is {Book.Show(b.V(at))}"));
        for (int r = 0; r < rows.Length; r++)
            for (int c = 0; c < rows[r].Length; c++)
            {
                Value v = b.S.GetValue(r0 + r, c0 + c);
                string where = $"{what}, row {r + 1}, column {c + 1}";
                if (rows[r][c] is string text) T.True(v.IsText && v.Text == text, $"{where}: expected the text \"{text}\", got {Book.Show(v)}");
                else
                {
                    double x = Convert.ToDouble(rows[r][c]);
                    T.True(v.IsNumber && Math.Abs(v.Number - x) <= 1e-12 * Math.Max(1, Math.Abs(x)), $"{where}: expected {x}, got {Book.Show(v)}");
                }
            }
    }

    static void ByHand()
    {
        var b = Sales();
        b.F("H1", "=GROUPBY(A2:A7,D2:D7,SUM)");
        b.F("H10", "=GROUPBY(A1:A7,D1:E7,SUM,3)");
        b.F("H20", "=GROUPBY(A2:B7,D2:D7,SUM,,2)");
        b.F("H30", "=GROUPBY(A2:A7,D2:D7,SUM,,,-2)");
        b.F("H40", "=GROUPBY(A2:A7,D2:D7,SUM,,,,B2:B7=\"x\")");
        b.F("H50", "=GROUPBY(A2:A7,D2:D7,PERCENTOF)");
        b.F("H60", "=PIVOTBY(A2:A7,B2:B7,D2:D7,SUM)");
        b.F("H70", "=GROUPBY(A2:C7,D2:D7,SUM,0,0)");
        b.F("H80", "=GROUPBY(A2:A7,D2:D7,AVERAGE,,0)");
        b.F("H90", "=GROUPBY(A1:A7,D1:D7,SUM)");
        b.F("N1", "=GROUPBY(A2:C7,D2:D7,SUM,0,3)");
        b.F("N20", "=PIVOTBY(A2:A7,B2:C7,D2:D7,SUM,0,0,,2)");
        b.Calc();

        // North, north and North are one region, shown as the first of them in the order of the regions.
        Block(b, "H1", "sales by region", ["East", 40], ["North", 100], ["South", 70], ["Total", 210]);
        Block(b, "H10", "sales and costs by region, with the data's own headers shown",
            ["Region", "Sales", "Costs"], ["East", 40, 4], ["North", 100, 10], ["South", 70, 7], ["Total", 210, 21]);
        Block(b, "H20", "sales by region and kind, with a subtotal for each region",
            ["East", "y", 40], ["East", "", 40], ["North", "x", 10], ["North", "y", 90], ["North", "", 100], ["South", "x", 70], ["South", "", 70], ["Grand Total", "", 210]);
        Block(b, "H30", "sales by region, the largest first", ["North", 100], ["South", 70], ["East", 40], ["Total", 210]);
        Block(b, "H40", "sales by region of kind x alone", ["North", 10], ["South", 70], ["Total", 80]);
        Block(b, "H50", "each region's share of the sales", ["East", 40.0 / 210], ["North", 100.0 / 210], ["South", 70.0 / 210], ["Total", 1]);
        Block(b, "H60", "sales by region down and kind across",
            ["", "x", "y", "Total"], ["East", "", 40, 40], ["North", 10, 90, 100], ["South", 70, "", 70], ["Total", 80, 130, 210]);
        Block(b, "H70", "three fields: every row has each field's value",
            ["East", "y", 2024, 40], ["North", "x", 2023, 10], ["North", "y", 2024, 90], ["South", "x", 2023, 70]);
        Block(b, "H80", "mean sale by region, without a total", ["East", 40], ["North", 100.0 / 3], ["South", 35]);
        Block(b, "H90", "a first row of text over numbers is taken for headers, and not shown", ["East", 40], ["North", 100], ["South", 70], ["Total", 210]);
        Block(b, "N1", "three fields with every subtotal",
            ["East", "y", 2024, 40], ["East", "y", "", 40], ["East", "", "", 40],
            ["North", "x", 2023, 10], ["North", "x", "", 10], ["North", "y", 2024, 90], ["North", "y", "", 90], ["North", "", "", 100],
            ["South", "x", 2023, 70], ["South", "x", "", 70], ["South", "", "", 70], ["Grand Total", "", "", 210]);
        // Two fields across: a row of the kinds and a row of the years above the sums, a subtotal after each kind.
        Block(b, "N20", "regions down, kind and year across",
            ["", "x", "x", "y", "y", "Grand Total"], ["", 2023, "", 2024, "", ""],
            ["East", "", "", 40, 40, 40], ["North", 10, 10, 90, 90, 100], ["South", 70, 70, "", "", 70]);
    }

    static void FileForms()
    {
        var b = Sales();
        b.F("H1", "=_xlfn.GROUPBY(A2:A7,D2:D7,_xleta.SUM)");
        b.F("H10", "=_xlfn.PIVOTBY(A2:A7,B2:B7,D2:D7,_xleta.SUM)");
        // A function that may be given one value or two is given one.
        b.F("H20", "=_xlfn.GROUPBY(A2:A7,D2:D7,_xlfn.LAMBDA(_xlpm.x,_xlop.t,IF(_xlfn.ISOMITTED(_xlpm.t),SUM(_xlpm.x),-1)))");
        // One that needs two is given the group's values and those of the total.
        b.F("H30", "=_xlfn.GROUPBY(A2:A7,D2:D7,_xlfn.LAMBDA(_xlpm.x,_xlpm.t,SUM(_xlpm.x)/SUM(_xlpm.t)))");
        b.F("H40", "=_xlfn.GROUPBY(A2:A7,D2:D7,_xleta.PERCENTOF)");
        Ordinary(b, "N1", "=SUM(_xlfn.GROUPBY(A2:A7,D2:D7,_xleta.SUM,,0))");
        Ordinary(b, "N2", "=INDEX(_xlfn.GROUPBY(A2:A7,D2:D7,_xleta.SUM),2,2)");
        b.F("N3", "=VLOOKUP(\"South\",GROUPBY(A2:A7,D2:D7,SUM),2,FALSE)");
        b.F("N4", "=ROWS(PIVOTBY(A2:A7,B2:B7,D2:D7,SUM))&\" by \"&COLUMNS(PIVOTBY(A2:A7,B2:B7,D2:D7,SUM))");
        b.Calc();

        Block(b, "H1", "GROUPBY as a file writes it", ["East", 40], ["North", 100], ["South", 70], ["Total", 210]);
        Block(b, "H10", "PIVOTBY as a file writes it",
            ["", "x", "y", "Total"], ["East", "", 40, 40], ["North", 10, 90, 100], ["South", 70, "", 70], ["Total", 80, 130, 210]);
        Block(b, "H20", "a function with a parameter that may be left out", ["East", 40], ["North", 100], ["South", 70], ["Total", 210]);
        Block(b, "H30", "a function of the group's values and the total's", ["East", 40.0 / 210], ["North", 100.0 / 210], ["South", 70.0 / 210], ["Total", 1]);
        Block(b, "H40", "PERCENTOF by its name", ["East", 40.0 / 210], ["North", 100.0 / 210], ["South", 70.0 / 210], ["Total", 1]);
        b.Number("N1", 210, "the sum of a summary, in a formula that is not an array formula");
        b.Number("N2", 100, "one cell of a summary, in a formula that is not an array formula");
        b.Number("N3", 70, "a summary looked up in");
        b.Text("N4", "5 by 4", "the size of a pivot");
    }

    static void Limits()
    {
        var b = Sales();
        b.F("H1", "=GROUPBY(A2:A7,D2:D7,SUM)");
        b.F("K1", "=SUM(I1:I3)");
        b.F("H10", "=GROUPBY(A2:A7,D2:D7,HSTACK(SUM,AVERAGE))");
        b.F("H20", "=GROUPBY(A:A,D:D,SUM)");
        // Values that are formulas, and a function that reads another formula: the summary waits for both.
        b.F("H30", "=GROUPBY(A2:A7,G2:G7,LAMBDA(x,SUM(x)*$F$1),,,-2)");
        b.F("F1", "=COUNT(D2:D7)/6");
        for (int r = 2; r <= 7; r++) b.F("G" + r, $"=D{r}*2");
        b.Calc();

        Block(b, "H1", "sales by region", ["East", 40], ["North", 100], ["South", 70], ["Total", 210]);
        T.True(!b.Usable("H1") && !b.Usable("I2") && !b.Usable("I4"), "a summary is for viewing only: Excel's own has not been seen here");
        b.Number("K1", 210, "a formula that reads a summary's cells");
        T.True(!b.Usable("K1"), "a formula that reads a summary's cells is for viewing only too");
        b.Error("H10", ErrorCode.Unsupported, "several functions at once");
        T.True(!b.Usable("H10"), "several functions at once: not calculated is never usable");
        b.Text("H20", "East", "whole columns: the rows in use, and one more for all that are empty");
        T.True(!b.Usable("H20"), "and that is for viewing only like the others");
        Block(b, "H30", "values that are formulas, sorted by what the function gives", ["North", 200], ["South", 140], ["East", 80], ["Total", 420]);

        b.Set("D2", 110);
        b.Calc();
        Block(b, "H1", "after a sale changed", ["East", 40], ["North", 200], ["South", 70], ["Total", 310]);
        Block(b, "H30", "after a sale changed, through the formulas", ["North", 400], ["South", 140], ["East", 80], ["Total", 620]);
        b.Number("K1", 310, "the formula that reads the summary follows");

        // A region goes: the summary has a row less, and the cell it no longer fills is empty.
        b.Set("A5", "South");
        b.Calc();
        Block(b, "H1", "after the only sale of East became South's", ["North", 200], ["South", 110], ["Total", 310]);
        b.Empty("H4", "the row the summary no longer fills");
        b.Empty("I4", "the row the summary no longer fills, second column");
    }
}
