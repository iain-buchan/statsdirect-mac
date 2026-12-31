using System.Text;
using StatsDirect.Formulas;

namespace StatsDirect.Formulas.Tests;

/// <summary>
/// LET, LAMBDA and the functions that take a function (MAP, REDUCE, SCAN, BYROW, BYCOL, MAKEARRAY, ISOMITTED).
///
/// Excel's own answers to some 490 such formulas are in excel-edges.txt (EdgeTests). Here are the examples of
/// Microsoft's documentation with the answers the documentation gives, the forms a file holds
/// (_xlfn.LET(_xlpm.x,...), _xlop., _xleta.), names of the workbook that are functions, formulas that are not array
/// formulas, what is refused, and which results may be used.
/// </summary>
static class LambdaTests
{
    public static void All()
    {
        T.Run("Lookup index lists inside LAMBDA stay out of analysis", LookupLists);
        T.Run("LET and LAMBDA: the examples of Microsoft's documentation", Documented);
        T.Run("LET and LAMBDA as a file writes them", FileForms);
        T.Run("LET and LAMBDA: names of the workbook that are functions", Names);
        T.Run("LET and LAMBDA in formulas that are not array formulas", OrdinaryFormulas);
        T.Run("LET and LAMBDA: what is not taken, and a function where a value is wanted", Refused);
        T.Run("LET and LAMBDA: cells that change, and which results may be used", ChangesAndUse);
        T.Run("LET: a long chain of names is read at once", LongChains);
    }

    /// <summary>Each name stands twice in the next. Looked through anew at each use, sixty of them would take 2^60 steps.</summary>
    static void LongChains()
    {
        foreach (string next in (string[])["@+@", "IF(@>0,@,1)", "MAX(@,@)+1", "IFERROR(@,@)", "ROUND(@,2)-@", "CHOOSE(1,@,@)"])
        {
            var text = new StringBuilder("=LET(a_0,1,");
            for (int i = 1; i <= 60; i++) text.Append("a_" + i + ",").Append(next.Replace("@", "a_" + (i - 1))).Append(',');
            string formula = text.Append("a_60)").ToString();
            var reading = Task.Run(() => new Book().Eval(formula).IsNumber);
            T.True(reading.Wait(20_000) && reading.Result, "sixty names of LET, each " + next);
        }
    }

    /// <summary>The array of the documentation's examples in A1:C2 (1 2 3 / 4 5 6), and letters in A4:C5.</summary>
    static Book Example()
    {
        var b = new Book();
        b.Set("A1", 1).Set("B1", 2).Set("C1", 3).Set("A2", 4).Set("B2", 5).Set("C2", 6);
        b.Set("A4", "a").Set("B4", "b").Set("C4", "c").Set("A5", "d").Set("B5", "e").Set("C5", "f");
        return b;
    }

    static void Ordinary(Book b, string at, string formula)
    {
        var (r, c) = Book.At(at);
        b.S.LoadFormula(r, c, formula, default, hasSaved: false, held: false, FormulaKind.Ordinary);
    }

    static void NotCalculated(Book b, string at, string what)
    {
        b.Error(at, ErrorCode.Unsupported, what);
        T.True(!b.Usable(at), what + ": not calculated is never usable");
    }

    static void Numbers(Book b, string what, params (string At, double Expected)[] cells)
    {
        foreach (var (at, expected) in cells) b.Number(at, expected, what + " at " + at);
    }

