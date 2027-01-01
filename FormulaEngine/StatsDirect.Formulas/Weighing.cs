#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace StatsDirect.Formulas;

// Formulas in which the last figure of a calculated number decides.
//
// The slope of a line through whole numbers is 1 here. Excel's is 0.99999999999999989 or 1.0000000000000002, as its steps
// round. Nobody minds, until a formula makes a choice by that number: OFFSET(A1,slope,0) is the cell below A1 here and A1
// itself in Excel, and neither tells the reader that it might have been the other. So it is with every function that cuts
// a number to a whole one (OFFSET, MID, MOD, CHOOSE and some eighty more), with those that look for exactly the number
// (MATCH, VLOOKUP, RANK, FREQUENCY), and with a comparison after a difference: =IF(SUM(A1:A3)-1=0,"right","wrong") says
// "right" here for 0.7, 0.2 and 0.1, and "wrong" in Excel. The number itself is right and stays. The choice made by it is
// for viewing only, and with it all that reads it. A ROUND before the choice settles it, in Excel too.
//
// Whether a choice turns on the last figure cannot be told from one number near a whole one: it may be made long before
// the last step, after it, or in another cell. So the whole formula is worked out again with those numbers as they may be
// in Excel, and each choice in it is held against the one made at first. How far away they may lie is told for each function
// (Leeway, held against Excel's own numbers in Tests/excel-last-figures.txt and excel-more-figures.txt). The looks (EvalContext.Turn):
//
//   1       every total, and every percentile, as Excel adds it up (known to the last figure: Agg.ByExcel, AtPlace), here
//           and in all others;
//   2, 3    the answers of the functions whose last figures nobody knows a small share further away than they may lie, up
//           and down, for the functions that cut at once or look for exactly the number (Way.Cuts, Way.Takes);
//   4, 5    all of them as far away as they may lie, up, and down;
//   6       those that lie side by side taken for one, and what may be a short number (0.09) for that: so they may be in Excel;
//   7       the same for the functions of the second and the third look, by a grid on which neighbours meet;
//   8 on    some up and the others down, in as many patterns, with their opposites, as part every two of them; three numbers go
//           every way there is (HairSets).
//
// Whether something is a number or an error is a choice too, where that lies at an end of a function's range (Bordered, EndsIn):
// =IFERROR(1/(C1-1),0) hides which it was. So is the count that a distribution cuts (Counted). Choices are known by their number
// in the formula: every look has to come by as many as there were at first, or nothing is for use (Calculator.Miscounted).
//
// A comparison, INT and ROUND take a number for the whole one beside it, as in Excel, and are asked in all but the first two.
// A different cell, branch or position is a different choice even when the returned values coincide. Otherwise,
// where a choice comes out differently and the result stays the same but for its last figures, nothing has turned on it.
//
// Two calculations that are written alike and read the same move alike, others apart, since the way a number moves goes by
// the function and by what it was given (Fold): so =MATCH(MAX(E:E),E:E,0) is no question, and 27^(1/3)=81^(1/4) is one.
// Which cells hold such a number is kept with the cell (CellFlags.Slight). In a look such a cell is worked out as
// everything else is, once in each calculation for all that read it (Column.View).

/// <summary>What a function makes of a number whose last figure may be another in Excel.</summary>
internal enum Way : byte
{
    /// <summary>Its answer follows the number.</summary>
    Follows,
    /// <summary>It counts cells or tells of a reference: no figure matters.</summary>
    Counts,
    /// <summary>It makes its choice before it works out what it gives (FunctionTable.Decided): IF, CHOOSE, IFERROR and their kin.</summary>
    Chooses,
    /// <summary>It cuts the number to a whole one at once, or looks for exactly this number.</summary>
    Cuts,
    /// <summary>The same, and its answer is one of the values it was given: another one of them may lie next to it.</summary>
    Takes,
    /// <summary>It takes a number a few units of the last figure away for the same, as =, &lt; and COUNTIF do.</summary>
    Holds,
    /// <summary>The same, and its answer is a rounded number, in which no difference is one of the last figure.</summary>
    Rounds,
    /// <summary>A choice of rows by numeric tests. Two measures can differ in the last figure alone.</summary>
    Groups,
}

/// <summary>What the steps of a function in plain numbers lose beside a share of its answer.</summary>
internal enum Loss : byte
{
    Nothing,
    /// <summary>The last figure of 1, from which something near it was taken away.</summary>
    One,
    /// <summary>The last figure of the numbers it is made of.</summary>
    Data,
    /// <summary>The same; none where all numbers are the same and their mean is that number.</summary>
    Deviation,
    /// <summary>A standard deviation, a variance and a sum of squares of numbers about their mean.</summary>
    Spread, Variance, Squares,
    /// <summary>The last figure of the numbers as a share of the stretch they lie in.</summary>
    Shape,
    /// <summary>Of two lists: as wide as both, or as the first over the second.</summary>
    Product, Slope,
    /// <summary>A point on the line through both.</summary>
    Line,
    /// <summary>What a line leaves of the first list.</summary>
    Residual,
    /// <summary>A share of a probability that grows with how large the numbers are beside their standard error (FunctionTable.Beside).</summary>
    Chance,
}

/// <summary>
/// How far from the answer here Excel's own may lie: so many units of the last figure of the answer (Short: where the answer is a short number, as 0.25), and so
/// many units of the last figure of something else (Of).
/// </summary>
internal sealed record Leeway(double Own, double Short = double.MaxValue, Loss Of = Loss.Nothing, double Units = 0)
{
    public static readonly Leeway Usual = new(2);
    /// <summary>Where the answer here is 0 it is 0 in Excel; or it may be so many units of 1.</summary>
    public bool Zero;
    public double AtZero;
    public Func<Value[], double, (double Units, double Beyond)>? By;
    /// <summary>For some values the answer here is Excel's to the last figure: By then gives nothing at all.</summary>
    public bool OrNone;
}

/// <summary>At which of its arguments a function ends at 0, and at which at 1 (FunctionTable.Borders). Between: also where the first is one of those from the fourth on.</summary>
internal sealed record Border(int[] AtZero, int[]? AtOne = null)
{
    public bool Between;

    public bool Near(int at, in Value v) => v.Kind == ValueKind.Number
        && ((EvalContext.NextToNothing(v.Number) && Array.IndexOf(AtZero, at) >= 0) || (AtOne != null && Math.Abs(Math.Abs(v.Number) - 1) < 1E-9 && Array.IndexOf(AtOne, at) >= 0));

    public bool Near(Value[] values)
    {
        for (int k = 0; k < values.Length; k++)
            if (Near(k, values[k]) || (Between && k > 2 && values[k].TryNumber(out double end) && values[0].TryNumber(out double x) && Math.Abs(x - end) <= 1E-9 * Math.Max(1, Math.Abs(end)))) return true;
        return false;
    }
}

/// <summary>How large the numbers were that something is made of, and by how much the farthest of them was moved in a look.</summary>
internal readonly record struct Extent(double Size, double Moved = 0)
{
    public Extent With(in Extent other) => new(Math.Max(Size, other.Size), Math.Max(Moved, other.Moved));
}

internal static partial class FunctionTable
{
    /// <summary>
    /// Of the inexact functions (InexactNames) those whose last figure in Excel is known: totals and percentiles, worked out as Excel does
    /// beside the answer here (EvalContext.Met), and functions that came out alike in every case that was measured.
    /// </summary>
    static readonly string[] KnownInExcel =
    [
        "AVERAGE", "AVERAGEA", "AVERAGEIF", "AVERAGEIFS", "DAVERAGE", "DSUM", "MMULT", "SUM", "SUMIF", "SUMIFS", "SUMPRODUCT", "SUMSQ", "SUMX2MY2", "SUMX2PY2", "SUMXMY2",
        "PERCENTILE", "PERCENTILE.EXC", "PERCENTILE.INC", "QUARTILE", "QUARTILE.EXC", "QUARTILE.INC",
        "ACCRINT", "DEGREES", "DPRODUCT", "PRODUCT", "RADIANS", "SQRTPI", "SYD", "YEARFRAC",
    ];

    /// <summary>
    /// Functions whose answers here are the exact number, and in Excel often one beside it: COMBIN(12,6), worked out by logarithms, is 923.9999999999998 there. (None
    /// of them is on the list of InexactNames: a saved result that differs is another answer.)
    /// </summary>
    static readonly string[] WholeHere = ["COMBIN", "COMBINA", "FACT", "FACTDOUBLE", "MULTINOMIAL", "ROUNDUP", "TIME"];

    /// <summary>Functions whose answers are Excel's to the last figure for some values and not for others (Leeway.OrNone).</summary>
    static readonly string[] ExactAtTimes = ["FACT", "FACTDOUBLE", "ROUNDUP", "TIME"];

    /// <summary>
    /// How far Excel's answers may lie from those here, where that is not the usual two units of the last figure. The laws follow from the steps a function
    /// takes in plain numbers. The sizes are held against 10,600 answers of Excel for Windows and 28,000 of Excel for Mac (WeighingTests.Reached), with something to spare.
    /// </summary>
    static readonly (Leeway Leeway, string Names)[] Leeways =
    [
        // From the system's mathematics library.
        (new(1), "ACOT ATAN EXP LN LOG10"),
        (new(4), "CSCH SECH SINH"),
        (new(6), "COTH"),
        // A logarithm, a quotient or a root of something near 1: there the last figure of 1 is lost. What is 0 is 0 in Excel too.
        (new(6, Of: Loss.One, Units: 1.5) { Zero = true }, "ACOSH ACOTH ATANH ERF ERF.PRECISE FISHER FISHERINV GAMMALN GAMMALN.PRECISE GAUSS TANH"),
        (new(4, Of: Loss.One, Units: 2) { Zero = true }, "ASINH"),
        (new(64, 16, Loss.One, 2) { Zero = true }, "ERFC ERFC.PRECISE NORM.S.INV NORMSINV"),
        (new(4, Of: Loss.One, Units: 8), "MIRR RRI"),
        // Densities, tails, and the numbers that belong to them.
        (new(8, 2), "NORM.S.DIST NORMSDIST"),
        (new(32, 4), "EXPON.DIST EXPONDIST WEIBULL WEIBULL.DIST"),
        (new(128, 16), "LOGNORM.DIST LOGNORMDIST PHI T.DIST T.DIST.RT T.DIST.2T TDIST"),
        (new(512, 32), "BETA.DIST BETADIST BINOM.DIST BINOM.DIST.RANGE BINOMDIST CHIDIST CHISQ.DIST CHISQ.DIST.RT F.DIST F.DIST.RT FDIST GAMMA.DIST GAMMADIST HYPGEOM.DIST HYPGEOMDIST "
            + "NEGBINOM.DIST NEGBINOMDIST NORM.DIST NORMDIST POISSON POISSON.DIST PROB"),
        (new(128, 16), "BETA.INV BETAINV CHIINV CHISQ.INV CHISQ.INV.RT F.INV F.INV.RT FINV GAMMA.INV GAMMAINV NORM.INV NORMINV"),
        (new(256, 32), "CONFIDENCE CONFIDENCE.NORM LOGINV LOGNORM.INV"),
        (new(2048, 64) { Zero = true }, "T.INV T.INV.2T TINV"),
        (new(4096, 64), "CONFIDENCE.T"),
        (new(1 << 13, 1 << 11), "CHISQ.TEST CHITEST"),
        (new(1 << 13, 1 << 11, Loss.Chance, 4), "F.TEST FTEST T.TEST TTEST Z.TEST ZTEST"),
        // Of a list of numbers: a mean that is off by its last figure, squares that are added before the mean is taken away.
        (new(6), "GEOMEAN HARMEAN"),
        (new(2, Of: Loss.Data, Units: 4), "AMORLINC SERIESSUM TRIMMEAN"),
        (new(2, Of: Loss.Deviation, Units: 5), "AVEDEV"),
        (new(4, Of: Loss.Spread, Units: 7), "DSTDEV DSTDEVP STDEV STDEV.P STDEV.S STDEVA STDEVP STDEVPA"),
        (new(4, Of: Loss.Variance, Units: 7), "DVAR DVARP VAR VAR.P VAR.S VARA VARP VARPA"),
        (new(4, Of: Loss.Squares, Units: 20), "DEVSQ"),
        (new(2, Of: Loss.Shape, Units: 24), "KURT SKEW SKEW.P"),
        // Of two.
        (new(2, Of: Loss.One, Units: 2), "CORREL PEARSON"),
        (new(4, Of: Loss.One, Units: 4), "RSQ"),
        (new(2, Of: Loss.Product, Units: 1), "COVAR COVARIANCE.P COVARIANCE.S"),
        (new(0.7, Of: Loss.Slope, Units: 0.7), "SLOPE"),
        (new(2, Of: Loss.Line, Units: 2), "FORECAST FORECAST.LINEAR INTERCEPT TREND"),
        (new(2, Of: Loss.Residual, Units: 1.5), "STEYX"),
        (new(64), "GROWTH LOGEST"),
        (new(64), "MDETERM"),
        (new(8), "MINVERSE"),
        // Of a bond, a loan, a machine.
        (new(16), "DURATION MDURATION ODDFPRICE ODDLPRICE PRICE PRICEMAT VDB"),
        (new(64), "DB DISC INTRATE YIELDDISC"),
        (new(4), "FVSCHEDULE IMABS IMARGUMENT"),
        (new(12), "COMBIN COMBINA DDB"),
        (new(32), "MULTINOMIAL"),
        (new(128), "TBILLEQ"),
        (new(4096), "YIELDMAT"),
        (new(64, Of: Loss.Data, Units: 64), "NPV XNPV"),
        // A rate that Excel finds by stepping towards it, and leaves as much as 5E-8 from where it is. IRR goes to the end but for a rate of 0.
        (new(1 << 29, 1 << 29, Loss.One, 1 << 29), "ODDFYIELD RATE XIRR YIELD"),
        (new(8) { AtZero = 1 << 15 }, "IRR"),
    ];

    /// <summary>
    /// The same where it hangs on what the function is given. A payment, a value or a number of payments loses the more figures the smaller the rate is
    /// (1 + rate, and then less 1), and is a rest of larger numbers where a loan is paid off. Gives the units of the answer, and what is lost beside them.
    /// </summary>
    static readonly (string Names, Func<Value[], double, (double Units, double Beyond)> By)[] LeewaysByValues =
    [
        ("FV", (v, x) =>
        {
            double units = Lost(v, 1), growth = Growth(v), rate = Math.Abs(At(v, 0)), periods = Math.Abs(At(v, 1));
            // A growth below the smallest double is 0 in Excel, and all that it was multiplied by is gone.
            return (Share(x), units * EvalContext.Unit(Math.Abs(At(v, 3)) * growth + Math.Abs(At(v, 2)) * (rate == 0 ? periods : Math.Abs(growth - 1) / rate)) + Math.Abs(At(v, 3)) * double.Epsilon);
        }),
        ("PV", (v, x) =>
        {
            double units = Lost(v, 1), growth = Math.Max(Growth(v), double.Epsilon), rate = Math.Abs(At(v, 0)), periods = Math.Abs(At(v, 1));
            return (Share(x), units * EvalContext.Unit(Math.Abs(At(v, 3)) / growth + Math.Abs(At(v, 2)) * (rate == 0 ? periods : Math.Abs(1 - 1 / growth) / rate)));
        }),
        ("PMT", (v, x) =>
        {
            double units = Lost(v, 1), growth = Growth(v), rate = Math.Abs(At(v, 0)), periods = Math.Abs(At(v, 1));
            return (Share(x), units * EvalContext.Unit((Math.Abs(At(v, 2)) * growth + Math.Abs(At(v, 3))) / (rate == 0 ? periods : Math.Abs(growth - 1) / rate)));
        }),
        ("CUMIPMT CUMPRINC", (v, _) => (3 * Lost(v, 1), 0)),
        ("IPMT PPMT", (v, _) => (Lost(v, 2), 0)),
        // The nearer the payment is to the interest alone, the less is left of it: the growth over all the periods says how near.
        ("NPER", (v, x) => (Lost(v, -1), At(v, 0) is var rate && rate > 0 ? 2 * EvalContext.Unit(1) * Math.Min(1E15, Math.Pow(1 + rate, Math.Abs(x))) / Math.Log(1 + rate) : 0)),
        ("PDURATION", (v, _) => (Lost(v, -1) + 2 * (Logarithm(At(v, 1)) + Logarithm(At(v, 2))) / Math.Max(Logarithm(At(v, 2) / At(v, 1)), 1E-300), 0)),
        ("EFFECT NOMINAL", (v, _) => (4, 2 * Math.Abs(At(v, 1)) * EvalContext.Unit(1))),
        ("NORM.INV NORMINV", (v, _) => (128, 4 * EvalContext.Unit(Math.Max(Math.Abs(At(v, 1)), Math.Abs(At(v, 2)))))),
        // Excel takes a number of quarter turns away that is right to 66 binary places: next to a whole number of them that is what remains.
        ("COS SIN", (v, _) => (1, 1.5 * Turned(v))),
        // The square of the argument taken from 1: of what is left the last figure of 1 is lost, and more of its root the smaller that is.
        ("ACOS", (v, x) => (2, EvalContext.Unit(1) * (1.5 + (At(v, 0) < 0 ? 0.9 / Math.Max(Math.Sin(x), 1E-8) : 0)))),
        ("ASIN", (_, x) => (2, 0.9 * EvalContext.Unit(1) / Math.Max(Math.Cos(x), 1E-8))),
        ("ACOSH", (_, x) => (4, x == 0 ? 0 : EvalContext.Unit(1) / x)),
        ("CONVERT", (v, _) => OfTemperature(v)),
        ("COT CSC SEC TAN", (v, x) => (6, 1.5 * Turned(v) * (1 + x * x))),
        ("GAMMA", (v, _) => (8 + 8 * Math.Abs(At(v, 0)), 0)),
        ("FACT FACTDOUBLE", (_, answer) => (answer < 9007199254740992 ? 0 : 8, 0)),
        // To places behind the point Excel for Mac is a unit off now and then: ROUNDUP(-80.125,2) is -80.13000000000001 there.
        ("ROUNDUP", (v, _) => (At(v, 1) >= 1 ? 2 : 0, 0)),
        ("TIME", (v, _) => (At(v, 0) is >= 0 and < 24 && At(v, 1) is >= 0 and < 60 && At(v, 2) is >= 0 and < 60 ? 0 : 12, 0)),
    ];

