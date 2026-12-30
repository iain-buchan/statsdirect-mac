#nullable enable
using System;
using System.Collections.Generic;
using StatsDirect.Numerics;

namespace StatsDirect.Formulas;

/// <summary>
/// The financial functions: annuities and rates, cash flows, bonds and bills, depreciation. The rules at the edges are
/// Excel's as far as they have been seen (STATUS.md). The arithmetic stands in Excel's order where that decides the last
/// figures. The tests hold each function to the examples of Excel's documentation.
/// </summary>
internal static partial class FunctionTable
{
    // ---- reading the arguments ----

    static double Or(double x, double otherwise) => double.IsNaN(x) ? otherwise : x;

    /// <summary>Any type of payment but 0 is payment at the start of the period.</summary>
    static double AtStart(double type) => double.IsNaN(type) || type == 0 ? 0 : 1;

    static bool ValidBasis(double basis) => basis >= 0 && basis <= 4;

    static bool ValidFrequency(double frequency) => frequency == 1 || frequency == 2 || frequency == 4;

    /// <summary>The sign of a number as a number: of nothing nothing, of what is not a number not a number.</summary>
    static double Sgn(double x) => double.IsNaN(x) ? double.NaN : Math.Sign(x);

    /// <summary>
    /// The arguments of a function of the former Analysis ToolPak. Each letter of <paramref name="kinds"/> is an argument: e a date (a whole day), x a
    /// number, j a whole number (rounded down: a basis of -0.5 is refused), b a logical value (1 or 0), v any value, which the function
    /// reads for itself once its error has been looked for. A logical value where a date or a
    /// number goes is #VALUE!. The arguments are read in their order, the one at <paramref name="first"/> before the
    /// rest, and the first error is the answer. <paramref name="check"/> is asked as each is read: false is #NUM!.
    /// An argument that is not given stays not-a-number, and the function's own default applies.
    /// </summary>
    static bool Atp(string kinds, Value[] v, FuncNode call, out double[] a, out Value error, int first = -1, Func<int, double[], bool>? check = null)
    {
        a = new double[kinds.Length];
        Array.Fill(a, double.NaN);
        error = default;
        for (int step = first < 0 ? 0 : -1; step < kinds.Length; step++)
        {
            int i = step < 0 ? first : step;
            if ((step >= 0 && i == first) || Omitted(v, call, i)) continue;
            Value value = v[i];
            if (value.IsError) { error = value; return false; }
            double x;
            switch (kinds[i])
            {
                case 'e':
                    if (!Day(value, toolPak: true, out x, out error)) return false;
                    // Excel's calendar has a 29 February 1900, and its answers for dates about it follow no rule found
                    // here: a date before March 1901, whose coupon before may lie there, is for viewing only.
                    if (x < SureDatesFrom) Value.Unsure++;
                    break;
                case 'b':
                    // The word TRUE as text is no logical value here.
                    if (value.IsText && !value.TryNumber(out _) || !Truth(value, out bool truth)) { error = VALUE; return false; }
                    x = truth ? 1 : 0;
                    break;
                case 'v':
                    continue;
                default:
                    if (!ToolPakNum(value, out x, out error)) return false;
                    if (kinds[i] == 'j') x = Math.Floor(x);
                    break;
            }
            a[i] = x;
            if (check != null && !check(i, a)) { error = NUM; return false; }
        }
        return true;
    }

    /// <summary>
    /// The numbers of a function, read by the general rule: a logical value counts as 1 or
    /// 0, an empty cell and an argument left out between commas as 0. An argument that is not there at all stays
    /// not-a-number, and the function's own default applies. The first error, in the order of the arguments, is the
    /// answer.
    /// </summary>
    static bool Nums(Value[] v, int count, out double[] a, out Value error)
    {
        a = new double[count];
        error = default;
        for (int i = 0; i < count; i++)
        {
            if (i >= v.Length) { a[i] = double.NaN; continue; }
            if (!ToNum(v[i], out a[i], out error)) return false;
        }
        return true;
    }

    /// <summary>
    /// An argument that is taken as a block of values: a range as it is written, an array, or one value as a block of
    /// one. Null when cells wait for calculation, and when the argument is itself an error or was left out between
    /// commas (#VALUE!); the error is then in <paramref name="error"/>. An error inside a block is for the function
    /// to judge.
    /// </summary>
    static ArrayValue? GridArg(EvalContext ctx, Node arg, out Value error)
    {
        error = default;
        if (arg is MissingNode) { error = VALUE; return null; }
        bool reference = ctx.AreaOf(arg, out var area, out Value v);
        if (ctx.Blocked) return null;
        if (reference) return ctx.Enter(ref area, shaped: true) ? ctx.RangeToArray(area) : null;
        if (v.IsError) { error = v; return null; }
        return ctx.ToArray(v);
    }

    // ---- the calendar, by year, month and day ----

    static bool IsLeap(int year) => (year % 4 == 0 && year % 100 != 0) || year % 400 == 0;

    /// <summary>The days of a month by the real calendar, for any year.</summary>
    static int MonthDays(int year, int month) => month == 2 ? (IsLeap(year) ? 29 : 28) : month is 4 or 6 or 9 or 11 ? 30 : 31;

    /// <summary>The last day of a month in Excel's calendar, which has a 29 February 1900.</summary>
    static int MonthDaysExcel(int year, int month) => year == 1900 && month == 2 ? 29 : MonthDays(year, month);

    /// <summary>A date as a year, a month and a day of Excel's calendar: day 0 is its 0 January 1900, day 60 its 29 February 1900.</summary>
    readonly record struct Ymd(int Y, int M, int D)
    {
        public static Ymd Of(double serial)
        {
            DateSerial.ToParts(serial, out int y, out int m, out int d);
            return new Ymd(y, m, d);
        }

        /// <summary>Excel's day number, its 29 February 1900 included; below 0 before 1900.</summary>
        public double Serial => SerialExcel(Y, M, D);

        public int Cmp(Ymd b) => Y != b.Y ? Y - b.Y : M != b.M ? M - b.M : D - b.D;

        /// <summary>By the real calendar: the ToolPak takes 1900 for a common year.</summary>
        public bool LastOfFebruary => M == 2 && D == (IsLeap(Y) ? 29 : 28);
    }

    static Ymd Later(Ymd a, Ymd b) => a.Cmp(b) > 0 ? a : b;

    static Ymd Earlier(Ymd a, Ymd b) => a.Cmp(b) < 0 ? a : b;

    /// <summary>Days from a to b on a year of 360, their days of the month taken as given.</summary>
    static double D360(Ymd a, Ymd b, int d1, int d2) => (b.Y - a.Y) * 360.0 + (b.M - a.M) * 30 + (d2 - d1);

    /// <summary>The European 30/360 (basis 4): both days held to 30.</summary>
    static double Euro360(Ymd a, Ymd b) => D360(a, b, Math.Min(a.D, 30), Math.Min(b.D, 30));

    /// <summary>The ToolPak's 30/360 (basis 0) between dates in order, with its rules for February.</summary>
    static double Days30(Ymd a, Ymd b)
    {
        int d1 = a.D, d2 = b.D;
        if (d1 == 31 && d2 == 31) { d1 = 30; d2 = 30; }
        else if (d1 == 31) d1 = 30;
        else if (d1 == 30 && d2 == 31) d2 = 30;
        else if (a.LastOfFebruary && b.LastOfFebruary) { d1 = 30; d2 = 30; }
        else if (a.LastOfFebruary) d1 = 30;
        return D360(a, b, d1, d2);
    }

    /// <summary>The American 30/360 as ACCRINT counts it, dates in either order; with <paramref name="both"/> the end's last of February and 31st move whatever the start is.</summary>
    static double Us360(Ymd a, Ymd b, bool both)
    {
        int d1 = a.D, d2 = b.D;
        if (b.LastOfFebruary && (a.LastOfFebruary || both)) d2 = 30;
        if (d2 == 31 && (d1 >= 30 || both)) d2 = 30;
        if (d1 == 31 || a.LastOfFebruary) d1 = 30;
        return D360(a, b, d1, d2);
    }

    /// <summary>Days from a to b by basis: 0 the ToolPak's 30/360, 4 the European 30/360, otherwise the days themselves.</summary>
    static double DaysBetween(Ymd a, Ymd b, int basis)
    {
        if (basis == 0) return a.Cmp(b) <= 0 ? Days30(a, b) : -Days30(b, a);
        if (basis == 4) return Euro360(a, b);
        return b.Serial - a.Serial;
    }

    // ---- annuities ----

    /// <summary>
    /// The answer of a function that adds parts which it has worked out first, each rounded by itself. Where they nearly cancel out, what is
    /// left of them is less exact than they are. So where it is less than a thousandth of their sizes, the answer is worked out with nothing
    /// rounded from the numbers as they are written: NPV(0.1,-100,230,-132) is 0. Where that cannot be done, as with a period that is not
    /// whole, an answer that may be out in the ninth figure is for viewing only. <paramref name="steps"/>: how many roundings a part has
    /// behind it, where a growth counts for as many as its logarithm.
    ///
    /// In the second look at a saved result that differs, what the rounded parts leave instead (Calculator.AddedAsSaved). That is another
    /// answer, and not this one rounded otherwise, where every number is whole, and where it is out by more than roundings come to.
    /// </summary>
    static Value Left(double left, double size, double steps, double rate, ReadOnlySpan<double> amounts, Func<double?> inFull, double? answer = null)
    {
        double given = answer ?? left, off = size * (Math.Abs(steps) + 4) / (1L << 53);
        if (!(Math.Abs(left) < size / 1024) || !double.IsFinite(size)) return Real(given);
        if (inFull() is not double exact)
        {
            if (!(Math.Abs(left) * 1e-9 >= off)) Value.Unsure++;
            return Real(given);
        }
        if (EvalContext.Now is not { SumsAs: not 0 } looking || given == exact) return Real(exact);
        bool whole = rate == Math.Floor(rate);
        foreach (double x in amounts) whole &= x == Math.Floor(x);
        if (whole || Math.Abs(given - exact) > 16 * off * (left == 0 ? 1 : Math.Abs(given / left))) looking.Lost = true;
        return Real(looking.SumsAs == 1 ? given : exact + looking.SumsAs * (given - exact));
    }

    /// <summary>
    /// The growth (1 + rate)^periods with nothing rounded, for whole periods, as the quotient of two numbers, and what a payment has grown
    /// by at the end of its period. False where the numbers are too long.
    /// </summary>
    static bool GrowthInFull(double rate, double periods, double type, out Written over, out Written under, out Written timing)
    {
        Written one = Written.One + Written.Of(rate);
        timing = type != 0 ? one : Written.One;
        bool known = Written.Power(one, Math.Abs(periods), out var growth) && !growth.IsZero;
        (over, under) = periods < 0 ? (Written.One, growth) : (growth, Written.One);
        return known;
    }

    /// <summary>What payments and one amount come to where there is no interest (Left).</summary>
    static Value WithoutInterest(double amount, double payment, double periods) =>
        Left(-(amount + payment * periods), Math.Abs(amount) + Math.Abs(payment * periods), 0, 0, [amount, payment, periods],
            () => (-(Written.Of(amount) + Written.Of(payment) * Written.Of(periods))).Rounded());