    static void Documented()
    {
        var b = Example();
        b.F("E1", "=LET(x,5,SUM(x,1))");
        b.F("E2", "=LET(x,5,y,6,SUM(x,y))");
        b.F("E3", "=LAMBDA(a,b,SQRT((a^2+b^2)))(3,4)");
        b.F("E4", "=LAMBDA(temp,(5/9)*(temp-32))(104)");
        b.F("E5", "=LAMBDA(x,y,IF(ISOMITTED(y),\"y param omitted\",x&y))(1,)");
        b.F("E6", "=LAMBDA(x,y,IF(ISOMITTED(y),\"y param omitted\",x&y))(1,2)");
        b.F("E7", "=LAMBDA(x,x*2)");
        b.F("E8", "=LAMBDA(x,x*2)(1,2)");
        b.F("G1", "=MAP(A1:C2,LAMBDA(a,IF(a>4,a*a,a)))");
        b.F("G4", "=REDUCE(,A1:C2,LAMBDA(a,b,a+b^2))");
        b.F("G5", "=REDUCE(1,A1:C2,LAMBDA(a,b,IF(b>3,a*b,a)))");
        b.F("G6", "=REDUCE(0,A1:C2,LAMBDA(a,n,IF(ISEVEN(n),1+a,a)))");
        b.F("K1", "=SCAN(\"\",A4:C5,LAMBDA(a,b,a&b))");
        b.F("K4", "=SCAN(1,A1:C2,LAMBDA(a,b,a*b))");
        b.F("O1", "=BYROW(A1:C2,LAMBDA(array,MAX(array)))");
        b.F("P1", "=BYROW(A1:C2,LAMBDA(array,SUMSQ(array)))");
        b.F("O4", "=BYCOL(A1:C2,LAMBDA(array,MAX(array)))");
        b.F("O5", "=BYCOL(A1:C2,LAMBDA(array,SUMSQ(array)))");
        b.F("S1", "=MAKEARRAY(2,3,LAMBDA(r,c,r*c))");
        b.F("S4", "=MAKEARRAY(3,3,LAMBDA(r,c,CHOOSE(r,\"Red\",\"Blue\",\"Green\")&\"-\"&CHOOSE(c,\"Small\",\"Medium\",\"Large\")))");
        b.Calc();

        b.Number("E1", 6, "LET(x,5,SUM(x,1))");
        b.Number("E2", 11, "LET(x,5,y,6,SUM(x,y))");
        b.Number("E3", 5, "the hypotenuse");
        b.Number("E4", 40, "104 degrees Fahrenheit in Celsius");
        b.Text("E5", "y param omitted", "ISOMITTED of a parameter that the call left out");
        b.Text("E6", "12", "ISOMITTED of a parameter that was given");
        b.Error("E7", ErrorCode.Calc, "a LAMBDA that is not called");
        b.Error("E8", ErrorCode.Value, "a LAMBDA called with too many arguments");
        Numbers(b, "MAP squares the numbers above 4", ("G1", 1), ("H1", 2), ("I1", 3), ("G2", 4), ("H2", 25), ("I2", 36));
        b.Number("G4", 91, "REDUCE without a starting value: 1 and the squares of 2 to 6");
        b.Number("G5", 120, "REDUCE multiplies the numbers above 3");
        b.Number("G6", 3, "REDUCE counts the even numbers");
        string[] letters = ["a", "ab", "abc", "abcd", "abcde", "abcdef"];
        string[] where = ["K1", "L1", "M1", "K2", "L2", "M2"];
        for (int i = 0; i < 6; i++) b.Text(where[i], letters[i], "SCAN joins the letters, at " + where[i]);
        Numbers(b, "SCAN's running product", ("K4", 1), ("L4", 2), ("M4", 6), ("K5", 24), ("L5", 120), ("M5", 720));
        Numbers(b, "BYROW, the largest of each row", ("O1", 3), ("O2", 6));
        Numbers(b, "BYROW, each row's sum of squares", ("P1", 14), ("P2", 77));
        Numbers(b, "BYCOL, the largest of each column", ("O4", 4), ("P4", 5), ("Q4", 6));
        Numbers(b, "BYCOL, each column's sum of squares", ("O5", 17), ("P5", 29), ("Q5", 45));
        Numbers(b, "MAKEARRAY, row times column", ("S1", 1), ("T1", 2), ("U1", 3), ("S2", 2), ("T2", 4), ("U2", 6));
        b.Text("S4", "Red-Small", "MAKEARRAY of texts"); b.Text("U4", "Red-Large", "MAKEARRAY of texts"); b.Text("T5", "Blue-Medium", "MAKEARRAY of texts");
        b.Text("S6", "Green-Small", "MAKEARRAY of texts"); b.Text("U6", "Green-Large", "MAKEARRAY of texts");
        foreach (string at in (string[])["E1", "E2", "E3", "E4", "E5", "G1", "I2", "G4", "G5", "G6", "K1", "M5", "O2", "P2", "Q4", "Q5", "U2", "U6"])
            T.True(b.Usable(at), at + ": worked out by checked functions from usable cells, and may be used");
        T.Covers("MAP REDUCE SCAN BYROW BYCOL MAKEARRAY ISOMITTED");
    }