    /// <summary>A temperature is counted from another zero: what is lost is a share of the last figure of that, or of the number of degrees Fahrenheit that was given.</summary>
    static (double Units, double Beyond) OfTemperature(Value[] v)
    {
        string from = Of(1), to = Of(2);
        return from is "K" or "kel" or "Rank" || to is "K" or "kel" or "Rank" ? (3, 0.75 * EvalContext.Unit(273.15))
            : from is "F" or "fah" ? (3, 0.4 * EvalContext.Unit(At(v, 0))) : to is "F" or "fah" ? (3, 0.6 * EvalContext.Unit(32)) : (8, 0);

        string Of(int i) => i < v.Length && v[i].IsText ? v[i].Text : "";
    }

    static double Turned(Value[] v) => Math.Abs(At(v, 0)) * (1.0 / (1L << 33) / (1L << 32));
    static double At(Value[] v, int i) => i >= 0 && i < v.Length && v[i].TryNumber(out double x) ? x : 0;
    /// <summary>The units that a power loses the further it is from 1.</summary>
    static double Share(double x) => 4 + (x == 0 ? 0 : 2 * Logarithm(x));
    static double Logarithm(double x) => Math.Abs(Math.Log(Math.Abs(x)));
    static double Growth(Value[] v) => Math.Pow(1 + At(v, 0), At(v, 1)) is var g && double.IsFinite(g) ? g : 1;
    /// <summary>The units lost by a rate, the first argument, over the periods that stand at that place.</summary>
    static double Lost(Value[] v, int periods) => 8 + Math.Abs(At(v, periods)) + (At(v, 0) is var rate && rate != 0 ? 2 / Math.Abs(rate) : 0);

    static readonly (Way Way, string Names)[] Ways =
    [
        (Way.Counts, "AREAS COLUMN COLUMNS COUNT COUNTA COUNTBLANK FORMULATEXT ISFORMULA ISREF ROW ROWS SHEET SHEETS TYPE"),
        (Way.Chooses, "CHOOSE IF IFERROR IFNA IFS SWITCH"),
        (Way.Cuts, "ACCRINT ACCRINTM AGGREGATE AMORDEGRC AMORLINC BASE BESSELI BESSELJ BESSELK BESSELY BIN2DEC BIN2HEX BIN2OCT BINOM.DIST BINOM.DIST.RANGE BINOM.INV "
            + "BINOMDIST BITAND BITLSHIFT BITOR BITRSHIFT BITXOR CHIDIST CHIINV CHISQ.DIST CHISQ.DIST.RT CHISQ.INV CHISQ.INV.RT COMBIN COMBINA "
            + "CONFIDENCE CONFIDENCE.NORM CONFIDENCE.T COUPDAYBS COUPDAYS COUPDAYSNC COUPNCD COUPNUM COUPPCD CRITBINOM CUMIPMT CUMPRINC DATEDIF DAYS DB DEC2BIN "
            + "DEC2HEX DEC2OCT DECIMAL DELTA DISC DOLLARDE DOLLARFR DURATION EDATE EFFECT EOMONTH EVEN F.DIST F.DIST.RT F.INV F.INV.RT FACTDOUBLE FDIST FINV "
            + "FREQUENCY GCD GESTEP GROUPBY HEX2BIN HEX2DEC HEX2OCT HYPGEOM.DIST HYPGEOMDIST INTRATE IPMT ISPMT LARGE LCM MAKEARRAY MATCH "
            + "MDURATION MID MIDB MOD MULTINOMIAL MUNIT NEGBINOM.DIST NEGBINOMDIST NETWORKDAYS NETWORKDAYS.INTL NOMINAL OCT2BIN OCT2DEC OCT2HEX "
            + "ODD ODDFPRICE ODDFYIELD ODDLPRICE ODDLYIELD PERCENTRANK PERCENTRANK.EXC PERCENTRANK.INC PERMUT PERMUTATIONA PIVOTBY POISSON POISSON.DIST PPMT PRICE "
            + "PRICEDISC PRICEMAT PROB QUARTILE QUARTILE.EXC QUARTILE.INC QUOTIENT RANK RANK.AVG RANK.EQ RECEIVED REPT ROMAN SIGN SMALL SYD T.DIST T.DIST.2T "
            + "T.DIST.RT T.INV T.INV.2T T.TEST TBILLEQ TBILLPRICE TBILLYIELD TDIST TINV TRIMMEAN TTEST VDB WORKDAY WORKDAY.INTL "
            + "XIRR XMATCH XNPV YEARFRAC YIELD YIELDDISC YIELDMAT"),
        (Way.Takes, "CHOOSECOLS CHOOSEROWS DROP EXPAND HLOOKUP INDIRECT LOOKUP MODE MODE.MULT MODE.SNGL OFFSET SORT SORTBY TAKE TOCOL TOROW TRIMRANGE UNIQUE VLOOKUP WRAPCOLS WRAPROWS XLOOKUP"),
        (Way.Holds, "ADDRESS AND AVERAGEIF AVERAGEIFS CHAR COUNTIF COUNTIFS DATE DAVERAGE DAY DAYS360 DCOUNT DCOUNTA DDB DGET DMAX DMIN DOLLAR DPRODUCT DSTDEV DSTDEVP DSUM DVAR "
            + "DVARP ERROR.TYPE EXACT FACT FILTER FIND FINDB FIXED HOUR ISBLANK ISERR ISERROR ISEVEN ISLOGICAL ISNA ISNONTEXT ISNUMBER ISODD ISOWEEKNUM ISTEXT LEFT LEFTB "
            + "LEN LENB MAXIFS MINIFS MINUTE MONTH NOT OR REPLACE REPLACEB RIGHT RIGHTB SEARCH SEARCHB SECOND SEQUENCE SUBSTITUTE SUMIF SUMIFS TEXTAFTER TEXTBEFORE TIME UNICHAR "
            + "WEEKDAY WEEKNUM XOR YEAR"),
        (Way.Rounds, "CEILING CEILING.MATH CEILING.PRECISE FLOOR FLOOR.MATH FLOOR.PRECISE INT ISO.CEILING MROUND ROUND ROUNDDOWN ROUNDUP TRUNC"),
    ];

    /// <summary>
    /// Functions of single values that have no answer beyond 0 or beyond 1 (-1 too) for some of their arguments, which are counted from 0: there Excel may have an error
    /// where a number is here, or the other way round (EvalContext.Bordered).
    /// </summary>
    static readonly (Border Border, string Names)[] Borders =
    [
        (new([0]), "COT COTH CSC CSCH GAMMALN GAMMALN.PRECISE LN LOG10 SQRT SQRTPI"),
        (new([], [0]), "ACOS ACOSH ACOTH ASIN ATANH FISHER"),
        (new([0, 1]), "ATAN2 EXPON.DIST EXPONDIST RRI"),
        (new([0, 1], [1]), "LOG"),
        (new([0], [0]), "GAMMA NORM.S.INV NORMSINV"),
        (new([1]), "PMT"),
        (new([2]), "NORM.DIST NORMDIST SLN STANDARDIZE"),
        (new([0, 2]), "LOGNORM.DIST LOGNORMDIST"),
        (new([0, 2], [0]), "LOGINV LOGNORM.INV NORM.INV NORMINV"),
        (new([0, 1, 2]), "GAMMA.DIST GAMMADIST PDURATION WEIBULL WEIBULL.DIST"),
        (new([0, 1, 2], [0]) { Between = true }, "BETA.DIST BETADIST"),
        (new([0, 1, 2], [0]), "BETA.INV BETAINV GAMMA.INV GAMMAINV"),
    ];

    static void MarkWays()
    {
        foreach (var (border, names) in Borders)
            foreach (string name in names.Split(' ')) table[name].Border = border;
        foreach (var (way, names) in Ways)
            foreach (string name in names.Split(' ')) table[name].Way = way;
        foreach (string name in InexactNames)
        {
            var def = table[name];
            def.Hair = Array.IndexOf(KnownInExcel, name) < 0;
            def.HairOfEach = def.Hair && IsOfSingleValues(def);
        }
        foreach (string name in WholeHere)
        {
            table[name].Hair = true;
            table[name].HairOfEach = IsOfSingleValues(table[name]);
        }
        foreach (var (leeway, names) in Leeways)
            foreach (string name in names.Split(' ')) table[name].Leeway = leeway;
        foreach (var (names, by) in LeewaysByValues)
            foreach (string name in names.Split(' ')) table[name].Leeway = table[name].Leeway with { By = by, OrNone = Array.IndexOf(ExactAtTimes, name) >= 0 };
    }

    /// <summary>For the tests: what each function makes of such a number, and whether its own answer is one.</summary>
    internal static IEnumerable<(string Name, Way Way, bool Hair)> WayOfEach()
    {
        foreach (var (name, def) in table) yield return (name, def.Way, def.Hair);
    }

    /// <summary>
    /// The test of an IF or IFS as the yes or no that it is, held against the one made at first; of a number whether it is above 0, 0 or below (see
    /// EvalContext.Equal). What is neither stays as it is.
    /// </summary>
    static Value Decided(EvalContext ctx, in Value test)
    {
        static Value YesOrNo(Value t) => t.Kind == ValueKind.Number ? Value.Num(Math.Sign(t.Number)) : t;
        if (!ctx.Weighs(ctx.Slight, 1) || ctx.Blocked) return test;
        // A list of truth values is already its own decision.
        if (test.Kind == ValueKind.Array && test.AsArray is { Count: >= 64, OfCells: false, Hairs: null } mask &&
            !mask.Kinds.AsSpan().ContainsAnyExcept((byte)ValueKind.Boolean))
        {
            ctx.Holding.Take(9L * mask.Count);
            return ctx.Chose(test, Way.Holds);
        }
        return ctx.Chose(test.Kind < ValueKind.Range ? YesOrNo(test) : ctx.Map(test, YesOrNo), Way.Holds);
    }

    /// <summary>The place that CHOOSE is given, cut to a whole number, held against the one at first.</summary>
    static Value PlaceDecided(EvalContext ctx, in Value place)
    {
        static Value Cut(Value x) => x.Kind == ValueKind.Number ? Value.Num(Math.Truncate(x.Number)) : x;
        if (!ctx.Weighs(ctx.Slight, 2) || ctx.Blocked) return place;
        return ctx.Chose(place.Kind < ValueKind.Range ? Cut(place) : ctx.Map(place, Cut), Way.Cuts);
    }

    /// <summary>Whether SWITCH has found what it looks for. Values of one kind match where = holds (0.1+0.2 matches 0.3).</summary>
    static bool Matches(EvalContext ctx, in Value a, in Value b)
    {
        if (a.Kind != b.Kind) return false;
        if (!ctx.Weighs(ctx.Slight, 3) || ctx.Blocked) return Value.EqualOp(a, b);
        return EvalContext.IsEqual(ctx.Chose(EvalContext.OrderOf(a, ctx.AsFirst(a, b)), Way.Holds));
    }

    /// <summary>One decision between yes and no.</summary>
    static bool Decided(EvalContext ctx, bool yes) => !ctx.Weighs(ctx.Slight, 3) || ctx.Blocked ? yes : ctx.Chose(Value.Bool(yes), Way.Holds).Number != 0;
}

internal sealed partial class EvalContext
{
    /// <summary>The looks: see the head of this file. 0 is the calculation itself.</summary>
    public const int Totals = 1, CoarseUp = 2, CoarseDown = 3, FarUp = 4, FarDown = 5, Together = 6, Beside = 7, Parted = 8;
    /// <summary>The most patterns in which numbers are moved apart, and how many there are for a formula with more than eight such numbers behind it.</summary>
    // Totals uses Excel's extended intermediate products on Windows.
    // If a product differs, also replay the plain binary64 products of
    // Excel for Mac, with the same row order and no perturbations.
    public const int MostPatterns = 20, PatternsOfMany = 6, DirectProducts = Parted + 2 * MostPatterns, LastLook = DirectProducts;

    /// <summary>
    /// A number was met whose last figure may be another in Excel. Whoever makes a choice asks for it by what it was given alone: it is cleared before
    /// the arguments are worked out, and what was met before them is added afterwards (Settled).
    /// </summary>
    public bool Slight { get => slight; set { slight = value; if (value) Raw++; } }
    bool slight;
    /// <summary>The function being worked out has made such a number itself. No choice of its own rests on that one (FuncNode.As).</summary>
    public bool OfItsOwn { get => own; set { own = value; if (value) Raw++; } }
    bool own;
    /// <summary>What had been met before counts again beside what is met now. It is nothing new (Raw).</summary>
    public void Again(bool slightBefore) => slight |= slightBefore;
    public void AgainOfItsOwn(bool ownBefore) => own = ownBefore;
    /// <summary>
    /// One answer is worked out that is kept for others who ask the same (RangeCache.KeepTested): what is noted of it is not to hold what was noted of the
    /// answers before it, where a function gives a whole list of them.
    /// </summary>
    public (bool Own, Extent Around) ByItself()
    {
        var before = (own, Around);
        (own, Around) = (false, default);
        return before;
    }
    public void Rejoin(in (bool Own, Extent Around) before) => (own, Around) = (own || before.Own, before.Around.With(Around));
    /// <summary>
    /// How often such a number was met or made while the formula was first worked out, but for those of which nothing is left than how a comparison came out
    /// (Ordered). While it is 0, all that the formula has made so far is the same in every look in which those comparisons come out the same.
    /// </summary>
    public int Raw;
    /// <summary>Every choice noted is such a comparison, or was made while Raw was 0: the looks need no more than to ask how the comparisons come out (SameOrders).</summary>
    public bool OnlyOrders;

    /// <summary>One side of a comparison: the cells that are read there, or a value that is the same in every look.</summary>
    readonly record struct Side(RangeArea Cells, Value Same)
    {
        public bool IsRange => Cells.Sheet != null && !Cells.IsSingleCell;
    }
    /// <summary>A comparison that was noted, and how it came out: of a column with a number by Key, of two single values as it was noted.</summary>
    readonly record struct Order(char Op, Side Left, Side Right, ulong Key, Value Result);
    List<Order> orders = [], ordersAside = [];
    bool onlyAside;
    const int MostOrders = 1000;
    /// <summary>Which look this is.</summary>
    public int Turn;
    /// <summary>The formula is being looked at again: nothing of that goes on the workbook's lists (Decline, Calculator.Work).</summary>
    public bool Weighing;
    DateTime moment;
    /// <summary>The time of the calculation: one for all of it, so that TODAY and NOW are the same however often a formula is worked out.</summary>
    public DateTime Moment { get => moment == default ? DateTime.Now : moment; set => moment = value; }
    /// <summary>In the first look: the numbers met of which nobody knows the last figure in Excel (HairSets).</summary>
    public ulong Hairs;
    /// <summary>In a look: how far such a number may lie away, as a share of itself, the most of all that were met: 2 to this power units of the last figure of 1.</summary>
    public int Level;
    const int MostLevel = 40;
    /// <summary>In a coarse look a number is moved by as much as this share of it, and four times as far as it may lie away.</summary>
    const double CoarseShare = 1E-12;
    double Moved => (Turn is CoarseUp or CoarseDown ? MovedCoarsely : MovedByLevel)[Level];
    static readonly double[] MovedByLevel = [.. Enumerable.Range(0, MostLevel + 1).Select(n => Math.ScaleB(1, n - 52))];
    static readonly double[] MovedCoarsely = Array.ConvertAll(MovedByLevel, share => 4 * share + CoarseShare);
    /// <summary>In a look: how often such a number has been met so far.</summary>
    public int Loose;
    /// <summary>
    /// In a look: a choice came out otherwise than at first; and the choices are held against the first ones at all. (That is so in the
    /// formula itself. In a cell that it reads the choices have been looked at with that cell's own formula, and only the coarse looks need its first ones.)
    /// </summary>
    public bool Apart, Comparing;
    /// <summary>In a look: of two numbers the other one is the larger. They may be equal in Excel.</summary>
    public bool Crossed;
    /// <summary>A different choice selected, or could have selected, a different observation.</summary>
    public bool SelectionInDoubt;
    /// <summary>The argument of the current @. Only a direct reference is narrowed to its intersection.</summary>
    public Node? UnderAt;
    /// <summary>In a look: the numbers that were added, or that a remainder was taken of. Beside them, next to nothing is nothing.</summary>
    public Extent Around;