    /// <summary>Excel's power inside a larger sum, the number as it comes: 0^0 is #NUM! and 0 to a negative power #DIV/0!.</summary>
    static bool RawPower(double x, double y, out double result, out Value error)
    {
        result = 0;
        error = default;
        if (x == 0 && y == 0) { error = NUM; return false; }
        if (x == 0 && y < 0) { error = DIV0; return false; }
        if (BinaryNode.TooLargeFor(x, y)) { error = NUM; return false; }
        if (y < 0 && BinaryNode.VanishesUnder(x, y)) { error = DIV0; return false; }
        if (x >= 0 || y == Math.Truncate(y)) { result = Math.Pow(x, y); return true; }
        double root = Value.To15(1 / y);
        if (Math.Abs(1 / y) < 2147483646.5 && root == Math.Truncate(root) && root % 2 != 0) { result = -Math.Exp(y * Math.Log(-x)); return true; }
        error = NUM;
        return false;
    }

    static Value FutureValue(double rate, double nper, double pmt, double pv, double type)
    {
        if (rate == 0) return WithoutInterest(pv, pmt, nper);
        // (1 + rate)^nper as Excel's power takes it: at a rate of -1, 0^0 is #NUM! and 0 to a negative power #DIV/0!.
        if (!RawPower(1 + rate, nper, out double term, out var e)) return e;
        // The growth less 1 through expm1 and log1p: taken from the power, a small rate loses its figures in 1 + rate
        // (Excel's own FV does lose them: FV(1E-10,10,-100,-500,1) is 1500.00000105, and Excel gives 1500.0000833).
        double lent, paid;
        if (Growth(rate, nper, out double grown)) (lent, paid) = (pv * InAll(grown, rate, nper), pmt * (1 + rate * type) * (grown / rate));
        else (lent, paid) = (pv * term, pmt * (1 + rate * type) * (term - 1) / rate);
        return Left(-(lent + paid), Math.Abs(lent) + Math.Abs(paid), nper * Math.Log(Math.Abs(1 + rate)), rate, [pv, pmt], () =>
        {
            if (!GrowthInFull(rate, nper, type, out var over, out var under, out var timing)) return null;
            Written r = Written.Of(rate);
            return Written.Ratio(-(Written.Of(pv) * over * r + Written.Of(pmt) * timing * (over - under)), r * under);
        });
    }

    /// <summary>The present value from (1 + rate)^nper, of parts that may cancel out (Left).</summary>
    static Value PresentValue(double rate, double nper, double pmt, double fv, double type)
    {
        if (rate == 0) return WithoutInterest(fv, pmt, nper);
        // (1 + rate)^nper as in FV; a term of 0 then divides by nothing.
        if (!RawPower(1 + rate, nper, out double term, out var e)) return e;
        double all = WorksheetPv(rate, nper, term, pmt, fv, type, out bool zeroTerm);
        if (zeroTerm) return DIV0;
        double owed = WorksheetPv(rate, nper, term, 0, fv, type, out _), paid = WorksheetPv(rate, nper, term, pmt, 0, type, out _);
        return Left(all, Math.Abs(owed) + Math.Abs(paid), nper * Math.Log(Math.Abs(1 + rate)), rate, [fv, pmt], () =>
        {
            if (!GrowthInFull(rate, nper, type, out var over, out var under, out var timing)) return null;
            Written r = Written.Of(rate);
            return Written.Ratio(-(Written.Of(fv) * under * r + Written.Of(pmt) * timing * (over - under)), r * over);
        });
    }

    /// <summary>The payment of an annuity, where what is owed at the end and what is to be left then may cancel out (Left).</summary>
    static Value PaymentOf(double rate, double nper, double pv, double fv, double type)
    {
        double p = Payment(rate, nper, pv, fv, type), grown = Base.expm1(nper * Base.log1p(rate));
        if (rate == 0 || !double.IsFinite(p) || !double.IsFinite(grown)) return Real(p);
        double all = InAll(grown, rate, nper), due = grown < -0.5 ? pv * all + fv : (pv + fv) + pv * grown;
        return Left(due, Math.Abs(pv) * all + Math.Abs(fv), nper * Base.log1p(rate), rate, [pv, fv], () =>
        {
            if (!GrowthInFull(rate, nper, type, out var over, out var under, out var timing) || (over - under).IsZero) return null;
            return Written.Ratio(-(Written.Of(rate) * (Written.Of(pv) * over + Written.Of(fv) * under)), timing * (over - under));
        }, p);
    }

    /// <summary>(1 + rate)^periods - 1 with all its figures, where the rate is above -1 and the result is a number other than 0.</summary>
    static bool Growth(double rate, double periods, out double grown)
    {
        grown = rate > -1 ? Base.expm1(periods * Base.log1p(rate)) : double.NaN;
        return double.IsFinite(grown) && grown != 0 && grown != -1;
    }

    /// <summary>The growth itself. Where next to nothing is left of 1, one more than the growth less 1 has lost its figures.</summary>
    static double InAll(double grown, double rate, double periods) => grown < -0.5 ? Math.Exp(periods * Base.log1p(rate)) : 1 + grown;

    /// <summary>The logarithm of one over the largest number.</summary>
    const double LeastGrowth = -709.782712893384;

    /// <summary>The payment of an annuity; not a number for a rate of -1 or less (Excel's PMT is #NUM! there, FV and PV are not).</summary>
    static double Payment(double rate, double nper, double pv, double fv, double type)
    {
        if (rate <= -1) return double.NaN;
        if (rate == 0) return -(pv + fv) / nper;
        // Where one over the growth is above the largest number, PMT is #NUM! in Excel.
        if (nper * Base.log1p(rate) < LeastGrowth) return double.NaN;
        // The growth less 1 through expm1 and log1p at every rate: Excel's PMT keeps the figures of a small rate
        // (PMT(1E-7,360,200000) is right to the last figure there), and a power of 1 + rate does not.
        double delta = Base.expm1(nper * Base.log1p(rate));
        // At a rate near -1 the growth itself is next to nothing, and would be lost in what it is less 1.
        double due = delta < -0.5 ? pv * InAll(delta, rate, nper) + fv : (pv + fv) + pv * delta;
        if (double.IsFinite(delta) && delta != 0)
            return double.IsFinite(due) ? -due / (1 + rate * type) * (rate / delta) : -((pv + fv) / delta + pv) * rate / (1 + rate * type);
        if (double.IsPositiveInfinity(delta)) return -pv * rate / (1 + rate * type);      // so many periods that only the interest is paid
        double term = Math.Pow(1 + rate, nper);
        return -(pv * term + fv) * rate / ((1 + rate * type) * (term - 1));
    }

    /// <summary>The present value from (1 + rate)^nper; <paramref name="zeroTerm"/> says that the term is 0 (#DIV/0!).</summary>
    static double WorksheetPv(double rate, double nper, double term, double p, double fv, double type, out bool zeroTerm)
    {
        zeroTerm = Math.Abs(term) < 2.2250738585072014E-308;
        if (zeroTerm) return double.NaN;
        double timing = 1 + rate * type;
        // The discount less 1 through expm1 and log1p. Excel's own PV takes it from the power, and at a small rate
        // gives figures that are not there: PV(1E-9,10,-100,1000,1) is 0.0000055, and Excel gives 0.0000837.
        if (rate > -1)
        {
            double less = Base.expm1(-nper * Base.log1p(rate));
            if (double.IsFinite(less) && less != 0 && less != -1) return -(fv * InAll(less, rate, -nper) + p * timing * (-less / rate));
        }
        return -(fv + p * timing * (term - 1) / rate) / term;
    }

    /// <summary>
    /// Interest (part 0) or principal (part 1) of the payment of a period; the period is taken as it is, whole or not.
    /// The principal grows geometrically. The interest is what the payments still to come are worth, times the rate:
    /// as payment less principal it would be the small difference of two large numbers at a low rate or near the end
    /// (Excel keeps those figures: IPMT(1E-9,2,3,8000) is -0.000005333333336 there).
    /// </summary>
    static Value PaymentPart(int part, double rate, double per, double nper, double pv, double fv, double type)
    {
        if (per < 1 || per >= nper + 1) return NUM;
        double p = Payment(rate, nper, pv, fv, type);
        if (!double.IsFinite(p)) return NUM;
        if (rate == 0 || (type != 0 && per == 1)) return part == 0 ? Value.Num(0) : PaymentOf(rate, nper, pv, fv, type);
        double step = Base.log1p(rate);
        // What is lent less what is left at the end, of the numbers as they are written: 0.01 and not 0.0100000054 of 123456789.01 and -123456789.
        double repaid = Math.Abs(pv + fv) < (Math.Abs(pv) + Math.Abs(fv)) / 1024 ? (Written.Of(pv) + Written.Of(fv)).Rounded() : pv + fv;
        if (part == 1 && Growth(rate, nper, out double grown)) return Real(-repaid * rate / grown * Math.Exp((per - 1 - type) * step));
        double gone = -Base.expm1(-(nper - per + 1) * step);   // 1 - (1 + rate)^-(periods left, this one counted)
        if (part == 0 && double.IsFinite(gone))
        {
            double paid = p * gone, saved = fv * rate * Math.Exp(-(nper - per + 1) * step) / (1 + rate * type);
            return Left(paid + saved, Math.Abs(paid) + Math.Abs(saved), nper * step, rate, [pv, fv], () =>
            {
                if (!GrowthInFull(rate, nper, type, out var all, out _, out var timing) || !GrowthInFull(rate, per - 1, type, out var before, out _, out _)) return null;
                Written more = all - Written.One;
                if (more.IsZero) return null;
                return Written.Ratio(Written.Of(rate) * (Written.Of(pv) * (before - all) + Written.Of(fv) * (before - Written.One)), timing * more);
            });
        }
        double principal = -repaid * rate / (Math.Pow(1 + rate, nper) - 1) * Math.Pow(1 + rate, per - 1 - type);
        return Real(part == 0 ? p - principal : principal);
    }

    /// <summary>What payments are worth now, each after some periods at a rate.</summary>
    static Value Discounted(double rate, double[] payments, double[] periods)
    {
        var terms = new double[payments.Length];
        double size = 0, last = 0;
        for (int i = 0; i < terms.Length; i++)
        {
            terms[i] = payments[i] / Math.Pow(1 + rate, periods[i]);
            size += Math.Abs(terms[i]);
            last = Math.Max(last, periods[i]);
        }
        return Left(Added.Total(terms), size, last, rate, payments, () => Written.Sum(Written.One + Written.Of(rate), payments, Array.ConvertAll(periods, x => -x)));
    }

    /// <summary>The smallest power of 10 not below f: the places DOLLARDE and DOLLARFR move by.</summary>
    static double Tens(double f)
    {
        double p = 1;
        while (p < f) p *= 10;
        return p;
    }