    static void FileForms()
    {
        var b = Example();
        b.F("E1", "=_xlfn.LET(_xlpm.x,5,SUM(_xlpm.x,1))");
        b.F("E2", "=_xlfn.LAMBDA(_xlpm.a,_xlpm.b,SQRT((_xlpm.a^2+_xlpm.b^2)))(3,4)");
        b.F("E3", "=_xlfn.LET(_xlpm.f,_xlfn.LAMBDA(_xlpm.x,_xlpm.x*2),_xlpm.f(4))");
        // A parameter that a call may leave out is _xlop. where it is declared; where it is used either mark is read.
        b.F("E4", "=_xlfn.LAMBDA(_xlpm.x,_xlop.y,IF(_xlfn.ISOMITTED(_xlpm.y),\"left out\",_xlpm.x&_xlpm.y))(1)");
        b.F("E5", "=_xlfn.LAMBDA(_xlpm.x,_xlop.y,IF(_xlfn.ISOMITTED(_xlop.y),\"left out\",_xlpm.x&_xlop.y))(1,2)");
        b.F("E6", "=_xlfn.LAMBDA(_xlpm.x,_xlop.y,IF(_xlfn.ISOMITTED(_xlop.y),\"left out\",_xlpm.x&_xlop.y))(1,)");
        b.F("E7", "=_xlfn.LAMBDA(_xlpm.x,_xlpm.y,_xlpm.x)(1)");
        b.F("E8", "=_xlfn.LAMBDA(_xlpm.x,_xlop.y,_xlpm.x)()");
        b.F("E10", "=_xlfn.BYROW(A1:C2,_xleta.SUM)");
        b.F("G1", "=_xlfn.MAP(A1:C2,_xlfn.LAMBDA(_xlpm.a,IF(_xlpm.a>4,_xlpm.a*_xlpm.a,_xlpm.a)))");
        b.F("G4", "=_xlfn.REDUCE(0,A1:C2,_xleta.SUM)");
        b.F("G5", "=_xlfn.SCAN(0,A1:C1,_xlfn.LAMBDA(_xlpm.a,_xlpm.b,_xlpm.a+_xlpm.b))");
        b.F("G7", "=_xlfn.MAKEARRAY(2,2,_xlfn.LAMBDA(_xlpm.r,_xlpm.c,_xlpm.r*10+_xlpm.c))");
        b.F("K1", "=_xlfn.BYCOL(A1:C2,_xlfn.LAMBDA(_xlpm.c,_xlfn.STDEV.S(_xlpm.c)))");
        b.F("K3", "=_xlpm.z+1");
        b.F("K4", "=_xlfn.LET(_xlpm.x,1,_xlpm.y+1)");
        b.F("K5", "=_xlfn.LET(_xlpm.x,2,x*3)");
        b.F("K6", "=_xlfn.LET(_xlpm.sum,5,SUM(_xlpm.sum,1))");
        b.F("K7", "=_xlfn.LET(_xlpm.x,A1:C2,_xlpm.n,COUNT(_xlpm.x),SUM(_xlpm.x)/_xlpm.n)");
        b.F("K8", "=_xleta.NOSUCHFUNCTION");
        b.F("K9", "=_xlfn.LAMBDA(_xlpm.x,_xlop.y,_xlpm.z,1)(1,2,3)");
        b.F("K10", "=_xlpm.f(1)");
        b.F("K11", "=_xlfn.LET(_xlpm.f,_xleta.MAX,_xlpm.f(A1:C2))");
        b.F("K12", "=_xlfn.LET(_xlpm.x,5,_xlfn.LET(_xlpm.x,7,_xlpm.x)+_xlpm.x)");
        b.F("K13", "=_xlfn.LAMBDA(_xlpm.x,_xlfn.LAMBDA(_xlpm.y,_xlpm.x+_xlpm.y))(1)(2)");
        b.F("K14", "=SUM(_xlfn.MAP(A1:C1,A2:C2,_xlfn.LAMBDA(_xlpm.a,_xlpm.b,_xlpm.a*_xlpm.b)))");
        b.F("K15", "=_xlfn.LET(_xlpm.r,A1:C2,ROWS(_xlpm.r)&\"x\"&COLUMNS(_xlpm.r))");
        // A file marks its names: A:B beside the name _xlpm.a is the columns A to B.
        b.F("K16", "=_xlfn.LET(_xlpm.a,1,SUM(A:B)+_xlpm.a)");
        b.Calc();

        b.Number("E1", 6, "LET as a file writes it");
        b.Number("E2", 5, "LAMBDA as a file writes it");
        b.Number("E3", 8, "a name of LET that holds a function, called");
        b.Text("E4", "left out", "a parameter that may be left out, and the call ends before it");
        b.Text("E5", "12", "a parameter that may be left out, given");
        b.Text("E6", "left out", "a parameter that may be left out, its place empty");
        b.Error("E7", ErrorCode.Value, "a call without a parameter that has to be given");
        b.Error("E8", ErrorCode.Value, "a call without the one parameter that has to be given");
        Numbers(b, "BYROW with a function by its name (_xleta.SUM)", ("E10", 6), ("E11", 15));
        Numbers(b, "MAP as a file writes it", ("G1", 1), ("H1", 2), ("I1", 3), ("G2", 4), ("H2", 25), ("I2", 36));
        b.Number("G4", 21, "REDUCE with _xleta.SUM");
        Numbers(b, "SCAN as a file writes it", ("G5", 1), ("H5", 3), ("I5", 6));
        Numbers(b, "MAKEARRAY as a file writes it", ("G7", 11), ("H7", 12), ("G8", 21), ("H8", 22));
        double sd = Math.Sqrt(4.5);
        b.Near("K1", sd, 1e-15, "BYCOL with STDEV.S"); b.Near("L1", sd, 1e-15, "BYCOL with STDEV.S"); b.Near("M1", sd, 1e-15, "BYCOL with STDEV.S");
        b.Error("K3", ErrorCode.Name, "a marked name that nothing declares");
        b.Error("K4", ErrorCode.Name, "a marked name that this LET does not declare");
        b.Number("K5", 6, "a name declared with its mark and used without");
        b.Number("K6", 6, "a name of LET that is also a function's word");
        b.Number("K7", 3.5, "a name for a range and a name for a number");
        NotCalculated(b, "K8", "a function by a name that no function has");
        NotCalculated(b, "K9", "a parameter that has to be given after one that need not be");
        NotCalculated(b, "K10", "a call of a marked name that nothing declares");
        b.Number("K11", 6, "a name of LET that holds a worksheet function");
        b.Number("K12", 12, "a LET inside a LET, with the same name");
        b.Number("K13", 3, "a function that gives a function");
        b.Number("K14", 32, "MAP over two ranges");
        b.Text("K15", "2x3", "a name of LET that holds a range keeps its shape");
        b.Number("K16", 13, "whole columns beside a marked name of the same letter");
        foreach (string at in (string[])["E1", "E2", "E3", "E4", "E10", "G1", "G4", "G5", "G8", "K1", "K7", "K11", "K14"])
            T.True(b.Usable(at), at + ": may be used");
    }

