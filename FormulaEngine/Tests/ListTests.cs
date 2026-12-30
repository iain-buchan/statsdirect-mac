using System.Globalization;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// Excel's answers for every kind of argument: a list or a range where a function or an operator takes one value, logical
/// values, texts, empty cells, and arguments left empty between commas (excel-lists.txt); and functions inside functions,
/// many of them put together at random (excel-nested.txt). Some 55,000 made-up formulas, each entered in the ordinary way,
/// as an array formula of one cell and as a dynamic array formula, in the places they had in Excel's own workbook, and
/// some array formulas over several cells. What this engine gives for use in an analysis must be Excel's answer, or stand
/// in Differ with the reason why it is not; the others are counted, and the count may not grow.
/// </summary>
static class ListTests
{
    // The columns of Excel's workbook: ZX, ZZ, and for the dynamic formulas one of twelve, each with room for 12 rows and 20 columns.
    const int OrdinaryColumn = 699, ArrayColumn = 701, FirstDynamic = 710, DynamicRows = 12, DynamicWidth = 20;

    /// <summary>The most answers that may be otherwise than Excel's among those that are not for use: as many as there are now.</summary>
    static readonly Dictionary<EdgeTests.Judged, int> Most = new()
    {
        [EdgeTests.Judged.OtherError] = 72, [EdgeTests.Judged.NotCalculated] = 422, [EdgeTests.Judged.Viewing] = 0, [EdgeTests.Judged.Other] = 23,
    };
    static readonly Dictionary<EdgeTests.Judged, int> MostNested = new()
    {
        [EdgeTests.Judged.OtherError] = 19, [EdgeTests.Judged.NotCalculated] = 517, [EdgeTests.Judged.Viewing] = 0, [EdgeTests.Judged.Other] = 0,
    };
    /// <summary>The most cells of the array formulas over several cells that are not calculated: as many as there are now.</summary>
    const int MostOfAreas = 15;