    /// <summary>One choice made while the formula was first worked out: its number among all the choices, and who made it.</summary>
    readonly record struct Made(int At, ulong By, Value Result, int[]? Positions);
    List<Made> made = [], aside = [];
    int choices, next;
    ulong by;
    /// <summary>Of the choices noted there is one that cuts a number at once or looks for exactly it.</summary>
    bool cuts, cutsAside;

    public bool CheckDifference, ProductDiffers, ProductSubtracted, Residual;
    public double ResidualSize;

    // A formula may scale and consume a product in the same cell.
    // Compare whole numbers before INT or an equality test can hide
    // their parity. One choice covers the entire broadcast result.
    public Value ScaledValue(in Value value, char op)
    {
        // A helper only reveals the alternate product when replayed.
        // Start tracking one decimal place before the 15-digit boundary
        // so that halving an integer for a parity test is covered too.
        if (Weighs((ProductDiffers || Slight) && HasInteger(value, ProductDiffers ? 0 : 1E14), op) && !Blocked)
            Chose(value, Way.Holds);
        return value;
    }

    public static bool HasInteger(in Value v, double minimum = 0)
    {
        if (v.Kind != ValueKind.Array) return Integer(v, minimum);
        // A scaled total can appear anywhere in a spill. Only replay
        // when a whole number is present, as for a scalar result.
        ArrayValue a = v.AsArray;
        for (int k = 0; k < a.Count; k++)
            if (a.Kinds[k] == (byte)ValueKind.Number && Integer(a.Get(k), minimum)) return true;
        return false;

        static bool Integer(in Value cell, double min) => cell.IsNumber && Math.Abs(cell.Number) >= min &&
            Math.Abs(cell.Number) < 9007199254740992 &&
            cell.Number == Math.Truncate(cell.Number);
    }

    // A product made after centring the data cannot be responsible
    // for rounding in the earlier subtraction of their mean.
    public void NoteDifference()
    {
        CheckDifference = true;
        ProductSubtracted |= ProductDiffers;
    }
    public bool AnyChoice => made.Count != 0;
    public bool AnyCut => cuts;

    /// <summary>A choice made at first was not met at all in this look, so that the formula went another way.</summary>
    public bool Unmet => Comparing && next < made.Count;
    /// <summary>How many choices the formula has come to so far, noted or not. As long as none comes out otherwise there are as many in every look.</summary>
    public int Choices => choices;

    /// <summary>The choices of a cell that the formula reads are noted apart from the formula's own.</summary>
    public void Exchange() => (made, aside, cuts, cutsAside, orders, ordersAside, OnlyOrders, onlyAside) = (aside, made, cutsAside, cuts, ordersAside, orders, onlyAside, OnlyOrders);

    void BeginWeighing()
    {
        ResidualSize = 0;
        Residual = ProductSubtracted = ProductDiffers = CheckDifference = slight = own = Apart = Crossed = SelectionInDoubt = EachMoved = folding = false;
        UnderAt = null;
        Raw = 0;
        Hairs = 0;
        Level = Loose = choices = next = 0;
        LastShift = default;
        read = default;
        Around = default;
        Scale = 0;
        Terms = 0;
        Key = 0;
        counts = 0;
        if (Turn != 0) return;
        FirstFilter = null;
        FirstSum = null;
        made.Clear();
        orders.Clear();
        OnlyOrders = true;
        cuts = false;
    }

    /// <summary>
    /// Counts a choice, and says whether it is to be noted or held against the one noted (Chose). At first that is a choice which rests
    /// on a slight number. Every other one is given the same in every look, and comes out the same. <paramref name="by"/>: who makes it.
    /// </summary>
    public bool Weighs(bool slight, ulong by)
    {
        this.by = by;
        int at = choices++;
        return Turn == 0 ? slight : Comparing && next < made.Count && made[next].At == at;
    }

    /// <summary>Notes a choice; in a look, holds it against the one noted. Gives what is to be used.</summary>
    public Value Chose(in Value result, Way way, int[]? positions = null)
    {
        if (Turn == 0)
        {
            made.Add(new Made(choices - 1, by, result, positions));
            if (way is Way.Cuts or Way.Takes) cuts = true;
            if (Raw != 0) OnlyOrders = false;
            return result;
        }
        var first = made[next++];
        // Another one in its place: the formula has gone another way.
        if (first.By == by)
        {
            if (Alike(first.Result, result, way) &&
                (ReferenceEquals(first.Positions, positions) || first.Positions.AsSpan().SequenceEqual(positions))) return result;
            // So small a share away as the coarse looks go, no comparison and no ROUND says anything: there the first answer stands.
            if (Turn is CoarseUp or CoarseDown && way is not (Way.Cuts or Way.Takes)) return first.Result;
        }
        Apart = true;
        Comparing = false;
        // From this point the choices can no longer be paired. If this or a later choice
        // selected a source, close (even equal) answers cannot establish that the same
        // observation was used. Check now, before returning to the reading cell's choices.
        // A changed comparison mask can change the selected observations even when the
        // aggregate stays the same. For example, in a product of two masks each may be
        // false in turn, though a change of both together would include another row.
        if (Mask(first))
            for (int i = 0; i < made.Count; i++)
                if (i != next - 1 && Mask(made[i])) { SelectionInDoubt = true; break; }
        SelectionInDoubt |= Selects(by);
        for (int i = next - 1; !SelectionInDoubt && i < made.Count; i++)
            SelectionInDoubt = Selects(made[i].By);
        // Below in one look and above in another: what the formula gives where the two are equal no look has shown.
        Crossed |= first.By == by && IsOrder(by) && Passed(first.Result, result);
        return result;
    }

    // 1, 2, 3 and 5 identify branch tests, CHOOSE, SWITCH and INDEX respectively. Other selectors
    // record the actual address or positions before reading any values. The arrays belong to the
    // selector and are complete at this point, so they need no copy.
    const ulong ByAddress = 8, ByPosition = 9, ByRows = 10, ByColumns = 11, ByGroup = 12;

    public void Selected(FuncNode call, in RangeArea area, Use use)
    {
        if (!Weighs(Slight, ByAddress) || Blocked) return;
        // An explicit @ on this reference, or a single-cell read, selects only the crossing cell.
        RangeArea used = area;
        if (use == Use.One || UnderAt == call)
        {
            if (!Crossing(area, out used)) { Chose(Value.Err(ErrorCode.Value), Way.Takes); return; }
        }
        Chose(Value.Range(new RangeRef(used)), Way.Takes);
    }

    // A repeated comparison may be the mask in SUMPRODUCT or SUM(IF(...)).
    // Even when none of the sampled shifts changes the total, independent
    // members of a tie at the threshold can select different observations.
    public void CheckBoundary(in RangeArea area, double x)
    {
        if (area.IsSingleCell || area.Rows == 0 || area.Cols == 0) return;
        for (int c = area.Col0; c <= area.Col1; c++)
        {
            var column = area.Sheet.ColOrNull(c);
            if (column == null || column.SlightCount == 0 || !column.AnySlight(area.Row0, area.Row1)) continue;
            if (Cache.Get(area).MaySeparate(x, ShiftRadius(x)))
            {
                Apart = SelectionInDoubt = true;
                Comparing = false;
            }
            break;
        }
    }

    // For a conditional sum or mean compare the selected observations,
    // not the rounding of the sum. A cached answer carries the same key.
    public (ulong Key, long Count)? Members;

    // A changed cohort can give an almost identical answer whose difference is amplified afterwards.
    // Keep the usual leeway when only the measurements may move, with all tests fixed.
    public Value GroupAnswer(bool testMayMove, Value answer)
    {
        if (Weighs(testMayMove, ByGroup) && !Blocked)
        {
            if (Members is { } rows)
                Chose(Value.Num(rows.Count), Way.Groups, [unchecked((int)rows.Key), unchecked((int)(rows.Key >> 32))]);
            else
                Chose(answer, Way.Groups);
        }
        return answer;
    }

    public void Selected(int position)
    {
        if (Weighs(Slight, ByPosition) && !Blocked) Chose(Value.Num(position), Way.Takes);
    }

    public void Selected(int[] positions, bool columns, Way way = Way.Takes)
    {
        if (Weighs(Slight, columns ? ByColumns : ByRows) && !Blocked) Chose(Value.Empty, way, positions);
    }

    static bool Mask(in Made entry) => entry.Result.Kind == ValueKind.Array && entry.By is '=' or 'N' or 'L' or 'G' or '<' or '>';

    static bool Selects(ulong by) => by is 1 or 2 or 3 or 5 or ByAddress or ByPosition or ByRows or ByColumns or ByGroup;

    /// <summary>Whether the choices of this maker say which of two numbers is the larger (OrderOf).</summary>
    static bool IsOrder(ulong by) => by is '=' or 'N' or 1 or 3 or 4;

    static bool Passed(in Value a, in Value b)
    {
        if (a.Kind == ValueKind.Number && b.Kind == ValueKind.Number) return a.Number * b.Number < 0;
        if (a.Kind != ValueKind.Array || b.Kind != ValueKind.Array) return false;
        ArrayValue x = a.AsArray, y = b.AsArray;
        for (int k = 0; k < Math.Min(x.Count, y.Count); k++)
            if (x.Kinds[k] == (byte)ValueKind.Number && y.Kinds[k] == (byte)ValueKind.Number && x.Numbers[k] * y.Numbers[k] < 0) return true;
        return false;
    }

    /// <summary>What a function or a comparison has made of what it was given, held against the first time; and what was met before it (Slight, Around).</summary>
    public Value Settled(Value result, Way way, ulong by, bool slight, Extent around)
    {
        if (Weighs(Slight, by) && !Blocked) result = Chose(result, way);
        Again(slight);
        Around = Around.With(around);
        return result;
    }

    /// <summary>
    /// The same for = and &lt;&gt;. What is held against the first time is which of the two is the larger. Where that is another one in some look, they may
    /// be equal in Excel, though they are in none of the looks.
    /// </summary>
    public Value Equal(char op, in Value l, in Value r, Value result, bool slight)
    {
        if (Weighs(Slight, op) && !Blocked)
        {
            bool single = l.Kind < ValueKind.Range && r.Kind < ValueKind.Range, equal = op == '=';
            Value order = Chose(single ? OrderOf(l, r) : Broadcast('?', l, r), Way.Holds);
            result = single ? Told(order) : Map(order, Told);
            Value Told(Value x) => x.IsError ? x : Value.Bool(IsEqual(x) == equal);
        }
        Again(slight);
        return result;
    }

    /// <summary>What stands before a comparison: how many choices were noted, and Raw and OnlyOrders.</summary>
    public (int Made, int Raw, bool Only) Before => (made.Count, Raw, OnlyOrders);

    /// <summary>
    /// A comparison has been made while the formula was first worked out. Where it was noted and lies between a column and one number, or between two single
    /// values, of cells or the same in every look, all that is left of what it read is how it came out. <paramref name="leftSame"/>, <paramref name="rightSame"/>:
    /// no number whose last figure may be another in Excel was met on that side.
    /// </summary>
    public void Ordered(char op, Node left, in Value l, bool leftSame, Node right, in Value r, bool rightSame, in (int Made, int Raw, bool Only) before)
    {
        if (made.Count != before.Made + 1 || Blocked || Looking || Theirs || orders.Count >= MostOrders || !Of(left, l, leftSame, out Side a) || !Of(right, r, rightSame, out Side b)) return;
        ulong key = 0;
        if (a.IsRange || b.IsRange)
        {
            if (a.IsRange == b.IsRange || (a.IsRange ? r : l).Kind != ValueKind.Number) return;
            if (Cache.Get(a.IsRange ? a.Cells : b.Cells) is { } column && (column.GoThrough || (key = OrderKey(op, a, l, b, r)) == 0)) return;
        }
        orders.Add(new Order(op, a, b, key, key != 0 ? default : made[^1].Result));
        (Raw, OnlyOrders) = (before.Raw, before.Only);

        bool Of(Node node, in Value v, bool same, out Side side)
        {
            side = default;
            if (v.Kind == ValueKind.Range)
            {
                var area = v.AsRange.Area;
                if (area.Cols != 1 || area.Rows < RangeCache.KeepFrom || area.IsSingleCell) return false;
                side = new(area, default);
                return true;
            }
            if (v.Kind > ValueKind.Range) return false;
            if (same) { side = new(default, v); return true; }
            if (node is not CellRefNode || !node.TryArea(this, out var cell)) return false;
            side = new(cell, default);
            return true;
        }
    }

    /// <summary>
    /// How a comparison between a column and a number comes out, as one number: which rows hold the numbers below the one, and which those equal to it. All other
    /// cells compare with every number as with this one, but the empty ones, which count as 0. 0 where the column holds an error.
    /// </summary>
    ulong OrderKey(char op, in Side a, in Value l, in Side b, in Value r)
    {
        if (b.IsRange) return OrderKey(op switch { '<' => '>', '>' => '<', 'L' => 'G', 'G' => 'L', _ => op }, b, r, a, l);
        double x = r.Number;
        var s = Cache.Get(a.Cells);
        if (s.A.Error != ErrorCode.None) return 0;
        var upTo = s.RowsUpTo;
        var (below, belowOrEqual) = s.PositionAsTested(x, 0);
        ulong key = Mixed(Mixed(upTo[^1] + (ulong)s.A.Filled) + ((ulong)op << 2) + (ulong)(Math.Sign(x) + 1));
        if (op is not ('L' or '>')) key = Mixed(key + upTo[below]);
        if (op is not ('G' or '<')) key = Mixed(key + upTo[belowOrEqual]);
        return key | 1;
    }

    /// <summary>In a look: whether all those comparisons come out as at first. Where cells are still to be worked out in this look, they are asked for (Blocked).</summary>
    public bool SameOrders()
    {
        bool same = true;
        foreach (var order in orders)
        {
            bool ready = Read(order.Left, out Value l) & Read(order.Right, out Value r);
            if (!ready || Blocked) continue;
            if (order.Key == 0) same = Identical(order.Result, order.Op is '=' or 'N' ? OrderOf(l, r) : BinaryNode.Apply(this, order.Op, l, r));
            else same = (order.Left.IsRange ? r : l).Kind == ValueKind.Number && OrderKey(order.Op, order.Left, l, order.Right, r) == order.Key;
            if (!same) return false;
        }
        return same;

        bool Read(in Side side, out Value v)
        {
            v = side.Same;
            if (side.Cells.Sheet == null) return true;
            var cells = side.Cells;
            if (side.IsRange) return Enter(ref cells, shaped: true);
            v = ReadCell(cells.Sheet, cells.Row0, cells.Col0);
            return true;
        }
        static bool Identical(in Value a, in Value b) => a.Kind == b.Kind && a.Kind != ValueKind.Text && a.Number == b.Number;
    }

    /// <summary>Of two numbers -1, 0 or 1: the first is below the second, equal to it as = compares, or above. Of anything else whether they are equal.</summary>
    public static Value OrderOf(in Value a, in Value b) => a.IsError ? a : b.IsError ? b
        : a.Kind is ValueKind.Number or ValueKind.Empty && b.Kind is ValueKind.Number or ValueKind.Empty && a.Kind != b.Kind | a.Kind == ValueKind.Number ? Value.Num(Value.CompareOp(a, b))
        : Value.Bool(Value.EqualOp(a, b));

    public static bool IsEqual(in Value order) => order.Kind == ValueKind.Number ? order.Number == 0 : order.Number != 0;

    /// <summary>Two numbers of which a function asks whether they are the same to the last figure.</summary>
    public void Compared(double a, double b)
    {
        if (Weighs(Slight, 4) && !Blocked) Chose(Value.Num(Math.Sign(a - b)), Way.Cuts);
    }

    /// <summary>The counts and degrees of freedom that the function at work has cut, told in one number; 0 where it took none.</summary>
    ulong counts;
    public void Cut(double count) => counts = Mixed(counts + (ulong)BitConverter.DoubleToInt64Bits(count) + 1);

    /// <summary>
    /// They are a choice of their own: at the end of a distribution two counts have nearly the same chance, by which one would not see that the other was
    /// taken. An answer of 0 is none: a chance of nothing it is with every count.
    /// </summary>
    void Counted(in Value answer)
    {
        if (counts == 0) return;
        double taken = counts >> 12;
        counts = 0;
        if (Weighs(Slight, 7) && !Blocked && (Turn != 0 || answer.Kind != ValueKind.Number || answer.Number != 0)) Chose(Value.Num(taken), Way.Cuts);
    }

    /// <summary>The place that INDEX takes, or the error it gives, by the numbers it was given for that. What stands there is no part of the choice.</summary>
    public Value Placed(Value place, bool slight)
    {
        if (Weighs(Slight, 5) && !Blocked) place = Chose(place, Way.Holds);
        Again(slight);
        return place;
    }

    /// <summary>A place in the formula to which the choices are taken back, where a part of it is worked out a second time, or for something else first.</summary>
    public readonly record struct Mark(int Choices, int Next, int Made, ulong Hairs, ulong Key, bool Comparing, int Orders, int Raw, bool Only);

    public Mark Here() => new(choices, next, made.Count, Hairs, Key, Comparing, orders.Count, Raw, OnlyOrders);