    static void LookupLists()
    {
        // The same saved formula returns two columns on Windows and only one on Mac.
        // Both answers can be ordinary numbers, even when the disagreement is in the shape.
        foreach (var kind in new[] { FormulaKind.Ordinary, FormulaKind.Dynamic })
        foreach (int cached in new[] { 2, 3 })
        {
            var b = new Book();
            var reader = b.W.AddSheet("Read");
            b.W.AgreementCountsAsChecked = true;
            b.W.BeginLoad();
            b.Set("A1", 2).Set("B1", 40).Set("C1", 8).Set("A2", 5).Set("A3", 9);
            b.W.DefineName("V_v", "=LAMBDA(v,VLOOKUP(2,Sheet1!$A$1:$C$1,v,FALSE))");
            b.W.DefineName("H_v", "=LAMBDA(v,HLOOKUP(2,Sheet1!$A$1:$A$3,v,FALSE))");
            b.S.LoadFormula(0, 3, "=COUNTA(V_v({2,3}),1)", Value.Num(cached), true, kind: kind);
            b.S.SetFormula(1, 3, "=SUM(TAKE(H_v({2,3}),1))", kind);
            b.F("F1", "=V_v({2,3})").F("F2", "=LAMBDA(v,VLOOKUP(v,A1:C1,{2,3},FALSE))(2)")
                .F("F3", "=LET(pair,V_v({2,3}),SUM(pair))")
                .F("A1", "=IFERROR(N(Sheet1!D1),-7)", reader)
                .F("A2", "=IFERROR(N(Sheet1!G2),-7)", reader)
                .F("J1", "=V_v(2)").F("J2", "=LAMBDA(v,v+1)(3)")
                .F("J3", "=LAMBDA(v,@VLOOKUP(2,A1:C1,v,FALSE))({2,3})");
            b.W.EndLoad();
            b.W.VerifySaved();
            void Check(int price)
            {
                foreach (var at in new[] { "D1", "D2", "F1", "G1", "F2", "G2", "F3" })
                    T.True(!b.Usable(at), $"{kind} {at} cache {cached} {Book.Show(b.V(at))}");
                T.True(!b.Usable("A1", reader) && !b.Usable("A2", reader), "cross-sheet readers");
                b.Number("F1", price); b.Number("G1", 8); b.Number("F3", price + 8);
                b.Number("J1", price); b.Number("J2", 4); b.Number("J3", price);
                T.True(b.Usable("J1") && b.Usable("J2") && b.Usable("J3"), "scalar index, arithmetic and explicit intersection");
            }
            Check(40);
            b.W.ReleaseHolds(); b.Calc(); Check(40);
            b.Set("B1", 41).Calc(); Check(41);
            b.Set("B1", 40).Calc(); Check(40);
        }
    }

    static Book WithNames()
    {
        var b = new Book();
        for (int r = 1; r <= 5; r++) b.Set("A" + r, r).Set("B" + r, 10 * r);
        b.W.DefineName("Fct", "=_xlfn.LAMBDA(_xlpm.n,IF(_xlpm.n<2,1,_xlpm.n*Fct(_xlpm.n-1)))");
        b.W.DefineName("Fibo", "=LAMBDA(n,IF(n<2,n,Fibo(n-1)+Fibo(n-2)))");
        b.W.DefineName("IsEven2", "=LAMBDA(n,IF(n=0,TRUE,IsOdd2(n-1)))");
        b.W.DefineName("IsOdd2", "=LAMBDA(n,IF(n=0,FALSE,IsEven2(n-1)))");
        b.W.DefineName("SumTo", "=LAMBDA(n,IF(n<=0,0,n+SumTo(n-1)))");
        b.W.DefineName("Loop", "=LAMBDA(n,Loop(n+1))");
        b.W.DefineName("Scale", "=LAMBDA(x,x*Sheet1!$B$1)");
        b.W.DefineName("Mean", "=LAMBDA(r,SUM(r)/COUNT(r))");
        b.W.DefineName("Clip", "=_xlfn.LAMBDA(_xlpm.x,_xlop.top,IF(_xlfn.ISOMITTED(_xlpm.top),MIN(_xlpm.x,3),MIN(_xlpm.x,_xlpm.top)))");
        b.W.DefineName("Ring", "=Ring+1");
        b.W.DefineName("RingA", "=RingB+1");
        b.W.DefineName("RingB", "=RingA+1");
        b.W.DefineName("Deep1", "=1");
        for (int i = 2; i <= 40; i++) b.W.DefineName("Deep" + i, "=Deep" + (i - 1) + "+1");
        return b;
    }

