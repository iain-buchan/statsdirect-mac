#nullable enable
using System;
using System.Collections.Generic;
using System.Numerics;

namespace StatsDirect.Formulas;

/// <summary>
/// The model behind FORECAST.ETS and its three companions: the values are put on an even timeline, the length of a
/// season is looked for unless it is given, and a level, a trend and a season are smoothed exponentially with the best
/// of a fixed table of parameters.
///
/// What has no sensible answer in the time and memory there is (a timeline wider than a number holds, hundreds of
/// millions of empty steps, a forecast hundreds of millions of steps ahead) is declined, with the reason (Declined).
///
/// Nothing here has been held against Excel, and R has no function that does the same: the four functions are for
/// viewing only.
/// </summary>
/// <summary>
/// The values or the timeline of a forecast as written: Rows by Cols, of which Cells holds the part from the top
/// left corner that can hold anything (of a whole column, the rows down to the worksheet's last used one).
/// </summary>
internal readonly record struct EtsCells(ArrayValue Cells, long Rows, long Cols)
{
    public long Count => Rows * Cols;
    public bool IsBlock => Rows > 1 && Cols > 1;
    public bool SameShapeAs(in EtsCells other) => Rows == other.Rows && Cols == other.Cols;
}

static class ExcelEts
{
    internal const int MaxSeason = 8784;
    const int MaxPoints = 175680;
    const double NoGamma = 2.220446049250313e-16;
    const int NoSeason = 2;

    public const string TooWide = "a timeline wider than a number holds";
    public const string TooSlow = "a timeline or a series that takes too long to work out";
    public const string TooFar = "a forecast more than a hundred million steps ahead";
    public const string TooLarge = "values too large to fit a forecast to";
    public const string Unforeseen = "a series for which a step of the forecast was not foreseen";

    /// <summary>The steps ahead beyond which the spread of a forecast is not added up.</summary>
    internal const double MostSteps = 1e8;

    internal sealed class Declined(string why) : Exception
    {
        public readonly string Why = why;
    }

    [ThreadStatic] static long work;
    const long MostWork = 1_000_000_000;

    static void Spend(long units)
    {
        if ((work += units) > MostWork) throw new Declined(TooSlow);
    }

    /// <summary>Starts the count of work for one formula.</summary>
    internal static void Begin() => work = 0;

    // Trial parameters: alpha and beta without a season, alpha, beta and gamma with one.
    static readonly double[] Plain =
    [
        0.9, 0.001,
        0.75, 0.001,
        0.5, 0.001,
        0.25, 0.001,
        0.126, 0.001,
        0.1, 0.001,
        0.002, 0.001,
        0.833333, 0.0833333,
        0.166667, 0.0833333,
        0.998, 0.099,
        0.1, 0.099,
        0.126, 0.125,
        0.666667, 0.166667,
        0.333333, 0.166667,
        0.998, 0.249,
        0.25, 0.249,
        0.5, 0.25,
        0.998, 0.499,
        0.5, 0.499,
        0.666667, 0.5,
        0.998, 0.749,
        0.75, 0.749,
        0.833333, 0.75,
        0.998, 0.899,
        0.9, 0.899,
    ];

    static readonly double[] Seasonal =
    [
        0.751, 0.001, 0.001,
        0.501, 0.001, 0.001,
        0.251, 0.001, 0.001,
        0.126, 0.001, 0.001,
        0.998, 0.099, 0.001,
        0.126, 0.125, 0.001,
        0.998, 0.249, 0.001,
        0.5, 0.25, 0.001,
        0.251, 0.25, 0.001,
        0.998, 0.499, 0.001,
        0.501, 0.5, 0.001,
        0.998, 0.749, 0.001,
        0.751, 0.75, 0.001,
        0.998, 0.899, 0.001,
        0.833333, 0.0833333, 0.0833333,
        0.166667, 0.0833333, 0.0833333,
        0.833333, 0.75, 0.0833333,
        0.9, 0.001, 0.099,
        0.9, 0.899, 0.099,
        0.002, 0.001, 0.125,
        0.666667, 0.166667, 0.166667,
        0.333333, 0.166667, 0.166667,
        0.666667, 0.5, 0.166667,
        0.75, 0.001, 0.249,
        0.75, 0.749, 0.249,
        0.251, 0.001, 0.25,
        0.002, 0.001, 0.25,
        0.5, 0.25, 0.25,
        0.251, 0.25, 0.25,
        0.5, 0.001, 0.499,
        0.5, 0.499, 0.499,
        0.002, 0.001, 0.5,
        0.333333, 0.166667, 0.5,
        0.25, 0.001, 0.749,
        0.25, 0.249, 0.749,
        0.002, 0.001, 0.75,
        0.166667, 0.0833333, 0.75,
        0.1, 0.001, 0.899,
        0.1, 0.099, 0.899,
    ];

    static readonly Value NA = Value.Err(ErrorCode.NA), NUM = Value.Err(ErrorCode.Num), DIV0 = Value.Err(ErrorCode.Div0);

    /// <summary>Whether a number is there and not zero: NaN stands for a value that is missing.</summary>
    static bool Truthy(double x) => x != 0 && !double.IsNaN(x);

    static double Round(double x) => Math.Floor(x + 0.5);

    /// <summary>The nearest whole number, a half going up.</summary>
    static double RoundHalfUp(double x)
    {
        double floor = Math.Floor(x);
        return x - floor >= 0.5 ? floor + 1 : floor;
    }

    /// <summary>An element of the array, and NaN (missing) outside it.</summary>
    static double At(double[] a, double index) => index >= 0 && index < a.Length ? a[(int)index] : double.NaN;

    // ---------------------------------------------------------------- the series

    internal sealed class Calendar(int months, long y, int m, int d)
    {
        public readonly int Months = months, M = m, D = d;
        public readonly long Y = y;
    }

    internal sealed class Series(double[] y, double last, double step, Calendar? calendar)
    {
        public readonly double[] Y = y;
        public readonly double Last = last, Step = step;
        public readonly Calendar? Calendar = calendar;
    }