    /// <summary>CUMIPMT and CUMPRINC: rate, periods and present value above 0, 1 ≤ start ≤ end ≤ periods, type 0 or 1; whole periods, the principal summed as a geometric series.</summary>
    static Fn Cumulative(bool principalWanted) => ToolPak(6, EachOf((v, call) =>
    {
        if (!Atp("xxxxxx", v, call, out var a, out var e)) return e;
        double rate = a[0], nper = a[1], pv = a[2], start = a[3], end = a[4], type = a[5];
        if (rate <= 0 || nper <= 0 || pv <= 0 || start < 1 || end < start || end > nper || (type != 0 && type != 1)) return NUM;
        double from0 = Math.Ceiling(start), to = Math.Floor(end);
        if (from0 > to) return Value.Num(0);
        double p = Payment(rate, nper, pv, 0, type);
        // With payments in advance the first payment is all principal, and the series starts at the second.
        double first = type != 0 && from0 == 1 ? p : 0;
        double from = from0 + (first != 0 && !double.IsNaN(first) ? 1 : 0);
        double unit = Growth(rate, nper, out double grown) ? -pv * rate / grown : -pv * rate / (Math.Pow(1 + rate, nper) - 1);
        double step = Base.log1p(rate);
        double principal = first + (from > to ? 0 : unit * Math.Exp((from - 1 - type) * step) * (Base.expm1((to - from + 1) * step) / rate));
        if (principalWanted) return Real(principal);
        // The interest added up by itself, as IPMT has it: less than the principal by far at a low rate, it would lose
        // its figures as the difference of two large numbers.
        if (to - from > 100_000) return Real((to - from0 + 1) * p - principal);
        double interest = 0;
        for (double k = from; k <= to; k++) interest += p * -Base.expm1(-(nper - k + 1) * step);
        return Real(interest);
    }));

    // ---- rates found by stepping ----

    /// <summary>
    /// RATE: the secant from the guess, as Excel steps. The order of the arithmetic is kept, and a whole count of
    /// periods is raised by repeated squaring, so that the path is the same on every machine.
    /// </summary>
    static Value WorksheetRate(double n, double payment, double present, double future, double type, double guess)
    {
        if (payment == 0 && present == 0 && future == 0) return NUM;
        bool whole = Math.Abs(n) <= 9007199254740991.0 && n == Math.Truncate(n);
        double Growth(double x)
        {
            if (!whole) return Math.Pow(x, n);
            double value = 1;
            for (double i = n; i > 0; i = Math.Floor(i / 2))
            {
                if (i % 2 != 0) value *= x;
                x *= x;
            }
            return value;
        }
        double Cash(double rate)
        {
            if (rate == 0) return present + n * payment + future;
            double factor = Growth(1 + rate);
            double stream = (type != 0 ? 1 + rate : 1) * ((factor - 1) / rate);
            return present * factor + payment * stream + future;
        }
        double a = guess, fa = Cash(a);
        if (fa == 0 && a > -1 + 1e-7) return Real(a);
        double b = a + (fa > 0 ? -0.001 : 0.001), fb = Cash(b);
        for (int i = 1; i <= 200; i++)
        {
            if (fa == fb)
            {
                // Two rounded steps can meet: the older point is taken again close by before the secant is given up.
                a += a > b ? -0.001 : 0.001;
                fa = Cash(a);
                if (fa == fb) return NUM;
            }
            if (!double.IsFinite(fa) || !double.IsFinite(fb)) return NUM;
            double delta = fb * (b - a) / (fb - fa);
            double next = b - delta;
            if (!double.IsFinite(next)) return NUM;
            double value = Cash(next);
            double tolerance = i == 200 ? 1e-4 : 1e-7;
            if (Math.Abs(delta) < tolerance && Math.Abs(value) < tolerance && next > -1 + tolerance) return Real(next);
            a = b; fa = fb; b = next; fb = value;
        }
        return NUM;
    }

    /// <summary>Excel's IRR works out the cash flows in order at s = 1/(1+r) - 1.</summary>
    static bool IrrBalance(double[] xs, int first, double s, out double balance, out Value error)
    {
        balance = 0;
        error = default;
        if (!double.IsFinite(s)) { error = NUM; return false; }
        double factor = 1 / (1 + s), discount = 1;
        balance = xs[first];
        for (int i = first + 1; i < xs.Length; i++)
        {
            discount *= factor;
            if (!double.IsFinite(discount) || Math.Abs(discount) < Value.SmallestKept) { error = DIV0; return false; }
            balance += xs[i] / discount;
        }
        // A divisor that fails later comes before a sum that overflows.
        if (double.IsFinite(balance)) return true;
        error = NUM;
        return false;
    }

    /// <summary>One secant search from a guess: the rate, an error of the arithmetic, or nothing when it does not settle.</summary>
    static Value? IrrAttempt(double[] xs, int first, double guess)
    {
        const double step = 0.001, tolerance = 1e-7, finalTolerance = 1e-4;
        double previousRate = guess / (-1 - guess);
        if (!IrrBalance(xs, first, previousRate, out double previousBalance, out var e)) return e;
        double rate = previousRate + (previousBalance < 0 ? -step : step);
        if (!IrrBalance(xs, first, rate, out double balance, out e)) return e;
        for (int i = 0; i < 200; i++)
        {
            if (balance == previousBalance)
            {
                // Equal balances leave the secant nothing to divide by: the older point is worked out again close by.
                previousRate += previousRate > rate ? -step : step;
                if (!IrrBalance(xs, first, previousRate, out previousBalance, out e)) return e;
                if (balance == previousBalance) return null;
            }
            double change = (rate - previousRate) * balance / (balance - previousBalance);
            previousRate = rate;
            previousBalance = balance;
            rate -= change;
            if (!IrrBalance(xs, first, rate, out balance, out e)) return e;
            if (Math.Abs(balance) <= tolerance && Math.Abs(rate - previousRate) <= tolerance)
                return rate - tolerance > -1 ? Real(1 / (1 + rate) - 1) : null;
        }
        if (Math.Abs(balance) <= finalTolerance && Math.Abs(rate - previousRate) <= finalTolerance && rate - finalTolerance > -1)
            return Real(1 / (1 + rate) - 1);
        return null;
    }

    const double IrrDefaultGuess = 0.1;

    /// <summary>Excel tries a search that does not settle again from three fixed guesses. An error of the arithmetic ends the search.</summary>
    static Value Irr(double[] xs, double guess)
    {
        // Excel starts discounting after the first cash flow that is not 0.
        int first = Array.FindIndex(xs, x => x != 0);
        double[] guesses = guess == IrrDefaultGuess ? [IrrDefaultGuess, -1.0 / 11, 2] : [guess, IrrDefaultGuess, -1.0 / 11, 2];
        foreach (double start in guesses)
        {
            var result = IrrAttempt(xs, first, start);
            if (result != null) return result.Value;
        }
        return NUM;
    }

    static bool BothSigns(IReadOnlyList<double> xs)
    {
        bool above = false, below = false;
        foreach (double x in xs)
        {
            if (x > 0) above = true;
            else if (x < 0) below = true;
        }
        return above && below;
    }

    /// <summary>The values or the dates of XNPV. One of them, typed or in a cell, is read as a number; an empty cell is 0. Null with what to give back.</summary>
    static ArrayValue? Dated(EvalContext ctx, Node arg, out Value error)
    {
        error = Value.Empty;
        var list = OneOrList(ctx, arg, out Value one);
        if (ctx.Blocked || list != null) return list;
        return ToolPakNum(one, out double x, out error) ? ArrayValue.Single(Value.Num(x)) : null;
    }

    /// <summary>
    /// The cash flows and their days for XIRR (lenient) and XNPV. In XNPV a first value or date that is no number is
    /// #VALUE!, and a later one #NUM!, in cells as in an array. XIRR reads text that is a number and takes an
    /// empty value for 0; a logical value or other text is #VALUE! wherever it stands before an empty date counts as
    /// #NUM!. Where one value is given for the values or the dates, a logical value or text that is no number is
    /// #VALUE! before the sizes are compared.
    /// </summary>
    static bool Dated(ArrayValue values, ArrayValue dates, bool lenient, out double[] vs, out double[] ds, out Value error)
    {
        vs = ds = [];
        error = default;
        foreach (var g in (ArrayValue[])[values, dates])
        {
            if (g.Count != 1) continue;
            Value only = g.Get(0);
            if (only.IsBoolean) { error = VALUE; return false; }
            if (only.IsText && !only.TryNumber(out _)) { error = Value.NotANumber(only); return false; }
        }
        int n = values.Count;
        if (n != dates.Count) { error = NUM; return false; }
        var flows = new List<double>(n);
        var days = new List<double>(n);
        bool blank = false;
        for (int i = 0; i < n; i++)
        {
            Value v = values.Get(i), d = dates.Get(i);
            if (v.IsError) { error = v; return false; }
            if (d.IsError) { error = d; return false; }
            double flow, day;
            if (lenient)
            {
                if (v.IsBoolean || d.IsBoolean) { error = VALUE; return false; }
                if (!ToNum(v, out flow, out error)) return false;
                if (d.IsEmpty) { blank = true; continue; }
                if (!ToNum(d, out day, out error)) return false;
            }
            else
            {
                // A first value or date that is empty is #VALUE!, a later one #NUM!.
                if (v.IsEmpty || d.IsEmpty)
                {
                    if (i == 0) { error = VALUE; return false; }
                    blank = true;
                    continue;
                }
                if (!v.IsNumber || !d.IsNumber) { error = i == 0 ? VALUE : NUM; return false; }
                flow = v.Number;
                day = d.Number;
            }
            if (day < 0) { error = NUM; return false; }
            flows.Add(flow);
            days.Add(Math.Floor(day));
        }
        if (blank) { error = NUM; return false; }
        vs = flows.ToArray();
        ds = days.ToArray();
        return true;
    }

    /// <summary>XIRR's root: Newton's steps from the guess, then halving between -1 and 1e10 when they fail. Not a number when there is none.</summary>
    static double XirrRoot(double[] vs, double[] ds, double guess)
    {
        double F(double r, out double slope)
        {
            double y = 0;
            slope = 0;
            for (int i = 0; i < vs.Length; i++)
            {
                double t = (ds[i] - ds[0]) / 365;
                y += vs[i] / Math.Pow(1 + r, t);
                slope -= t * vs[i] / Math.Pow(1 + r, t + 1);
            }
            return y;
        }
        double x = guess;
        for (int k = 0; k < 100; k++)
        {
            double y = F(x, out double dy);
            double next = x - y / dy;
            if (!(next > -1) || !double.IsFinite(next)) break;
            if (Math.Abs(next - x) < 1e-12 * Math.Max(1, Math.Abs(next))) return next;
            x = next;
        }
        double a = -1 + 1e-12, b = Math.Max(1, guess);
        double fa = F(a, out _);
        while (Sgn(F(b, out _)) == Sgn(fa) && b < 1e10) b *= 2;
        if (Sgn(F(b, out _)) == Sgn(fa)) return double.NaN;
        for (int k = 0; k < 400 && b - a > 1e-15 * Math.Max(1, Math.Abs(a)); k++)
        {
            double m = (a + b) / 2;
            if (Sgn(F(m, out _)) == Sgn(fa)) a = m;
            else b = m;
        }
        return (a + b) / 2;
    }

    // ---- coupons ----

    /// <summary>The coupon date k periods from an anchor; an anchor on the last day of its month keeps to the months' last days (unless <paramref name="monthEnds"/> is false).</summary>
    static Ymd CouponDate(Ymd anchor, int k, int freq, bool monthEnds = true)
    {
        var (y, m) = AddMonths(anchor.Y, anchor.M, k * 12 / freq);
        int last = MonthDays(y, m);
        return new Ymd(y, m, monthEnds && anchor.D == MonthDays(anchor.Y, anchor.M) ? last : Math.Min(anchor.D, last));
    }