    static void Names()
    {
        var b = WithNames();
        b.F("D1", "=Fct(5)"); b.F("D2", "=Fct(A3)"); b.F("D3", "=Fibo(20)"); b.F("D4", "=IsEven2(10)"); b.F("D5", "=IsEven2(7)");
        b.F("D6", "=SumTo(900)"); b.F("D7", "=SumTo(2000)"); b.F("D8", "=Loop(1)"); b.F("D9", "=Scale(A2)"); b.F("D10", "=Mean(A1:A5)");
        b.F("D11", "=Mean(B1:B5)+Mean(A1:A5)"); b.F("D12", "=Clip(A5)"); b.F("D13", "=Clip(A5,4)"); b.F("D14", "=Clip(A5,10)"); b.F("D15", "=Clip()");
        b.F("D16", "=Clip(1,2,3)"); b.F("D17", "=Ring"); b.F("D18", "=RingA"); b.F("D19", "=SUM(MAP(A1:A5,Fct))"); b.F("D20", "=Fct");
        b.F("D21", "=Deep30"); b.F("D22", "=Deep40"); b.F("D23", "=Fct(170)"); b.F("D24", "=Fct(171)");
        b.F("F1", "=MAP(A1:A3,Scale)");
        Ordinary(b, "G1", "=Fct(4)"); Ordinary(b, "G2", "=Mean(A1:A5)"); Ordinary(b, "G3", "=Scale(A3)+1"); Ordinary(b, "G4", "=SUM(MAP(A1:A5,Fct))");
        b.Calc();

        b.Number("D1", 120, "a name that is a function calling itself");
        b.Number("D2", 6, "a name that is a function, given a cell");
        b.Number("D3", 6765, "a function that calls itself twice");
        b.Logical("D4", true, "two names that call each other"); b.Logical("D5", false, "two names that call each other");
        b.Number("D6", 405450, "900 calls, one inside the other");
        NotCalculated(b, "D7", "2,000 calls, one inside the other");
        NotCalculated(b, "D8", "a function that never stops calling itself");
        b.Number("D9", 20, "a function of a name that reads a cell");
        b.Number("D10", 3, "a function of a name, given a range");
        b.Number("D11", 33, "the same function twice in one formula");
        b.Number("D12", 3, "a parameter that may be left out: left out");
        b.Number("D13", 4, "a parameter that may be left out: given");
        b.Number("D14", 5, "a parameter that may be left out: given");
        b.Error("D15", ErrorCode.Value, "a call without the parameter that has to be given");
        b.Error("D16", ErrorCode.Value, "a call with more arguments than parameters");
        b.Error("D17", ErrorCode.Circular, "a name that needs itself");
        b.Error("D18", ErrorCode.Circular, "two names that need each other");
        b.Number("D19", 153, "MAP with a name that is a function");
        b.Error("D20", ErrorCode.Calc, "a name that is a function, not called");
        b.Number("D21", 30, "names that use names, thirty deep");
        NotCalculated(b, "D22", "names that use names, forty deep");
        b.Near("D23", 7.257415615307994e306, 1e-13, "the factorial of 170, by 170 calls");
        b.Error("D24", ErrorCode.Num, "the factorial of 171 is too large for a number");
        Numbers(b, "MAP with a name that reads a cell", ("F1", 10), ("F2", 20), ("F3", 30));
        b.Number("G1", 24, "an ordinary formula calls a name that is a function");
        b.Number("G2", 3, "an ordinary formula gives such a function a range");
        b.Number("G3", 31, "an ordinary formula adds to what such a function gives");
        b.Number("G4", 153, "an ordinary formula with MAP and such a function");
        foreach (string at in (string[])["D1", "D2", "D3", "D4", "D6", "D9", "D10", "D12", "D19", "D21", "F3", "G1", "G2", "G4"])
            T.True(b.Usable(at), at + ": may be used");

        // The same on threads with small stacks, as a program that hosts the engine has (the app calls it on a
        // queue's thread, with half a megabyte): where the stack runs short the calls go on on a thread with a larger
        // one (EvalContext.Elsewhere), so a function calls itself as deep on every thread, up to
        // EvalContext.MostCalls, and beyond that the formula is not calculated: never a wrong number, never a crash.
        int[] depths = [25, 50, 100, 200, 300, 400, 500, 600, 700, 800, 900, 999];
        var found = new List<string>();
        foreach (int kilobytes in (int[])[256, 512, 1024, 2048, 4096])
        {
            int deepest = 0;
            string? wrong = null;
            var thread = new Thread(() =>
            {
                try
                {
                    var c = WithNames();
                    for (int i = 0; i < depths.Length; i++) c.F("D" + (i + 1), "=SumTo(" + depths[i] + ")");
                    c.F("E1", "=Loop(1)");
                    c.Calc();
                    for (int i = 0; i < depths.Length; i++)
                    {
                        Value v = c.V("D" + (i + 1));
                        if (v.IsNumber && v.Number == depths[i] * (depths[i] + 1) / 2) deepest = depths[i];
                        else if (v.Error != ErrorCode.Unsupported) wrong = $"SumTo({depths[i]}) gave {Book.Show(v)}";
                    }
                    if (c.V("E1").Error != ErrorCode.Unsupported) wrong = "Loop(1) gave " + Book.Show(c.V("E1"));
                }
                catch (Exception e) { wrong = e.Message; }
            }, kilobytes * 1024);
            thread.Start();
            thread.Join();
            T.True(wrong == null, $"on a thread with a stack of {kilobytes} KB every call is its sum or not calculated: {wrong}");
            T.True(deepest == 999, $"on a thread with a stack of {kilobytes} KB a function calls itself 999 deep (it reached {deepest})");
            found.Add($"{deepest} calls on {kilobytes} KB");
        }
        T.Note("A function that calls itself, on a thread with a small stack: worked out to " + string.Join(", ", found) + "; not calculated beyond 1,000.");
    }