    static double Aggregate(int kind, List<double> ys, int others)
    {
        switch (kind)
        {
            case 2: return ys.Count;
            case 3: return ys.Count + others;
            case 4:
            {
                double m = ys.Count > 0 ? double.NegativeInfinity : 0;
                foreach (double x in ys) if (x > m) m = x;
                return m;
            }
            case 5:
            {
                var sorted = ys.ToArray();
                Array.Sort(sorted);
                int m = sorted.Length >> 1;
                return sorted.Length % 2 != 0 ? sorted[m] : (sorted[m - 1] + sorted[m]) / 2;
            }
            case 6:
            {
                double m = ys.Count > 0 ? double.PositiveInfinity : 0;
                foreach (double x in ys) if (x < m) m = x;
                return m;
            }
            default:
            {
                double s = 0;
                foreach (double x in ys) s += x;
                return kind == 7 ? s : s / ys.Count;
            }
        }
    }

    /// <summary>
    /// The step when the steps differ little: they are sorted into fewer than five bins of equal width, and the
    /// fullest bin gives the step. Null when they differ more than that.
    /// </summary>
    static double? NarrowStep(double[] ds)
    {
        double lo = double.PositiveInfinity, hi = double.NegativeInfinity;
        foreach (double d in ds)
        {
            if (d < lo) lo = d;
            if (d > hi) hi = d;
        }
        if (lo == hi) return lo;
        double width = (hi - lo) / Math.Truncate((hi - lo) / (lo / 5 / 5) + 1);
        double count = Math.Truncate((hi - lo) / width + 1.5);
        if (count >= 5) return null;
        // (with steps that are finite and above nothing the count is 2, 3 or 4; anything else is an accident)
        if (!(count >= 1)) throw new Declined(TooWide);
        int bins = (int)count;
        var size = new int[bins];
        var first = new double[bins];
        var alike = new bool[bins];
        foreach (double d in ds)
        {
            double place = Math.Truncate((d - lo) / width);
            if (!(place >= 0 && place < bins)) throw new Declined(TooWide);
            int b = (int)place;
            if (size[b]++ == 0)
            {
                first[b] = d;
                alike[b] = true;
            }
            else if (!(Math.Abs(d - first[b]) <= 3e-7)) alike[b] = false;
        }
        int at = 0;
        for (int i = 1; i < bins; i++)
            if (size[i] > size[at]) at = i;
        return alike[at] ? first[at] : lo + at * width;
    }

    /// <summary>The step that most steps share (to one part in a hundred million). Null when two share the lead.</summary>
    static double? ModeStep(double[] ds)
    {
        var first = new List<double>();
        var size = new List<int>();
        foreach (double d in ds)
        {
            double within = 1e-8 * Math.Max(1, Math.Abs(d));
            int g = 0;
            while (g < first.Count && !(Math.Abs(d - first[g]) <= within)) g++;
            Spend(g + 1);
            if (g < first.Count) size[g]++;
            else
            {
                first.Add(d);
                size.Add(1);
            }
        }
        int best = 0;
        bool tie = false;
        for (int g = 0; g < first.Count; g++)
            if (size[g] > size[best])
            {
                best = g;
                tie = false;
            }
            else if (g != best && size[g] == size[best]) tie = true;
        return tie ? null : first[best];
    }

    static long FloorDiv(long a, long b) => a / b - (a % b != 0 && (a < 0) != (b < 0) ? 1 : 0);

    /// <summary>The date of a day counted from 1 January 1970 (Howard Hinnant's civil_from_days).</summary>
    static (long Y, int M, int D) ToCivil(long days)
    {
        long z = days + 719_468;
        long era = FloorDiv(z, 146_097);
        long doe = z - era * 146_097;
        long yoe = (doe - doe / 1460 + doe / 36_524 - doe / 146_096) / 365;
        long doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
        long mp = (5 * doy + 2) / 153;
        int m = (int)(mp < 10 ? mp + 3 : mp - 9);
        return (yoe + era * 400 + (m <= 2 ? 1 : 0), m, (int)(doy - (153 * mp + 2) / 5 + 1));
    }

    /// <summary>The day, counted from 1 January 1970, of a date (Hinnant's days_from_civil).</summary>
    static long FromCivil(long y, int m, int d)
    {
        y -= m <= 2 ? 1 : 0;
        long era = FloorDiv(y, 400);
        long yoe = y - era * 400;
        long doy = (153 * (m > 2 ? m - 3 : m + 9) + 2) / 5 + d - 1;
        return era * 146_097 + yoe * 365 + yoe / 4 - yoe / 100 + doy - 719_468;
    }

    static readonly int[] MonthDays = [31, 28, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];

    static int DaysInMonth(long y, int m) => m == 2 && ((y % 4 == 0 && y % 100 != 0) || y % 400 == 0) ? 29 : MonthDays[m - 1];

    /// <summary>
    /// A timeline of dates a month, a quarter, half a year or a year apart, each on the same day of the month (or
    /// on the month's last day where it is shorter): its steps are counted in months. Null for any other timeline.
    /// </summary>
    static Calendar? CalendarOf(List<double> ts)
    {
        int n = ts.Count;
        var y = new long[n];
        var m = new int[n];
        var d = new int[n];
        int day = 0;
        for (int i = 0; i < n; i++)
        {
            double t = ts[i];
            // a whole serial number after February 1900, and not beyond the year 275760
            if (!(t == Math.Truncate(t) && t > 60 && t <= 100_025_569)) return null;
            (y[i], m[i], d[i]) = ToCivil((long)t - 25_569);
            if (d[i] > day) day = d[i];
        }
        for (int i = 0; i < n; i++)
            if (d[i] != Math.Min(day, DaysInMonth(y[i], m[i]))) return null;
        long months = y[1] * 12 + m[1] - (y[0] * 12 + m[0]);
        if (months is not (1 or 3 or 6 or 12)) return null;
        for (int i = 1; i < n; i++)
            if (y[i] * 12 + m[i] - (y[i - 1] * 12 + m[i - 1]) != months) return null;
        return new Calendar((int)months, y[n - 1], m[n - 1], d[n - 1]);
    }