    /// <summary>The coupon period around x on the schedule of an anchor: k with date(k) ≤ x &lt; date(k + 1).</summary>
    static int PeriodOf(Ymd anchor, Ymd x, int freq)
    {
        int k = (int)Math.Floor(((x.Y - anchor.Y) * 12 + (x.M - anchor.M)) * (double)freq / 12);
        while (CouponDate(anchor, k, freq).Cmp(x) > 0) k--;
        while (CouponDate(anchor, k + 1, freq).Cmp(x) <= 0) k++;
        return k;
    }

    /// <summary>The usual coupon period in days where the year has 360 days, or 365 on basis 3.</summary>
    static double NormalDays(int basis, int freq) => (basis == 3 ? 365.0 : 360.0) / freq;

    /// <summary>Settlement between the coupon dates before and after it; N is the count of coupons still to come. Early: the coupon date before lies before 1900.</summary>
    readonly record struct Coupon(double Settlement, Ymd Settle, Ymd Before, Ymd After, bool Early, int N);

    static Coupon Coupons(double settlement, double maturity, int freq)
    {
        Ymd settle = Ymd.Of(settlement), mat = Ymd.Of(maturity);
        int k = PeriodOf(mat, settle, freq);
        Ymd before = CouponDate(mat, k, freq), after = CouponDate(mat, k + 1, freq);
        return before.Serial < 0 ? new Coupon(settlement, settle, Ymd.Of(0), after, true, 0) : new Coupon(settlement, settle, before, after, false, -k);
    }

    /// <summary>Days from the coupon date before settlement to settlement, by basis; the days themselves are day numbers taken from each other.</summary>
    static double DaysFrom(in Coupon c, int basis) => basis is 0 or 4 ? DaysBetween(c.Before, c.Settle, basis) : c.Settlement - c.Before.Serial;

    /// <summary>
    /// Days from settlement to the next coupon as COUPDAYSNC answers them; on basis 0 the usual period less the days
    /// gone. Where the coupons are on a 28th or 29th, and not at the months' ends, one of the two beside settlement may be at
    /// the end of February. After it, the days are counted to the next coupon itself: from 15 March to 28 August 163, not
    /// 165. Before it, that end of February is a 30th: from 18 September to 28 February 162, not 161. The rules give every
    /// one of Excel's 10,405 answers of 29 December 2026.
    /// </summary>
    static double DaysToNext(in Coupon c, int basis, int freq)
    {
        if (basis == 0)
        {
            if (c.Early) return D360(c.Settle, c.After, c.Settle.D, c.After.D);
            bool since = c.Before.M == 2 && c.Before.D == MonthDays(c.Before.Y, 2), till = c.After.M == 2 && c.After.D == MonthDays(c.After.Y, 2);
            if (since && c.After.D < 30 && c.After.D < MonthDays(c.After.Y, c.After.M)) return D360(c.Settle, c.After, c.Settle == c.Before ? 30 : c.Settle.D, c.After.D);
            if (till && c.Before.D < 30 && c.Before.D < MonthDays(c.Before.Y, c.Before.M)) return D360(c.Settle, c.After, c.Settle.D, 30);
            return NormalDays(0, freq) - DaysFrom(c, basis);
        }
        return basis == 4 ? DaysBetween(c.Settle, c.After, 4) : c.After.Serial - c.Settlement;
    }

    /// <summary>The period, the days gone and the days to come as PRICE, YIELD and DURATION take them: on basis 1 the period is the days themselves; the days to come are the period less the days gone.</summary>
    static (double E, double A, double Dsc) BondDays(in Coupon c, int basis, int freq)
    {
        double e = basis == 1 ? c.After.Serial - c.Before.Serial : NormalDays(basis, freq);
        double a = DaysFrom(c, basis);
        return (e, a, e - a);
    }

    /// <summary>The day of the month of the date a count of periods before maturity, each date stepped from the one before it.</summary>
    static int SteppedDay(Ymd mat, int steps, int freq)
    {
        int y = mat.Y, m = mat.M, d = mat.D;
        for (int i = 0; i < steps && d > 28; i++)
        {
            (y, m) = AddMonths(y, m, -12 / freq);
            d = Math.Min(d, MonthDays(y, m));
        }
        return d;
    }

    /// <summary>Days from a to b as COUPDAYS counts them: day numbers, 29 February 1900 included, or the real calendar's from before 1900.</summary>
    static double DaysTo(Ymd a, Ymd b) => a.Y < 1900
        ? CivilDays(b.Y, b.M, 1) + b.D - (CivilDays(a.Y, a.M, 1) + a.D)
        : b.Serial - a.Serial;

    /// <summary>
    /// COUPDAYS on basis 1. Excel steps the coupon dates back from maturity, each from the one before it, so a day
    /// that a shorter month cut stays cut, and takes the first such date after settlement. From there it steps back a
    /// period at a time, to the month's last day from a date on its last day, to the first date not after settlement,
    /// and counts the period that date starts.
    /// </summary>
    static double ActualPeriod(in Coupon c, Ymd mat, int freq)
    {
        int steps = ((mat.Y - c.After.Y) * 12 + mat.M - c.After.M) * freq / 12;
        Ymd at = c.After with { D = SteppedDay(mat, steps, freq) };
        Ymd next = at.Cmp(c.Settle) > 0 ? at : CouponDate(c.After, 1, freq) with { D = SteppedDay(mat, steps - 1, freq) };
        Ymd Back(Ymd x) => CouponDate(x, -1, freq, x.D == MonthDaysExcel(x.Y, x.M));
        Ymd from = Back(next);
        for (int guard = 0; from.Cmp(c.Settle) > 0; guard++)
        {
            if (guard > 100000) return double.NaN;
            next = from;
            from = Back(next);
        }
        // A coupon on 31 December 1899 cannot be told from settlement on day 0 in Excel's calendar.
        if (freq == 2 && c.Settlement == 0 && from == new Ymd(1899, 12, 31)) return DaysTo(Back(from), from);
        return DaysTo(from, next);
    }

    /// <summary>The COUP functions check each argument as they read it: the order of the dates, then the frequency, then the basis.</summary>
    static Fn Coup(Func<Coupon, int, int, Ymd, Value> answer) => ToolPak(3, EachOf((v, call) =>
    {
        if (!Atp("eejj", v, call, out var a, out var e, check: static (i, x) => i switch
            {
                1 => x[0] < x[1],
                2 => ValidFrequency(x[2]),
                3 => ValidBasis(x[3]),
                _ => true,
            })) return e;
        int freq = (int)a[2];
        return answer(Coupons(a[0], a[1], freq), (int)Or(a[3], 0), freq, Ymd.Of(a[1]));
    }));

    // ---- bonds ----

    static bool BadCoupon(double settlement, double maturity, double freq, double basis) => settlement >= maturity || !ValidFrequency(freq) || !ValidBasis(basis);

    static bool EarlyCoupon(double settlement, double maturity, int freq) => settlement < 1 || Coupons(settlement, maturity, freq).Before.Serial < 1;

    /// <summary>The price for 100 of face value at a yield: the payments discounted from settlement, less the interest accrued.</summary>
    static double BondPrice(int n, double e, double a, double dsc, double rate, double yld, double redemption, int freq)
    {
        double coupon = 100 * rate / freq;
        if (n == 1) return (redemption + coupon) / (1 + dsc / e * yld / freq) - coupon * a / e;
        double v = 1 + yld / freq;
        double p = redemption / Math.Pow(v, n - 1 + dsc / e);
        for (int k = 1; k <= n; k++) p += coupon / Math.Pow(v, k - 1 + dsc / e);
        return p - coupon * a / e;
    }

    /// <summary>Macaulay's duration, in years.</summary>
    static double BondDuration(double settlement, double maturity, double rate, double yld, int freq, int basis)
    {
        var c = Coupons(settlement, maturity, freq);
        var (e, _, dsc) = BondDays(c, basis, freq);
        double v = 1 + yld / freq, pv = 0, weighted = 0;
        for (int k = 1; k <= c.N; k++)
        {
            double t = k - 1 + dsc / e;
            double cf = 100 * rate / freq + (k == c.N ? 100 : 0);
            pv += cf / Math.Pow(v, t);
            weighted += t * cf / Math.Pow(v, t);
        }
        return weighted / pv / freq;
    }

    /// <summary>A root of a falling function near a guess: Newton's steps on a measured slope, then halving. Not a number when there is none.</summary>
    static double SolveDecreasing(Func<double, double> f, double guess, double lo)
    {
        // A bond without interest at its own redemption yields nothing, not the last figure of a search.
        if (f(0) == 0) return 0;
        double x = guess;
        for (int k = 0; k < 100; k++)
        {
            double y = f(x);
            if (!double.IsFinite(y)) break;
            double h = Math.Max(1e-6, Math.Abs(x) * 1e-6);
            double slope = (f(x + h) - y) / h;
            if (!(slope < 0)) break;
            double next = Math.Max((x + lo) / 2, x - y / slope);
            if (Math.Abs(next - x) < 1e-14 * Math.Max(1, Math.Abs(x))) return next;
            x = next;
        }
        double a = lo, b = Math.Max(1, guess);
        while (f(b) > 0 && b < 1e10) b *= 2;
        if (!(f(a) >= 0) || f(b) > 0) return double.NaN;
        for (int k = 0; k < 200 && b - a > 1e-15 * Math.Max(1, Math.Abs(b)); k++)
        {
            double m = (a + b) / 2;
            if (f(m) > 0) a = m;
            else b = m;
        }
        return (a + b) / 2;
    }

    /// <summary>A coupon date a count of months from x as ACCRINT steps its schedule: the day kept within the month, that of a bond paying at month ends on the last.</summary>
    static Ymd ShiftMonths(Ymd x, int months, bool monthEnds)
    {
        var (y, m) = AddMonths(x.Y, x.M, months);
        int last = MonthDays(y, m);
        return new Ymd(y, m, monthEnds ? last : Math.Min(x.D, last));
    }

    /// <summary>
    /// ACCRINT's coupon periods as Excel counts them: dates stepped from the first interest date, each from the one
    /// before. The period before settlement counts its days over the length of the period that ends at the first
    /// interest date; each whole period back to the issue counts 1 (0 when the method is FALSE, and the period of the
    /// settlement then starts at that regular one); the issue's own period counts its days over that period's length.
    /// </summary>
    static double AccruedPeriods(double issue, double firstInterest, double settlement, int freq, int basis, bool fromIssue)
    {
        int months = 12 / freq;
        Ymd fi = Ymd.Of(firstInterest), iss = Ymd.Of(issue), st = Ymd.Of(settlement);
        bool monthEnds = fi.D == MonthDays(fi.Y, fi.M);
        double Days(Ymd a, Ymd b) => basis == 0 ? Us360(a, b, false) : basis == 4 ? Euro360(a, b) : b.Serial - a.Serial;
        Ymd regular = ShiftMonths(fi, -months, monthEnds), before = regular;
        if (fromIssue && st.Cmp(fi) > 0)
            for (Ymd q = fi; q.Cmp(st) < 0;)
            {
                before = q;
                q = ShiftMonths(q, months, monthEnds);
                if (q.Y > 9999) return double.NaN;      // past the end of Excel's calendar: #NUM!
            }
        double sum = Days(iss.Cmp(before) > 0 ? iss : before, st) / (basis == 1 ? fi.Serial - regular.Serial : NormalDays(basis, freq));
        for (Ymd end = before; end.Cmp(iss) > 0;)
        {
            Ymd start = ShiftMonths(end, -months, monthEnds);
            if (iss.Cmp(start) <= 0) sum += fromIssue ? 1 : 0;
            // The issue's period beginning before 1900 leaves no periods to count.
            else if (start.Serial < 0) return 0;
            else sum += Days(iss, end) / (basis is 0 or 2 ? Us360(start, end, true) : basis == 3 ? NormalDays(basis, freq) : Days(start, end));
            end = start;
        }
        return sum;
    }