    /// <summary>Answers that are not Excel's, by their reason.</summary>
    static readonly Dictionary<string, string> Differ = EdgeTests.Listed(
        ("nothing, where Excel shows what its rounding leaves",
        [
            "INDEX(LINEST(O1:O6,I1:I6),2)", "INDEX(LINEST(O1:O6,I1:I6^{1,2}),1)", "INDEX(LINEST(O1:O6,I1:I6^{1,2}),1,3)", "LINEST(O1:O6,I1:I6^{1,2})",
            "ARRAYTOTEXT(LINEST(O1:O6,I1:I6,{TRUE,FALSE}),1)",
        ]),
        ("the rate itself: Excel stops its search a little before it",
        [
            "XIRR(C1:C3,I1:I3)", "XIRR(C1:C3*1,I1:I3)", "XIRR(C1:C3,I1:I3*1)", "XIRR(IF(TRUE,C1:C3),IF(TRUE,A1:A3))",
        ]),
        ("a list that does not vary has no correlation: Excel divides what its rounding leaves",
        [
            "CORREL({0.1,0.1,0.1},{1,2,3})", "CORREL({0.1;0.1;0.1},{1;2;4})",
        ]),
        ("one error for the whole, where Excel shows it once for each row",
        [
            "ARRAYTOTEXT(SUBTOTAL(9,INDEX(A1:B5,{1;2},0)),1)",
        ]));
    static readonly Dictionary<string, string> DifferNested = EdgeTests.Listed(
        ("nothing, where Excel shows what its rounding leaves",
        [
            "INTERCEPT({0.1,0.2,0.3},{1,2,3})",
            "TREND({0.1,0.2,0.3},{1,2,3},0)",
            "FORECAST(0,{0.1,0.2,0.3},{1,2,3})",
            "INDEX(LINEST({0.1,0.2,0.3},{1,2,3}),2)",
            "TREND({0.1,0.3,0.5},{1,2,3},0.5)",
            "FORECAST(0.5,{0.1,0.3,0.5},{1,2,3})",
        ]),
        ("the exact total of the numbers as they are held: Excel rounds each sum on the way",
        [
            "SUMIF(L1:L6,\">2\",C1:C3)", "SUM(SUMIF(L1:L6,\">2\",C1:C3))", "ARRAYTOTEXT(SUMIF(L1:L6,\">2\",C1:C3),1)",
        ]),
        ("a column below 1 over several keys: Excel writes the error in quotation marks, as if it were a text",
        [
            "ARRAYTOTEXT(CEILING(VLOOKUP(RNa,I1:O6,0,I1:I6>{2,4}),{2;3}),1)",
            "ARRAYTOTEXT(TOCOL(VLOOKUP(RNd,I1:O6,-1,L1:L6=2.5)),1)",
            "ARRAYTOTEXT(HLOOKUP(A1:C1,A1:C5,-1,ISNUMBER(BYCOL(RNd,LAMBDA(va,SUM(va))))),1)",
            """ARRAYTOTEXT(VLOOKUP(IFNA(ABS(A2),CHOOSE(2,{2,"a",TRUE},2,{1;2;3})),I1:O6,0,(IFS(TRUE,{1;2;3},TRUE,E1)>VAR(RNb))),1)""",
            "ARRAYTOTEXT(TRANSPOSE(N(HLOOKUP(A1:B3,A1:C5,0,A1:A5>2))),1)",
            "ARRAYTOTEXT(SWITCH(INDEX(A1:B5,{1;2;3},1),1,MAX(K1:K4),2,O1:O6,HLOOKUP({1,2,3},A1:C5,0,A1:A5>2)),1)",
            "ARRAYTOTEXT(XLOOKUP(HLOOKUP(LEN(RNb),A1:C5,E6,ISEVEN(E1)),I1:I6,O1:O6,INDEX(A4:A8,2)),1)",
            """ARRAYTOTEXT(ABS(HLOOKUP(IF(FALSE,RNa,A1:A5),A1:C5,E6,AND(TRUE,N1:N6="apple"))),1)""",
            "ARRAYTOTEXT(VLOOKUP(H1:H3,I1:O6,-1,ISBLANK(O1:O6)),1)",
            "ARRAYTOTEXT(IF(HLOOKUP(10,A1:C5,-1,L1:L6=2.5),RNc(I1:J6),INDEX(RNb,{1;2;3})),1)",
            "ARRAYTOTEXT(HLOOKUP(LAMBDA(va,COUNTBLANK(E1:E8))(CHOOSEROWS(10,{1;2;3})),A1:C5,0,(OFFSET(A1,1,0)>LET(va,{0.5,2},va))),1)",
        ]),
        ("a function that came with the Analysis ToolPak, given several cells beside a list: Excel hands the cells' values on one place late",
        [
            "ARRAYTOTEXT(QUOTIENT(D1:D2,{2;3}),1)",
            "ARRAYTOTEXT(QUOTIENT(D1:D2,{2;3;4}),1)",
            "ARRAYTOTEXT(QUOTIENT(O1:O2,{2;3;4}),1)",
            "ARRAYTOTEXT(QUOTIENT({20;30},O1:O2),1)",
            "ARRAYTOTEXT(MROUND(O1:O2,{3;4;7}),1)",
            "ARRAYTOTEXT(EDATE(O1:O2,{3;4;7}),1)",
            "ARRAYTOTEXT(WEEKNUM(O1:O2,{1;2}),1)",
            "ARRAYTOTEXT(YEARFRAC(O1:O2,{1;2}),1)",
            """ARRAYTOTEXT(VLOOKUP(XLOOKUP(QUOTIENT(A4:A8,{2;3}),I1:I6,J1:J6,"none"),N1:O6,2,FALSE),1)""",
            """ARRAYTOTEXT(XLOOKUP(QUOTIENT(IF(1,H1:H3,{3;1;2;5}),{2,3}),I1:I6,O1:O6,IF(EXACT(E1:E8,"a-p"),MAP(10,LAMBDA(vc,ABS(vc))),IFNA(RNa,10))),1)""",
            "ARRAYTOTEXT((MROUND(I1:J6,{2;3})=SUMSQ(A1:B5)),1)",
            "ARRAYTOTEXT((INDEX(QUOTIENT(A1:A5,{2;3}),3,1)={1,2,3}),1)",
            "ARRAYTOTEXT((CEILING(FILTER(H1:H3,I1:I6>{2,4}),2)-RNc(MROUND(A1:B3,{2;3}))),1)",
            "ARRAYTOTEXT(SORT(MROUND(A1:B3,{2;3})),1)",
            "ARRAYTOTEXT(MROUND(TRIMRANGE(B1:B5),{2,3}),1)",
        ]),
        ("one value that Excel takes for a list of one",
        [
            "SUM(ISNUMBER(INT(VLOOKUP(RNa,I1:O6,A1,OR({1;0;1},A1:A5>2)))))",
            "ARRAYTOTEXT((VLOOKUP(MAP(2,LAMBDA(vb,vb+1)),I1:O6,A1,NOT(TRUE))/FLOOR(AVERAGEA({-1;0;1}),2)),1)",
        ]));