    public void BackTo(in Mark mark)
    {
        (choices, next, Hairs, Key, Comparing) = (mark.Choices, mark.Next, mark.Hairs, mark.Key, mark.Comparing);
        if (Turn != 0) return;
        made.RemoveRange(mark.Made, made.Count - mark.Made);
        orders.RemoveRange(mark.Orders, orders.Count - mark.Orders);
        (Raw, OnlyOrders) = (mark.Raw, mark.Only);
    }

    /// <summary>The room for the choices of one very long formula is not kept.</summary>
    public void ForgetChoices()
    {
        FirstFilter = null;
        FirstSum = null;
        if (made.Capacity > 4096) made = [];
        if (aside.Capacity > 4096) aside = [];
    }

    bool Alike(in Value a, in Value b, Way way)
    {
        if (a.Kind != b.Kind) return false;
        switch (a.Kind)
        {
            case ValueKind.Empty: return true;
            case ValueKind.Number: return Near(a.Number, b.Number, way);
            case ValueKind.Text: return string.Equals(a.Text, b.Text, StringComparison.Ordinal);
            case ValueKind.Range: return a.AsRange.Area.Equals(b.AsRange.Area);
            case ValueKind.Array:
                ArrayValue x = a.AsArray, y = b.AsArray;
                if (ReferenceEquals(x, y)) return true;
                if (x.Rows != y.Rows || x.Cols != y.Cols) return false;
                if (x.Count >= 64 && !x.Kinds.AsSpan().ContainsAnyExcept((byte)ValueKind.Boolean) &&
                    !y.Kinds.AsSpan().ContainsAnyExcept((byte)ValueKind.Boolean))
                    return x.Numbers.AsSpan().SequenceEqual(y.Numbers);
                for (int k = 0; k < x.Count; k++)
                {
                    if (x.Kinds[k] != y.Kinds[k]) return false;
                    if (x.Kinds[k] == (byte)ValueKind.Text ? !string.Equals(x.Get(k).Text, y.Get(k).Text, StringComparison.Ordinal)
                        : x.Kinds[k] == (byte)ValueKind.Number ? !Near(x.Numbers[k], y.Numbers[k], way) : x.Numbers[k] != y.Numbers[k]) return false;
                }
                return true;
            default: return a.Number == b.Number;
        }
    }

    /// <summary>
    /// Whether the second is the first number but for its last figures. Two whole numbers are two. A small difference that comes from a
    /// cell is one where the cell differs so (=INDEX(C1:C9,3) of a difference that is 0 here and 1E-17 in Excel).
    /// </summary>
    bool Near(double a, double b, Way way)
    {
        if (a == b) return true;
        if (way == Way.Groups) return false;
        const double end = 9007199254740992;
        if (Math.Floor(a) == a && Math.Floor(b) == b && Math.Abs(a) < end && Math.Abs(b) < end) return false;
        double apart = Math.Abs(a - b), share = way == Way.Rounds ? 3E-15 : Math.Clamp(1E5 * Moved, 1E-11, 1E-4);
        if (apart <= share * Math.Max(Math.Abs(a), Math.Abs(b))) return true;
        // What is taken from a table of very small numbers may be another of them, however large the number that was looked for.
        if ((way != Way.Takes || a == 0 || b == 0) && apart <= Math.Max(1E-13 * Around.Size, way == Way.Rounds ? 0 : 4 * Around.Moved)) return true;
        return way != Way.Rounds && Calc.AsCell(a, b);
    }

    /// <summary>Whether a result is the first one but for its last figures. Then it does not matter that a choice came out otherwise on the way: =IF(p&gt;1,1,p).</summary>
    public bool AsBefore(in Value first, in Value now, bool numeric = false, double unchangedZero = 0, double rawResidual = 0)
    {
        if (first.Kind != now.Kind || first.Kind == ValueKind.Range) return false;
        if (first.Kind != ValueKind.Array) return Same(first, now);
        ArrayValue x = first.AsArray, y = now.AsArray;
        if (x.Rows != y.Rows || x.Cols != y.Cols) return false;
        for (int k = 0; k < x.Count; k++)
            if (x.Kinds[k] != y.Kinds[k] || !Same(x.Get(k), y.Get(k))) return false;
        return true;

        bool Same(in Value a, in Value b)
        {
            if (a.Kind == ValueKind.Text) return string.Equals(a.Text, b.Text, StringComparison.Ordinal);
            if (a.Kind != ValueKind.Number || a.Number == b.Number) return a.Number == b.Number;
            if (numeric) return a.Number == 0 && Math.Abs(b.Number) == rawResidual ||
                Math.Abs(a.Number) <= unchangedZero && Math.Abs(b.Number) <= unchangedZero || Calc.Agrees(a, b);
            return Math.Abs(a.Number - b.Number) <= Math.Max(4E-15, 4 * Moved) * Math.Max(Math.Abs(a.Number), Math.Abs(b.Number));
        }
    }

    // ---- the numbers ----

    /// <summary>
    /// A total or a percentile, as it is worked out here and as Excel has it. In a look it is Excel's. <paramref name="size"/>: that of the
    /// numbers it was made of.
    /// </summary>
    public double Met(double ours, double excel, double size)
    {
        if (Turn != 0) Around = Around.With(new(size));
        // A sum or mean can subtract an uncertain product just as an
        // explicit minus can. Compare both worksheet evaluations when
        // cancellation could turn a residual into an apparent zero.
        if (Slight && size > 0 && Math.Abs(ours) < size)
        {
            NoteDifference();
            if (ProductDiffers && Turn == 0 && ours != excel &&
                !Calc.Agrees(Value.Num(ours), Value.Num(excel))) TaintedByFunction = true;
        }
        // Where numbers that lie side by side are one, what is left of them is nothing. Of numbers known to the last figure the total is known too.
        if (Turn == Together && Slight && Math.Abs(excel) <= 4.1 * Moved * size) return 0;
        if (ours == excel) return ours;
        // Remember when a total that cancels to zero here leaves a
        // rounding residual in Excel. A later scale can magnify that
        // residual. Keep the unscaled answer available.
        if (ours == 0 && double.IsFinite(excel) && Turn is Totals or DirectProducts)
        {
            Residual = true;
            ResidualSize = Math.Max(ResidualSize, Math.Abs(excel));
        }
        OfItsOwn = true;
        return Turn == 0 ? ours : excel;
    }

    /// <summary>What two calculations have in common when they are the same: the function and what it was given, but for the last figures of that.</summary>
    ulong Key;
    /// <summary>Whether what is read goes into the key: inside a function whose answer is about to be moved.</summary>
    bool folding;
    /// <summary>The function has answered for each value of a list, and each answer was moved.</summary>
    public bool EachMoved;
    static readonly ulong PowerLikeness = Fold(0, "POWER");

    /// <summary>One more number in a key. The last twenty binary figures are rounded away, so that a number and the same one moved give one key.</summary>
    static ulong Fold(ulong key, double x)
    {
        ulong bits = x == 0 ? 0 : ((ulong)BitConverter.DoubleToInt64Bits(x) + (1UL << 19)) >> 20;
        return Mixed(key + bits + 0x9E3779B97F4A7C15);
    }

    public static ulong Fold(ulong key, string text)
    {
        foreach (char c in text) key = (key ^ c) * 0x100000001B3;
        return Mixed(key + 0x9E3779B97F4A7C15);
    }

    public static ulong Fold(ulong key, in Value v)
    {
        if (v.Kind == ValueKind.Text) return Fold(key, v.Text!);
        return v.Kind == ValueKind.Array ? Mixed(key + LikenessOf(v.AsArray).Key) : v.Kind is ValueKind.Empty or ValueKind.Range ? Mixed(key + 1) : Fold(key + (ulong)v.Kind, v.Number);
    }

    /// <summary>A list may be read again and again (a name of LET, an argument beside a list): what it adds to a key is worked out once.</summary>
    static Likeness LikenessOf(ArrayValue array)
    {
        if (array.Likeness is { } known) return known;
        ulong of = 0;
        int taken = 0;
        double least = 0, most = 0;
        long count = 0;
        for (int k = 0; k < array.Count; k++)
        {
            Steps(ref taken);
            Value item = array.Get(k);
            of = Fold(of, item);
            if (item.Kind == ValueKind.Number) (least, most) = count++ == 0 ? (item.Number, item.Number) : (Math.Min(least, item.Number), Math.Max(most, item.Number));
        }
        return array.Likeness = new Likeness(of, least, most, count);
    }

    public void FoldIn(in Value v)
    {
        if (!folding) return;
        Key = Fold(Key, v);
        if (v.Kind == ValueKind.Number) read.Add(v.Number, v.Number, 1);
        else if (v.Kind == ValueKind.Array) { var of = LikenessOf(v.AsArray); read.Add(of.Least, of.Most, of.Count); }
    }

    /// <summary>An operator is a part of the calculation too.</summary>
    public void FoldIn(char op) { if (folding) Key = Mixed(Key + op); }

    /// <summary>The numbers of a range go into the key, and the largest of them is noted.</summary>
    void FoldIn(in RangeArea area)
    {
        Likeness of;
        if (area.Rows * (long)area.Cols < RangeCache.KeepFrom) of = KeyOf(area);
        else
        {
            var known = Cache.Get(area);
            of = known.Likeness ??= KeyOf(area);
        }
        Key = Mixed(Key + of.Key);
        read.Add(of.Least, of.Most, of.Count);
    }

    static Likeness KeyOf(in RangeArea area)
    {
        ulong key = 0;
        double least = 0, most = 0;
        long count = 0;
        var columns = area.Sheet.Columns;
        int last = Math.Min(area.Col1, columns.Length - 1), taken = 0, end = 0;
        for (int c = area.Col0; c <= last; c++) end = Math.Max(end, columns[c]?.Capacity ?? 0);
        end = Math.Min(area.Row1, end - 1);
        for (int r = area.Row0; r <= end; r++)
            for (int c = area.Col0; c <= last; c++)
            {
                Steps(ref taken);
                if (columns[c] is not { } column || r >= column.Capacity || column.Kinds[r] != (byte)ValueKind.Number) continue;
                double x = column.Numbers[r];
                key = Fold(key, x);
                (least, most) = count++ == 0 ? (x, x) : (Math.Min(least, x), Math.Max(most, x));
            }
        return new Likeness(key, least, most, count);
    }

    /// <summary>What was being gathered for the function round it, while something is worked out once for all that read it (a name of LET).</summary>
    public readonly record struct Gathered(bool Slight, bool Folding, Extent Around, double Scale, long Terms, object? Read);

    public Gathered SetAside()
    {
        var outside = new Gathered(Slight, folding, Around, Scale, Terms, folding ? read : null);
        (Slight, folding, Around) = (false, false, default);
        return outside;
    }

    /// <summary>Goes on with that, and says what was met meanwhile. Whoever reads the value has met it too (Reads).</summary>
    public (bool Slight, Extent Size) TakeUp(in Gathered outside)
    {
        var met = (Slight, Around);
        (slight, folding, Around) = (outside.Slight, outside.Folding, outside.Around);
        if (Turn != 0) (Scale, Terms, read) = (outside.Scale, outside.Terms, outside.Read is ReadNumbers was ? was : default);
        return met;
    }

    /// <summary>A value is read that was worked out before.</summary>
    public void Reads(bool slight, in Extent size, in Value v)
    {
        if (slight) { Slight = true; Loose++; }
        Around = Around.With(size);
        FoldIn(v);
    }

    /// <summary>In a look: a remainder is taken of this number.</summary>
    public void Divided(double x)
    {
        if (Turn != 0) Around = Around.With(new(Math.Abs(x), Math.Abs(x) * Moved));
    }

    /// <summary>In the look in which numbers that lie side by side are one: how far from this one a number may lie and be the same. 0 in every other.</summary>
    public double Nearby(double x) => Turn == Together ? ShiftRadius(x) : 0;

    /// <summary>The same allowance at the precision of the current look, including the coarse looks.</summary>
    public double ShiftRadius(double x) => 4.1 * Moved * Math.Abs(x);

    /// <summary>A sum or a difference, 0 where it is no more than what the last figures of such numbers may make.</summary>
    public double AsOne(double x, double result) => Math.Abs(result) <= 4.1 * Moved * Math.Abs(x) ? 0 : result;

    /// <summary>In that look the first number in place of the second where the two may be one; else the second.</summary>
    public Value AsFirst(Value a, Value b) => Turn == Together && a.Kind == ValueKind.Number && b.Kind == ValueKind.Number && a.Number != b.Number
        && Math.Abs(a.Number - b.Number) <= Nearby(Math.Max(Math.Abs(a.Number), Math.Abs(b.Number))) ? a : b;

    /// <summary>The same for two numbers of a sum: the second that leaves nothing of the first.</summary>
    public Value AsOpposite(Value a, Value b) => a.Kind == ValueKind.Number && AsFirst(Value.Num(-a.Number), b) is var c && c.Kind == ValueKind.Number ? c : b;

    /// <summary>The same for a list, of whose values only the numbers count.</summary>
    public ArrayValue Merged(ArrayValue list)
    {
        if (Turn != Together || !Slight) return list;
        var one = new ArrayValue(list.Rows, list.Cols) { Texts = list.Texts, AllNumbers = list.AllNumbers };
        var numbers = new List<double>(list.Count);
        for (int k = 0; k < list.Count; k++)
            if ((one.Kinds[k] = list.Kinds[k]) == (byte)ValueKind.Number) numbers.Add(list.Numbers[k]);
        double[] merged = Merged(numbers.ToArray());
        for (int k = 0, n = 0; k < list.Count; k++)
            one.Numbers[k] = one.Kinds[k] == (byte)ValueKind.Number ? merged[n++] : list.Numbers[k];
        return one;
    }

    /// <summary>In that look the numbers of a list, each as the least of those it may be one with; else as they are.</summary>
    public double[] Merged(double[] numbers)
    {
        if (Turn != Together || !Slight || numbers.Length < 2) return numbers;
        var order = (double[])numbers.Clone();
        Array.Sort(order);
        var least = new Dictionary<double, double>();
        double first = order[0];
        foreach (double x in order)
        {
            if (x - first > Nearby(Math.Max(Math.Abs(x), Math.Abs(first)))) first = x;
            least[x] = first;
        }
        return Array.ConvertAll(numbers, x => least[x]);
    }

    /// <summary>
    /// What a division or a function makes of a number next to the end of those that it takes (1/x of 0, SQRT of 0, ACOS of 1): whether that is a number or an error is a choice
    /// too. COUNT(1/x) says which, and x may be 0 here and 1E-17 in Excel.
    /// </summary>
    public Value Bordered(Value result, ulong by, bool near)
    {
        if (Weighs(Slight && near, by) && !Blocked) Chose(result.Kind < ValueKind.Range ? Value.Bool(result.IsError) : Map(result, v => Value.Bool(v.IsError)), Way.Holds);
        return result;
    }

    /// <summary>The same for a whole formula that comes to an error: there may be a number in Excel.</summary>
    public void EndsIn(in Value result)
    {
        if (Weighs(Slight, 6)) Chose(Value.Bool(result.IsError), Way.Holds);
    }

    public static bool NextToNothing(double x) => Math.Abs(x) < 1E-3;

    /// <summary>Whether a divisor, or one of several, is next to nothing.</summary>
    public static bool NextToNothing(in Value v)
    {
        if (v.Kind != ValueKind.Array) return v.TryNumber(out double x) && NextToNothing(x);
        var list = v.AsArray;
        for (int k = 0; k < list.Count; k++)
            if (list.Kinds[k] == (byte)ValueKind.Number && NextToNothing(list.Numbers[k])) return true;
        return false;
    }

    /// <summary>For each pattern a bit: up in the first of its two looks and down in the second, or the other way round.</summary>
    public static ulong Patterns(ulong key) => Mixed(HairSets.One(key) + 0x9E3779B97F4A7C15);

    /// <summary>The numbers that the function being worked out has read: all together, and the first two lists of them.</summary>
    struct ReadNumbers
    {
        public double Least, Most, First, FirstWidth, Others, SecondWidth;
        public long Count;
        public int Lists;

        public void Add(double least, double most, long count)
        {
            if (count == 0) return;
            (Least, Most) = Count == 0 ? (least, most) : (Math.Min(Least, least), Math.Max(Most, most));
            Count += count;
            double largest = Math.Max(Math.Abs(least), Math.Abs(most));
            if (count > 1 && ++Lists == 1) { (First, FirstWidth) = (largest, most - least); return; }
            if (count > 1 && Lists == 2) SecondWidth = most - least;
            Others = Math.Max(Others, largest);
        }

        public readonly double Largest => Math.Max(Math.Abs(Least), Math.Abs(Most));

        /// <summary>One number again and again whose sum, square and sum of squares are exact: then its mean is that number, however one works it out.</summary>
        public readonly bool Same => Least == Most && IsSame(Least, Count);
        /// <summary>The first list, or the second, is such a number again and again.</summary>
        public readonly bool FirstSame => FirstWidth == 0 && IsSame(First, Count / 2);
        public readonly bool SecondSame => SecondWidth == 0 && IsSame(Others, Count / 2);

        /// <summary>How wide the second list is, how far from 0 it goes, and how the first rises with it. Where there is none, 1, 2, 3 ... stand in its place.</summary>
        readonly double Width => Lists < 2 ? Math.Max(1, Count - 1) : SecondWidth;
        public readonly double Farthest => Lists < 2 ? Math.Max(Others, Count) : Others;
        public readonly double Steepness => Width > 0 ? FirstWidth / Width : 0;
        /// <summary>By how much a line is turned by the last figures of the numbers it goes through.</summary>
        public readonly double Leaning => Width > 0 ? (Unit(First) + Unit(Farthest) * Steepness) / Width : 0;
    }
    ReadNumbers read;