    /// <summary>PRICE and YIELD read the basis first, and check it and the frequency as they are read.</summary>
    static bool PriceRead(int i, double[] x) => i switch { 6 => ValidBasis(x[6]), 5 => ValidFrequency(x[5]), _ => true };

    // ---- depreciation ----

    /// <summary>A number rounded to three decimal places on its shortest decimal text, a half upwards in size: the rate DB works with.</summary>
    static double RoundTo3(double x)
    {
        if (x == 0 || !double.IsFinite(x)) return x;
        double whole = x * 1000;
        if (whole != 0 && whole == Math.Truncate(whole) && Math.Abs(whole) < 4503599627370496.0) return whole / 1000;
        string text = Math.Abs(x).ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        int at = text.IndexOf('E');
        string moved = at < 0
            ? text + "E3"
            : text[..at] + "E" + (int.Parse(text[(at + 1)..], System.Globalization.CultureInfo.InvariantCulture) + 3).ToString(System.Globalization.CultureInfo.InvariantCulture);
        double y = double.Parse(moved, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture);
        if (!double.IsFinite(y) || y >= 9007199254740992.0) return x;
        return Math.Sign(x) * (Math.Round(y, MidpointRounding.AwayFromZero) / 1000);
    }

    /// <summary>An amount as AMORDEGRC rounds it, to a whole number: a half upwards, on the fifteen figures that Excel shows (917.4999999999999 is 918).</summary>
    static double Round0(double x) => Math.Floor(Value.To15(x) + 0.5);

    /// <summary>The double-declining balance of a period (whole or not), never below the salvage.</summary>
    static double Ddb(double cost, double salvage, double life, double period, double factor)
    {
        double rate = factor / life, before;
        // What is left after some periods, exact for a tiny rate too, where 1 less the rate loses figures.
        double Left(double periods) => cost * (rate < 1e-3 ? Math.Exp(periods * Base.log1p(-rate)) : Math.Pow(1 - rate, periods));
        if (rate >= 1)
        {
            rate = 1;
            before = period == 1 ? cost : 0;
        }
        else before = Left(period - 1);
        double after = Left(period);
        // The amount is the rate of what was left, not the difference of two values that are nearly the same.
        return Math.Max(0, after < salvage ? before - salvage : rate == 1 ? before : before * rate);
    }

    /// <summary>
    /// The first period of the French methods: what the full amount of a year comes to for the part of a year to the end of that
    /// period. None at all counts as a whole year, and the life is then not a year longer. On bases 1 and 3 a 29 February
    /// is taken for the 28th; on basis 1 the year has the days of the year of purchase.
    /// </summary>
    static double AmorFirst(double purchased, double first, double full, int basis, out bool longer)
    {
        Ymd a = Ymd.Of(purchased), b = Ymd.Of(first);
        if (basis is 1 or 3)
        {
            if (a is { M: 2, D: 29 }) a = a with { D = 28 };
            if (b is { M: 2, D: 29 }) b = b with { D = 28 };
        }
        double days = basis == 0 ? Us360(a, b, false) : basis == 4 ? Euro360(a, b) : b.Serial - a.Serial;
        double part = days / (basis is 0 or 4 ? 360 : basis == 1 && IsLeap(a.Y) ? 366 : 365) * full;
        longer = part != 0;
        return longer ? part : full;
    }

    /// <summary>1 March 1901: a coupon period before it cannot reach back to Excel's 29 February 1900.</summary>
    const double SureDatesFrom = 426;

    /// <summary>More steps than this in one function are not taken: the formula is not calculated.</summary>
    const double MostSteps = 10_000_000;

    /// <summary>
    /// VDB from a start to an end. Excel's periods run from the fraction of the start, after a first one of that
    /// length. Each period declines the book value by the rate, never below the salvage, and from the period where
    /// the rest spread evenly over the rest of the life gives more, by that even amount; a period cut short takes its
    /// share of its amount. Without the switch: each whole period's double-declining amount, the first and last in part.
    /// </summary>
    static double Vdb(double cost, double salvage, double life, double start, double end, double factor, bool noSwitch)
    {
        // Excel books the difference of a salvage above the cost over one period at most, from a start within the first year.
        if (salvage > cost) return noSwitch || start >= 1 ? 0 : (cost - salvage) * Math.Min(1, end - start);
        if (noSwitch)
        {
            double s0 = Math.Floor(start), e0 = Math.Ceiling(end), total = 0;
            for (double i = s0 + 1; i <= e0; i++)
            {
                double d = Ddb(cost, salvage, life, i, factor);
                total += i == s0 + 1 ? d * (Math.Min(end, s0 + 1) - start) : i == e0 ? d * (end + 1 - e0) : d;
            }
            return total;
        }
        double rate = factor / life, frac = start - Math.Floor(start);
        // Period k runs from At(k) to At(k + 1): 0, then the fraction of the start and whole periods after it.
        double At(double k) => k == 0 ? 0 : frac != 0 ? frac + k - 1 : k;
        double first = frac != 0 ? Math.Floor(start) + 1 : start;
        double left = cost - salvage, even = 0, sum = 0;
        for (double k = 0; At(k) < end; k++)
        {
            double t = At(k), amount = even;
            if (even == 0 || double.IsNaN(even))
            {
                // The decline before the salvage limits it decides the switch; a rate of 1 or more takes everything at once.
                double declined = rate >= 1 ? left : (left + salvage) * rate;
                if (rate < 1 && left / (life - t) > declined) even = amount = left / (life - t);
                else amount = Math.Min(declined, left);
            }
            double part = amount * (Math.Min(At(k + 1), end) - t);
            left -= part;
            if (k >= first) sum += part;
        }
        return sum;
    }

    /// <summary>AMORDEGRC's coefficient by the life of the asset, 1 over the rate; a life of 2 years or less is #NUM!.</summary>
    static double AmorCoefficient(double life) => life <= 2 ? double.NaN : life <= 4 ? 1.5 : life <= 6 ? 2 : 2.5;

    /// <summary>AMORDEGRC and AMORLINC check cost, dates, salvage, period and rate before they read the basis.</summary>
    static bool AssetRead(int i, double[] x) => i != 5 || (x[5] > 0 && x[0] > 0 && x[3] >= 0 && x[3] <= x[0] && x[4] >= 0 && x[1] <= x[2]);

    // ---- securities at a discount ----

    /// <summary>Securities of (settlement, maturity, a, b, basis) on the part of a year between the dates; the basis is read first.</summary>
    static Fn OnYears(Func<double, double, double, double> answer) => ToolPak(4, EachOf((v, call) =>
    {
        if (!Atp("eexxj", v, call, out var a, out var e, first: 4, check: static (i, x) => i != 4 || ValidBasis(x[4]))) return e;
        double basis = Or(a[4], 0);
        if (a[0] >= a[1] || !ValidBasis(basis) || a[2] <= 0 || a[3] <= 0) return NUM;
        return Real(answer(YearFrac(a[0], a[1], (int)basis), a[2], a[3]));
    }));

    /// <summary>The same day a year on; a day there is none of runs over (29 February gives 1 March).</summary>
    static double YearOn(double serial)
    {
        Ymd s = Ymd.Of(serial);
        return SerialExcel(s.Y + 1, s.M, s.D);
    }

    /// <summary>Treasury bills: settlement before maturity, which is no more than a year on; the third argument above 0; the days are the days themselves.</summary>
    static Fn TreasuryBill(Func<double, double, double> answer) => ToolPak(3, EachOf((v, call) =>
    {
        if (!Atp("eex", v, call, out var a, out var e)) return e;
        if (a[2] <= 0 || a[0] >= a[1] || a[1] > YearOn(a[0])) return NUM;
        return Real(answer(a[1] - a[0], a[2]));
    }));

    /// <summary>PRICEMAT and YIELDMAT: interest from the issue paid at maturity; on basis 1 every span is divided by the year from issue to settlement, and on basis 0 the days to maturity are those from the issue less those gone (30 and 31 December are one day apart or none, by where the count begins).</summary>
    static (double Dim, double A, double Dsm) AtMaturity(double settlement, double maturity, double issue, int basis)
    {
        if (basis != 1)
        {
            double all = YearFrac(issue, maturity, basis), gone = YearFrac(issue, settlement, basis);
            return (all, gone, basis == 0 ? Math.Round((all - gone) * 360) / 360 : YearFrac(settlement, maturity, basis));
        }
        DateSerial.ToParts(issue, out int y1, out int m1, out int d1);
        DateSerial.ToParts(settlement, out int y2, out int m2, out int d2);
        double b = YearLength(issue, settlement, y1, m1, d1, y2, m2, d2);
        return ((maturity - issue) / b, (settlement - issue) / b, (maturity - settlement) / b);
    }

    // ---- bonds with an odd first or last period ----

    /// <summary>The usual length of a quasi-coupon period; counted in days themselves on basis 1, and on bases 1 to 3 where the last period is the odd one.</summary>
    static double QuasiPeriod(Ymd q0, Ymd q1, int basis, int freq, bool actual) => actual ? DaysBetween(q0, q1, 1) : NormalDays(basis, freq);

    /// <summary>
    /// ODDFPRICE's terms besides the yield, as Excel counts them. The usual period on basis 1 is the coupon period that
    /// settlement lies in, counted back from the first coupon. A first period shorter than that is one part period; one of
    /// the same length is not odd, and #NUM! in Excel. A longer one is made of quasi-coupon periods
    /// stepped back from the first coupon, each date from the one after it, so a day that a shorter month cut stays
    /// cut (28 February, then 28 August); there are as many as COUPNUM finds from the issue to the first coupon. The
    /// whole quasi-coupon periods between settlement and the first coupon are stepped on from settlement.
    /// </summary>
    static (int N, double Odd, double Accrued, double T) OddFirst(double settlement, double maturity, double issue, double first, int freq, int basis)
    {
        Ymd f1 = Ymd.Of(first), iss = Ymd.Of(issue), settle = Ymd.Of(settlement);
        double Days(Ymd from, Ymd to) => Math.Max(0, DaysBetween(from, to, basis));
        var c = Coupons(settlement, first, freq);
        double usual = basis == 1 ? c.After.Serial - c.Before.Serial : NormalDays(basis, freq);
        double whole = Days(iss, f1);
        if (whole == usual) return (0, double.NaN, double.NaN, double.NaN);
        if (whole < usual)
            return (Coupons(settlement, maturity, freq).N - 1, whole / usual, Days(iss, settle) / usual, Days(settle, f1) / usual);
        double odd = 0, accrued = 0;
        Ymd late = f1;
        for (int i = Coupons(issue, first, freq).N; i >= 1; i--)
        {
            var (y, m) = AddMonths(late.Y, late.M, -12 / freq);
            Ymd early = new(y, m, Math.Min(late.D, MonthDays(y, m)));
            double length = basis == 1 ? Days(early, late) : usual;
            odd += (i > 1 ? length : Days(iss, late)) / length;
            accrued += Days(Later(iss, early), Earlier(settle, late)) / length;
            late = early;
        }
        // The days to the next coupon: counted themselves on bases 2 and 3, otherwise the usual period less the days gone.
        double toCome = basis is 2 or 3 ? Days(settle, c.After) : usual - DaysFrom(c, basis);
        // Stepped on from settlement; where the first coupon is on the last day of its month (or on the 29th or 30th
        // of a longer month other than February, with settlement on a last day), from the last day of settlement's
        // month and from month end to month end.
        int last = MonthDays(f1.Y, f1.M);
        bool monthEnds = f1.D == last || (f1.M != 2 && f1.D > 28 && f1.D < last && settle.D == MonthDays(settle.Y, settle.M));
        Ymd at = monthEnds ? settle with { D = MonthDays(settle.Y, settle.M) } : settle;
        // The last day of settlement's month counts for one when it lies after settlement.
        int between = at.Cmp(settle) > 0 ? 1 : 0;
        for (int guard = 0; guard < 100000; guard++)
        {
            var (y, m) = AddMonths(at.Y, at.M, 12 / freq);
            at = new Ymd(y, m, monthEnds ? MonthDays(y, m) : Math.Min(at.D, MonthDays(y, m)));
            if (at.Cmp(f1) >= 0) break;
            between++;
        }
        return (Coupons(first, maturity, freq).N, odd, accrued, between + toCome / usual);
    }

