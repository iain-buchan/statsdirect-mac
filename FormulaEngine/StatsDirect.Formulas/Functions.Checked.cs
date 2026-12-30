#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace StatsDirect.Formulas;

internal static partial class FunctionTable
{
    /// <summary>
    /// The checked list. A function is on it only when this project's tests compare its results here with R, with a
    /// closed form, or with values worked out by hand, and the tests say so by name: the test run fails if this list
    /// and the functions the tests cover are not the same. A result that used any other function is shown for viewing
    /// only and may not enter an analysis.
    /// </summary>
    static readonly string[] CheckedNames =
    [
        "ABS", "ACOS", "AND", "ASIN", "ATAN", "ATAN2", "AVEDEV", "AVERAGE", "AVERAGEIF", "AVERAGEIFS", "BINOM.DIST",
        "BINOMDIST", "CEILING", "CEILING.MATH", "CHIDIST", "CHIINV", "CHISQ.DIST", "CHISQ.DIST.RT", "CHISQ.INV",
        "CHISQ.INV.RT", "CHOOSE", "COLUMN", "COLUMNS", "COMBIN", "CONCAT", "CONCATENATE", "CONFIDENCE",
        "CONFIDENCE.NORM", "CONFIDENCE.T", "CORREL", "COS", "COSH", "COUNT", "COUNTA", "COUNTBLANK", "COUNTIF",
        "COUNTIFS", "COVAR", "COVARIANCE.P", "COVARIANCE.S", "DATE", "DATEDIF", "DAY", "DEGREES", "DEVSQ", "ERROR.TYPE", "EVEN",
        "EXACT", "EXP", "EXPON.DIST", "EXPONDIST", "F.DIST", "F.DIST.RT", "F.INV", "F.INV.RT", "FACT", "FALSE",
        "FDIST", "FILTER", "FIND", "FINV", "FISHER", "FISHERINV", "FLOOR", "FLOOR.MATH", "FORECAST",
        "FORECAST.LINEAR", "GAMMALN", "GAMMALN.PRECISE", "GCD", "GEOMEAN", "HARMEAN", "HLOOKUP", "IF", "IFERROR",
        "IFNA", "IFS", "INDEX", "INDIRECT", "INT", "INTERCEPT", "ISBLANK", "ISERR", "ISERROR", "ISEVEN", "ISFORMULA",
        "ISLOGICAL", "ISNA", "ISNONTEXT", "ISNUMBER", "ISODD", "ISTEXT", "KURT", "LARGE", "LCM", "LEFT", "LEN", "LN",
        "LOG", "LOG10", "LOOKUP", "LOWER", "MATCH", "MAX", "MAXIFS", "MEDIAN", "MID", "MIN", "MINIFS", "MOD", "MODE",
        "MODE.SNGL", "MONTH", "MROUND", "N", "NA", "NORM.DIST", "NORM.INV", "NORM.S.DIST", "NORM.S.INV", "NORMDIST",
        "NORMINV", "NORMSDIST", "NORMSINV", "NOT", "ODD", "OFFSET", "OR", "PEARSON", "PERCENTILE", "PERCENTILE.EXC",
        "PERCENTILE.INC", "PERCENTRANK", "PERCENTRANK.INC", "PERMUT", "PI", "POISSON", "POISSON.DIST", "POWER",
        "PRODUCT", "PROPER", "QUARTILE", "QUARTILE.EXC", "QUARTILE.INC", "QUOTIENT", "RADIANS", "RANK", "RANK.AVG",
        "RANK.EQ", "REPLACE", "REPT", "RIGHT", "ROUND", "ROUNDDOWN", "ROUNDUP", "ROW", "ROWS", "RSQ", "SEARCH",
        "SEQUENCE", "SIGN", "SIN", "SINH", "SKEW", "SKEW.P", "SLOPE", "SMALL", "SORT", "SQRT", "SQRTPI",
        "STANDARDIZE", "STDEV", "STDEV.P", "STDEV.S", "STDEVP", "STEYX", "SUBSTITUTE", "SUM", "SUMIF", "SUMIFS",
        "SUMPRODUCT", "SUMSQ", "SUMX2MY2", "SUMX2PY2", "SUMXMY2", "SWITCH", "T", "T.DIST", "T.DIST.2T", "T.DIST.RT",
        "T.INV", "T.INV.2T", "TAN", "TANH", "TDIST", "TEXTJOIN", "TINV", "TRANSPOSE", "TRIM", "TRIMMEAN", "TRUE",
        "TRUNC", "TYPE", "UNICHAR", "UNICODE", "UNIQUE", "UPPER", "VAR", "VAR.P", "VAR.S", "VARP", "VLOOKUP",
        "WEEKDAY", "XLOOKUP", "XOR", "YEAR",
        // The second set (28 December 2026): more distributions and the tests of significance.
        "BETA.DIST", "BETA.INV", "BETADIST", "BETAINV", "BINOM.DIST.RANGE", "BINOM.INV", "CHISQ.TEST", "CHITEST",
        "CRITBINOM", "ERF", "ERF.PRECISE", "ERFC", "ERFC.PRECISE", "F.TEST", "FTEST", "GAMMA", "GAMMA.DIST",
        "GAMMA.INV", "GAMMADIST", "GAMMAINV", "GAUSS", "HYPGEOM.DIST", "HYPGEOMDIST", "LOGINV", "LOGNORM.DIST",
        "LOGNORM.INV", "LOGNORMDIST", "NEGBINOM.DIST", "NEGBINOMDIST", "PHI", "T.TEST", "TTEST", "WEIBULL",
        "WEIBULL.DIST", "Z.TEST", "ZTEST",
        // The third set (28 December 2026): values counted with text and logical values, how numbers are spread,
        // counting, matrices and lines by least squares.
        "AVERAGEA", "COMBINA", "FACTDOUBLE", "FREQUENCY", "GROWTH", "LINEST", "LOGEST", "MAXA", "MDETERM", "MINA",
        "MINVERSE", "MMULT", "MODE.MULT", "MULTINOMIAL", "MUNIT", "PERCENTRANK.EXC", "PERMUTATIONA", "PROB",
        "SERIESSUM", "STDEVA", "STDEVPA", "TREND", "VARA", "VARPA",
        // The fourth set (28 December 2026): the everyday functions, each
        // held to R, to the calendar counted by hand or to the examples of Excel's documentation.
        "ACOSH", "ACOT", "ACOTH", "ADDRESS", "ARABIC", "AREAS", "ARRAYTOTEXT", "ASINH", "ATANH", "BASE", "BITAND",
        "BITLSHIFT", "BITOR", "BITRSHIFT", "BITXOR", "CEILING.PRECISE", "CHOOSECOLS", "CHOOSEROWS", "CLEAN", "COT",
        "COTH", "CSC", "CSCH", "DAYS360", "DECIMAL", "DELTA", "DROP", "ECMA.CEILING", "EXPAND",
        "FLOOR.PRECISE", "GESTEP", "HSTACK", "HYPERLINK", "ISO.CEILING", "ISOWEEKNUM", "ISREF", "NETWORKDAYS",
        "NETWORKDAYS.INTL", "PERCENTOF", "ROMAN", "SEC", "SECH", "SHEET", "SHEETS", "SORTBY", "TAKE", "TEXTAFTER",
        "TEXTBEFORE", "TEXTSPLIT", "TOCOL", "TOROW", "TRIMRANGE", "VALUETOTEXT", "VSTACK", "WEEKNUM", "WORKDAY",
        "WORKDAY.INTL", "WRAPCOLS", "WRAPROWS", "XMATCH", "YEARFRAC",
        // The fifth set (28 December 2026): the financial functions, held
        // to the examples of Excel's documentation and to what must hold between them.
        "ACCRINT", "ACCRINTM", "AMORDEGRC", "AMORLINC", "COUPDAYBS", "COUPDAYS", "COUPDAYSNC", "COUPNCD", "COUPNUM",
        "COUPPCD", "CUMIPMT", "CUMPRINC", "DB", "DDB", "DISC", "DOLLARDE", "DOLLARFR", "DURATION", "EFFECT", "FV",
        "FVSCHEDULE", "INTRATE", "IPMT", "IRR", "ISPMT", "MDURATION", "MIRR", "NOMINAL", "NPER", "NPV", "ODDFPRICE",
        "ODDFYIELD", "ODDLPRICE", "ODDLYIELD", "PDURATION", "PMT", "PPMT", "PRICE", "PRICEDISC", "PRICEMAT", "PV",
        "RATE", "RECEIVED", "RRI", "SLN", "SYD", "TBILLEQ", "TBILLPRICE", "TBILLYIELD", "VDB", "XIRR", "XNPV", "YIELD",
        "YIELDDISC", "YIELDMAT",
        // The sixth set (28 December 2026): the engineering functions. Numbers
        // in other bases are held to whole-number arithmetic, complex numbers to .NET's own and to the examples of
        // Excel's documentation, CONVERT to the units' definitions. The four Bessel functions are not here: Excel's
        // approximations, which they follow, are good to seven or eight figures only.
        "BIN2DEC", "BIN2HEX", "BIN2OCT", "DEC2BIN", "DEC2HEX", "DEC2OCT", "HEX2BIN", "HEX2DEC", "HEX2OCT", "OCT2BIN",
        "OCT2DEC", "OCT2HEX", "COMPLEX", "IMABS", "IMAGINARY", "IMARGUMENT", "IMCONJUGATE", "IMCOS", "IMCOSH", "IMCOT",
        "IMCSC", "IMCSCH", "IMDIV", "IMEXP", "IMLN", "IMLOG10", "IMLOG2", "IMPOWER", "IMPRODUCT", "IMREAL", "IMSEC",
        "IMSECH", "IMSIN", "IMSINH", "IMSQRT", "IMSUB", "IMSUM", "IMTAN", "CONVERT",
        // The seventh set (28 December 2026): the database functions, held
        // to the orchard of Excel's documentation and to answers worked out by hand. Their criteria are COUNTIF's.
        "DAVERAGE", "DCOUNT", "DCOUNTA", "DGET", "DMAX", "DMIN", "DPRODUCT", "DSTDEV", "DSTDEVP", "DSUM", "DVAR", "DVARP",
        // The tenth set (28 December 2026): the functions that take a function,
        // held to the examples of Microsoft's documentation. LET and LAMBDA themselves are not functions: a
        // formula with them may be used when every function it calls is on this list.
        "BYCOL", "BYROW", "ISOMITTED", "MAKEARRAY", "MAP", "REDUCE", "SCAN",
        // The eleventh set (29 December 2026): days, months and times of the day, held to the calendar and the clock of
        // .NET and to Excel's answers.
        "DAYS", "EDATE", "EOMONTH", "HOUR", "MINUTE", "SECOND", "TIME",
        // The twelfth set (29 December 2026): held to Excel's answers with rows hidden by hand and by filters.
        "AGGREGATE", "SUBTOTAL",
        // The thirteenth set (29 December 2026): the number, the date or the time in a text, held to Excel's answers in
        // twenty-two regions. Without a region a text that turns on one is not calculated.
        "DATEVALUE", "TIMEVALUE", "VALUE",
    ];