    /// <summary>A number whose sum, square and sum of squares are exact so many times over.</summary>
    public static bool IsSame(double x, long count)
    {
        static bool Exact(double a, double b) => Math.FusedMultiplyAdd(a, b, -(a * b)) == 0;
        return Exact(x, count) && Exact(x, x) && Exact(x * x, count);
    }

    /// <summary>One unit of the last figure of a number.</summary>
    public static double Unit(double x) => x == 0 || !double.IsFinite(x) ? 0 : Math.BitIncrement(Math.Abs(x)) - Math.Abs(x);

    /// <summary>What is lost beside a share of the answer.</summary>
    double Beyond(Loss of, double units, double x)
    {
        double size = Scale > 0 ? Scale : read.Largest, last = units * Unit(size), first = units * Unit(read.First);
        x = Math.Abs(x);
        return of switch
        {
            Loss.One => units * Unit(1),
            Loss.Data => last,
            Loss.Deviation => x == 0 && read.Same ? 0 : last,
            Loss.Spread => x > 0 ? last * size / (2 * x) : read.Same ? 0 : last,
            Loss.Variance => x > 0 ? last * size : read.Same ? 0 : last * last,
            Loss.Squares => x > 0 || read.Same ? 0 : last * last,
            Loss.Shape => read.Most > read.Least ? units * Unit(1) * (1 + x) * (1 + read.Largest / (read.Most - read.Least)) : 0,
            Loss.Product => units * Unit(1) * (read.FirstWidth > 0 || read.FirstSame ? read.FirstWidth : Unit(read.First))
                * (read.Lists < 2 ? read.FirstWidth : read.SecondWidth > 0 || read.SecondSame ? read.SecondWidth : Unit(read.Others)),
            Loss.Slope => x == 0 && read.Lists > 1 && read.FirstSame ? 0 : units * (read.Leaning + Unit(1) * read.Steepness),
            Loss.Line => first + units * read.Farthest * read.Leaning,
            Loss.Chance => last * x * (1 + (x > 0 ? Math.Abs(Math.Log(x)) : 0)),
            Loss.Residual => x > 0 ? first * read.First / (2 * x) : Math.Sqrt(first * read.First),
            _ => 0,
        };
    }

    /// <summary>A number of nine figures or fewer, but for the last unit or two.</summary>
    static bool IsShort(double x)
    {
        x = Math.Abs(x);
        for (double scale = 1; scale <= 1E12; scale *= 10)
        {
            double y = x * scale, whole = Math.Round(y);
            if (whole >= 1E9) return false;
            if (whole >= 1 && Math.Abs(y - whole) <= 4 * Unit(y)) return true;
        }
        return false;
    }

    /// <summary>
    /// An answer whose last figures nobody knows as Excel has them, where it may be in this look: <paramref name="units"/> of its last figure away, and what is
    /// lost beside them (<paramref name="beyond"/>). A coarse look goes further still. Without either Excel's answer is the one here.
    /// </summary>
    double Shifted(double x, ulong key, double units, double beyond)
    {
        // Towards 0 the units below a power of two are half as large as those above it.
        double size = Math.Abs(x), outward = units * Unit(x) + beyond, inward = units * (size - Math.BitDecrement(size)) + beyond, far = Math.Max(outward, inward);
        if (!(far > 0) || !double.IsFinite(x) || !double.IsFinite(far)) return x;
        Loose++;
        // What may be nothing but a rest is measured by the numbers it was left of.
        double most = size > far ? size : Math.Max(far, Math.Max(Scale, read.Largest));
        while (Level < MostLevel && far > most * MovedByLevel[Level]) Level++;
        if (Turn < CoarseUp || Turn == DirectProducts)
        {
            Hairs = Calc.Sets.With(Hairs, HairSets.One(key));
            if (Turn == Totals) LastShift = (x, outward, inward);
            Around = Around.With(new(most, far));
            return x;
        }
        double moved = Project(Turn, x, key, outward, inward, out bool finite);
        if (!finite) return x;
        Around = Around.With(new(most, Math.Abs(moved - x)));
        return moved;
    }

    // The level has a ceiling. Never infer a bound merely from that
    // level: an ill-conditioned spread can move much further. In the
    // positive normal range below even a coarse shift cannot reach zero.
    internal bool BoundedShift(double x) =>
        Loose == 1 && HairSets.IsOne(Hairs) && LastShift.Number == x && x is > 1E-30 and < 1E30 &&
        LastShift.Outward > 0 && Math.Max(LastShift.Outward, LastShift.Inward) <= x * MovedByLevel[Level];

    internal static double Gap(int level) => 16 * MovedCoarsely[level];
    internal (double Number, double Outward, double Inward) LastShift;

    // Use exactly the same perturbations when replaying a terminal calculation.
    internal static double Project(int turn, double x, ulong key, double outward, double inward, out bool finite)
    {
        double far = Math.Max(outward, inward), size = Math.Abs(x);
        double moved, up = x < 0 ? inward : outward, down = x < 0 ? outward : inward;
        switch (turn)
        {
            case CoarseUp or CoarseDown:
                ulong way = Patterns(key);
                far = (4 * far + CoarseShare * size) * (0.3 + 0.7 * ((way >> 11) * (1.0 / (1UL << 53))));
                moved = (way & 1) == 0 == (turn == CoarseUp) ? x + far : x - far;
                break;
            case FarUp: moved = x + up; break;
            case FarDown: moved = x - down; break;
            // What may be a short number is that number. Others stay, and whoever compares two numbers takes those that lie side by side for one (Nearby).
            case Together: moved = Shortest(x, far) is var plain && double.IsNaN(plain) ? x : plain; break;
            case Beside: moved = (Math.Floor(x / (2 * far)) + 0.5) * (2 * far); break;
            default: moved = ((Patterns(key) >> ((turn - Parted) >> 1)) & 1) == 0 == ((turn & 1) == 0) ? x + up : x - down; break;
        }
        finite = double.IsFinite(moved);
        return finite ? moved : x;
    }

    /// <summary>The number of the fewest figures within that distance of another; NaN where it takes more than twelve figures, and beyond 1E15 and 1E-10.</summary>
    static double Shortest(double x, double far)
    {
        double size = Math.Abs(x);
        if (size <= far) return 0;
        int first = (int)Math.Floor(Math.Log10(size));
        if (first is > 15 or < -10) return double.NaN;
        for (int places = -first; places <= 11 - first; places++)
        {
            double scale = Math.Pow(10, Math.Abs(places)), s = places >= 0 ? Math.Round(size * scale) / scale : Math.Round(size / scale) * scale;
            if (Math.Abs(s - size) <= far) return x < 0 ? -s : s;
        }
        return double.NaN;
    }

    /// <summary>The answer of a function by its own Leeway.</summary>
    double Shifted(FunctionDef def, double x, ulong key, Value[]? values = null)
    {
        var leeway = def.Leeway;
        if (x == 0 && leeway.Zero) return x;
        // A spread that was moved below 0 would have no root.
        if (leeway.Of is Loss.Deviation or Loss.Spread or Loss.Variance or Loss.Squares)
            return Math.Max(0, Shifted(x, key, leeway.Own, Beyond(leeway.Of, leeway.Units, x)));
        if (leeway.By != null && values != null)
        {
            var (units, beyond) = leeway.By(values, x);
            return Shifted(x, key, x == 0 ? 0 : IsShort(x) ? Math.Min(units, leeway.Short) : units, beyond);
        }
        return Shifted(x, key, leeway.Own <= 2 || !IsShort(x) ? leeway.Own : Math.Min(leeway.Own, leeway.Short), x == 0 && leeway.AtZero > 0 ? leeway.AtZero * Unit(1) : Beyond(leeway.Of, leeway.Units, x));
    }

    /// <summary>The answer of a function of one or two single values, for these.</summary>
    public Value Shifted(FunctionDef def, in Value answer, in Value a, in Value b = default)
    {
        Counted(answer);
        if (def.Hair && def.Leeway.By != null && def.Likeness != PowerLikeness && answer.Kind == ValueKind.Number && (Turn != 0 || def.Leeway.OrNone)) return Shifted(def, answer, [a, b]);
        if (def.Border is { } border) Bordered(answer, def.Likeness, border.Near(0, a) || border.Near(1, b));
        if (!def.Hair) return answer;
        if (def.Likeness == PowerLikeness) return Raised(a, b, answer);
        if (answer.Kind != ValueKind.Number) return answer;
        OfItsOwn = true;
        return Turn == 0 ? answer : Alone(def, answer.Number, Fold(Fold(def.Likeness, a), b), null);
    }

    /// <summary>The same for as many as the function takes.</summary>
    public Value Shifted(FunctionDef def, in Value answer, Value[] values)
    {
        Counted(answer);
        if (def.Border is { } border) Bordered(answer, def.Likeness, border.Near(values));
        if (!def.Hair || answer.Kind != ValueKind.Number || (def.Leeway.OrNone && def.Leeway.By!(values, answer.Number) == (0, 0))) return answer;
        OfItsOwn = true;
        if (Turn == 0) return answer;
        ulong key = def.Likeness;
        foreach (var v in values) key = Fold(key, v);
        return Alone(def, answer.Number, key, values);
    }

    /// <summary>A function of single values reads no lists.</summary>
    Value Alone(FunctionDef def, double x, ulong key, Value[]? values)
    {
        var outside = (Scale, read);
        (Scale, read) = (0, default);
        if (values != null) foreach (var v in values) if (v.Kind == ValueKind.Number) read.Add(v.Number, v.Number, 1);
        var result = Value.Result(Shifted(def, x, key, values));
        (Scale, read) = outside;
        return result;
    }

    /// <summary>The answer of a function that reads ranges, or of one that gives an array of such numbers.</summary>
    public Value Shifted(FuncNode call, Fn work)
    {
        var def = call.Def;
        Value result;
        if (Turn == 0)
        {
            result = work(this, call);
            OfItsOwn |= result.Kind is ValueKind.Number or ValueKind.Array;
            return result;
        }
        var outside = (Scale, Terms, Key, folding, read);
        (Scale, Terms, Key, folding, read, EachMoved) = (0, 0, def.Likeness, true, default, false);
        result = work(this, call);
        if (result.Kind == ValueKind.Number) result = Value.Result(Shifted(def, result.Number, Key));
        else if (result.Kind == ValueKind.Array && !EachMoved)
        {
            var from = result.AsArray;
            var to = new ArrayValue(from.Rows, from.Cols);
            if (Turn == Totals) (to.Hairs, to.Behind) = (new ulong[from.Count], Hairs);
            double largest = 0;
            if (def.Name == "MINVERSE") for (int k = 0; k < from.Count; k++) largest = Math.Max(largest, Math.Abs(from.Numbers[k]));
            for (int k = 0; k < from.Count; k++)
            {
                Value item = from.Get(k);
                if (item.Kind == ValueKind.Number)
                {
                    ulong key = Mixed(Key + (ulong)k);
                    double x = item.Number;
                    int loose = Loose;
                    item = Value.Result(def.Name switch
                    {
                        "LINEST" or "LOGEST" => OfLine(from, k, key, def.Name == "LOGEST"),
                        "MINVERSE" => Shifted(x, key, def.Leeway.Own, def.Leeway.Own * Unit(largest)),
                        _ => Shifted(def, x, key),
                    });
                    if (to.Hairs != null && Loose != loose) to.Hairs[k] = HairSets.One(key);
                }
                to.Set(k, item);
            }
            to.DetectNumbers();
            result = Value.Arr(to);
        }
        OfItsOwn |= result.Kind is ValueKind.Number or ValueKind.Array;
        ulong own = Key;
        (Scale, Terms, Key, folding, read) = outside;
        EachMoved = false;
        if (folding) Key = Mixed(Key + own);
        return result;
    }

    /// <summary>
    /// Of all that a function gave some numbers alone are taken: the others do not stand behind the formula. <paramref name="before"/>: what stood there before
    /// the function was worked out.
    /// </summary>
    public void TakeOf(ArrayValue all, ulong before, int row, int rows, int col, int cols)
    {
        if (all.Hairs is not { } hairs) return;
        Hairs = Calc.Sets.With(before, all.Behind);
        for (int i = 0; i < rows; i++)
            for (int j = 0; j < cols; j++) Hairs = Calc.Sets.With(Hairs, hairs[(row + i) * all.Cols + col + j]);
    }

    /// <summary>One of the numbers that LINEST and LOGEST give: the line itself, and below it how well it fits.</summary>
    double OfLine(ArrayValue all, int k, ulong key, bool curve)
    {
        int cols = all.Cols, row = k / cols, col = k % cols;
        double x = all.Numbers[k];
        // The logarithms that a curve goes through.
        if (curve) (read.First, read.FirstWidth) = (Math.Max(1, Math.Abs(Math.Log(Math.Max(read.First, 1E-300)))), 1);
        double last = 8 * Unit(read.First), slope = Beyond(Loss.Slope, 0.7, x), line = Beyond(Loss.Line, 2, x), squares = 8 * Unit(read.First * read.First * read.Count);
        // What the line explains and what it leaves, of which the others are made.
        double explained = all.Rows > 4 ? all.Numbers[4 * cols] : 0, left = all.Rows > 4 && cols > 1 ? all.Numbers[4 * cols + 1] : 0, share = left > 0 ? squares / left : 0;
        return (row, col) switch
        {
            (0, _) when curve => Shifted(x, key, 64, 0),
            (0, _) => col == cols - 1 ? Shifted(x, key, 2, line) : Shifted(x, key, 0.7, slope),
            (1, _) => Shifted(x, key, 128, x == 0 ? 2 * (col == cols - 1 ? line : slope) : x * share),
            (2, 0) => Shifted(x, key, 8, 8 * Unit(1) + (explained + left > 0 ? squares / (explained + left) : 0)),
            (2, _) => Shifted(x, key, 128, x == 0 ? last : x * share),
            (3, 0) => Shifted(x, key, 512, share * (all.Numbers[k + 1] + x)),
            // The degrees of freedom are counted.
            (3, _) => x,
            (_, 0) => Shifted(x, key, 64, squares),
            _ => Shifted(x, key, 512, squares),
        };
    }

    /// <summary>The same for a function that SUBTOTAL and AGGREGATE know by a number, of numbers that have been read.</summary>
    public Value Shifted(FunctionDef def, RangeStats of, Func<Value> work)
    {
        Value result = work();
        if (result.Kind != ValueKind.Number) return result;
        OfItsOwn = true;
        if (Turn == 0) return result;
        ulong key = 0;
        foreach (double x in of.Values) key = Fold(key, x);
        var outside = (Scale, Terms, read);
        (Scale, read) = (0, default);
        read.Add(of.A.Min, of.A.Max, of.A.Count);
        result = Value.Result(Shifted(def, result.Number, Mixed(def.Likeness + key)));
        (Scale, Terms, read) = outside;
        return result;
    }

    /// <summary>
    /// A power, from the system's mathematics library. A whole power of a whole number is one that both have; so is a square, a square root or
    /// one divided by the number, unless what is rounded away lies next to the middle between two numbers. Of a number below 0
    /// only a whole power is a number: there the exponent is cut (=(-8)^x).
    /// </summary>
    public Value Raised(in Value a, in Value b, Value answer)
    {
        bool numbers = a.TryNumber(out double x) & b.TryNumber(out double y);
        if (Weighs(Slight && numbers && x < 0, PowerLikeness) && !Blocked) answer = Chose(answer, Way.Cuts);
        if (!numbers || answer.Kind != ValueKind.Number) return answer;
        double r = answer.Number;
        if (x == 0 || x == 1 || y == 0 || y == 1 || (y > 0 && Math.Floor(x) == x && Math.Floor(y) == y && Math.Abs(r) < 9007199254740992)) return answer;
        double nearly = 0.49 * (Math.BitIncrement(Math.Abs(r)) - Math.Abs(r));
        if (y == 2 && Math.Abs(Math.FusedMultiplyAdd(x, x, -r)) < nearly) return answer;
        if (y == 0.5 && Math.Abs(Math.FusedMultiplyAdd(r, r, -x) / (2 * r)) < nearly) return answer;
        if (y == -1 && Math.Abs(Math.FusedMultiplyAdd(r, x, -1) / x) < nearly) return answer;
        Slight = true;
        // The larger the logarithm of the answer, the more of its last figures the library leaves uncertain. A number below 0 Excel multiplies by itself.
        return Turn == 0 ? answer : Value.Result(Shifted(r, Fold(Fold(PowerLikeness, x), y), 2 + 2.4 * Math.Abs(Math.Log(Math.Abs(r))) + (x < 0 ? Math.Abs(y) / 8 : 0), 0));
    }
}

/// <summary>What a list adds to the key of a calculation that reads it, and its numbers: the least, the largest, and how many.</summary>
internal sealed record Likeness(ulong Key, double Least, double Most, long Count);