    static void OrdinaryFormulas()
    {
        var b = new Book();
        for (int r = 1; r <= 10; r++) b.Set("A" + r, r).Set("B" + r, 10 * r);
        Ordinary(b, "D1", "=LET(x,A1:A10,SUM(x))");
        Ordinary(b, "D2", "=LET(x,5,x*2)");
        Ordinary(b, "D3", "=LET(x,A1:A10,x*2)");
        Ordinary(b, "D4", "=LAMBDA(x,x*2)(A3)");
        Ordinary(b, "D5", "=SUM(MAP(A1:A10,LAMBDA(x,x*2)))");
        Ordinary(b, "D6", "=LAMBDA(r,SUM(r))(A1:A10)");
        Ordinary(b, "D7", "=LAMBDA(x,x*2)(A1:A10)");
        Ordinary(b, "D8", "=LET(x,A1:A10,y,B1:B10,SUMPRODUCT(x,y))");
        Ordinary(b, "D9", "=LET(x,A1:A10,INDEX(x,3))");
        Ordinary(b, "D10", "=LET(n,COUNT(A1:A10),m,AVERAGE(A1:A10),m*n)");
        Ordinary(b, "E3", "=LET(x,A3,x*2)");
        Ordinary(b, "E4", "=LET(x,A1:A10,MAX(x)-MIN(x))");
        Ordinary(b, "E5", "=REDUCE(0,A1:A10,LAMBDA(a,v,a+v))");
        Ordinary(b, "E6", "=SUM(BYROW(A1:B10,LAMBDA(r,SUM(r))))");
        Ordinary(b, "E7", "=LET(x,A1:A10,SUM(x*2))");
        Ordinary(b, "E8", "=LET(x,A1:A10,SQRT(x))");
        Ordinary(b, "E9", "=IF(LET(x,A5,x>3),\"big\",\"small\")");
        Ordinary(b, "E10", "=_xlfn.LET(_xlpm.x,A1:A10,_xlpm.m,AVERAGE(_xlpm.x),SUMPRODUCT((_xlpm.x-_xlpm.m)^2)/(COUNT(_xlpm.x)-1))");
        Ordinary(b, "F1", "=LET(x,A1:A10,COUNTIF(x,\">5\"))");
        Ordinary(b, "F2", "=LAMBDA(a,b,a+b)(A2,B2)");
        Ordinary(b, "F3", "=LET(f,LAMBDA(v,v+1),f(A3)*f(B3))");
        Ordinary(b, "F4", "=LET(x,A1:A10,ROWS(x))");
        Ordinary(b, "F5", "=LET(x,A:A,SUM(x))");
        Ordinary(b, "F6", "=LET(x,A1:A10,SUMPRODUCT(x*2))");
        Ordinary(b, "F7", "=SUM(_xlfn.BYROW(A1:B10,_xleta.SUM))");
        Ordinary(b, "F8", "=SUM(_xlfn.BYCOL(A1:B10,_xleta.MAX))");
        b.Calc();

        b.Number("D1", 55, "a name for a range, summed");
        b.Number("D2", 10, "a name for a number");
        b.Number("D3", 6, "a name for a range where the formula takes one value: the cell in its own row");
        b.Number("D4", 6, "a LAMBDA given one cell");
        b.Number("D5", 110, "MAP inside SUM");
        b.Number("D6", 55, "a LAMBDA given a range that it sums");
        b.Number("D7", 14, "a LAMBDA whose body takes one value of a range: the cell in the formula's row");
        b.Number("D8", 3850, "two names for ranges");
        b.Number("D9", 3, "INDEX of a name for a range");
        b.Number("D10", 55, "names for numbers that functions gave");
        b.Number("E3", 6, "a name for one cell");
        b.Number("E4", 9, "a name for a range, read twice");
        b.Number("E5", 55, "REDUCE");
        b.Number("E6", 605, "BYROW inside SUM");
        // =SUM(A1:A10*2), not an array formula, doubles the one cell in the formula's row, and Excel reads a name of LET
        // the same way. SUMPRODUCT reads arrays in every kind of formula.
        b.Number("E7", 14, "a name for a range, doubled inside SUM");
        b.Number("F6", 110, "a name for a range, doubled inside SUMPRODUCT");
        b.Near("E8", Math.Sqrt(8), 1e-15, "a name for a range inside a function of one value");
        b.Text("E9", "big", "LET as the test of IF");
        b.Near("E10", 55.0 / 6, 1e-15, "the variance, with names as a file writes them");
        b.Number("F1", 5, "COUNTIF of a name for a range");
        b.Number("F2", 22, "a LAMBDA given two cells");
        b.Number("F3", 124, "a name of LET that holds a function, called twice");
        b.Number("F4", 10, "ROWS of a name for a range");
        b.Number("F5", 55, "a name for a whole column");
        b.Number("F7", 605, "BYROW with a function by its name, which reads the whole row in every kind of formula");
        b.Number("F8", 110, "BYCOL likewise");
        for (int r = 1; r <= 10; r++)
            foreach (string col in (string[])["D", "E", "F"])
                if (b.V(col + r).Kind != ValueKind.Empty) T.True(b.Usable(col + r), col + r + ": may be used");
    }

