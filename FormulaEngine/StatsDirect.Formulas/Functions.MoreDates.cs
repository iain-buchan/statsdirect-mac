#nullable enable
using System;
using System.Collections.Generic;

namespace StatsDirect.Formulas;

/// <summary>
/// More dates: weeks, day counts on a year of 360 days, parts of a year and working days. The rules at the edges are
/// Excel's as far as they have been seen (STATUS.md). A date written as text is not read here (that turns on a region's rules),
/// so DATEVALUE and TIMEVALUE are not among them.
/// </summary>
internal static partial class FunctionTable
{
    /// <summary>
    /// A date as a whole day number; outside the calendar it is #NUM!. The functions of the former Analysis ToolPak
    /// take a logical value for #VALUE!.
    /// </summary>
    static bool Day(in Value v, bool toolPak, out double day, out Value error)
    {
        day = 0;
        if (toolPak && v.Kind == ValueKind.Boolean) { error = VALUE; return false; }
        if (!Moment(v, out double moment, out error)) return false;
        day = Math.Floor(moment);
        return true;
    }

    /// <summary>A moment: a day number with its part of a day; outside the calendar it is #NUM!.</summary>
    static bool Moment(in Value v, out double moment, out Value error)
    {
        if (!ToNum(v, out moment, out error)) return false;
        if (moment >= 0 && moment < DateSerial.Last + 1) return true;
        error = NUM;
        return false;
    }

    static bool DayArg(EvalContext ctx, Node arg, out double day, out Value error) => Day(One(ctx, arg), toolPak: true, out day, out error);

    /// <summary>0 for Sunday: Excel takes day 1, 1 January 1900, for a Sunday.</summary>
    static int WeekdayOf(double day) => (int)((day + 6) % 7);

    /// <summary>The day number of a date of the calendar, month and day in their ranges; not a number when there is none.</summary>
    static double SerialOf(int year, int month, int day) => DateSerial.FromParts(year, month, day, out double serial) ? serial : double.NaN;

    /// <summary>Days of the real calendar counted from a fixed day, for any year (Howard Hinnant's days from civil).</summary>
    static long CivilDays(long year, int month, int day)
    {
        year -= month <= 2 ? 1 : 0;
        long era = (year >= 0 ? year : year - 399) / 400;
        long yearOfEra = year - era * 400;
        long dayOfYear = (153 * (month + (month > 2 ? -3 : 9)) + 2) / 5 + day - 1;
        return era * 146097 + yearOfEra * 365 + yearOfEra / 4 - yearOfEra / 100 + dayOfYear;
    }

    /// <summary>A count of months from year 0 as a year and a month from 1 to 12.</summary>
    static (int Year, int Month) AddMonths(int year, int month, int months)
    {
        int total = year * 12 + (month - 1) + months, y = (int)Math.Floor(total / 12.0);
        return (y, total - y * 12 + 1);
    }

    /// <summary>The last day of a month in Excel's calendar, which has a 29 February 1900.</summary>
    static int LastDayExcel(int year, int month) => year == 1900 && month == 2 ? 29 : DateTime.DaysInMonth(year, month);

    /// <summary>
    /// Excel's day number of a date, its 29 February 1900 (day 60) included. A day beyond the month's end runs on
    /// into the months after, by the real calendar.
    /// </summary>
    static double SerialExcel(int year, int month, int day)
    {
        if (year == 1900 && month == 2 && day == 29) return 60;
        long n = CivilDays(year, month, 1) + day - 1 - CivilDays(1899, 12, 31);
        return n < 60 ? n : n + 1;
    }

    /// <summary>The week, from Monday, belongs to the year of its Thursday.</summary>
    static double IsoWeek(double day)
    {
        double thursday = day - (WeekdayOf(day) + 6) % 7 + 3;
        // A Thursday before day 1 is in 1899, whose 1 January is day -364 on this count.
        if (thursday < 1) return Math.Floor((thursday + 364) / 7) + 1;
        DateSerial.ToParts(thursday, out int year, out _, out _);
        return Math.Floor((thursday - SerialOf(year, 1, 1)) / 7) + 1;
    }

    /// <summary>The first day of the week (0 for Sunday) by the type WEEKNUM takes; -1 for a type there is none of.</summary>
    static int WeekStart(double type) => type switch { 1 => 0, 2 => 1, 11 => 1, 12 => 2, 13 => 3, 14 => 4, 15 => 5, 16 => 6, 17 => 0, _ => -1 };