    static void MarkChecked()
    {
        foreach (string name in CheckedNames) table[name].Checked = true;
    }

    /// <summary>
    /// Functions whose result two correct programs may give with different last digits: totals and means (the order of
    /// adding), spreads and regression sums, the distributions (series and continued fractions), and what comes from the
    /// system's mathematics library. Not on it: whatever picks one of its arguments or counts, rounds, looks up or
    /// compares, and the square root, which every machine rounds the same way. The list matters only when a saved result
    /// differs from the result worked out here: see Calculator.WithinRounding.
    /// </summary>
    static readonly string[] InexactNames =
    [
        "ACOS", "ASIN", "ATAN", "ATAN2", "AVEDEV", "AVERAGE", "AVERAGEIF", "AVERAGEIFS", "BINOM.DIST", "BINOMDIST",
        "CHIDIST", "CHIINV", "CHISQ.DIST", "CHISQ.DIST.RT", "CHISQ.INV", "CHISQ.INV.RT", "CONFIDENCE", "CONFIDENCE.NORM",
        "CONFIDENCE.T", "CORREL", "COS", "COSH", "COVAR", "COVARIANCE.P", "COVARIANCE.S", "DEGREES", "DEVSQ", "EXP",
        "EXPON.DIST", "EXPONDIST", "F.DIST", "F.DIST.RT", "F.INV", "F.INV.RT", "FDIST", "FINV", "FISHER", "FISHERINV",
        "FORECAST", "FORECAST.LINEAR", "GAMMALN", "GAMMALN.PRECISE", "GEOMEAN", "HARMEAN", "INTERCEPT", "KURT", "LN",
        "LOG", "LOG10", "NORM.DIST", "NORM.INV", "NORM.S.DIST", "NORM.S.INV", "NORMDIST", "NORMINV", "NORMSDIST",
        "NORMSINV", "PEARSON", "PERCENTILE", "PERCENTILE.EXC", "PERCENTILE.INC", "POISSON", "POISSON.DIST", "POWER",
        "PRODUCT", "QUARTILE", "QUARTILE.EXC", "QUARTILE.INC", "RADIANS", "RSQ", "SIN", "SINH", "SKEW", "SKEW.P",
        "SLOPE", "SQRTPI", "STDEV", "STDEV.P", "STDEV.S", "STDEVP", "STEYX", "SUM", "SUMIF", "SUMIFS", "SUMPRODUCT",
        "SUMSQ", "SUMX2MY2", "SUMX2PY2", "SUMXMY2", "T.DIST", "T.DIST.2T", "T.DIST.RT", "T.INV", "T.INV.2T", "TAN",
        "TANH", "TDIST", "TINV", "TRIMMEAN", "VAR", "VAR.P", "VAR.S", "VARP",
        "BETA.DIST", "BETA.INV", "BETADIST", "BETAINV", "BINOM.DIST.RANGE", "CHISQ.TEST", "CHITEST", "ERF",
        "ERF.PRECISE", "ERFC", "ERFC.PRECISE", "F.TEST", "FTEST", "GAMMA", "GAMMA.DIST", "GAMMA.INV", "GAMMADIST",
        "GAMMAINV", "GAUSS", "HYPGEOM.DIST", "HYPGEOMDIST", "LOGINV", "LOGNORM.DIST", "LOGNORM.INV", "LOGNORMDIST",
        "NEGBINOM.DIST", "NEGBINOMDIST", "PHI", "T.TEST", "TTEST", "WEIBULL", "WEIBULL.DIST", "Z.TEST", "ZTEST",
        "AVERAGEA", "GROWTH", "LINEST", "LOGEST", "MDETERM", "MINVERSE", "MMULT", "PROB", "SERIESSUM", "STDEVA",
        "STDEVPA", "TREND", "VARA", "VARPA",
        "ACOSH", "ACOT", "ACOTH", "ASINH", "ATANH", "COT", "COTH", "CSC", "CSCH", "PERCENTOF", "SEC", "SECH", "YEARFRAC",
        "ACCRINT", "ACCRINTM", "AMORLINC", "CUMIPMT", "CUMPRINC", "DB", "DDB", "DISC", "DOLLARDE", "DOLLARFR",
        "DURATION", "EFFECT", "FV", "FVSCHEDULE", "INTRATE", "IPMT", "IRR", "ISPMT", "MDURATION", "MIRR", "NOMINAL",
        "NPER", "NPV", "ODDFPRICE", "ODDFYIELD", "ODDLPRICE", "ODDLYIELD", "PDURATION", "PMT", "PPMT", "PRICE",
        "PRICEDISC", "PRICEMAT", "PV", "RATE", "RECEIVED", "RRI", "SYD", "TBILLEQ", "TBILLPRICE", "TBILLYIELD", "VDB",
        "XIRR", "XNPV", "YIELD", "YIELDDISC", "YIELDMAT",
        "CONVERT", "IMABS", "IMARGUMENT",
        "DAVERAGE", "DPRODUCT", "DSTDEV", "DSTDEVP", "DSUM", "DVAR", "DVARP",
    ];