    /// <summary>The serial number of the calendar's day so many steps from its last date; NaN beyond the year 275760.</summary>
    static double CalendarAt(Calendar c, double k)
    {
        double total = c.Y * 12.0 + (c.M - 1) + k * c.Months;
        double year = Math.Floor(total / 12);
        double month = total - year * 12 + 1;
        if (!(Math.Abs(year) <= 300_000)) return double.NaN;
        long days = FromCivil((long)year, (int)month, 1);
        if (Math.Abs(days) > 100_000_000) return double.NaN;
        double serial = days + 25_569;
        if (serial < 61) serial -= 1;
        return serial + c.D - 1;
    }

    /// <summary>How many places of the two grids are looked at (see SeriesOf).</summary>
    internal static long Places(in EtsCells values, in EtsCells timeline) =>
        values.SameShapeAs(timeline)
            ? (long)Math.Max(values.Cells.Rows, timeline.Cells.Rows) * Math.Max(values.Cells.Cols, timeline.Cells.Cols)
            : Math.Max(values.Cells.Count, timeline.Cells.Count);

    /// <summary>
    /// The values on an even timeline, the last of them at the last time: points are sorted by time, those of one
    /// step put together (aggregation), a step without a value filled in between its neighbours or with nothing
    /// (complete). Null with the error value to give back.
    /// </summary>
    internal static Series? SeriesOf(in EtsCells values, in EtsCells timeline, bool complete, int aggregation, out Value error)
    {
        error = Value.Empty;
        if (values.Count != timeline.Count)
        {
            error = NA;
            return null;
        }
        const byte Number = (byte)ValueKind.Number, Error = (byte)ValueKind.Error, Empty = (byte)ValueKind.Empty;
        // The places to look at, in the order of the whole (row by row); beyond its cells a grid holds nothing. Grids
        // of one shape go together row by row and column by column; a row with a column, place by place.
        ArrayValue vc = values.Cells, tc = timeline.Cells;
        bool same = values.SameShapeAs(timeline);
        int rows = same ? Math.Max(vc.Rows, tc.Rows) : 1, cols = same ? Math.Max(vc.Cols, tc.Cols) : Math.Max(vc.Count, tc.Count);
        int n = checked(rows * cols);
        // The points that have a time. What stands beside it: 1 a number, 0 nothing, 2 anything else.
        var t = new double[n];
        var v = new double[n];
        var kind = new byte[n];
        int count = 0;
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                int ti = same ? (r < tc.Rows && c < tc.Cols ? r * tc.Cols + c : -1) : c < tc.Count ? c : -1;
                int vi = same ? (r < vc.Rows && c < vc.Cols ? r * vc.Cols + c : -1) : c < vc.Count ? c : -1;
                byte tk = ti < 0 ? Empty : tc.Kinds[ti], vk = vi < 0 ? Empty : vc.Kinds[vi];
                if (tk == Error)
                {
                    error = tc.Get(ti);
                    return null;
                }
                if (vk == Error)
                {
                    error = vc.Get(vi);
                    return null;
                }
                if (tk != Number) continue;
                t[count] = tc.Numbers[ti];
                v[count] = vk == Number ? vc.Numbers[vi] : 0;
                kind[count++] = vk == Number ? (byte)1 : vk == Empty ? (byte)0 : (byte)2;
            }
        // By time, points of one time staying in their order.
        var order = new int[count];
        for (int i = 0; i < count; i++) order[i] = i;
        EvalContext.Sort(order, (a, b) => t[a].CompareTo(t[b]));
        int lo = 0, hi = count;
        if (complete)
        {
            while (lo < hi && kind[order[lo]] != 1) lo++;
            while (hi > lo && kind[order[hi - 1]] != 1) hi--;
        }
        int kept = hi - lo;
        if (kept < 2)
        {
            error = DIV0;
            return null;
        }
        var ts = new List<double>();
        for (int i = lo; i < hi; i++)
        {
            double x = t[order[i]];
            if (ts.Count == 0 || x != ts[^1]) ts.Add(x);
        }
        if (ts.Count < 2)
        {
            error = NUM;
            return null;
        }
        double last = ts[^1];
        if (!double.IsFinite(last - ts[0])) throw new Declined(TooWide);
        var calendar = CalendarOf(ts);
        var ds = new double[ts.Count - 1];
        for (int i = 0; i < ds.Length; i++) ds[i] = ts[i + 1] - ts[i];
        double? found = NarrowStep(ds) ?? ModeStep(ds);
        // The step is that of the times with a number beside them. Where the others would give another step, that has
        // been seen in Excel for a list with text in every second place only.
        if (aggregation != 3 && calendar == null)
        {
            var numbered = new List<double>();
            for (int i = lo; i < hi; i++)
            {
                double x = t[order[i]];
                if (kind[order[i]] == 1 && (numbered.Count == 0 || x != numbered[^1])) numbered.Add(x);
            }
            if (numbered.Count > 1 && numbered.Count < ts.Count)
            {
                var between = new double[numbered.Count - 1];
                for (int i = 0; i < between.Length; i++) between[i] = numbered[i + 1] - numbered[i];
                double? own = NarrowStep(between) ?? ModeStep(between);
                if (own != found) { found = own; Value.Unsure++; }
            }
        }
        if (found is not { } step)
        {
            error = NUM;
            return null;
        }
        // Each point's place, counted back from the last time. Places fall as time rises, so the points of one
        // place stand together.
        var places = new List<double>();
        var held = new List<double>();
        var has = new List<bool>();
        var ys = new List<double>();
        int others = 0, at = 0;
        double place = double.NaN;
        void Close()
        {
            bool any = ys.Count > 0 || (aggregation == 3 && others > 0);
            places.Add(place);
            has.Add(any);
            held.Add(any ? Aggregate(aggregation, ys, others) : 0);
            ys.Clear();
            others = 0;
        }
        for (int i = lo; i < hi; i++)
        {
            int p = order[i];
            while (ts[at] != t[p]) at++;
            double k = calendar != null ? ts.Count - 1 - at : Math.Floor((last - t[p]) / step + 0.5 - 1e-8);
            if (k != place)
            {
                if (i > lo) Close();
                place = k;
            }
            if (kind[p] == 1) ys.Add(v[p]);
            else if (kind[p] == 2) others++;
        }
        Close();
        double top = Math.Max(0, places[0]);
        double all = top + 1;
        // More than three places in ten without a value: #NUM!. (With so many places that most must be empty the
        // list is not even made.)
        if (!(all <= 4.0 * kept))
        {
            error = NUM;
            return null;
        }
        int size = (int)all;
        var y = new double[size];
        var filled = new bool[size];
        for (int i = 0; i < places.Count; i++)
        {
            int index = (int)(top - places[i]);
            y[index] = held[i];
            filled[index] = has[i];
        }
        int empty = 0;
        foreach (bool f in filled) if (!f) empty++;
        if (empty > 0.3 * size)
        {
            error = NUM;
            return null;
        }
        if (empty > 0)
        {
            var whole = (double[])y.Clone();
            // the nearest places with a value before and after each
            var before = new int[size];
            var after = new int[size];
            for (int i = 0, a = -1; i < size; i++)
            {
                before[i] = a;
                if (filled[i]) a = i;
            }
            for (int i = size - 1, b = size; i >= 0; i--)
            {
                after[i] = b;
                if (filled[i]) b = i;
            }
            for (int i = 0; i < size; i++)
            {
                if (filled[i]) continue;
                int a = before[i], b = after[i];
                whole[i] = !complete ? 0
                    : a < 0 ? b >= size ? double.NaN : y[b]
                    : b >= size ? y[a]
                    : y[a] + (y[b] - y[a]) * (i - a) / (b - a);
            }
            y = whole;
        }
        return new Series(y, last, step, calendar);
    }

    /// <summary>
    /// How many steps after the last time a target stands (less than nothing before it, a fraction between two
    /// steps). False for a target before the first time: #NUM!.
    /// </summary>
    internal static bool HorizonOf(Series s, double target, out double h)
    {
        h = StepsTo(s, target);
        return !(s.Y.Length - 1 + Math.Truncate(h) < 0);
    }

    static double StepsTo(Series s, double target)
    {
        if (s.Calendar is { } c)
        {
            double q = Math.Floor((target - s.Last) / (30 * c.Months));
            while (CalendarAt(c, q) > target) q--;
            while (CalendarAt(c, q + 1) <= target) q++;
            double a = CalendarAt(c, q);
            return target == a ? q : q + (target - a) / (CalendarAt(c, q + 1) - a);
        }
        double h = (target - s.Last) / s.Step;
        double r = RoundHalfUp(h);
        return Math.Abs(h - r) * 1000 <= 1 ? r : h;
    }

    // ---------------------------------------------------------------- the season

    /// <summary>The line of least squares through points: its slope and where it starts.</summary>
    static void Line(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys, out double slope, out double start)
    {
        int n = xs.Length;
        if (n < 2)
        {
            slope = 0;
            start = n > 0 ? ys[0] : 0;
            return;
        }
        double sx = 0, sy = 0, sxx = 0, sxy = 0;
        for (int i = 0; i < n; i++)
        {
            sx += xs[i];
            sy += ys[i];
            sxx += xs[i] * xs[i];
            sxy += xs[i] * ys[i];
        }
        double den = n * sxx - sx * sx;
        slope = Truthy(den) ? (n * sxy - sx * sy) / den : 0;
        start = (sy - slope * sx) / n;
    }

    /// <summary>The line through values at the places 1, 2, 3 and so on.</summary>
    static void LineOfPlaces(ReadOnlySpan<double> ys, out double slope, out double start)
    {
        int n = ys.Length;
        if (n < 2)
        {
            slope = 0;
            start = n > 0 ? ys[0] : 0;
            return;
        }
        double sx = 0, sy = 0, sxx = 0, sxy = 0;
        for (int i = 0; i < n; i++)
        {
            double x = i + 1;
            sx += x;
            sy += ys[i];
            sxx += x * x;
            sxy += x * ys[i];
        }
        double den = n * sxx - sx * sx;
        slope = Truthy(den) ? (n * sxy - sx * sy) / den : 0;
        start = (sy - slope * sx) / n;
    }

    static double Slope(ReadOnlySpan<double> ys)
    {
        LineOfPlaces(ys, out double slope, out _);
        return slope;
    }

    /// <summary>The series less its line, and that again less its mean and over its spread.</summary>
    static void Preprocessed(double[] y, out double[] r, out double[] z)
    {
        int n = y.Length;
        LineOfPlaces(y, out double a, out double b);
        r = new double[n];
        double s = 0, q = 0;
        for (int i = 0; i < n; i++)
        {
            double v = y[i] - (a * (i + 1) + b);
            r[i] = v;
            s += v;
            q += v * v;
        }
        double mean = s / n;
        double sd = Math.Sqrt(Math.Max(0, n > 1 ? q / (n - 1) - mean * mean : 0));
        z = new double[n];
        for (int i = 0; i < n; i++) z[i] = Truthy(sd) ? (r[i] - mean) / sd : r[i];
    }

    static void Fft(double[] v, int size, out double[] re, out double[] im)
    {
        re = new double[size];
        im = new double[size];
        for (int i = 0, j = 0; i < size; i++)
        {
            if (i < v.Length) re[j] = v[i];
            for (int bit = size >> 1; bit != 0 && (j ^= bit) < bit; bit >>= 1) { }
        }
        for (int len = 2; len <= size && len > 0; len <<= 1)
        {
            double ang = -2 * Math.PI / len;
            int half = len >> 1;
            // (the same turns serve every block of this length)
            var wr = new double[half];
            var wi = new double[half];
            for (int k = 0; k < half; k++)
            {
                wr[k] = Math.Cos(ang * k);
                wi[k] = Math.Sin(ang * k);
            }
            for (int i = 0; i < size; i += len)
                for (int k = 0; k < half; k++)
                {
                    int a = i + k, b = a + half;
                    double xr = re[b] * wr[k] - im[b] * wi[k];
                    double xi = re[b] * wi[k] + im[b] * wr[k];
                    re[b] = re[a] - xr;
                    im[b] = im[a] - xi;
                    re[a] += xr;
                    im[a] += xi;
                }
        }
    }

    /// <summary>The first bins of the Fourier transform: quickly for a length that is a power of two, else sum by sum.</summary>
    static void Dft(double[] v, int bins, out double[] re, out double[] im)
    {
        int n = v.Length;
        if ((n & (n - 1)) == 0)
        {
            Fft(v, n, out re, out im);
            return;
        }
        var cos = new double[n];
        var sin = new double[n];
        for (int m = 0; m < n; m++)
        {
            cos[m] = Math.Cos(2 * Math.PI * m / n);
            sin[m] = -Math.Sin(2 * Math.PI * m / n);
        }
        re = new double[bins];
        im = new double[bins];
        for (int k = 0; k < bins; k++)
        {
            double a = 0, b = 0;
            for (int j = 0, m = 0; j < n; j++, m = (m + k) % n)
            {
                a += v[j] * cos[m];
                b += v[j] * sin[m];
            }
            re[k] = a;
            im[k] = b;
        }
    }

    sealed class Spectrum(double[] power, double mean, double sd)
    {
        public readonly double[] Power = power;
        public readonly double Mean = mean, Sd = sd;
    }

    /// <summary>The power at each frequency of a series less its line, its ends tapered; with the mean and spread of the powers.</summary>
    static Spectrum SpectrumOf(double[] y)
    {
        int n = y.Length;
        double half = Math.Ceiling(n / 2.0);
        double s = 0, sxy = 0;
        for (int i = 0; i < n; i++)
        {
            s += y[i];
            sxy += (i + 1 - half) * y[i];
        }
        double mean = s / n;
        double dn = n;
        double den = 2 * dn * (dn * dn - 1) / 24;
        double slope = Truthy(den) ? sxy / den : 0;
        var v = new double[n];
        for (int i = 0; i < n; i++) v[i] = y[i] - (slope * (i + 1 - half) + mean);
        int edge = (int)Math.Truncate(0.1 * n);
        for (int j = 0; j < edge; j++)
        {
            double w = 0.5 * (1 - Math.Cos(Math.PI * (2 * j + 1) / (2 * edge)));
            v[j] *= w;
            v[n - 1 - j] *= w;
        }
        int bins = (n >> 1) + 1;
        Dft(v, bins, out var re, out var im);
        var power = new double[Math.Max(bins - 1, 0)];
        double ps = 0, pq = 0;
        for (int k = 1; k < bins; k++)
        {
            double p = (re[k] * re[k] + im[k] * im[k]) / (0.875 * n);
            power[k - 1] = p;
            ps += p;
            pq += p * p;
        }
        int j2 = power.Length;
        double mu = j2 > 0 ? ps / j2 : 0;
        return new Spectrum(power, mu, j2 > 1 ? Math.Sqrt(Math.Max(0, pq / (j2 - 1) - mu * mu)) : 0);
    }

    /// <summary>The period of the strongest frequency, when it stands out enough (else 1), and its power.</summary>
    static void Quick(int n, Spectrum s, out double period, out double best)
    {
        var power = s.Power;
        if (power.Length < 2)
        {
            period = 1;
            best = 0;
            return;
        }
        best = power[0];
        double second = power[1];
        period = n;
        if (second > best)
        {
            (best, second) = (second, best);
            period = Round(n / 2.0 - 3e-7);
        }
        for (int k = 2; k < power.Length; k++)
        {
            double p = power[k];
            if (p > best)
            {
                second = best;
                best = p;
                period = Round((double)n / (k + 1) - 3e-7);
            }
            else if (p > second) second = p;
        }
        bool valid = period >= 2 && period <= Math.Min(5, Math.Truncate(2.0 * n / 5))
            ? (Truthy(second) ? best / second : 0) > 2 - 3.0 / n && best > s.Mean
            : best > s.Mean + 2.5 * s.Sd && n >= 2.5 * period;
        if (!valid) period = 1;
    }

    /// <summary>The periods worth a look: those of the three strongest frequencies above the mean, and of every sharp peak.</summary>
    static List<double> Candidates(int n, Spectrum s)
    {
        var power = s.Power;
        // the three strongest, the earlier first of two alike
        var top = new List<(double P, double Value)>(4);
        var strong = new List<double>();
        for (int k = 0; k < power.Length; k++)
        {
            double value = power[k];
            double p = Round((double)n / (k + 1));
            if (!(value > s.Mean && p >= 4 && 2 * p < n)) continue;
            int place = 0;
            while (place < top.Count && !(value > top[place].Value)) place++;
            if (place < 3)
            {
                top.Insert(place, (p, value));
                if (top.Count > 3) top.RemoveAt(3);
            }
            if (k > 0 && k < power.Length - 1)
            {
                double left = power[k - 1], right = power[k + 1];
                if ((Truthy(left) && Truthy(right) && value / left > 4 && value / right > 4) || (left == 0 && right == 0)) strong.Add(p);
            }
        }
        var list = new List<double>();
        foreach (var (p, _) in top) list.Add(p);
        foreach (double p in strong)
            if (!list.Contains(p)) list.Add(p);
        return list;
    }

    static double[] Lagged(double[] v, int size, int n)
    {
        Fft(v, size, out var re, out var im);
        for (int k = 0; k < size; k++) re[k] = re[k] * re[k] + im[k] * im[k];
        Fft(re, size, out var back, out _);
        var result = new double[n];
        for (int k = 0; k < n; k++) result[k] = back[k] / size;
        return result;
    }

    /// <summary>How far the series agrees with itself moved along by each number of steps (1 for none).</summary>
    static double[] Autocorrelation(double[] y)
    {
        int n = y.Length;
        double s = 0;
        foreach (double v in y) s += v;
        double mu = s / n;
        var z = new double[n];
        bool any = false;
        for (int i = 0; i < n; i++)
        {
            z[i] = mu > 3e-7 ? y[i] - mu : y[i];
            if (Truthy(z[i])) any = true;
        }
        var flat = new double[n];
        if (n > 0) flat[0] = 1;
        if (!any) return flat;
        int size = 1;
        while (size < 2 * n) size <<= 1;
        var sums = Lagged(z, size, n);
        var ones = new double[n];
        Array.Fill(ones, 1);
        var pairs = Lagged(ones, size, n);
        double scale = sums[0] / pairs[0] / n;
        if (scale == 0) return flat;
        var acf = new double[n];
        acf[0] = 1;
        for (int k = 1; k < n; k++) acf[k] = sums[k] / n / pairs[k] / scale;
        return acf;
    }

    /// <summary>A rise to the place and a fall after it, over two steps each way (four at 5).</summary>
    static bool SmallHill(double[] acf, int t)
    {
        int d = t == 5 ? 4 : 2;
        Span<double> xs = stackalloc double[5], ys = stackalloc double[5];
        for (int i = 0; i <= d; i++)
        {
            xs[i] = t - d + i;
            ys[i] = At(acf, t - d + i);
        }
        Line(xs[..(d + 1)], ys[..(d + 1)], out double rise, out _);
        if (!(rise > 0)) return false;
        for (int i = 0; i < d; i++)
        {
            xs[i] = t + 1 + i;
            ys[i] = At(acf, t + 1 + i);
        }
        Line(xs[..d], ys[..d], out double fall, out _);
        return fall < 0;
    }

    static double Loss(ReadOnlySpan<double> xs, ReadOnlySpan<double> ys, double a, double b)
    {
        double s = 0;
        for (int i = 0; i < ys.Length; i++)
        {
            double e = ys[i] - (a * xs[i] + b);
            s += e * e;
        }
        return s / xs.Length;
    }

    /// <summary>
    /// A rise and then a fall over a longer stretch: less the line through its ends, the stretch is cut in two where
    /// two lines fit it best, and the first must rise and the second fall.
    /// </summary>
    static bool LargeHill(double[] acf, int lo, int hi)
    {
        int n = acf.Length;
        Span<double> bx = stackalloc double[6], by = stackalloc double[6];
        int ends = 0;
        for (int x = lo - 2; x <= lo; x++)
            if (x >= 3)
            {
                bx[ends] = x;
                by[ends++] = At(acf, x - 1);
            }
        for (int x = hi; x <= hi + 2; x++)
            if (x <= n)
            {
                bx[ends] = x;
                by[ends++] = At(acf, x - 1);
            }
        Line(bx[..ends], by[..ends], out double ba, out double bb);
        int len = hi - lo + 1;
        var xs = new double[len];
        var ys = new double[len];
        for (int i = 0; i < len; i++)
        {
            double x = lo + i;
            xs[i] = x;
            ys[i] = acf[lo + i] - (ba * x + bb);
        }
        int step = (int)Math.Ceiling((len - 4) / 100.0);
        if (step < 1) step = 1;
        double best = double.PositiveInfinity;
        bool valid = false;
        for (int cut = 2; cut < len - 2; cut += step)
        {
            Spend(2L * len);
            var lx = xs.AsSpan(0, cut + 1);
            var ly = ys.AsSpan(0, cut + 1);
            var rx = xs.AsSpan(cut);
            var ry = ys.AsSpan(cut);
            Line(lx, ly, out double la, out double lb);
            Line(rx, ry, out double ra, out double rb);
            double c = Loss(lx, ly, la, lb) + Loss(rx, ry, ra, rb);
            if (c < best)
            {
                best = c;
                valid = la > 0 && ra < 0;
            }
        }
        return valid;
    }

    /// <summary>The highest place of a stretch, when it is a hill and no end of the stretch: the period, and how far the series agrees with itself there.</summary>
    static bool Peak(double[] acf, double lo, double hi, bool doubled, out double period, out double corr)
    {
        period = 0;
        corr = 0;
        int n = acf.Length;
        if (lo > hi || hi >= n || !(lo >= 0)) return false;
        int l = (int)lo, h = (int)hi;
        int t = l;
        for (int x = l + 1; x <= h; x++)
            if (acf[x] > acf[t]) t = x;
        int q = doubled ? t >> 1 : t;
        if (2.5 * q > n || t == l || t == h) return false;
        bool hill;
        if ((t >= 3 && t <= 5) || (doubled && t >= 6 && t <= 11)) hill = SmallHill(acf, t);
        else if (h - l + 1 < 5) return false;
        else hill = LargeHill(acf, l, h);
        if (!hill) return false;
        period = q;
        corr = acf[q];
        return true;
    }

    /// <summary>The stretch in which a period's hill is looked for.</summary>
    static void Interval(int n, double p, out double lo, out double hi)
    {
        double f = n / p;
        lo = Round(n / (f + 1) - 1);
        hi = Round(n / (f - 1) + 1);
        if (lo <= 3)
        {
            lo = 3;
            if (hi < 3) hi = 5;
        }
        if (hi > n) hi = lo;
        int halfP = (int)p >> 1;
        if (halfP < hi) lo = Math.Max(lo, halfP);
    }

    /// <summary>The period that the series' agreement with itself bears out, among the candidates; 1 for none.</summary>
    static double Correlated(int n, Spectrum zs, double[] acf, double fast, double fastPower)
    {
        // period, power, agreement
        var accepted = new List<double[]>();
        foreach (double p in Candidates(n, zs))
        {
            Interval(n, p, out double lo, out double hi);
            if (!Peak(acf, lo, hi, false, out double q, out double corr)
                && !(2 * hi < n && Peak(acf, 2 * lo, 2 * hi, true, out q, out corr))) continue;
            if (corr <= 0.45) continue;
            double[]? same = accepted.Find(r => r[0] == q);
            if (same != null) same[2] = Math.Max(same[2], corr);
            else
            {
                int bin = 0;
                Spend(zs.Power.Length);
                for (int k = 1; k < zs.Power.Length; k++)
                    if (Math.Abs((k + 1) / (double)n - 1 / q) < Math.Abs((bin + 1) / (double)n - 1 / q)) bin = k;
                accepted.Add([q, At(zs.Power, bin), corr]);
            }
        }
        if (accepted.Count < 2) return accepted.Count > 0 ? accepted[0][0] : 1;
        var ranked = accepted;
        if (fast >= 2 && fast <= 5)
        {
            double[]? same = ranked.Find(r => r[0] == fast);
            if (same != null)
            {
                same[1] = Math.Max(same[1], fastPower);
                same[2] = Math.Max(same[2], At(acf, fast));
            }
            else ranked.Add([fast, fastPower, At(acf, fast)]);
        }
        // by power, the strongest first, two alike staying in their order
        var sorted = new List<double[]>(ranked.Count);
        foreach (var r in ranked)
        {
            int place = sorted.Count;
            while (place > 0 && r[1] > sorted[place - 1][1]) place--;
            sorted.Insert(place, r);
        }
        int keep = sorted.Count;
        for (int i = 1; i < sorted.Count; i++)
            if (sorted[i - 1][1] > 2 * sorted[i][1])
            {
                keep = i;
                break;
            }
        double[] best = sorted[keep - 1];
        for (int i = keep - 2; i >= 0; i--)
            if (sorted[i][2] > best[2]) best = sorted[i];
        return best[0];
    }

    /// <summary>The strength of one period in the series itself.</summary>
    static double Strength(double[] y, double p)
    {
        double len = Math.Truncate(y.Length / p) * p;
        int count = (int)len, from = y.Length - count;
        double re = 0, im = 0;
        for (int i = 0; i < count; i++)
        {
            double v = y[from + i];
            re += v * Math.Cos(-2 * Math.PI * i / p);
            im += v * Math.Sin(-2 * Math.PI * i / p);
        }
        return Math.Sqrt(re * re + im * im) / len;
    }

    /// <summary>The length of the season found in a series; 0 for none.</summary>
    internal static int DetectSeason(double[] series)
    {
        int n = Math.Min(series.Length, MaxPoints);
        // above 2048 points, the last power of two of them
        if (n > 2048) n = 1 << BitOperations.Log2((uint)n);
        var y = series;
        if (n != series.Length)
        {
            y = new double[n];
            Array.Copy(series, series.Length - n, y, 0, n);
        }
        Preprocessed(y, out var r, out var z);
        Quick(n, SpectrumOf(r), out double fast, out double fastPower);
        var zs = SpectrumOf(z);
        double corr = Correlated(n, zs, Autocorrelation(z), fast, fastPower);
        double chosen = corr == 1 ? fast
            : fast == 1 || corr >= 6 || 2 * fast > n ? corr
            : Strength(y, fast) > Strength(y, corr) ? fast : corr;
        return chosen > 1 && chosen <= MaxSeason ? (int)chosen : 0;
    }

    // ---------------------------------------------------------------- the model

    /// <summary>The series made long enough for three and a half seasons, by the slope of each place in the season.</summary>
    static double[] Extended(double[] y, int m, bool seasonal)
    {
        int target = (int)Math.Ceiling(3.5 * m);
        if (y.Length >= target) return y;
        double d = 0;
        if (!seasonal) d = Slope(y);
        else
        {
            Span<double> phase = stackalloc double[4];
            for (int j = 0; j < m; j++)
            {
                int count = 0;
                for (int i = j; i < y.Length && count < 4; i += m) phase[count++] = y[i];
                d += Slope(phase[..count]);
            }
            d = d / m / m;
        }
        var result = new double[target];
        Array.Copy(y, result, y.Length);
        for (int i = y.Length; i < target; i++)
        {
            int j = i % m;
            result[i] = (j < y.Length ? y[j] : double.NaN) + (i - j) * d;
        }
        return result;
    }

    sealed class Start(double level, double trend, double[] season)
    {
        public readonly double Level = level, Trend = trend;
        public readonly double[] Season = season;
    }

    /// <summary>Where the smoothing starts: a season from the series less its moving average, a trend, and a level one step back.</summary>
    static Start StartOf(double[] y, int m, bool seasonal)
    {
        var season = new double[m];
        double level = y[0];
        if (seasonal)
        {
            int end = Math.Min(y.Length, 5 * m);
            int count = end - 2 * m;
            var averages = new double[Math.Max(count, 0)];
            double window = 0;
            for (int i = 0, a = 0; i < end; i++)
            {
                if (i >= 2 * m)
                {
                    averages[a++] = window / (2 * m);
                    window -= y[i - 2 * m];
                }
                window += y[i];
            }
            int shift = (m >> 1) - 1;
            for (int k = 0; k < m; k++)
            {
                double total = 0;
                int cnt = 0;
                for (int i = k; i < count; i += m)
                {
                    total = total + y[i + shift] - averages[i];
                    cnt++;
                }
                season[(k + shift) % m] = total / cnt;
            }
            level = y[0] - season[0];
            double sum = 0;
            for (int j = m - 1; j >= 0; j--) sum += season[j];
            double mean = sum / m;
            for (int j = 0; j < m; j++) season[j] -= mean;
            level += mean;
        }
        var plain = new double[y.Length];
        for (int i = 0; i < y.Length; i++) plain[i] = y[i] - season[i % m];
        double trend = Slope(plain);
        return new Start(level - trend, trend, season);
    }

    /// <summary>How many of the points the parameters are tried on; the rest are held back to judge them.</summary>
    static int TrainedOf(int n, int m)
    {
        if (n <= 10) return n;
        int held = Math.Min((int)Math.Truncate(0.4 * n), Math.Max(Math.Max(n - (int)Math.Truncate(0.8 * n), 2 * m), 10));
        return n - held;
    }

    sealed class Run
    {
        public double Level, Trend, Loss;
        public double[] Season = [], Errors = [], Fitted = [], Trends = [];
    }

    /// <summary>
    /// One pass of the smoothing over a series. Null as soon as the squared errors add up to more than the bound.
    /// With <paramref name="keep"/> false the sum alone is wanted.
    /// </summary>
    static Run? RunOf(double[] y, double a, double b, double g, Start start, int trained, double bound, bool keep)
    {
        var season = (double[])start.Season.Clone();
        int m = season.Length, n = y.Length;
        double level = start.Level, trend = start.Trend, loss = 0;
        var run = new Run { Season = season };
        if (keep)
        {
            run.Errors = new double[n];
            run.Fitted = new double[n];
            run.Trends = new double[n];
        }
        for (int i = 0, j = 0; i < n; i++, j = j + 1 == m ? 0 : j + 1)
        {
            double f = level + trend + season[j];
            double e = y[i] - f;
            loss += e * e;
            if (loss > bound) return null;
            if (i < trained)
            {
                level = a * e + trend + level;
                trend = b * e + trend;
                season[j] = g * e + season[j];
            }
            else level += trend;
            if (keep)
            {
                run.Errors[i] = e;
                run.Fitted[i] = f;
                run.Trends[i] = trend;
            }
        }
        run.Level = level;
        run.Trend = trend;
        run.Loss = loss;
        return run;
    }

    internal sealed class Fit
    {
        public double Alpha, Beta, Gamma, Level, Trend, Mase, Smape, Mae, Rmse;
        public double[] Season = [], Errors = [];
    }

    /// <summary>The model fitted to a series with a season of so many steps (0 for none).</summary>
    internal static Fit FitOf(double[] y, int m)
    {
        bool seasonal = m > 0;
        int k = seasonal ? m : NoSeason;
        var longer = Extended(y, k, seasonal);
        var start = StartOf(longer, k, seasonal);
        var table = seasonal ? Seasonal : Plain;
        int width = seasonal ? 3 : 2;
        int trained = TrainedOf(longer.Length, k);
        double best = double.PositiveInfinity;
        int at = 0;
        for (int c = 0; c < table.Length; c += width)
        {
            var r = RunOf(longer, table[c], table[c + 1], seasonal ? table[c + 2] : NoGamma, start, trained, best, keep: false);
            if (r == null) continue;
            if (r.Loss < best)
            {
                best = r.Loss;
                at = c;
                if (r.Loss == 0) break;
            }
        }
        double alpha = table[at], beta = table[at + 1], gamma = seasonal ? table[at + 2] : NoGamma;
        int n = y.Length;
        var run = RunOf(y, alpha, beta, gamma, start, n, double.PositiveInfinity, keep: true)!;
        double level = run.Level, trend = run.Trend;
        if (Wanders(run.Trends, n))
        {
            level = y[n - 1] - run.Season[(n - 1) % k];
            trend = start.Trend;
            beta = 0.001;
        }
        var fit = new Fit { Alpha = alpha, Beta = beta, Gamma = gamma, Level = level, Trend = trend, Season = run.Season, Errors = run.Errors };
        Accuracy(y, run, TrainedOf(n, k), fit);
        return fit;
    }

    /// <summary>The trend moves about more than its own size over the later half of the series (all of a short one).</summary>
    static bool Wanders(double[] trends, int n)
    {
        int from = n > 10 ? n >> 1 : 0;
        int k = n > 10 ? n >> 1 : n;
        double s = 0, q = 0;
        for (int i = from + 1; i < n; i++)
        {
            s += trends[i];
            q += trends[i] * trends[i];
        }
        double mean = s / k;
        double dev = k > 1 ? Math.Sqrt(Math.Abs((q - s * s / (k - 1)) / (k - 1))) : 0;
        return mean == 0 || Math.Abs(dev / mean) > 1;
    }

    static void Accuracy(double[] y, Run r, int trained, Fit fit)
    {
        int n = y.Length;
        int from = trained < n ? trained : 0;
        int count = n - from;
        double abs = 0, sq = 0, sm = 0;
        for (int i = from; i < n; i++)
        {
            double e = r.Errors[i];
            abs += Math.Abs(e);
            sq += e * e;
            if (Truthy(y[i]) || Truthy(r.Fitted[i])) sm += Math.Abs(e) / (Math.Abs(y[i]) + Math.Abs(r.Fitted[i]));
        }
        double d = 0;
        for (int i = 1; i < trained; i++) d += Math.Abs(y[i] - y[i - 1]);
        double denom = trained > 1 ? d / (trained - 1) : 0;
        double mae = abs / count;
        fit.Mase = Truthy(denom) ? mae / denom : 0;
        fit.Smape = sm * 2 / count;
        fit.Mae = mae;
        fit.Rmse = Math.Sqrt(sq / count);
    }

    /// <summary>A whole number of steps as it stands; between two, in proportion.</summary>
    static double Between(Func<double, double> at, double h)
    {
        double lo = Math.Truncate(h);
        if (h == lo) return at(lo);
        double first = at(lo);
        return (h - lo) * (at(lo + 1) - first) + first;
    }

    /// <summary>The forecast so many steps after the last of n points.</summary>
    internal static double Forecast(Fit f, int n, double h)
    {
        int m = f.Season.Length;
        return Between(k => k * f.Trend + f.Level + At(f.Season, ((n + k - 1) % m + m) % m), h);
    }

    /// <summary>How the variance of a forecast grows with the steps ahead, in units of the variance of one step.</summary>
    internal static double Spread(Fit f, int m, double h)
    {
        if (h > MostSteps) throw new Declined(TooFar);
        return Between(k =>
        {
            double w = k > 0 ? 1 : 0;
            for (long j = 1, phase = 1; j < k; j++, phase = phase + 1 == m ? 0 : phase + 1)
            {
                double term = f.Alpha + f.Beta * j + (m > 0 && phase == 0 ? f.Gamma : 0);
                w += term * term;
            }
            return w;
        }, h);
    }

    /// <summary>The season to work with: looked for when 1 is given; a given one must be shorter than seven tenths of the series.</summary>
    internal static int SeasonOf(double[] y, double season) =>
        season == 1 ? DetectSeason(y) : season < Math.Truncate(70.0 * y.Length / 100) ? (int)season : 0;
}