/// <summary>What the cells of a column are in the looks (Weighing.cs), for as long as one calculation takes.</summary>
internal sealed class ColumnView(int rows)
{
    /// <summary>By row: a bit for each look in which the cell is known; and above them how far the numbers behind it may lie away (EvalContext.Level).</summary>
    public readonly ulong[] Known = new ulong[rows];
    public const int LevelAt = 58;
    // Flags above the look bits. A difference in an input may
    // magnify a change in its last place, even through a helper cell.
    public const ulong DifferenceBit = 1UL << (LevelAt - 1), ProductBit = 1UL << (LevelAt - 2), ResidualBit = 1UL << (LevelAt - 3);
    /// <summary>By row: the numbers behind the cell of which nobody knows the last figure in Excel (HairSets).</summary>
    public readonly ulong[] Hairs = new ulong[rows];
    public (double Outward, double Inward)[]? Shifts;
    public int CheckedFrom, CheckedTo = -1;
    // The two search bits describe just the last complete range checked.
    // Ignore them after Forget or if the pass stopped part way through.
    public bool SearchReady;
    public const ulong UncertainKey = 1UL << (LevelAt - 4), CheckTogether = 1UL << (LevelAt - 5);
    public const ulong SearchBits = UncertainKey | CheckTogether;
    public int CutFrom, CutTo = -1;
    public double CutGap;
    public readonly Cells?[] Looks = new Cells?[EvalContext.LastLook + 1];
    /// <summary>The column's own cells while those of a look stand in their place, and which look that is.</summary>
    public double[] Numbers = [];
    public byte[] Kinds = [];
    public string?[]? Texts;
    public int Shown;

    internal sealed class Cells(int rows)
    {
        public readonly double[] Numbers = new double[rows];
        public readonly byte[] Kinds = new byte[rows];
        public string?[]? Texts;
        /// <summary>A stretch of rows that are known without a gap, and what stands behind them, block by block (the rows of a block outside the stretch are left out).</summary>
        public int From, To = -1;
        public const int BlockRows = 128;
        public readonly Behind[] Blocks = new Behind[(rows + BlockRows - 1) / BlockRows];
        /// <summary>The rows asked for last, and what stands behind them: thousands of formulas may read the same range.</summary>
        public int AskedFrom, AskedTo = -1;
        public Behind Asked;
    }

    /// <summary>What stands behind some cells: the numbers of which nobody knows the last figure (HairSets; in the first look alone), whether there are any, how far they may lie away, and the largest slight number and the farthest that one was moved.</summary>
    internal struct Behind
    {
        public ulong Hairs;
        public bool Loose, Difference, Product, Residual;
        public double ResidualSize;
        public int Level;
        public Extent Largest;

        public void Add(in Behind other, HairSets sets)
        {
            Hairs = sets.With(Hairs, other.Hairs);
            Loose |= other.Loose;
            Difference |= other.Difference;
            Product |= other.Product;
            Residual |= other.Residual;
            ResidualSize = Math.Max(ResidualSize, other.ResidualSize);
            Level = Math.Max(Level, other.Level);
            Largest = Largest.With(other.Largest);
        }
    }

    public static ulong Bit(int look) => 1UL << (look - 1);

    /// <summary>Whether anything is known of these rows.</summary>
    public bool Knows(int row0, int row1) => row0 < Known.Length && Known.AsSpan(row0, Math.Min(row1, Known.Length - 1) - row0 + 1).ContainsAnyExcept(0UL);

    /// <summary>Cells have been written, or worked out anew.</summary>
    public void Forget(int row0, int row1)
    {
        row1 = Math.Min(row1, Known.Length - 1);
        if (row0 > row1) return;
        Array.Clear(Known, row0, row1 - row0 + 1);
        CheckedTo = CutTo = -1;
        if (Shifts != null) Array.Clear(Shifts, row0, row1 - row0 + 1);
        foreach (var cells in Looks) if (cells != null && cells.From <= row1 && cells.To >= row0) (cells.From, cells.To, cells.AskedTo) = (0, -1, -1);
    }

    public void Write(Cells cells, int row, in Value v)
    {
        cells.Kinds[row] = (byte)v.Kind;
        cells.Numbers[row] = v.Number;
        if (v.Kind == ValueKind.Text) (cells.Texts ??= new string?[Known.Length])[row] = v.Text;
    }
}

/// <summary>
/// Which numbers of unknown last figures stand behind a formula or a cell, by their keys, told in one number: 0 for none, the key itself for one (an even
/// number), Many for more than eight, any other odd number for a set that is kept here.
/// </summary>
internal sealed class HairSets
{
    public const ulong Many = ulong.MaxValue;
    const int Most = 8;
    readonly Dictionary<ulong, ulong[]> sets = [];

    public static ulong One(ulong key) => key < 2 ? 2 : key & ~1UL;
    public static bool IsOne(ulong set) => set != 0 && (set & 1) == 0;

    /// <summary>Both together.</summary>
    public ulong With(ulong a, ulong b)
    {
        if (a == b || b == 0) return a;
        if (a == 0) return b;
        if (a == Many || b == Many) return Many;
        ReadOnlySpan<ulong> x = IsOne(a) ? new ReadOnlySpan<ulong>(in a) : sets[a], y = IsOne(b) ? new ReadOnlySpan<ulong>(in b) : sets[b];
        Span<ulong> all = stackalloc ulong[Most];
        int n = 0;
        for (int i = 0, j = 0; i < x.Length || j < y.Length;)
        {
            ulong next = j == y.Length || (i < x.Length && x[i] <= y[j]) ? x[i] : y[j];
            if (i < x.Length && x[i] == next) i++;
            if (j < y.Length && y[j] == next) j++;
            if (n == Most) return Many;
            all[n++] = next;
        }
        if (n == x.Length) return a;
        if (n == y.Length) return b;
        ulong name = 0;
        for (int k = 0; k < n; k++) name = EvalContext.Mixed(name + all[k]);
        name = Math.Min(name | 1, Many - 2);
        if (!sets.ContainsKey(name)) sets[name] = all[..n].ToArray();
        return name;
    }

    /// <summary>
    /// The patterns in which each two of the numbers go apart, in one of them at least: as few as will do, a bit for each. Three numbers go every way there is:
    /// what is made of two of them may lie the farthest from the third where one goes up and the other down.
    /// </summary>
    public uint PatternsFor(ulong set)
    {
        if (set == 0 || IsOne(set)) return 0;
        if (set == Many) return (1u << EvalContext.PatternsOfMany) - 1;
        var keys = sets[set];
        Span<ulong> ways = stackalloc ulong[Most];
        for (int k = 0; k < keys.Length; k++) ways[k] = EvalContext.Patterns(keys[k]);
        uint taken = 0;
        if (keys.Length == 3)
        {
            for (int p = 0, seen = 0; p < EvalContext.MostPatterns && seen != 14; p++)
            {
                int way = (int)((ways[0] ^ ways[1]) >> p & 1) | (int)((ways[0] ^ ways[2]) >> p & 1) << 1;
                if (way == 0 || (seen >> way & 1) != 0) continue;
                seen |= 1 << way;
                taken |= 1u << p;
            }
            return taken;
        }
        for (int p = 0; p < EvalContext.MostPatterns; p++)
        {
            bool parts = false, left = false;
            for (int i = 1; i < keys.Length; i++)
                for (int j = 0; j < i; j++)
                {
                    ulong apart = ways[i] ^ ways[j];
                    if ((apart & taken) != 0) continue;
                    if ((apart >> p & 1) != 0) parts = true; else left = true;
                }
            if (parts) taken |= 1u << p;
            if (!left) break;
        }
        return taken;
    }

    public void Clear() => sets.Clear();
}

internal sealed partial class Calculator
{
    /// <summary>The sets of numbers met in this calculation (EvalContext.Hairs).</summary>
    internal readonly HairSets Sets = new();
    /// <summary>What Work has just found: the result holds a number whose last figure may be another in Excel (CellFlags.Slight).</summary>
    bool slight;
    // Most columns have separated keys. Do not resolve references a second time for them.
    bool recheckMatches;
    readonly List<Column> viewed = [];
    readonly List<(Column Column, ColumnView View)> shown = [];
    const long MaxShiftBytes = 4L << 20;
    long viewBytes, shiftBytes;
    /// <summary>More than this is not spent on the looks of one formula: what would need it is for viewing only. What was kept for others goes before that.</summary>
    const long MostViewBytes = 1L << 29, ManyViewBytes = 1L << 27;
    RangeCache?[]? lookCaches;
    readonly List<(Sheet Sheet, int Row, int Col)> asked = [], open = [];
    readonly HashSet<(Sheet, int, int)> begun = [];
    HashSet<(double Ours, double Other)>? pairs;
    bool askedPair;

    /// <summary>What was kept for the looks goes at the end of a calculation.</summary>
    void ForgetViews()
    {
        foreach (var column in viewed) column.View = null;
        viewed.Clear();
        recheckMatches = false;
        viewBytes = shiftBytes = 0;
        lookCaches = null;
        Sets.Clear();
    }

    /// <summary>
    /// A formula has been worked out, and met numbers whose last figure may be another in Excel. Works it out again with those as they may
    /// be there. Where a choice comes out otherwise the result is for viewing only. Where nothing of the result changes, it is no such number itself.
    /// </summary>
    void Weigh(FormulaDefinition definition, Sheet sheet, int row, int col, Value result)
    {
        slight = ctx.Slight;
        if (ctx.TaintedByInput || ctx.TaintedByFunction || ctx.NotCalculated) return;
        if (IsNoNumber(result)) ctx.EndsIn(result);
        // A text helper may itself be used as a criterion in another cell.
        // Check its spelling in the arithmetic replay even if it makes no choice.
        bool checkText = slight && (result.IsText || result.Kind == ValueKind.Array && result.AsArray.Texts != null);
        bool choicesToCheck = ctx.AnyChoice;
        // Subtraction of nearly equal products can amplify a last-bit
        // discrepancy into a materially different value, without a choice.
        bool difference = slight && ctx.CheckDifference;
        // Scaling a difference through a linked cell can give two distinct
        // whole numbers, even when the unscaled answers agree as numbers.
        bool whole = slight && EvalContext.HasInteger(result);
        // A residual can reach the output through any expression, even
        // when it contains no explicit multiplication or division.
        if (!choicesToCheck && !slight) return;
        if (viewBytes > ManyViewBytes) ForgetViews();
        var outside = (ctx.ReadBeyond, ctx.RateOfSeveral, ctx.SeveralReferences, ctx.Refused);
        bool apart = false, same = true, cuts = ctx.AnyCut;
        // Where the result shows such a number itself, one look has to say so (same); where it does not, it is the same in every look with the same choices.
        bool byOrders = !checkText && ctx.OnlyOrders && !RangeCache.Nothing, raw = ctx.Raw != 0;
        int choices = ctx.Choices;
        long since = Stopwatch.GetTimestamp();
        MatchProbe match = default;
        if (recheckMatches && choicesToCheck && cuts && !byOrders && !RangeCache.Nothing &&
            definition.Root is FuncNode { Def.Name: "MATCH" } call)
            match = RepeatedMatch(call, definition.Kind, sheet, row, col, result);
        ctx.Weighing = true;
        try
        {
            if (match.View != null && match.Separated((int)result.Number)) apart = true;
            Look(EvalContext.Totals);
            ulong hairs = ctx.Hairs;
            bool fromDifference = ctx.CheckDifference;
            if (!apart && choicesToCheck && hairs != 0 && !ctx.ProductDiffers &&
                FixedPlace(definition, sheet, row, col, result, out bool moves, out bool together))
            {
                if (together) Look(EvalContext.Together);
                same &= !moves;
                hairs = 0;
                if (book.FormulaTimeLimit > 0 && Stopwatch.GetElapsedTime(since).TotalMilliseconds > book.FormulaTimeLimit) apart = true;
            }
            if (!apart && choicesToCheck && hairs != 0 && !ctx.ProductDiffers &&
                definition.Root is FuncNode { Def.Name: "COUNTIFS" or "SUMIFS" } filter)
            {
                if (FixedCut(filter, definition.Kind, sheet, row, col, result)) hairs = 0;
                if (book.FormulaTimeLimit > 0 && Stopwatch.GetElapsedTime(since).TotalMilliseconds > book.FormulaTimeLimit) apart = true;
            }
            if (ctx.ProductDiffers) Look(EvalContext.DirectProducts);
            // Probe the wider arithmetic uncertainty for a label made
            // from a difference. Ordinary formatting of a statistical
            // result only needs the actual alternate worksheet rendering.
            if ((choicesToCheck || checkText && (difference || fromDifference)) && hairs != 0)
            {
                if (cuts) { Look(EvalContext.CoarseUp); Look(EvalContext.CoarseDown); }
                Look(EvalContext.FarUp);
                Look(EvalContext.FarDown);
                Look(EvalContext.Together);
                if (cuts && !HairSets.IsOne(hairs)) Look(EvalContext.Beside);
                if (!apart)
                    for (uint patterns = Sets.PatternsFor(hairs), p = 0; patterns >> (int)p != 0; p++)
                        if ((patterns >> (int)p & 1) != 0)
                        {
                            Look(EvalContext.Parted + 2 * (int)p);
                            Look(EvalContext.Parted + 2 * (int)p + 1);
                        }
            }
        }
        finally
        {
            ctx.Weighing = false;
            ctx.Turn = 0;
            ctx.Begin(sheet, row, col, definition.Kind);
            (ctx.ReadBeyond, ctx.RateOfSeveral, ctx.SeveralReferences, ctx.Refused) = outside;
        }
        if (apart) ctx.TaintedByFunction = true;
        slight = !choicesToCheck || apart || !same;

        void Look(int look)
        {
            if (apart) return;
            // In the look at the totals and in that in which numbers side by side are one, more may be otherwise than the comparisons.
            bool quick = byOrders && !(raw && same) && look is not (EvalContext.Totals or EvalContext.DirectProducts or EvalContext.Together);
            // In a coarse look they stand as they were made.
            if (quick && look is EvalContext.CoarseUp or EvalContext.CoarseDown) return;
            if (!quick && match.View != null && look is not (EvalContext.Totals or EvalContext.Together or EvalContext.DirectProducts) &&
                !book.StopAsked &&
                match.TryReplay(look, lookCaches![look], out int position))
            {
                apart = position != result.Number;
                if (book.FormulaTimeLimit > 0 && Stopwatch.GetElapsedTime(since).TotalMilliseconds > book.FormulaTimeLimit) apart = true;
                return;
            }
            apart = !LookAt(look, definition, sheet, row, col, result, out Value other, ref quick);
            if (quick && !apart) return;
            // A rendered label is categorical data when read directly.
            // In a mixed spill compare the text exactly without treating
            // small changes to ordinary numeric siblings as a new label.
            if (checkText && !ctx.AsBefore(result, other)) apart = true;
            // Even a positive product can change from odd to even after
            // scaling. Compare the result using the ordinary workbook
            // tolerances and its strict test for distinct integers.
            if (look is EvalContext.Totals or EvalContext.DirectProducts &&
                (ctx.Residual || difference && ctx.ProductSubtracted || whole && ctx.ProductDiffers))
            {
                bool strict = difference && ctx.ProductSubtracted || whole && ctx.ProductDiffers;
                // Allow the same small neighbourhood of zero on either
                // side of a matrix residual. Preserve exact zero when the
                // alternative is the original, unamplified residual.
                double unchanged = strict ? 0 : Math.Min(Math.Max(4E-15, ctx.ResidualSize), book.RelativeAllowance);
                if (!ctx.AsBefore(result, other, numeric: true, unchangedZero: unchanged, rawResidual: strict ? 0 : ctx.ResidualSize)) apart = true;
            }
            // Where nothing came out otherwise there are as many choices as at first. If not, some were held against others than their own.
            if (!apart && !ctx.Apart && ctx.Choices != choices)
            {
                apart = true;
                Miscounted ??= $"{definition.Text}: {choices} choices, {ctx.Choices} in look {look}";
            }
            same = same && Identical(result, other);
            if (book.FormulaTimeLimit > 0 && Stopwatch.GetElapsedTime(since).TotalMilliseconds > book.FormulaTimeLimit) apart = true;
        }
    }

    /// <summary>For the tests: the first formula that made another number of choices in a look though none came out otherwise. There should be none.</summary>
    internal static string? Miscounted;

    /// <summary>What a calculation gives where there is no number: Excel may have one there, or it here, for the last figure of what it is made of.</summary>
    static bool IsNoNumber(in Value v) => v.IsError && v.Error is ErrorCode.Div0 or ErrorCode.Num;

    /// <summary>For the tests: what a cell's formula gives in one look (EvalContext.Turn); empty where that comes to nothing.</summary>
    internal Value InLook(int look, Sheet sheet, int row, int col)
    {
        ctx.Weighing = true;
        try
        {
            bool quick = false;
            LookAt(look, book.Formulas.Definition(sheet.ColOrNull(col)!.Formulas![row] - 1), sheet, row, col, sheet.GetValue(row, col), out Value result, ref quick);
            return result;
        }
        finally
        {
            ctx.Weighing = false;
            ForgetViews();
        }
    }

    static bool Identical(in Value a, in Value b)
    {
        if (a.Kind != b.Kind) return false;
        if (a.Kind == ValueKind.Text) return string.Equals(a.Text, b.Text, StringComparison.Ordinal);
        if (a.Kind != ValueKind.Array) return a.Number == b.Number;
        ArrayValue x = a.AsArray, y = b.AsArray;
        if (x.Rows != y.Rows || x.Cols != y.Cols) return false;
        for (int k = 0; k < x.Count; k++)
        {
            if (x.Kinds[k] != y.Kinds[k]) return false;
            if (x.Kinds[k] == (byte)ValueKind.Text ? !string.Equals(x.Get(k).Text, y.Get(k).Text, StringComparison.Ordinal) : x.Numbers[k] != y.Numbers[k]) return false;
        }
        return true;
    }