    static void Refused()
    {
        var b = new Book();
        for (int r = 1; r <= 5; r++) b.Set("A" + r, r);
        // What Excel does not take as a formula, and a file therefore never holds: not calculated.
        string[] notFormulas =
        [
            "=LET(x,1,x,2,x)", "=LET(TRUE,1,2)", "=LET(x,1,2,3)", "=LET(1,2,3)", "=LET(x)", "=LET()", "=LAMBDA()", "=LAMBDA(x,)", "=LAMBDA(x,x,x)", "=LAMBDA(1,2)",
            "=LAMBDA(TRUE,1)", "=LAMBDA(a.b,1)(2)", "=ISOMITTED()", "=MAP(A1:A3)", "=REDUCE(0,A1:A5)", "=LET(a1,1,a1+1)", "=LET(x,1,x)(", "=LAMBDA(x,x)(1",
            "=_xlfn.LET(_xlop.x,1,_xlop.x)", "=LAMBDA(x,x)(1)(", "=BYROW(A1:A3,)",
        ];
        // A function where a value is wanted, and a call of something that is not a function: what Excel shows has not
        // been seen, and the formula is not calculated.
        string[] notValues =
        [
            "=LAMBDA(x,x)+1", "=SUM(LAMBDA(x,x))", "=HSTACK(LAMBDA(x,x),1)", "=LET(f,LAMBDA(x,x),HSTACK(f,1))", "=LAMBDA(f,f+1)(LAMBDA(x,x))",
            "=LAMBDA(f,HSTACK(f,1))(LAMBDA(x,x))", "=IF(A1:A3>1,LAMBDA(x,x),LAMBDA(x,-x))", "=IFERROR(LAMBDA(x,x),7)", "=ISERROR(LAMBDA(x,x))",
            "=COUNT(HSTACK(1,LET(f,LAMBDA(x,x),f)))", "=MAP(A1:A3,LAMBDA(x,LAMBDA(y,y)))", "=SUM", "=LET(f,SUM,f+1)", "=LAMBDA(f,x,f(x))(SUM,LAMBDA(y,y))",
            "=LET(x,5,x(1))", "=(1+2)(3)", "=COUNT(IF(A1:A3>1,LAMBDA(x,x),2))", "=@LAMBDA(x,x)", "=LAMBDA(x,x)%", "=LET(a,A1,b,A5,SUM(a:b))", "=LET(a,A1,SUM(a:A5))",
            "=SCAN(0,A1:A3,LAMBDA(a,b,LAMBDA(x,x)))", "=MAKEARRAY(2,2,LAMBDA(r,c,SUM))", "=BYCOL(A1:A3,LAMBDA(c,LAMBDA(x,x)))", "=ISOMITTED(LAMBDA(x,x)+1)",
            "=TEXTJOIN(\",\",TRUE,LAMBDA(x,x))", "=INDEX(LAMBDA(x,x),1)", "=N(LAMBDA(x,x))", "=T(SUM)",
        ];
        int row = 1;
        foreach (string formula in notFormulas) b.F("C" + row++, formula);
        row = 1;
        foreach (string formula in notValues) b.F("E" + row++, formula);
        // As many parameters as Excel takes, and one more.
        var many = new StringBuilder("=LAMBDA(");
        var given = new StringBuilder("(");
        for (int i = 1; i <= 253; i++) { many.Append("p_").Append(i).Append(','); given.Append(i).Append(i < 253 ? "," : ")"); }
        b.F("G1", many + "p_1+p_253)" + given);
        b.F("G2", many + "p_254,p_1+p_254)" + given.ToString()[..^1] + ",254)");
        // What is an error by the rules Microsoft documents.
        b.F("G3", "=LAMBDA(x,x)"); b.F("G4", "=LAMBDA(x,x)(1,2)"); b.F("G5", "=LAMBDA(x,x)()"); b.F("G6", "=LET(f,LAMBDA(x,x),f)"); b.F("G7", "=IF(TRUE,LAMBDA(x,x))");
        b.F("G8", "=MAP(A1:A3,LAMBDA(x,A1:A2))"); b.F("G9", "=BYROW(A1:B3,LAMBDA(r,r))"); b.F("G10", "=MAKEARRAY(0,3,LAMBDA(r,c,1))"); b.F("G11", "=MAP(A1:A3,LAMBDA(x,y,x))");
        b.Calc();

        row = 1;
        foreach (string formula in notFormulas) NotCalculated(b, "C" + row++, formula);
        row = 1;
        foreach (string formula in notValues) NotCalculated(b, "E" + row++, formula);
        b.Number("G1", 254, "a LAMBDA with 253 parameters");
        NotCalculated(b, "G2", "a LAMBDA with 254 parameters");
        b.Error("G3", ErrorCode.Calc, "a LAMBDA that is not called");
        b.Error("G4", ErrorCode.Value, "too many arguments");
        b.Error("G5", ErrorCode.Value, "too few arguments");
        b.Error("G6", ErrorCode.Calc, "a LET that gives its function");
        b.Error("G7", ErrorCode.Calc, "an IF that gives a function");
        b.Error("G8", ErrorCode.Calc, "MAP with a function that gives several values");
        b.Error("G9", ErrorCode.Calc, "BYROW with a function that gives the row back");
        b.Error("G10", ErrorCode.Value, "MAKEARRAY with no rows");
        b.Error("G11", ErrorCode.Value, "MAP with a function of the wrong number of parameters");
    }