    /// <summary>Days on a year of 360: the European rule holds both days to 30; the American moves a start on the 31st or on the last of February to the 30th.</summary>
    static double Days360(int y1, int m1, int d1, int y2, int m2, int d2, bool european)
    {
        if (european) { d1 = Math.Min(d1, 30); d2 = Math.Min(d2, 30); }
        else
        {
            if (d1 == 31 || (m1 == 2 && d1 == DateSerial.DaysInMonth(y1, 2))) d1 = 30;
            if (d2 == 31 && d1 >= 30) d2 = 30;
        }
        return (y2 - y1) * 360.0 + (m2 - m1) * 30 + (d2 - d1);
    }

    /// <summary>By the real calendar: the ToolPak takes 1900 for a common year.</summary>
    static bool LastOfFebruary(int year, int month, int day) => month == 2 && day == (DateTime.IsLeapYear(year) ? 29 : 28);

    /// <summary>The ToolPak's 30/360 (YEARFRAC's basis 0) between dates in order, with its rules for February.</summary>
    static double Days30(int y1, int m1, int d1, int y2, int m2, int d2)
    {
        int from = d1, to = d2;
        if (d1 == 31 && d2 == 31) { from = 30; to = 30; }
        else if (d1 == 31) from = 30;
        else if (d1 == 30 && d2 == 31) to = 30;
        else if (LastOfFebruary(y1, m1, d1) && LastOfFebruary(y2, m2, d2)) { from = 30; to = 30; }
        else if (LastOfFebruary(y1, m1, d1)) from = 30;
        return (y2 - y1) * 360.0 + (m2 - m1) * 30 + (to - from);
    }

    /// <summary>The length of the year between dates in order, actual over actual: 365 or 366 within a year, else the average of the years spanned.</summary>
    static double YearLength(double start, double end, int y1, int m1, int d1, int y2, int m2, int d2)
    {
        if (y1 == y2 || (y2 == y1 + 1 && (m1 > m2 || (m1 == m2 && d1 >= d2))))
        {
            double march1 = SerialOf(y1, 3, 1), march2 = SerialOf(y2, 3, 1);
            bool leap = y1 == y2
                ? DateTime.IsLeapYear(y1)
                : (DateTime.IsLeapYear(y1) && start < march1 && end >= march1) || (DateTime.IsLeapYear(y2) && end >= march2 && start < march2);
            return leap || (m2 == 2 && d2 == 29) ? 366 : 365;
        }
        return (double)(CivilDays(y2 + 1, 1, 1) - CivilDays(y1, 1, 1)) / (y2 - y1 + 1);
    }

    /// <summary>Years between two dates in either order. Basis 0 is the American 30/360, 1 actual over actual, 2 actual over 360, 3 actual over 365, 4 the European 30/360.</summary>
    static double YearFrac(double start, double end, int basis)
    {
        if (start > end) (start, end) = (end, start);
        DateSerial.ToParts(start, out int y1, out int m1, out int d1);
        DateSerial.ToParts(end, out int y2, out int m2, out int d2);
        return basis switch
        {
            0 => Days30(y1, m1, d1, y2, m2, d2) / 360,
            1 => (end - start) / YearLength(start, end, y1, m1, d1, y2, m2, d2),
            2 => (end - start) / 360,
            3 => (end - start) / 365,
            _ => Days360(y1, m1, d1, y2, m2, d2, european: true) / 360,
        };
    }

    static readonly bool[] SaturdayAndSunday = [true, false, false, false, false, false, true];

    static bool IsWeekend(bool[] weekend, double day)
    {
        int w = WeekdayOf(day);
        return w >= 0 && weekend[w];
    }

    /// <summary>
    /// The days of the week that are not worked (index 0 is Sunday): a code from 1 to 7 or from 11 to 17, or seven
    /// characters of 0 and 1 from Monday. An argument that is not there means Saturday and Sunday.
    /// </summary>
    static bool[]? Weekend(EvalContext ctx, FuncNode call, int index, bool errorIsValue, out Value error)
    {
        error = default;
        if (index >= call.Args.Length || call.Args[index] is MissingNode) return SaturdayAndSunday;
        Value w = One(ctx, call.Args[index]);
        if (w.IsError) { error = errorIsValue ? VALUE : NUM; return null; }
        var mask = new bool[7];
        if (w.Kind == ValueKind.Text)
        {
            string text = w.Text;
            if (text.Length != 7) { error = VALUE; return null; }
            for (int i = 0; i < 7; i++)
            {
                if (text[i] != '0' && text[i] != '1') { error = VALUE; return null; }
                mask[(i + 1) % 7] = text[i] == '1';
            }
            return mask;
        }
        double k = Math.Truncate(w.Number);                         // nothing is 0, TRUE is 1
        if (k >= 1 && k <= 7) { mask[((int)k + 5) % 7] = true; mask[((int)k + 6) % 7] = true; }
        else if (k >= 11 && k <= 17) mask[(int)k - 11] = true;
        else { error = NUM; return null; }
        return mask;
    }