    /// <summary>
    /// The formula in one look, and first the slight cells it reads, each from its own formula in the same look. False where a choice comes
    /// out otherwise and the result with it, and where the look comes to nothing: a cell that waits to be worked out again, a ring, something not calculated.
    /// </summary>
    /// <param name="quick">It is enough to ask how its comparisons come out. False afterwards where one came out otherwise, and the whole formula was worked out.</param>
    bool LookAt(int look, FormulaDefinition definition, Sheet sheet, int row, int col, Value before, out Value result, ref bool quick)
    {
        result = default;
        var cache = ctx.Cache;
        lookCaches ??= new RangeCache?[EvalContext.LastLook + 1];
        var own = lookCaches[look] ??= new RangeCache(book, cache);
        bool coarse = look is EvalContext.CoarseUp or EvalContext.CoarseDown;
        open.Clear();
        begun.Clear();
        try
        {
            while (true)
            {
                bool itself = open.Count == 0, unmet = false;
                var at = itself ? (Sheet: sheet, Row: row, Col: col) : open[^1];
                var of = definition;
                if (!itself)
                {
                    if (IsKnown(at, look)) { open.RemoveAt(open.Count - 1); continue; }
                    at = AnchorOf(at);
                    var column = at.Sheet.ColOrNull(at.Col);
                    if (column == null || !column.HasFormula(at.Row)) return false;
                    of = book.Formulas.Definition(column.Formulas![at.Row] - 1);
                }
                asked.Clear();
                Value v, first = itself ? before : default;
                // In a coarse look only what cuts a number at once decides anew. The other choices of a cell that is read stand as they were made at first.
                if (coarse && !itself) ctx.Exchange();
                try
                {
                    if (coarse && !itself)
                    {
                        (ctx.Turn, ctx.Cache, ctx.Comparing) = (0, cache, false);
                        first = Work(of, at.Sheet, at.Row, at.Col);
                        if (ctx.Blocked) return false;
                    }
                    (ctx.Turn, ctx.Cache, ctx.Comparing) = (look, own, coarse || itself);
                    if (itself && quick)
                    {
                        v = before;
                        if (!SameOrders(of, at.Sheet, at.Row, at.Col) && !ctx.Blocked) { quick = false; continue; }
                    }
                    else
                    {
                        v = Work(of, at.Sheet, at.Row, at.Col);
                        if (itself && !ctx.Blocked && IsNoNumber(before)) ctx.EndsIn(v);
                        unmet = ctx.Unmet;
                    }
                }
                finally
                {
                    PutBack();
                    if (coarse && !itself) ctx.Exchange();
                }
                if (ctx.Apart && !ctx.Blocked && (ctx.Crossed || ctx.SelectionInDoubt || ctx.TaintedByInput || ctx.TaintedByFunction || ctx.NotCalculated || !ctx.AsBefore(first, v))) return false;
                if (ctx.Blocked)
                {
                    if (asked.Count == 0) return false;
                    begun.Add(at);
                    foreach (var cell in asked)
                    {
                        if (begun.Contains(AnchorOf(cell))) return false;
                        open.Add(cell);
                    }
                    continue;
                }
                if (unmet || ctx.ReadCircular || ctx.NotCalculated) return false;
                if (itself) { result = v; return true; }
                if (!Keep(look, of, at, v)) return false;
                begun.Remove(at);
                open.RemoveAt(open.Count - 1);
            }
        }
        finally
        {
            ctx.Cache = cache;
            ctx.Turn = 0;
            ctx.Comparing = false;
        }
    }

    /// <summary>Whether the comparisons by which the formula decided come out in this look as at first (EvalContext.SameOrders). False too where that cannot be told.</summary>
    bool SameOrders(FormulaDefinition definition, Sheet sheet, int row, int col)
    {
        ctx.Begin(sheet, row, col, definition.Kind);
        EvalContext.Now = ctx;
        try { return ctx.SameOrders(); }
        catch (Declining) { return false; }
        catch (OutOfMemoryException) { ctx.Cache.Clear(); return false; }
        finally { EvalContext.Now = null; }
    }

    static bool IsKnown((Sheet Sheet, int Row, int Col) at, int look) =>
        at.Sheet.ColOrNull(at.Col)?.View is { } view && at.Row < view.Known.Length && (view.Known[at.Row] & ColumnView.Bit(look)) != 0;

    /// <summary>The cell whose formula fills this one.</summary>
    static (Sheet Sheet, int Row, int Col) AnchorOf((Sheet Sheet, int Row, int Col) at)
    {
        if (at.Sheet.Spills.Count == 0 || at.Sheet.ColOrNull(at.Col)?.HasFormula(at.Row) != false) return at;
        return at.Sheet.SpillAt(at.Row, at.Col) is { } spill ? (at.Sheet, spill.Row, spill.Col) : at;
    }

    // When the separation proof below cannot cover a column, many MATCH
    // formulas ask the same question of each projected column. Only reuse
    // complete looks at this exact range. A write invalidates both the
    // column view and the corresponding range index.
    MatchProbe RepeatedMatch(FuncNode call, FormulaKind kind, Sheet sheet, int row, int col, in Value answer)
    {
        if (!answer.IsNumber || ctx.Theirs || ctx.Looking || kind == FormulaKind.Fixed || book.StopAsked ||
            call.Args is not [CellRefNode cell, AreaRefNode table, ConstNode zero] ||
            !zero.Value.IsNumber || zero.Value.Number != 0 ||
            !table.Ref.Resolve(sheet, row, col, out var keys) || keys.Cols != 1 ||
            keys.Sheet.ColOrNull(keys.Col0) is not { View: { SearchReady: false, Shifts: not null } view,
                AnyDoubt: false, DirtyCount: 0, CircularCount: 0, NotCalculatedCount: 0 } ||
            view.CheckedTo != keys.Row1 || view.CheckedFrom != keys.Row0 ||
            !cell.Ref.Resolve(sheet, row, col, out var member) || member.Sheet != keys.Sheet ||
            member.Col0 != keys.Col0 || member.Row0 < keys.Row0 || member.Row0 > keys.Row1)
            return default;
        return new(view, keys, member.Row0);
    }

    readonly record struct MatchProbe(ColumnView? View, RangeArea Keys, int Member)
    {
        ColumnView.Cells? Complete(int look)
        {
            if (View!.Looks[look] is not { } cells ||
                cells.AskedFrom != Keys.Row0 || cells.AskedTo != Keys.Row1 ||
                cells.From > Keys.Row0 || cells.To < Keys.Row1 ||
                (View.Known[Member] & ColumnView.Bit(look)) == 0 ||
                cells.Kinds[Member] != (byte)ValueKind.Number ||
                cells.Asked.Difference || cells.Asked.Product || cells.Asked.Residual ||
                // Even the coarsest AsBefore allowance must be less than one row.
                EvalContext.Gap(cells.Asked.Level) * Keys.Rows >= 1) return null;
            return cells;
        }

        // A different projected number at the original hit proves that
        // MATCH must choose another row. This can only withhold a result.
        public bool Separated(int position)
        {
            int hit = Keys.Row0 + position - 1;
            return hit >= Keys.Row0 && hit < Member &&
                Complete(EvalContext.Totals) is { Asked.Hairs: not 0 } &&
                Complete(EvalContext.CoarseUp) is { } cells &&
                (View!.Known[hit] & ColumnView.Bit(EvalContext.CoarseUp)) != 0 &&
                cells.Kinds[hit] == (byte)ValueKind.Number && cells.Numbers[hit] != cells.Numbers[Member];
        }

        // In an exact look the first position in the ordinary MATCH
        // index is the whole result. Together needs a nearby search.
        public bool TryReplay(int look, RangeCache? cache, out int position)
        {
            position = 0;
            if (Complete(look) is not { } cells || cache?.PreparedIndex(Keys) is not { } index ||
                !index.Numbers.TryGetValue(cells.Numbers[Member], out int i)) return false;
            position = i + 1;
            return true;
        }
    }

    // Exact search for a member of its own column. When distinct keys
    // cannot meet and all ties move as one, the first matching position
    // stays fixed. If only Together could change it, run that look in full.
    bool FixedPlace(FormulaDefinition def, Sheet sheet, int row, int col, in Value answer, out bool moves, out bool together)
    {
        together = moves = false;
        if (!answer.IsNumber || ctx.Theirs || ctx.Looking || RangeCache.Nothing ||
            ctx.CheckDifference || ctx.Residual || ctx.Apart || def.Kind == FormulaKind.Fixed ||
            def.Root is not FuncNode call || call.Args is not [CellRefNode cell, AreaRefNode table, ..] ||
            !table.Ref.Resolve(sheet, row, col, out var keys) || keys.Cols != 1 || keys.Rows is < 256 or > 100000 ||
            !cell.Ref.Resolve(sheet, row, col, out var member) || member.Sheet != keys.Sheet ||
            member.Col0 != keys.Col0 || member.Row0 < keys.Row0 || member.Row0 > keys.Row1) return false;
        var args = call.Args;
        switch (call.Def.Name)
        {
            case "XLOOKUP" when args is [_, _, AreaRefNode results]:
                if (!results.Ref.Resolve(sheet, row, col, out var amounts) || amounts.Cols != 1 || amounts.Rows != keys.Rows ||
                    amounts.Sheet.ColOrNull(amounts.Col0) is not { Formulas: null, Flags: null, AnyDoubt: false }) return false;
                break;
            case "VLOOKUP" when args is [_, _, ConstNode one, ConstNode exact] &&
                one.Value.IsNumber && one.Value.Number == 1 && exact.Value.Kind is ValueKind.Number or ValueKind.Boolean && exact.Value.Number == 0:
                moves = true;
                break;
            case "MATCH" when args is [_, _, ConstNode zero] && zero.Value.IsNumber && zero.Value.Number == 0:
            case "XMATCH" when args.Length == 2:
                break;
            default: return false;
        }
        if (keys.Sheet.ColOrNull(keys.Col0) is not { View: { Shifts: not null } view, AnyDoubt: false,
            DirtyCount: 0, CircularCount: 0, NotCalculatedCount: 0 } column || keys.Row1 >= column.Capacity) return false;
        // Only one range per view. Sliding ranges should not repeatedly sort.
        if (view.CheckedTo == -1)
        {
            view.CheckedFrom = keys.Row0;
            view.CheckedTo = keys.Row1;
            view.SearchReady = false;
            try { view.SearchReady = CheckKeys(keys, column, view); }
            catch (OutOfMemoryException) { return false; }
        }
        if (!view.SearchReady) { recheckMatches = true; return false; }
        if (view.CheckedFrom != keys.Row0 || view.CheckedTo != keys.Row1) return false;
        ulong flags = view.Known[member.Row0];
        if ((flags & ColumnView.UncertainKey) != 0) return false;
        together = (flags & ColumnView.CheckTogether) != 0;
        moves &= view.Shifts[member.Row0].Outward != 0;
        return true;
    }

    bool CheckKeys(in RangeArea keys, Column column, ColumnView view)
    {
        if (view.Looks[EvalContext.Totals] is not { } totals || !ctx.Cache.Fits(keys.Rows * 2L)) return false;
        int level = 0;
        for (int r = keys.Row0; r <= keys.Row1; r++)
        {
            if ((r & 1023) == 0 && book.StopAsked) throw new CalculationStopped();
            if (column.Kinds[r] != (byte)ValueKind.Number || column.Numbers[r] is not (> 1E-30 and < 1E30)) return false;
            var known = view.Known[r];
            if ((known & ColumnView.Bit(EvalContext.Totals)) == 0 || totals.Kinds[r] != (byte)ValueKind.Number ||
                column.Numbers[r] != totals.Numbers[r] ||
                (known & (ColumnView.ProductBit | ColumnView.DifferenceBit | ColumnView.ResidualBit)) != 0) return false;
            if (column.Flags == null || (column.Flags[r] & (byte)CellFlags.Slight) == 0) continue;
            var shift = view.Shifts![r];
            if (shift.Outward < Math.BitIncrement(column.Numbers[r]) - column.Numbers[r]) return false;
            level = Math.Max(level, (int)(known >> ColumnView.LevelAt));
        }
        // BoundedShift checked both directions against the recorded level.
        // Allow two coarse moves plus the 4.1-unit Nearby test and rounding.
        // Equal keys must move identically, including the Parted patterns.
        double gap = EvalContext.Gap(level);
        var numbers = column.Numbers.AsSpan(keys.Row0, keys.Rows).ToArray();
        var rows = new int[keys.Rows];
        for (int i = 0; i < rows.Length; i++) rows[i] = keys.Row0 + i;
        Array.Sort(numbers, rows);
        // Split at gaps that no possible movement can bridge. A single
        // close pair need not cost every other key a full set of looks.
        // Together alone compares the projected keys using the largest
        // level anywhere in the range. The exact searches in all other
        // looks need only the movement bounds for the two keys involved.
        for (int start = 0; start < rows.Length;)
        {
            int end = start + 1;
            ulong check = 0;
            while (end < rows.Length)
            {
                if ((end & 1023) == 0 && book.StopAsked) throw new CalculationStopped();
                double apart = numbers[end] - numbers[end - 1];
                if (apart > numbers[end] * gap) break;
                int left = rows[end - 1], right = rows[end];
                if (apart == 0)
                {
                    if (view.Hairs[left] != view.Hairs[right] || view.Shifts![left] != view.Shifts[right])
                        check |= ColumnView.UncertainKey;
                }
                else
                {
                    int pair = Math.Max((int)(view.Known[left] >> ColumnView.LevelAt),
                        (int)(view.Known[right] >> ColumnView.LevelAt));
                    check |= apart <= numbers[end] * EvalContext.Gap(pair) ? ColumnView.UncertainKey : ColumnView.CheckTogether;
                }
                end++;
            }
            // Apply the most conservative requirement to every member,
            // including both ends of a chain of close neighbours.
            for (; start < end; start++)
            {
                if ((start & 1023) == 0 && book.StopAsked) throw new CalculationStopped();
                ref ulong entry = ref view.Known[rows[start]];
                entry = (entry & ~ColumnView.SearchBits) | check;
            }
        }
        return true;
    }

    // A one-sided test against a member of its own range always ties the
    // member itself, including its 15-figure text conversion. Only an
    // isolated member surrounded by sufficiently large gaps qualifies.
    bool FixedCut(FuncNode call, FormulaKind kind, Sheet sheet, int row, int col, in Value result)
    {
        if (!result.IsNumber || ctx.Theirs || ctx.Looking || RangeCache.Nothing ||
            ctx.CheckDifference || ctx.Residual || ctx.Apart || ctx.TaintedByInput ||
            ctx.TaintedByFunction || kind == FormulaKind.Fixed) return false;

        var args = call.Args;
        int first = call.Def.Name == "COUNTIFS" ? 0 : 1;
        if (args.Length != first + 4 ||
            args[first] is not AreaRefNode a ||
            args[first + 1] is not BinaryNode { Op: '&', Left: ConstNode prefix, Right: CellRefNode p } ||
            !prefix.Value.IsText || prefix.Value.Text is not ("<" or "<=" or ">" or ">=") ||
            !a.Ref.Resolve(sheet, row, col, out var keys) || keys.Cols != 1 || keys.Rows is < 256 or > 100000 ||
            !p.Ref.Resolve(sheet, row, col, out var pivot) ||
            keys.Sheet != pivot.Sheet || keys.Col0 != pivot.Col0 || pivot.Row0 < keys.Row0 || pivot.Row0 > keys.Row1 ||
            keys.Sheet.ColOrNull(keys.Col0) is not { View: { Shifts: not null } view, AnyDoubt: false,
                DirtyCount: 0, CircularCount: 0, NotCalculatedCount: 0 } column ||
            keys.Row1 >= column.Capacity) return false;

        // One bound per column, discarded as soon as any of its rows change.
        if (view.CutTo == -1)
        {
            view.CutGap = CutAllowance(keys, column, view);
            view.CutFrom = keys.Row0;
            view.CutTo = keys.Row1;
        }
        // Gap allows sixteen coarse displacements. Double it here because
        // a neighbour can have a larger scale than the member itself.
        double gap = view.CutGap;
        if (gap <= 0 || view.CutFrom != keys.Row0 || view.CutTo != keys.Row1) return false;
        gap = Math.Max(gap, EvalContext.Gap(ctx.Level));
        if (ctx.Cache.Prepared(keys, ordered: true) is not { } stats) return false;
        double key = column.Numbers[pivot.Row0];
        var (from, to) = stats.Position(key, 2 * gap * key);
        if (to - from != 1) return false;

        // A joined numeric criterion can itself be disputed at a decimal
        // midpoint. Check every distinct projection of the pivot directly.
        // The Parted looks use either FarUp or FarDown for a single number.
        var shift = view.Shifts[pivot.Row0];
        if (shift.Outward <= 0 || !HairSets.IsOne(view.Hairs[pivot.Row0])) return false;
        for (int look = EvalContext.CoarseUp; look <= EvalContext.Beside; look++)
        {
            double x = EvalContext.Project(look, key, view.Hairs[pivot.Row0], shift.Outward, shift.Inward, out bool finite);
            if (!finite || x is not (> 1E-5 and < 1E14)) return false;
            double joined = Value.To15(x, out double alternative);
            if (alternative != 0 || Value.Order15(x, joined) != 0) return false;
        }

        // A fixed measure cannot change with the keys. Exclude cancellation:
        // Together may turn even an unchanged small total into zero.
        if (first == 1)
        {
            if (!LiteralRange(args[0], out var amounts) ||
                ctx.Cache.Prepared(amounts, ordered: false) is not { } measure) return false;
            ref readonly var m = ref measure.A;
            if (m.Count != keys.Rows || m.Min < 0 || m.Max > 1E100) return false;
        }
        // A literal gate is compared with the same literal on each pass,
        // except that Nearby can merge two close numbers in Together.
        if (!LiteralRange(args[first + 2], out var gate) || args[first + 3] is not ConstNode literal ||
            !literal.Value.IsText) return false;
        var test = Criterion.Parse(literal.Value);
        if (!test.IsNumberTest || test.Op is not ('G' or 'L' or '>' or '<') ||
            !double.IsFinite(test.Number) || Math.Abs(test.Number) > 1E100) return false;
        if (ctx.Cache.Prepared(gate, ordered: true) is not { } g || g.Count != keys.Rows ||
            g.Position(test.Number, gap * Math.Abs(test.Number)) != g.Position(test.Number)) return false;
        return true;

        bool LiteralRange(Node node, out RangeArea range)
        {
            range = default;
            return node is AreaRefNode area && area.Ref.Resolve(sheet, row, col, out range) &&
                range.Cols == 1 && range.Rows == keys.Rows &&
                range.Sheet.ColOrNull(range.Col0) is { Formulas: null, Flags: null, AnyDoubt: false, DirtyCount: 0 };
        }
    }