    public static void All()
    {
        T.RunLong("Excel's answers for lists where one value is taken", () => Compare("excel-lists.txt", Most, Differ));
        T.Run("Excel's answers for functions inside functions", () => Compare("excel-nested.txt", MostNested, DifferNested));
    }

    static void Compare(string file, Dictionary<EdgeTests.Judged, int> most, Dictionary<string, string> differ)
    {
        var book = new Workbook();
        var sheet = book.AddSheet("S1");
        sheet.SetHiddenRows([], false);
        var names = new List<(string Name, string RefersTo)>();
        var cases = new List<(int Row, string Formula, string[] Answers)>();
        var areas = new List<(int Rows, int Cols, string Formula, string[] Answers)>();
        foreach (string line in File.ReadLines(Path.Combine(AppContext.BaseDirectory, file)))
        {
            if (line[0] == '#') continue;
            string[] parts = line.Split('\t');
            if (parts[0] == "name") names.Add((parts[1], parts[2]));
            else if (parts[0] == "area")
            {
                string[] size = parts[1].Split('x');
                areas.Add((int.Parse(size[0], CultureInfo.InvariantCulture), int.Parse(size[1], CultureInfo.InvariantCulture), parts[2], parts[3..]));
            }
            else if (parts[0] == "run")
            {
                var (first, col) = Book.At(parts[1]);
                double start = double.Parse(parts[3], CultureInfo.InvariantCulture), step = double.Parse(parts[4], CultureInfo.InvariantCulture);
                for (int i = 0; i < int.Parse(parts[2], CultureInfo.InvariantCulture); i++) sheet.SetValue(first + i, col, Value.Num(start + step * i));
            }
            else if (char.IsAsciiDigit(parts[0][0])) cases.Add((int.Parse(parts[0], CultureInfo.InvariantCulture) - 1, parts[1], parts.Length == 3 ? [parts[2], parts[2], parts[2]] : parts[2..]));
            else
            {
                var (row, col) = Book.At(parts[0]);
                if (parts[1][0] == '=') sheet.SetFormula(row, col, parts[1]);
                else sheet.SetValue(row, col, EdgeTests.Read(parts[1]));
            }
        }
        foreach (var (name, refersTo) in names) book.DefineName(name, "=" + refersTo);
        static int Column(int kind, int row) => kind switch { 0 => OrdinaryColumn, 1 => ArrayColumn, _ => FirstDynamic + DynamicWidth * ((row + 1) % DynamicRows) };
        foreach (var (row, formula, _) in cases)
        {
            sheet.SetFormula(row, Column(0, row), "=" + formula, FormulaKind.Ordinary);
            sheet.SetFormula(row, Column(1, row), "=" + formula, FormulaKind.Fixed, 1, 1);
            sheet.SetFormula(row, Column(2, row), "=" + formula, FormulaKind.Dynamic);
        }
        // Beside everything else, one below the other.
        const int AreaColumn = 1200, AreaRows = 20;
        for (int i = 0; i < areas.Count; i++) sheet.SetFormula(AreaRows * i, AreaColumn, "=" + areas[i].Formula, FormulaKind.Fixed, areas[i].Rows, areas[i].Cols);
        book.Recalculate();

        string[] kinds = ["", " (array)", " (dynamic)"];
        int asked = 0, again = 0, usable = 0;
        var counts = new int[7];
        List<string> unexpected = [], lines = [];
        var listed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (row, formula, answers) in cases)
            for (int kind = 0; kind < 3; kind++)
            {
                string there = answers[kind];
                if (there == "?") { again++; continue; }
                asked++;
                Value here = sheet.GetValue(row, Column(kind, row));
                bool forUse = sheet.GetState(row, Column(kind, row)).Usable;
                if (forUse) usable++;
                var judged = EdgeTests.Judge(here, there, EdgeTests.Allowed(formula));
                if (!forUse || judged is EdgeTests.Judged.Same or EdgeTests.Judged.Close or EdgeTests.Judged.ErrorHere) counts[(int)judged]++;
                if (judged is EdgeTests.Judged.Same or EdgeTests.Judged.Close) continue;
                string what = $"{row + 1} ={formula}{kinds[kind]}: Excel {there}, here {Book.Show(here)}";
                lines.Add($"{judged}{(forUse ? " for use" : "")}\t{what}");
                if (!forUse && judged != EdgeTests.Judged.ErrorHere) continue;
                if (differ.ContainsKey(formula)) listed.Add(formula);
                else unexpected.Add(what);
            }
        int cells = 0, notCalculated = 0;
        for (int i = 0; i < areas.Count; i++)
            for (int k = 0; k < areas[i].Answers.Length; k++, cells++)
            {
                int row = AreaRows * i + k / areas[i].Cols, col = AreaColumn + k % areas[i].Cols;
                Value here = sheet.GetValue(row, col);
                var judged = EdgeTests.Judge(here, areas[i].Answers[k], EdgeTests.LastFigures);
                if (judged is EdgeTests.Judged.Same or EdgeTests.Judged.Close) continue;
                string what = $"={areas[i].Formula} over {areas[i].Rows} x {areas[i].Cols} cells, place {k + 1}: Excel {areas[i].Answers[k]}, here {Book.Show(here)}";
                lines.Add($"{judged} area\t{what}");
                if (judged == EdgeTests.Judged.NotCalculated) notCalculated++;
                else unexpected.Add(what);
            }
        if (Environment.GetEnvironmentVariable("LIST_DIFFERENCES") is { Length: > 0 } wanted) File.WriteAllLines(wanted + "." + file, lines);
        T.Note($"{cases.Count} formulas, {asked} answers of Excel's ({again} where Excel gives none): {counts[0]} the same to fifteen figures, {counts[1]} close; {usable} given for use; " +
               $"not Excel's and not for use: {counts[(int)EdgeTests.Judged.OtherError]} another error, {counts[(int)EdgeTests.Judged.NotCalculated]} not calculated here, " +
               $"{counts[(int)EdgeTests.Judged.Viewing]} a value where Excel has an error, {counts[(int)EdgeTests.Judged.Other]} another value.");
        T.Note($"{areas.Count} array formulas over several cells: {cells} cells, {notCalculated} not calculated here; {listed.Count} formulas differ for a listed reason.");
        T.True(unexpected.Count == 0, $"{unexpected.Count} answers are not Excel's: " + string.Join("; ", unexpected.Take(12)));
        T.True(listed.Count == differ.Count, "listed as different and not so: " + string.Join("; ", differ.Keys.Where(f => !listed.Contains(f))));
        T.True(notCalculated <= MostOfAreas, $"{notCalculated} cells of array formulas over several cells are not calculated, where there were {MostOfAreas}");
        foreach (var (what, there) in most) T.True(counts[(int)what] <= there, $"{what}: {counts[(int)what]} answers that are not for use are not Excel's, where there were {there}");
    }
}