    static double OddFirstPrice((int N, double Odd, double Accrued, double T) terms, double rate, double yld, double redemption, int freq)
    {
        var (n, odd, accrued, t) = terms;
        double coupon = 100 * rate / freq, v = 1 + yld / freq;
        double p = coupon * odd / Math.Pow(v, t) + redemption / Math.Pow(v, t + n);
        for (int j = 1; j <= n; j++) p += coupon / Math.Pow(v, t + j);
        return p - coupon * accrued;
    }

    /// <summary>
    /// ODDLPRICE and ODDLYIELD: sums over quasi-coupon periods counted on from the last coupon, as Excel counts them.
    /// There are as many as COUPNUM finds from the last coupon to maturity. Each date is stepped from the one before
    /// it, so a day that a shorter month cut stays cut (30 November, 29 February, 29 May). A period's length is the
    /// days between its two dates by the basis, on basis 0 with the end's last of February and 31st moved whatever
    /// the start is; the days gone and the days to come are counted the usual way and are never below nothing.
    /// </summary>
    static (double Dc, double A, double Dsc) OddLast(double settlement, double maturity, double last, int freq, int basis)
    {
        Ymd settle = Ymd.Of(settlement), mat = Ymd.Of(maturity), early = Ymd.Of(last);
        int count = Coupons(last, maturity, freq).N;
        double Length(Ymd from, Ymd to) => Math.Max(0, basis == 0 ? Us360(from, to, both: true) : DaysBetween(from, to, basis));
        double Days(Ymd from, Ymd to) => Math.Max(0, DaysBetween(from, to, basis));
        double dc = 0, a = 0, dsc = 0;
        for (int i = 1; i <= count; i++)
        {
            var (y, m) = AddMonths(early.Y, early.M, 12 / freq);
            if (y > 9999) return (double.NaN, double.NaN, double.NaN);      // past the end of Excel's calendar: #NUM!
            Ymd late = new(y, m, Math.Min(early.D, MonthDays(y, m)));
            double usual = Length(early, late);
            double whole = i < count ? usual : Length(early, mat);
            dc += whole / usual;
            a += (late.Cmp(settle) < 0 ? whole : early.Cmp(settle) < 0 ? Days(early, settle) : 0) / usual;
            dsc += Days(Later(settle, early), Earlier(mat, late)) / usual;
            early = late;
        }
        return (dc, a, dsc);
    }

    /// <summary>
    /// The checks of the bonds with an odd first period; an odd period whose quasi-coupon period, on the regular
    /// schedule, begins before 1900 is #NUM! in Excel, and so is a first coupon that is not one of the coupon dates
    /// counted back from maturity (28 February before a maturity on 31 August, once a year).
    /// </summary>
    static bool OddFirstBad(double settlement, double maturity, double issue, double first, double freq, double basis) =>
        !ValidFrequency(freq) || !ValidBasis(basis) || !(issue < settlement && settlement < first && first < maturity) || Coupons(issue, first, (int)freq).Early
        || Coupons(first, maturity, (int)freq).Before.Serial != first;

    static bool OddLastBad(double settlement, double maturity, double last, double freq, double basis) =>
        !ValidFrequency(freq) || !ValidBasis(basis) || !(last < settlement && settlement < maturity) || last < 1 || Coupons(last, maturity, (int)freq).Before.Serial < 1;