    /// <summary>Of those, the ones whose result is not uncertain by a share of itself alone (ResultScale).</summary>
    static readonly (ResultScale Scale, string[] Names)[] Scales =
    [
        (ResultScale.Unit, ["CORREL", "PEARSON", "RSQ", "SKEW", "SKEW.P", "KURT", "T.TEST", "TTEST", "F.TEST", "FTEST", "CHISQ.TEST", "CHITEST", "Z.TEST", "ZTEST", "PROB"]),
        (ResultScale.Total, ["SUM", "AVERAGE", "AVERAGEA", "SUMIF", "SUMIFS", "AVERAGEIF", "AVERAGEIFS", "SUMPRODUCT", "SUMX2MY2", "DSUM", "DAVERAGE"]),
        (ResultScale.Data, ["SERIESSUM", "GEOMEAN", "HARMEAN", "TRIMMEAN", "PERCENTILE", "PERCENTILE.INC", "PERCENTILE.EXC", "QUARTILE", "QUARTILE.INC", "QUARTILE.EXC", "NPV"]),
        (ResultScale.Spread, ["STDEV", "STDEV.S", "STDEV.P", "STDEVP", "AVEDEV", "STDEVA", "STDEVPA"]),
        (ResultScale.SpreadSquared, ["VAR", "VAR.S", "VAR.P", "VARP", "DEVSQ", "VARA", "VARPA"]),
        (ResultScale.Root, ["RATE", "IRR", "XIRR", "YIELD", "ODDFYIELD"]),
    ];

    static void MarkInexact()
    {
        foreach (string name in InexactNames) table[name].Inexact = true;
        foreach (var (scale, names) in Scales)
            foreach (string name in names) table[name].Scale = scale;
    }

    /// <summary>For the tests: the list as it stands.</summary>
    internal static IReadOnlyList<string> CheckedList => CheckedNames;
}