    double CutAllowance(in RangeArea keys, Column column, ColumnView view)
    {
        if (view.Looks[EvalContext.Totals] is not { } totals) return 0;
        int level = 0;
        for (int r = keys.Row0; r <= keys.Row1; r++)
        {
            if ((r & 1023) == 0 && book.StopAsked) throw new CalculationStopped();
            if (column.Kinds[r] != (byte)ValueKind.Number || column.Numbers[r] is not (> 1E-30 and < 1E30)) return 0;
            var known = view.Known[r];
            if ((known & ColumnView.Bit(EvalContext.Totals)) == 0 || totals.Kinds[r] != (byte)ValueKind.Number ||
                column.Numbers[r] != totals.Numbers[r] ||
                (known & (ColumnView.ProductBit | ColumnView.DifferenceBit | ColumnView.ResidualBit)) != 0) return 0;
            if (column.Flags == null || (column.Flags[r] & (byte)CellFlags.Slight) == 0) return 0;
            if (view.Shifts![r].Outward < Math.BitIncrement(column.Numbers[r]) - column.Numbers[r]) return 0;
            level = Math.Max(level, (int)(known >> ColumnView.LevelAt));
        }
        return EvalContext.Gap(level);
    }

    // Totals has already visited these cells in dependency order. For a
    // single terminal shift of literal inputs each uncertainty look has the
    // same starting value, key and distances. Reuse those three facts,
    // never the selected row or its eligibility.
    static bool Terminal(Node node, Sheet sheet, int row, int col)
    {
        static bool Literal(Sheet s, int r, int c) =>
            s.ColOrNull(c) is { Formulas: null, Flags: null, AnyDoubt: false } input &&
            r < input.Capacity && input.Kinds[r] == (byte)ValueKind.Number;

        if (node is FuncNode { Def.Name: "STDEV.S" or "STDEV", Args: [AreaRefNode data] })
        {
            if (!data.Ref.Resolve(sheet, row, col, out var area) || area.Rows != 1 || area.Cols is < 2 or > 16) return false;
            for (int c = area.Col0; c <= area.Col1; c++)
                if (!Literal(area.Sheet, area.Row0, c)) return false;
            return true;
        }
        CellRefNode? arg = node switch
        {
            FuncNode { Def.Name: "LN", Args: [CellRefNode a] } => a,
            FuncNode { Def.Name: "LN", Args: [BinaryNode { Op: '+', Left: CellRefNode a, Right: ConstNode { Value.IsNumber: true } }] } => a,
            BinaryNode { Op: '^', Left: CellRefNode a, Right: ConstNode { Value.IsNumber: true } } => a,
            BinaryNode { Op: '^', Left: CellRefNode a, Right: BinaryNode { Op: '/', Left: ConstNode { Value.IsNumber: true }, Right: ConstNode { Value.IsNumber: true } } } => a,
            _ => null
        };
        return arg != null && arg.Ref.Resolve(sheet, row, col, out var cell) && Literal(cell.Sheet, cell.Row0, cell.Col0);
    }

    /// <summary>What a cell's own formula gave in a look stands in the cell for that look, and in the cells it fills. False where the array has another size.</summary>
    bool Keep(int look, FormulaDefinition definition, (Sheet Sheet, int Row, int Col) at, Value v)
    {
        if (definition.Kind == FormulaKind.Fixed) v = Shaped(v, definition.FixedRows, definition.FixedCols);
        else if (v.Kind == ValueKind.Array && v.AsArray.Count == 0) v = Value.Err(ErrorCode.Calc);
        var filled = at.Sheet.Spills.Count == 0 ? null : at.Sheet.SpillAnchoredAt(at.Row, at.Col);
        int rows = filled?.Rows ?? 1, cols = filled?.Cols ?? 1;
        var array = v.Kind == ValueKind.Array ? v.AsArray : null;
        if ((array?.Rows ?? 1) != rows || (array?.Cols ?? 1) != cols) return false;
        ulong bits = ColumnView.Bit(look);
        // What stands behind the cell is taken from the first look alone, through which every cell goes: what a reader finds must not hang on which looks others have had.
        bool first = look == EvalContext.Totals;
        if (first)
        {
            bits |= (ulong)ctx.Level << ColumnView.LevelAt;
            if (ctx.CheckDifference) bits |= ColumnView.DifferenceBit;
            if (ctx.ProductDiffers) bits |= ColumnView.ProductBit;
            if (ctx.Residual) bits |= ColumnView.ResidualBit;
        }
        for (int j = 0; j < cols; j++)
        {
            var column = at.Sheet.Columns[at.Col + j]!;
            if (at.Row + rows > column.Capacity || ViewOf(column, look) is not { } view) return false;
            var cells = view.Looks[look]!;
            if (first && column.FormulaCount >= 256 && !RangeCache.Nothing && v.IsNumber &&
                definition.Kind != FormulaKind.Fixed && !ctx.Looking && !ctx.Theirs &&
                !ctx.TaintedByInput && !ctx.TaintedByFunction && !ctx.Apart && !ctx.ProductDiffers &&
                !ctx.Residual && !ctx.CheckDifference && ctx.BoundedShift(v.Number) &&
                Terminal(definition.Root, at.Sheet, at.Row, at.Col))
            {
                long bytes = 16L * view.Known.Length;
                if (view.Shifts == null && shiftBytes + bytes <= MaxShiftBytes && viewBytes + bytes <= ManyViewBytes)
                {
                    view.Shifts = new (double, double)[view.Known.Length];
                    viewBytes += bytes;
                    shiftBytes += bytes;
                }
                if (view.Shifts != null) view.Shifts[at.Row] = (ctx.LastShift.Outward, ctx.LastShift.Inward);
            }
            for (int i = 0; i < rows; i++)
            {
                Value item = array == null ? v : array.Get(i * cols + j);
                if (item.IsEmpty) item = Value.Num(0);
                else if (item.Kind == ValueKind.Number && !double.IsFinite(item.Number)) item = Value.Err(ErrorCode.Num);
                view.Write(cells, at.Row + i, item);
                view.Known[at.Row + i] |= bits;
                if (first) view.Hairs[at.Row + i] = array?.Hairs is { } hairs ? Sets.With(array.Behind, hairs[i * cols + j]) : ctx.Hairs;
            }
        }
        return true;
    }

    /// <summary>The column as it is in a look; null where that would take too much room.</summary>
    ColumnView? ViewOf(Column column, int look)
    {
        var view = column.View;
        if (view == null)
        {
            column.View = view = new ColumnView(column.Capacity);
            viewed.Add(column);
            viewBytes += 16L * column.Capacity;
        }
        if (view.Looks[look] == null)
        {
            if ((viewBytes += 9L * column.Capacity) > MostViewBytes) return null;
            view.Looks[look] = new ColumnView.Cells(column.Capacity);
        }
        return view;
    }

    /// <summary>
    /// Makes the rows of a column that holds slight cells ready to be read in a look: the cells of the look stand in the place of its own
    /// until PutBack. False where slight cells among them are still to be worked out; they are asked for.
    /// </summary>
    internal bool Show(EvalContext ctx, Sheet sheet, int col, Column column, int row0, int row1)
    {
        if (ViewOf(column, ctx.Turn) is not { } view) { ctx.Block(new RangeArea(sheet, row0, col, row0, col)); return false; }
        var cells = view.Looks[ctx.Turn]!;
        if (view.Shown == 0)
        {
            (view.Numbers, view.Kinds, view.Texts) = (column.Numbers, column.Kinds, column.Texts);
            (column.Numbers, column.Kinds, column.Texts) = (cells.Numbers, cells.Kinds, cells.Texts);
            view.Shown = ctx.Turn;
            shown.Add((column, view));
        }
        pairs = null; askedPair = false;
        row1 = Math.Min(row1, view.Known.Length - 1);
        if (row0 > row1) return true;
        ulong bit = ColumnView.Bit(ctx.Turn);
        bool first = ctx.Turn == EvalContext.Totals;
        var known = view.Known;
        var flags = column.Flags;
        bool ready = true;
        ColumnView.Behind behind = default;
        if (row0 == row1) Read(row0);
        else if (row0 == cells.AskedFrom && row1 == cells.AskedTo) behind = cells.Asked;
        else
        {
            // The rows that are not in the stretch which is known already. A range that lies beside that makes it longer, a longer one takes its place.
            bool joins = cells.From <= cells.To && row0 <= cells.To + 1 && row1 >= cells.From - 1;
            if (!joins && row1 - row0 > cells.To - cells.From)
            {
                Array.Clear(cells.Blocks);
                (cells.From, cells.To, joins) = (row0, row0 - 1, true);
            }
            int taken = 0;
            if (joins)
            {
                int from = cells.From, to = cells.To;
                for (int r = row0; r < from; r++) Join(r);
                for (int r = Math.Max(row0, to + 1); r <= row1; r++) Join(r);
                // A stretch with a gap is none.
                if (ready) (cells.From, cells.To) = (Math.Min(row0, from), Math.Max(row1, to)); else (cells.From, cells.To, cells.AskedTo) = (0, -1, -1);
            }
            if (ready)
            {
                behind = default;
                for (int r = row0; r <= row1;)
                {
                    EvalContext.Steps(ref taken);
                    if (joins && r % ColumnView.Cells.BlockRows == 0 && r + ColumnView.Cells.BlockRows - 1 <= row1)
                    {
                        behind.Add(cells.Blocks[r / ColumnView.Cells.BlockRows], Sets);
                        r += ColumnView.Cells.BlockRows;
                    }
                    else Read(r++);
                }
                if (ready) (cells.AskedFrom, cells.AskedTo, cells.Asked) = (row0, row1, behind);
            }

            void Join(int r)
            {
                EvalContext.Steps(ref taken);
                behind = default;
                Read(r);
                cells.Blocks[r / ColumnView.Cells.BlockRows].Add(behind, Sets);
            }
        }
        if (!ready) { ctx.Block(new RangeArea(sheet, row0, col, row1, col)); return false; }
        ctx.Hairs = Sets.With(ctx.Hairs, behind.Hairs);
        if (behind.Loose) ctx.Loose++;
        ctx.CheckDifference |= behind.Difference;
        ctx.ProductDiffers |= behind.Product;
        if (behind.Residual)
        {
            ctx.Residual = true;
            ctx.ResidualSize = Math.Max(ctx.ResidualSize, behind.ResidualSize);
        }
        ctx.Level = Math.Max(ctx.Level, behind.Level);
        ctx.Around = ctx.Around.With(behind.Largest);
        return true;

        void Read(int r)
        {
            bool isSlight = flags != null && (flags[r] & (byte)CellFlags.Slight) != 0;
            if ((known[r] & bit) == 0)
            {
                if (isSlight)
                {
                    if (ctx.Turn is EvalContext.Totals or EvalContext.DirectProducts ||
                        view.Shifts == null || view.Shifts[r].Outward == 0 || ctx.Looking || ctx.Theirs)
                    {
                        asked.Add((sheet, r, col));
                        ready = false;
                        return;
                    }
                    var shift = view.Shifts[r];
                    cells.Kinds[r] = (byte)ValueKind.Number;
                    cells.Numbers[r] = EvalContext.Project(ctx.Turn, view.Looks[EvalContext.Totals]!.Numbers[r],
                        view.Hairs[r], shift.Outward, shift.Inward, out _);
                }
                else
                {
                    byte kind = view.Kinds[r];
                    cells.Kinds[r] = kind;
                    cells.Numbers[r] = view.Numbers[r];
                    if (kind == (byte)ValueKind.Text)
                    {
                        if (cells.Texts == null) column.Texts = cells.Texts = new string?[known.Length];
                        cells.Texts[r] = view.Texts![r];
                    }
                }
                known[r] |= bit;
            }
            if (!isSlight) return;
            behind.Add(new ColumnView.Behind
            {
                Hairs = first ? view.Hairs[r] : 0,
                Loose = view.Hairs[r] != 0,
                Difference = (known[r] & ColumnView.DifferenceBit) != 0,
                Product = (known[r] & ColumnView.ProductBit) != 0,
                Residual = (known[r] & ColumnView.ResidualBit) != 0,
                ResidualSize = (known[r] & ColumnView.ResidualBit) != 0 && view.Numbers[r] == 0 &&
                    cells.Kinds[r] == (byte)ValueKind.Number ? Math.Abs(cells.Numbers[r]) : 0,
                Level = (int)(known[r] >> ColumnView.LevelAt),
                Largest = cells.Kinds[r] != (byte)ValueKind.Number ? default
                    : new(Math.Abs(cells.Numbers[r]), view.Kinds[r] == (byte)ValueKind.Number ? Math.Abs(cells.Numbers[r] - view.Numbers[r]) : 0),
            }, Sets);
        }
    }

    /// <summary>Every column has its own cells again.</summary>
    void PutBack()
    {
        foreach (var (column, view) in shown)
        {
            (column.Numbers, column.Kinds, column.Texts) = (view.Numbers, view.Kinds, view.Texts);
            (view.Numbers, view.Kinds, view.Texts, view.Shown) = ([], [], null, 0);
        }
        shown.Clear();
        pairs = null; askedPair = false;
    }

    /// <summary>Whether one of the slight cells read in this look holds the first number, and the second in the look.</summary>
    internal bool AsCell(double ours, double other)
    {
        // A scalar usually asks just once. Look for that pair directly, building the index only
        // on a second question about the same cells (as can happen for an array result).
        if (!askedPair)
        {
            askedPair = true;
            foreach (var (column, view) in shown)
            {
                if (column.Flags is not { } flags) continue;
                ulong bit = ColumnView.Bit(view.Shown);
                var values = view.Numbers.AsSpan(0, flags.Length);
                for (int r = 0; r < values.Length; r++)
                {
                    int next = values[r..].IndexOf(ours);
                    if (next < 0) break;
                    r += next;
                    if ((flags[r] & (byte)CellFlags.Slight) != 0 && (view.Known[r] & bit) != 0 &&
                        view.Kinds[r] == (byte)ValueKind.Number && column.Numbers[r].Equals(other)) return true;
                }
            }
            return false;
        }
        if (pairs == null)
        {
            pairs = [];
            foreach (var (column, view) in shown)
            {
                if (column.Flags is not { } flags) continue;
                ulong bit = ColumnView.Bit(view.Shown);
                for (int r = 0; r < flags.Length; r++)
                    if ((flags[r] & (byte)CellFlags.Slight) != 0 && (view.Known[r] & bit) != 0 && view.Kinds[r] == (byte)ValueKind.Number) pairs.Add((view.Numbers[r], column.Numbers[r]));
            }
        }
        return pairs.Contains((ours, other));
    }

    /// <summary>Whether the cell, and the cells its array fills, hold a slight number: kept with them for whatever reads them.</summary>
    void MarkSlight(Sheet sheet, Column column, int row, int col)
    {
        Mark(column, row, row);
        if (sheet.Spills.Count == 0 || sheet.SpillAnchoredAt(row, col) is not { } filled) return;
        for (int j = 0; j < filled.Cols; j++) Mark(sheet.Columns[col + j]!, j == 0 ? row + 1 : row, row + filled.Rows - 1);

        void Mark(Column of, int row0, int row1)
        {
            if (row0 > row1 || (!slight && of.SlightCount == 0 && of.View == null)) return;
            for (int r = row0; r <= row1; r++) of.SetSlight(r, slight);
            // What they are in the looks was worked out before this, and so was what the looks keep of ranges with them (RangeCache).
            if (of.View is { } view && view.Knows(row0, row1)) of.TouchRows(row0, row1, ++book.Clock);
        }
    }
}