    static void ChangesAndUse()
    {
        var b = new Book();
        for (int r = 1; r <= 5; r++) b.Set("A" + r, r);
        b.Set("B1", 10);
        b.W.DefineName("Scale", "=LAMBDA(x,x*Sheet1!$B$1)");
        b.F("D1", "=LET(x,A1:A5,SUM(x))");
        b.F("D2", "=Scale(A2)");
        b.F("D3", "=SUM(MAP(A1:A5,LAMBDA(v,v*B1)))");
        // The same formula filled down: what stands in a LAMBDA is read from the cell the formula is in.
        b.F("D4", "=LAMBDA(x,x+A1)(10)");
        b.F("D5", "=LAMBDA(x,x+A2)(10)");
        b.F("D6", "=REDUCE(0,A1:A5,LAMBDA(a,v,a+v*B1))");
        b.F("E1", "=D1*2");
        b.F("D7", "=LET(t,E1,t+1)");
        b.Calc();
        Numbers(b, "at first", ("D1", 15), ("D2", 20), ("D3", 150), ("D4", 11), ("D5", 12), ("D6", 150), ("E1", 30), ("D7", 31));
        b.Set("A1", 100);
        b.Calc();
        Numbers(b, "after A1 became 100", ("D1", 114), ("D2", 20), ("D3", 1140), ("D4", 110), ("D5", 12), ("D6", 1140), ("E1", 228), ("D7", 229));
        b.Set("B1", 2);
        b.Calc();
        Numbers(b, "after B1 became 2", ("D1", 114), ("D2", 4), ("D3", 228), ("D4", 110), ("D5", 12), ("D6", 228), ("D7", 229));
        foreach (string at in (string[])["D1", "D2", "D3", "D4", "D5", "D6", "D7"]) T.True(b.Usable(at), at + ": may be used");

        // A function that is not on the checked list makes a result for viewing only, wherever in the formula it is.
        b.F("G1", "=LET(x,A1:A5,BESSELJ(1,1)+SUM(x))");
        b.F("G2", "=SUM(MAP(A1:A3,LAMBDA(v,BESSELJ(v,1))))");
        b.F("G3", "=LAMBDA(f,f(1,1))(BESSELJ)");
        b.F("G4", "=LET(f,LAMBDA(v,BESSELJ(v,1)),5)");
        // A cell for viewing only makes what is worked out from it for viewing only.
        b.F("H1", "=BESSELJ(1,1)");
        b.F("G5", "=LET(x,H1,x+1)");
        b.F("G6", "=LAMBDA(x,x+1)(H1)");
        b.F("G7", "=SUM(MAP(H1:H1,LAMBDA(v,v)))");
        // Text that only a region's rules make a number is not calculated, inside a LAMBDA as anywhere.
        b.F("G8", "=LAMBDA(x,x+\"1,5\")(1)");
        b.F("G9", "=IFERROR(LAMBDA(x,x+\"1,5\")(1),0)");
        b.F("G10", "=LET(x,\"1,5\"+1,5)");
        b.Calc();
        foreach (string at in (string[])["G1", "G2", "G3", "G5", "G6", "G7"])
            T.True(b.V(at).IsNumber && !b.Usable(at), at + " is a number for viewing only: " + Book.Show(b.V(at)));
        // A function that the formula holds and never calls leaves no mark: nothing of the result came from it.
        b.Number("G4", 5, "a LET whose function is never called");
        T.True(b.Usable("G4"), "G4: a function that is never called does not make the result for viewing only");
        NotCalculated(b, "G8", "text with a comma added to a number, inside a LAMBDA");
        NotCalculated(b, "G9", "IFERROR does not turn not calculated into its second argument");
        // A name of LET that is never read is never worked out: LET(x,1/0,5) is 5.
        b.Number("G10", 5, "a name of LET that is never read");
    }
}