    static bool HolidayOf(in Value v, List<double> days, out Value error)
    {
        if (v.IsError) { error = v; return false; }
        if (!Day(v, toolPak: true, out double day, out error)) return false;
        days.Add(day);
        return true;
    }

    /// <summary>
    /// The holidays as whole days in rising order, each once. An empty cell of a range is no holiday; nothing given
    /// as a value is a date (day 0). A logical value is #VALUE!. <paramref name="single"/> says that one value was
    /// given, not a range or an array.
    /// </summary>
    static double[]? Holidays(EvalContext ctx, FuncNode call, int index, out bool single, out Value error)
    {
        error = default;
        single = false;
        if (index >= call.Args.Length || call.Args[index] is MissingNode) return [];
        var days = new List<double>();
        {
            var cells = CellsOf(ctx, call.Args[index], out Value one, out bool reference);
            if (cells == null)
            {
                if (ctx.Blocked) { error = Value.Empty; return null; }
                single = one.Kind is ValueKind.Number or ValueKind.Text;
                if (!HolidayOf(one, days, out error)) return null;
            }
            else
                for (int i = 0; i < cells.Count; i++)
                {
                    Value v = cells.Get(i);
                    if (v.IsEmpty && reference) continue;
                    if (!HolidayOf(v, days, out error)) return null;
                }
        }
        days.Sort();
        int kept = 0;
        for (int i = 0; i < days.Count; i++)
            if (i == 0 || days[i] != days[kept - 1]) days[kept++] = days[i];
        return days.GetRange(0, kept).ToArray();
    }

    /// <summary>The holidays from one day to another, both counted, that fall on days worked.</summary>
    static int HolidaysWorked(double[] holidays, double from, double to, bool[] weekend)
    {
        int at = Array.BinarySearch(holidays, from), n = 0;
        if (at < 0) at = ~at;
        for (; at < holidays.Length && holidays[at] <= to; at++)
            if (!IsWeekend(weekend, holidays[at])) n++;
        return n;
    }

    static int DaysWorkedAWeek(bool[] weekend)
    {
        int n = 0;
        foreach (bool rest in weekend) if (!rest) n++;
        return n;
    }

    /// <summary>Days worked from one day to another, both counted; below nothing when the end is the earlier.</summary>
    static double NetworkDays(double start, double end, bool[] weekend, double[] holidays)
    {
        int sign = start <= end ? 1 : -1;
        double a = Math.Min(start, end), b = Math.Max(start, end);
        double weeks = Math.Floor((b - a + 1) / 7);
        double count = weeks * DaysWorkedAWeek(weekend);
        for (double s = a + weeks * 7; s <= b; s++)
            if (!IsWeekend(weekend, s)) count++;
        return sign * (count - HolidaysWorked(holidays, a, b, weekend));
    }

    /// <summary>Whole weeks first, then day by day; holidays passed on days worked are made up beyond the day reached.</summary>
    static Value WorkDay(double start, double days, bool[] weekend, double[] holidays)
    {
        if (days == 0) return Value.Num(start);
        if (Math.Abs(days) > DateSerial.Last) return NUM;
        int step = days > 0 ? 1 : -1, perWeek = DaysWorkedAWeek(weekend);
        double weeks = Math.Floor((Math.Abs(days) - 1) / perWeek);
        double left = Math.Abs(days) - weeks * perWeek;
        double d = start + step * weeks * 7;
        while (left > 0)
        {
            d += step;
            if (!IsWeekend(weekend, d)) left--;
        }
        int extra = step > 0 ? HolidaysWorked(holidays, start + 1, d, weekend) : HolidaysWorked(holidays, d, start - 1, weekend);
        while (extra > 0)
        {
            d += step;
            if (d < 0 || d > DateSerial.Last) return NUM;
            if (!IsWeekend(weekend, d) && Array.BinarySearch(holidays, d) < 0) extra--;
        }
        return d < 0 || d > DateSerial.Last ? NUM : Value.Num(d);
    }

    /// <summary>The number of days to go, rounded down; a logical value is #VALUE!.</summary>
    static bool DaysArg(EvalContext ctx, Node arg, out double days, out Value error)
    {
        if (!ToolPakNum(One(ctx, arg), out days, out error)) return false;
        days = Math.Floor(days);
        return true;
    }