    static void RegisterFinancial()
    {
        // ---- annuities, interest rates and prices in fractions ----
        Reg("CUMIPMT", 6, 6, Cumulative(false));
        Reg("CUMPRINC", 6, 6, Cumulative(true));
        Reg("DOLLARDE", 2, 2, ToolPak(2, EachOf((v, call) =>
        {
            if (!Atp("xj", v, call, out var a, out var e)) return e;
            if (a[1] < 0) return NUM;
            if (a[1] < 1) return DIV0;
            double whole = Math.Truncate(a[0]);
            return Real(whole + (a[0] - whole) * Tens(a[1]) / a[1]);
        })));
        Reg("DOLLARFR", 2, 2, ToolPak(2, EachOf((v, call) =>
        {
            if (!Atp("xj", v, call, out var a, out var e)) return e;
            if (a[1] < 0) return NUM;
            if (a[1] < 1) return DIV0;
            double whole = Math.Truncate(a[0]);
            return Real(whole + (a[0] - whole) * a[1] / Tens(a[1]));
        })));
        Reg("EFFECT", 2, 2, ToolPak(2, EachOf((v, call) =>
        {
            if (!Atp("xj", v, call, out var a, out var e)) return e;
            return a[0] <= 0 || a[1] < 1 ? NUM : Real(Base.expm1(a[1] * Base.log1p(a[0] / a[1])));
        })));
        Reg("NOMINAL", 2, 2, ToolPak(2, EachOf((v, call) =>
        {
            if (!Atp("xj", v, call, out var a, out var e)) return e;
            return a[0] <= 0 || a[1] < 1 ? NUM : Real(Base.expm1(Base.log1p(a[0]) / a[1]) * a[1]);
        })));
        Reg("FV", 3, 5, Each(v => Nums(v, 5, out var a, out var e) ? FutureValue(a[0], a[1], a[2], Or(a[3], 0), AtStart(a[4])) : e));
        // The principal is read first. Of several rates an empty cell is 0, and text and logical values are #VALUE!; one
        // rate, typed or in a cell, is read as a number, a text too.
        Reg("FVSCHEDULE", 2, 2, ToolPak(2, ForEach((ctx, call) =>
        {
            Value first = One(ctx, call.Args[0]);
            if (ctx.Blocked) return Value.Empty;
            if (!ToolPakNum(first, out double value, out var e)) return e;
            var cells = OneOrList(ctx, call.Args[1], out Value one);
            if (ctx.Blocked) return Value.Empty;
            if (cells == null) return ToolPakNum(one, out double rate, out e) ? Real(value * (1 + rate)) : e;
            var factors = new DoubleList();
            factors.Add(value);
            for (int i = 0; i < cells.Count; i++)
            {
                Value x = cells.Get(i);
                if (x.IsEmpty) continue;
                if (x.IsError) return x;
                if (!x.IsNumber) return VALUE;
                factors.Add(1 + x.Number);
            }
            return Real(ProductOf(factors.ToArray()));
        }, 1 << 0), refused: 1));
        Reg("IPMT", 4, 6, Each(v => Nums(v, 6, out var a, out var e) ? PaymentPart(0, a[0], a[1], a[2], a[3], Or(a[4], 0), AtStart(a[5])) : e));
        Reg("PPMT", 4, 6, Each(v => Nums(v, 6, out var a, out var e) ? PaymentPart(1, a[0], a[1], a[2], a[3], Or(a[4], 0), AtStart(a[5])) : e));
        // The period and the count of periods are taken as they are: ISPMT(0.1,1.5,4,1000) is -62.5.
        Reg("ISPMT", 4, 4, Each(v => !Nums(v, 4, out var a, out var e) ? e : a[2] == 0 ? DIV0 : Real(a[3] * a[0] * ((a[1] - a[2]) / a[2]))));
        Reg("NPER", 3, 5, Each(v =>
        {
            if (!Nums(v, 5, out var a, out var e)) return e;
            double rate = a[0], p = a[1], pv = a[2], fv = Or(a[3], 0), t = AtStart(a[4]);
            if (rate == 0) return p == 0 ? DIV0 : Real(-(pv + fv) / p);
            if (rate <= -1) return NUM;
            double paid = pv * rate + p * (1 + rate * t), more = -(pv + fv) * rate / paid;
            return Real((Math.Abs(more) < 0.5 ? Base.log1p(more) : Math.Log((p * (1 + rate * t) - fv * rate) / paid)) / Base.log1p(rate));
        }));
        Reg("NPV", 2, Any, (ctx, call) =>
        {
            if (!Num(ctx, call.Args[0], out double rate, out var e)) return e;
            var stats = Numbers(ctx, call, out Value early, from: 1);
            if (stats == null) return early;
            if (rate == -1) return DIV0;
            var values = stats.Values;
            var periods = new double[values.Length];
            for (int j = 0; j < values.Length; j++) periods[j] = j + 1;
            return Discounted(rate, values, periods);
        });
        Reg("PDURATION", 3, 3, Each(v => !Nums(v, 3, out var a, out var e) ? e
            : a[0] <= 0 || a[1] <= 0 || a[2] <= 0 ? NUM : Real((Math.Log(a[2]) - Math.Log(a[1])) / Math.Log(1 + a[0]))));
        Reg("PMT", 3, 5, Each(v => Nums(v, 5, out var a, out var e) ? PaymentOf(a[0], a[1], a[2], Or(a[3], 0), AtStart(a[4])) : e));
        Reg("PV", 3, 5, Each(v => Nums(v, 5, out var a, out var e) ? PresentValue(a[0], a[1], a[2], Or(a[3], 0), AtStart(a[4])) : e));
        Reg("RRI", 3, 3, Each(v =>
        {
            if (!Nums(v, 3, out var a, out var e)) return e;
            double nper = a[0], pv = a[1], fv = a[2];
            if (nper > 0 && pv == 0 && fv == 0) return Value.Num(0);
            if (nper <= 0 || pv == 0 || (pv < 0 && fv > 0) || (pv > 0 && fv < 0)) return NUM;
            return Real(Math.Pow(fv / pv, 1 / nper) - 1);
        }));

        // ---- rates found by stepping, and the cash flows beside them ----
        Reg("IRR", 1, 2, (ctx, call) =>
        {
            var cells = GridArg(ctx, call.Args[0], out var e);
            if (cells == null) return ctx.Blocked ? Value.Empty : e;
            double guess = IrrDefaultGuess;
            if (call.Args.Length > 1 && !Num(ctx, call.Args[1], out guess, out e)) return e;
            // The numbers in order: text, logical values and empty cells are passed over; an error is #VALUE!.
            var xs = new List<double>();
            for (int i = 0; i < cells.Count; i++)
            {
                var kind = (ValueKind)cells.Kinds[i];
                if (kind == ValueKind.Number) xs.Add(cells.Numbers[i]);
                else if (kind == ValueKind.Error) return VALUE;
            }
            // A guess of -1 or less is #VALUE!, before the signs of the cash flows are looked at.
            if (guess <= -1) return VALUE;
            return BothSigns(xs) ? Irr(xs.ToArray(), guess) : NUM;
        });
        // The numbers of the values in order; one value given is an array of it, and text there is no number.
        Reg("MIRR", 3, 3, (ctx, call) =>
        {
            if (!Num(ctx, call.Args[1], out double finance, out var e) || !Num(ctx, call.Args[2], out double reinvest, out e)) return e;
            var cells = GridArg(ctx, call.Args[0], out e);
            if (cells == null) return ctx.Blocked ? Value.Empty : e;
            var xs = new List<double>();
            for (int i = 0; i < cells.Count; i++)
            {
                var kind = (ValueKind)cells.Kinds[i];
                if (kind == ValueKind.Number) xs.Add(cells.Numbers[i]);
                else if (kind == ValueKind.Error) return cells.Get(i);
            }
            int n = xs.Count;
            // Only a later payment out is divided by a power of 1 + the finance rate.
            bool laterOut = false;
            for (int i = 1; i < n; i++) laterOut |= xs[i] < 0;
            if (reinvest == -1 || (finance == -1 && laterOut)) return DIV0;
            // The answer is that of the same payments in any other unit: sums of very large ones do not leave the range of a double.
            double largest = 0;
            foreach (double x in xs) largest = Math.Max(largest, Math.Abs(x));
            if (largest > 1e150) for (int i = 0; i < n; i++) xs[i] = Math.ScaleB(xs[i], -500);
            double pos = 0, neg = 0;
            for (int i = 0; i < n; i++)
            {
                if (xs[i] > 0) pos += xs[i] * Math.Pow(1 + reinvest, n - 1 - i);
                else if (xs[i] < 0) neg += xs[i] / Math.Pow(1 + finance, i);
            }
            // No payment out, or one value alone, is #DIV/0!; no payment in gives -1, as in Excel.
            if (neg == 0 || n < 2) return DIV0;
            return Real(Math.Pow(-pos / neg, 1.0 / (n - 1)) - 1);
        });
        Reg("RATE", 3, 6, Each(v =>
        {
            if (!Nums(v, 6, out var a, out var e)) return e;
            double guess = Or(a[5], 0.1);
            return guess <= -1 ? VALUE : a[0] <= 0 ? NUM : WorksheetRate(a[0], a[1], a[2], Or(a[3], 0), Or(a[4], 0), guess);
        }));
        // Excel's answers lie within its tolerance of the root; from a guess below 0 it finds no rate above 0.
        Reg("XIRR", 2, 3, ToolPak(2, ForEach((ctx, call) =>
        {
            var values = GridArg(ctx, call.Args[0], out var e);
            if (values == null) return ctx.Blocked ? Value.Empty : e;
            var dates = GridArg(ctx, call.Args[1], out e);
            if (dates == null) return ctx.Blocked ? Value.Empty : e;
            double guess = 0.1;
            if (call.Args.Length > 2 && call.Args[2] is not MissingNode)
            {
                Value given = One(ctx, call.Args[2]);
                if (ctx.Blocked) return Value.Empty;
                if (!ToolPakNum(given, out guess, out e)) return e;
            }
            if (!Dated(values, dates, lenient: true, out double[] vs, out double[] ds, out e)) return e;
            if (vs.Length == 1) return NA;
            if (!BothSigns(vs)) return NUM;
            foreach (double day in ds)
                if (day < ds[0]) return NUM;
            double r = XirrRoot(vs, ds, guess);
            if (double.IsNaN(r)) return NUM;
            if (!(r > -1) || !double.IsFinite(r)) return NUM;
            double y = 0, scale = 0;
            for (int i = 0; i < vs.Length; i++)
            {
                double term = vs[i] / Math.Pow(1 + r, (ds[i] - ds[0]) / 365);
                y += term;
                scale += Math.Abs(term);
            }
            if (!double.IsFinite(scale) || scale == 0 || Math.Abs(y) > 1e-10 * scale) return NUM;
            return guess < 0 && r >= 0 ? NUM : Real(r);
        }, 1 << 2), refused: 1 << 2));
        // The rate must be above 0, no date may come before the first, and a date of day 0 is #NUM! (XIRR takes one).
        Reg("XNPV", 3, 3, ToolPak(3, ForEach((ctx, call) =>
        {
            Value given = One(ctx, call.Args[0]);
            if (ctx.Blocked) return Value.Empty;
            var values = Dated(ctx, call.Args[1], out var e);
            if (values == null) return ctx.Blocked ? Value.Empty : e;
            var dates = Dated(ctx, call.Args[2], out e);
            if (dates == null) return ctx.Blocked ? Value.Empty : e;
            if (!ToolPakNum(given, out double rate, out e)) return e;
            if (rate <= 0) return NUM;
            if (!Dated(values, dates, lenient: false, out double[] vs, out double[] ds, out e)) return e;
            var years = new double[vs.Length];
            for (int i = 0; i < vs.Length; i++)
            {
                if (ds[i] < ds[0] || ds[i] < 1) return NUM;
                years[i] = (ds[i] - ds[0]) / 365;
            }
            return Discounted(rate, vs, years);
        }, 1 << 0), refused: 1));

        // ---- coupons ----
        Reg("COUPDAYBS", 3, 4, Coup((c, basis, _, _) => Real(DaysFrom(c, basis))));
        Reg("COUPDAYS", 3, 4, Coup((c, basis, freq, mat) => Real(basis == 1 ? ActualPeriod(c, mat, freq) : NormalDays(basis, freq))));
        Reg("COUPDAYSNC", 3, 4, Coup((c, basis, freq, _) => Real(DaysToNext(c, basis, freq))));
        Reg("COUPNCD", 3, 4, Coup((c, _, _, _) => Real(c.After.Serial)));
        Reg("COUPNUM", 3, 4, Coup((c, _, _, _) => c.N == 0 || c.Before.Serial < 1 ? NUM : Value.Num(c.N)));
        Reg("COUPPCD", 3, 4, Coup((c, _, _, _) => Real(c.Before.Serial)));

        // ---- bonds ----
        // The par value left out is 1,000, though it stands before a required argument.
        Reg("ACCRINT", 6, 8, ToolPak(6, EachOf((v, call) =>
        {
            if (!Atp("eeexxjjb", v, call, out var a, out var e, check: static (i, x) => i != 5 || ValidFrequency(x[5]))) return e;
            double issue = a[0], first = a[1], settlement = a[2], rate = a[3], par = Or(a[4], 1000), basis = Or(a[6], 0);
            int freq = (int)a[5];
            if (rate <= 0 || par <= 0 || !ValidBasis(basis) || issue >= settlement || issue < 1 || first < 1 || EarlyCoupon(issue, first, freq)) return NUM;
            return Real(AccruedPeriods(issue, first, settlement, freq, (int)basis, Or(a[7], 1) != 0) * (par * rate / freq));
        }), mayOmit: 16));
        Fn duration(bool modified) => ToolPak(5, EachOf((v, call) =>
        {
            if (!Atp("eexxjj", v, call, out var a, out var e, check: static (i, x) => i != 4 || ValidFrequency(x[4]))) return e;
            double settlement = a[0], maturity = a[1], rate = a[2], yld = a[3], basis = Or(a[5], 0);
            int freq = (int)a[4];
            if (BadCoupon(settlement, maturity, freq, basis) || EarlyCoupon(settlement, maturity, freq) || rate < 0 || yld < 0) return NUM;
            double years = BondDuration(settlement, maturity, rate, yld, freq, (int)basis);
            return Real(modified ? years / (1 + yld / freq) : years);
        }));
        Reg("DURATION", 5, 6, duration(false));
        Reg("MDURATION", 5, 6, duration(true));
        // A coupon date before settlement that lies before 1900 leaves no coupons, as COUPNUM finds none.
        Reg("PRICE", 6, 7, ToolPak(6, EachOf((v, call) =>
        {
            if (!Atp("eexxxjj", v, call, out var a, out var e, first: 6, check: PriceRead)) return e;
            double settlement = a[0], maturity = a[1], rate = a[2], yld = a[3], redemption = a[4], basis = Or(a[6], 0);
            int freq = (int)a[5];
            if (BadCoupon(settlement, maturity, freq, basis) || EarlyCoupon(settlement, maturity, freq) || rate < 0 || yld < 0 || redemption <= 0) return NUM;
            var c = Coupons(settlement, maturity, freq);
            if (c.Early) return NUM;
            var (period, gone, toCome) = BondDays(c, (int)basis, freq);
            return Real(BondPrice(c.N, period, gone, toCome, rate, yld, redemption, freq));
        })));
        // One coupon left: Excel's closed form; otherwise the yield at which PRICE gives the price.
        Reg("YIELD", 6, 7, ToolPak(6, EachOf((v, call) =>
        {
            if (!Atp("eexxxjj", v, call, out var a, out var e, first: 6, check: PriceRead)) return e;
            double settlement = a[0], maturity = a[1], rate = a[2], pr = a[3], redemption = a[4], basis = Or(a[6], 0);
            int freq = (int)a[5];
            if (BadCoupon(settlement, maturity, freq, basis) || EarlyCoupon(settlement, maturity, freq) || rate < 0 || pr <= 0 || redemption <= 0) return NUM;
            var c = Coupons(settlement, maturity, freq);
            var (period, gone, toCome) = BondDays(c, (int)basis, freq);
            int n = c.N;
            if (n == 1)
            {
                if (basis is 2 or 3)
                {
                    // The period is the days themselves here, not 360 or 365 over the frequency: seen on basis 2.
                    toCome = c.After.Serial - c.Settlement;
                    if (basis == 3 && period != gone + toCome) Value.Unsure++;
                    period = gone + toCome;
                }
                // The days to maturity are counted for themselves (one day from 31 December to 1 January), where PRICE takes
                // what the days gone leave of the period (none). Seen for a settlement in 1900 only.
                if (basis == 0 && DaysBetween(c.Settle, c.After, 0) is var days && days != toCome) { toCome = days; Value.Unsure++; }
                double paid = pr / 100 + gone / period * rate / freq;
                return Real((redemption / 100 + rate / freq - paid) / paid * (freq * period / toCome));
            }
            // The schedule does not turn on the yield: it is made once for all the prices the search asks for.
            double root = SolveDecreasing(y => BondPrice(n, period, gone, toCome, rate, y, redemption, freq) - pr, rate != 0 ? rate : 0.05, -freq + 1e-9);
            return double.IsNaN(root) ? NUM : Real(root);
        })));

        // ---- depreciation ----
        // Declining by the rate times a coefficient; the first period, rounded, no more than cost less salvage; the
        // year before the last of the life takes half the rest, the last year the same again; the period that passes
        // the salvage takes nothing more. A period that is not whole counts as the one it is in, but AMORDEGRC gives nothing
        // for a part of the first. The rules give every one of Excel's 4,000 answers of 29 December 2026.
        Reg("AMORDEGRC", 6, 7, ToolPak(6, EachOf((v, call) =>
        {
            if (!Atp("xeexxxj", v, call, out var a, out var e, check: AssetRead)) return e;
            double cost = a[0], purchased = a[1], first = a[2], salvage = a[3], period = a[4], rate = a[5], basis = Or(a[6], 0);
            if (!ValidBasis(basis) || basis == 2) return NUM;
            double r = rate * AmorCoefficient(1 / rate);
            if (double.IsNaN(r)) return NUM;
            double life = Math.Ceiling(1 / rate);
            if (cost == salvage || period > life) return Value.Num(0);
            double dep = Round0(Math.Min(AmorFirst(purchased, first, r * cost, (int)basis, out bool longer), cost - salvage));
            if (period == 0) return Real(dep);
            if (period > MostSteps) return NotCalculatedHere;
            if (longer) life++;
            double book = cost - dep;
            dep = 0;
            for (double k = 1; k <= period; k++)
            {
                // Half of the book value in the year before the last, and all the rest in the last one.
                bool half = life - k == 3;
                dep = book < salvage ? 0 : half ? book * 0.5 : r * book;
                if (half) r = 1;
                book -= dep;
            }
            return Real(Round0(dep));
        })));
        Reg("AMORLINC", 6, 7, ToolPak(6, EachOf((v, call) =>
        {
            if (!Atp("xeexxxj", v, call, out var a, out var e, check: AssetRead)) return e;
            double cost = a[0], purchased = a[1], first = a[2], salvage = a[3], period = a[4], rate = a[5], basis = Or(a[6], 0);
            if (!ValidBasis(basis) || basis == 2) return NUM;
            if (cost == salvage) return Value.Num(0);
            double full = cost * rate;
            // The first period no more than cost less salvage; then full years while there is as much left.
            double dep = Math.Min(AmorFirst(purchased, first, full, (int)basis, out _), cost - salvage);
            if (period == 0) return Real(dep);
            double left = cost - salvage - dep;
            dep = full;
            for (double k = 1; k <= period; k++)
            {
                if (k > MostSteps) return NotCalculatedHere;
                dep = Math.Min(full, left);
                left -= dep;
                if (dep == 0) break;
            }
            return Real(dep);
        })));
        // The rate rounded to three decimals; a first year of some months only, and what is left of it after the life.
        Reg("DB", 4, 5, Each(v =>
        {
            if (!Nums(v, 5, out var a, out var e)) return e;
            double cost = a[0], salvage = a[1], life = a[2], period = a[3], month = double.IsNaN(a[4]) ? 12 : Value.Whole(a[4]);
            if (cost < 0 || month < 1 || month > 12 || life <= 0 || period <= 0 || period > life + (month < 12 ? 1 : 0)) return NUM;
            if (cost == 0) return Value.Num(0);
            double rate = RoundTo3(1 - Math.Pow(salvage / cost, 1 / life));
            double first = cost * rate * month / 12;
            double p = Math.Truncate(period);
            if (p <= 1) return Real(first);
            // The book value declines geometrically after the first year.
            double dep = (cost - first) * Math.Pow(1 - rate, p - 2) * rate;
            return Real(p > life ? dep * (12 - month) / 12 : dep);
        }));
        Reg("DDB", 4, 5, Each(v =>
        {
            if (!Nums(v, 5, out var a, out var e)) return e;
            double cost = a[0], salvage = a[1], life = a[2], period = a[3], factor = Or(a[4], 2);
            return cost < 0 || salvage < 0 || life <= 0 || period <= 0 || period > life || factor <= 0 ? NUM : Real(Ddb(cost, salvage, life, Math.Max(1, period), factor));
        }));
        Reg("VDB", 5, 7, Each(v =>
        {
            if (!Nums(v, 6, out var a, out var e)) return e;
            bool noSwitch = false;
            if (v.Length > 6)
            {
                if (v[6].IsError) return v[6];
                if (!Truth(v[6], out noSwitch)) return VALUE;
            }
            double cost = a[0], salvage = a[1], life = a[2], start = a[3], end = a[4], factor = Or(a[5], 2);
            if (life == 0 && start == 0 && end == 0 && cost >= 0 && salvage >= 0 && factor >= 0) return DIV0;
            if (cost < 0 || salvage < 0 || life <= 0 || start < 0 || end < start || end > life || factor < 0) return NUM;
            // The periods are walked from the first, not from the start asked for: the limit is on the end.
            if (end > MostSteps) return NotCalculatedHere;
            return Real(Vdb(cost, salvage, life, start, end, factor, noSwitch));
        }));
        Reg("SLN", 3, 3, Each(v => !Nums(v, 3, out var a, out var e) ? e : a[2] == 0 ? DIV0 : Real((a[0] - a[1]) / a[2])));
        Reg("SYD", 4, 4, Each(v =>
        {
            if (!Nums(v, 4, out var a, out var e)) return e;
            double cost = a[0], salvage = a[1], life = a[2], per = a[3];
            if (salvage < 0 || life <= 0 || per <= 0 || per > life) return NUM;
            double years = life * (life + 1);
            return double.IsFinite(years) ? Real((cost - salvage) * (life - per + 1) * 2 / years) : DIV0;
        }));

        // ---- securities at a discount, and bills ----
        // The par value counts as an argument that must be there; left out between commas it is 1,000.
        Reg("ACCRINTM", 4, 5, ToolPak(4, EachOf((v, call) =>
        {
            if (!Atp("eexxj", v, call, out var a, out var e)) return e;
            double issue = a[0], settlement = a[1], rate = a[2], par = Or(a[3], 1000), basis = Or(a[4], 0);
            if (issue == settlement && ValidBasis(basis) && rate > 0 && par > 0) return Value.Num(0);
            if (issue >= settlement || !ValidBasis(basis) || rate <= 0 || par <= 0) return NUM;
            return Real(par * rate * YearFrac(issue, settlement, (int)basis));
        }), mayOmit: 8));
        Reg("DISC", 4, 5, OnYears((years, pr, redemption) => (redemption - pr) / redemption / years));
        Reg("INTRATE", 4, 5, OnYears((years, investment, redemption) => (redemption - investment) / investment / years));
        Reg("PRICEDISC", 4, 5, OnYears((years, discount, redemption) => redemption - discount * redemption * years));
        Reg("RECEIVED", 4, 5, OnYears((years, investment, discount) =>
        {
            double d = 1 - discount * years;
            return d <= 0 ? double.NaN : investment / d;
        }));
        Reg("YIELDDISC", 4, 5, OnYears((years, pr, redemption) => (redemption - pr) / pr / years));
        Reg("PRICEMAT", 5, 6, ToolPak(5, EachOf((v, call) =>
        {
            if (!Atp("eeexxj", v, call, out var a, out var e, first: 5, check: static (i, x) => i != 5 || ValidBasis(x[5]))) return e;
            double settlement = a[0], maturity = a[1], issue = a[2], rate = a[3], yld = a[4], basis = Or(a[5], 0);
            if (settlement < 1 || settlement >= maturity || issue >= settlement || !ValidBasis(basis) || rate < 0 || yld < 0) return NUM;
            var (dim, gone, dsm) = AtMaturity(settlement, maturity, issue, (int)basis);
            return Real(((1 + dim * rate) / (1 + dsm * yld) - gone * rate) * 100);
        })));
        Reg("YIELDMAT", 5, 6, ToolPak(5, EachOf((v, call) =>
        {
            if (!Atp("eeexxj", v, call, out var a, out var e, first: 5, check: static (i, x) => i != 5 || ValidBasis(x[5]))) return e;
            double settlement = a[0], maturity = a[1], issue = a[2], rate = a[3], pr = a[4], basis = Or(a[5], 0);
            if (settlement < 1 || settlement >= maturity || issue >= settlement || !ValidBasis(basis) || rate < 0 || pr <= 0) return NUM;
            var (dim, gone, dsm) = AtMaturity(settlement, maturity, issue, (int)basis);
            return Real(((1 + dim * rate) / (pr / 100 + gone * rate) - 1) / dsm);
        })));
        // Over half a year the yield of a bond that pays twice, with one year of 365 days at most.
        Reg("TBILLEQ", 3, 3, TreasuryBill((dsm, disc) =>
        {
            double price = 100 * (1 - disc * dsm / 360);
            if (price == 0) return 0;
            if (price < 0) return double.NaN;
            if (dsm <= 182) return 365 * disc / (360 - disc * dsm);
            double t = Math.Min(dsm / 365, 1);
            return (-2 * t + 2 * Math.Sqrt(t * t - (2 * t - 1) * (1 - 100 / price))) / (2 * t - 1);
        }));
        Reg("TBILLPRICE", 3, 3, TreasuryBill((dsm, disc) =>
        {
            double price = 100 * (1 - disc * dsm / 360);
            return price < 0 ? double.NaN : price;
        }));
        Reg("TBILLYIELD", 3, 3, TreasuryBill((dsm, pr) => (100 - pr) / pr * (360 / dsm)));

        // ---- bonds with an odd first or last period ----
        Fn oddFirst(bool yield) => ToolPak(8, EachOf((v, call) =>
        {
            if (!Atp("eeeexxxjj", v, call, out var a, out var e, check: static (i, x) => i != 7 || ValidFrequency(x[7]))) return e;
            double settlement = a[0], maturity = a[1], issue = a[2], first = a[3], rate = a[4], given = a[5], redemption = a[6], basis = Or(a[8], 0);
            int freq = (int)a[7];
            if (OddFirstBad(settlement, maturity, issue, first, freq, basis) || rate < 0 || (yield ? given <= 0 : given < 0) || redemption <= 0) return NUM;
            var terms = OddFirst(settlement, maturity, issue, first, freq, (int)basis);
            if (!yield) return Real(OddFirstPrice(terms, rate, given, redemption, freq));
            double root = SolveDecreasing(y => OddFirstPrice(terms, rate, y, redemption, freq) - given, rate != 0 ? rate : 0.05, -freq + 1e-9);
            return double.IsNaN(root) ? NUM : Real(root);
        }));
        Reg("ODDFPRICE", 8, 9, oddFirst(false));
        Reg("ODDFYIELD", 8, 9, oddFirst(true));
        Fn oddLast(bool yield) => ToolPak(7, EachOf((v, call) =>
        {
            if (!Atp("eeexxxjj", v, call, out var a, out var e, check: static (i, x) => i != 6 || ValidFrequency(x[6]))) return e;
            double settlement = a[0], maturity = a[1], last = a[2], rate = a[3], given = a[4], redemption = a[5], basis = Or(a[7], 0);
            int freq = (int)a[6];
            if (OddLastBad(settlement, maturity, last, freq, basis) || rate < 0 || (yield ? given <= 0 : given < 0) || redemption <= 0) return NUM;
            var (dc, gone, dsc) = OddLast(settlement, maturity, last, freq, (int)basis);
            double coupon = 100 * rate / freq;
            if (!yield) return Real((redemption + dc * coupon) / (1 + dsc * given / freq) - gone * coupon);
            double paid = given + gone * coupon;
            return Real((redemption + dc * coupon - paid) / paid * (freq / dsc));
        }));
        Reg("ODDLPRICE", 7, 8, oddLast(false));
        Reg("ODDLYIELD", 7, 8, oddLast(true));
    }
}