    static void RegisterMoreDates()
    {
        Reg("ISOWEEKNUM", 1, 1, Each(v => Day(v[0], toolPak: false, out double day, out var e) ? Value.Num(IsoWeek(day)) : e));
        // Week 1 holds 1 January (type 21: the weeks of ISO 8601), so day 0 is in week 0.
        Reg("WEEKNUM", 1, 2, ToolPak(1, EachOf((v, call) =>
        {
            if (!Day(v[0], toolPak: true, out double day, out var e)) return e;
            double type = 1;
            if (!Omitted(v, call, 1))                               // an empty cell is type 0: #NUM!
            {
                if (!ToolPakNum(v[1], out type, out e)) return e;
                type = Value.Whole(type);
            }
            if (type == 21) return Value.Num(IsoWeek(day));
            int first = WeekStart(type);
            if (first < 0) return NUM;
            DateSerial.ToParts(day, out int year, out _, out _);
            double january1 = SerialOf(year, 1, 1);
            return Value.Num(Math.Floor((day - january1 + (WeekdayOf(january1) - first + 7) % 7) / 7) + 1);
        })));
        // The days of the moments, rounded to the second as DAY reads them.
        Reg("DAYS360", 2, 3, Each(v =>
        {
            if (!Moment(v[0], out double start, out var e) || !Moment(v[1], out double end, out e)) return e;
            bool european = false;
            if (Given(v, 2))
            {
                if (v[2].IsError) return v[2];
                if (!Truth(v[2], out european)) return VALUE;
            }
            if (!DateSerial.ToParts(DateSerial.DayOf(start), out int y1, out int m1, out int d1)) return NUM;
            if (!DateSerial.ToParts(DateSerial.DayOf(end), out int y2, out int m2, out int d2)) return NUM;
            return Value.Num(Days360(y1, m1, d1, y2, m2, d2, european));
        }));
        // Excel reads the basis first: one there is none of is #NUM! whatever the dates are.
        Reg("YEARFRAC", 2, 3, ToolPak(2, Each(v =>
        {
            double basis = 0;
            if (Given(v, 2))
            {
                if (!ToolPakNum(v[2], out basis, out var first)) return first;
                basis = Math.Floor(basis);
                if (basis < 0 || basis > 4) return NUM;
            }
            if (!Day(v[0], toolPak: true, out double start, out var e) || !Day(v[1], toolPak: true, out double end, out e)) return e;
            return Real(YearFrac(start, end, (int)basis));
        })));

        Reg("NETWORKDAYS", 2, 3, ToolPak(2, ForEach((ctx, call) =>
        {
            if (!DayArg(ctx, call.Args[0], out double start, out var e) || !DayArg(ctx, call.Args[1], out double end, out e)) return e;
            var holidays = Holidays(ctx, call, 2, out _, out e);
            return holidays == null ? e : Value.Num(NetworkDays(start, end, SaturdayAndSunday, holidays));
        }, 1 | 2), refused: 1 | 2));
        // Seven days of rest a week leave no days worked: 0 here, #VALUE! in WORKDAY.INTL.
        Reg("NETWORKDAYS.INTL", 2, 4, ToolPak(2, ForEach((ctx, call) =>
        {
            // The days of rest are judged before the dates.
            var weekend = Weekend(ctx, call, 2, errorIsValue: true, out var e);
            if (weekend == null) return e;
            if (!DayArg(ctx, call.Args[0], out double start, out e) || !DayArg(ctx, call.Args[1], out double end, out e)) return e;
            var holidays = Holidays(ctx, call, 3, out bool single, out e);
            if (holidays == null) return e;
            if (DaysWorkedAWeek(weekend) == 0) return Value.Num(0);
            // One holiday given as a value is counted by Saturday and Sunday, whatever the days of rest: as Excel has it.
            if (single)
            {
                int sign = start <= end ? 1 : -1;
                return Value.Num(NetworkDays(start, end, weekend, []) - sign * HolidaysWorked(holidays, Math.Min(start, end), Math.Max(start, end), SaturdayAndSunday));
            }
            return Value.Num(NetworkDays(start, end, weekend, holidays));
        }, 1 | 2 | 4), refused: 1 | 2));
        Reg("WORKDAY", 2, 3, ToolPak(2, ForEach((ctx, call) =>
        {
            if (!DayArg(ctx, call.Args[0], out double start, out var e) || !DaysArg(ctx, call.Args[1], out double days, out e)) return e;
            var holidays = Holidays(ctx, call, 2, out _, out e);
            return holidays == null ? e : WorkDay(start, days, SaturdayAndSunday, holidays);
        }, 1 | 2), refused: 1 | 2));
        Reg("WORKDAY.INTL", 2, 4, ToolPak(2, ForEach((ctx, call) =>
        {
            if (!DayArg(ctx, call.Args[0], out double start, out var e) || !DaysArg(ctx, call.Args[1], out double days, out e)) return e;
            if (days == 0) return Value.Num(start);
            var weekend = Weekend(ctx, call, 2, errorIsValue: false, out e);
            if (weekend == null) return e;
            if (DaysWorkedAWeek(weekend) == 0) return VALUE;
            var holidays = Holidays(ctx, call, 3, out _, out e);
            return holidays == null ? e : WorkDay(start, days, weekend, holidays);
        }, 1 | 2 | 4), refused: 1 | 2));
    }
}
