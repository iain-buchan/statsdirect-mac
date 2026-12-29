#nullable enable
using System;

namespace StatsDirect.Formulas;

// What the engine does not do, however a formula asks for it, so that no formula takes the memory, the stack or the
// time of the program it runs in. The engine is loaded into the app itself and serves every open workbook: a formula
// that used all of one of these would take the others with it. Each limit ends in "not calculated", never in a number.
//
//   An array            sixteen whole columns at most (RangeArea.MostAsArray), tested where an array is made
//                       (ArrayValue); a formula fills one whole column of cells at most (RangeArea.MostToFill).
//   A text              32,767 characters at most, as in Excel (Value.MostText): beyond it & and CONCATENATE cut the text
//                       off, CONCAT and TEXTJOIN give #CALC! and every other function #VALUE!, as in Excel.
//   Parts inside parts  256 deep at most where the formula is read (Parser.MostNesting); a formula that is long
//                       rather than deep (a sum of thousands of cells) is worked out on a larger stack when the
//                       caller's runs short (EvalContext.Elsewhere).
//   Names inside names  20,000 readings of names for one formula (Workbook.MostNamesInFormula).
//   Memory              400 megabytes at most for the arrays of one formula and the texts in them
//                       (Workbook.FormulaMemoryLimit, Holding). A million values are 9 megabytes; a million values
//                       of 32,767 characters each, which the first two limits allow, would be 60 gigabytes.
//   Time                a formula that takes longer than Workbook.FormulaTimeLimit is given up, and those given up in
//                       one calculation have twice that time between them (Calculator.ShareTime); a calculation can be
//                       stopped from another thread (Workbook.Stop). Both are looked at for every value that a
//                       function of single values answers, for every operator and at every call of a function
//                       (EvalContext.Tick).
//   Arrays of arrays    a calculation in which arrays go on changing what one another read ends too: what still waits
//                       is not calculated (Calculator.Store).
//
// From the reviews of commit 19080dc2 (Codex's findings 21 to 24, the second review's 11 and 14 to 16) and the check
// of 9b1c951c (findings 3, 4 and 8).

/// <summary>
/// Thrown where a formula cannot be worked out and the place has no value to say so with: an array of more values than
/// the engine holds, a formula that takes longer than the workbook allows. Caught where the formula is worked out
/// (Calculator.Work): the formula is not calculated, for the reason given, and the calculation goes on with the next.
/// </summary>
internal sealed class Declining(string why) : Exception(why);

/// <summary>
/// What the formula being worked out holds in its arrays, in bytes: nine for each value, eight more where there is
/// text, and the texts that were made for it. An array counts itself as it is made (ArrayValue); a text is counted
/// where a function or the operator &amp; makes one for each value of an array. When a function is done, what it was
/// given and made on the way goes, and its result stays (Keep). It is a count and not a measurement, so that a formula
/// is given up at the same place whatever else the machine does; single texts and numbers are not counted, and an
/// array of texts that stand in cells counts them only where a function hands them on one by one.
/// </summary>
internal sealed class Holding
{
    public const string TooMuch = "a formula that needs more memory than the workbook allows";

    /// <summary>What is held at this point of the formula.</summary>
    public long Bytes;
    /// <summary>What the names of LET hold beside that: until the LET is done, however soon the function that first read a name is.</summary>
    public long Names;
    /// <summary>No limit but while a formula is worked out (Calculator.Work): nothing outside it catches Declining.</summary>
    public long Most = long.MaxValue;

    public void Begin() { Bytes = Names = 0; Most = long.MaxValue; }

    public void Take(long bytes)
    {
        Bytes += bytes;
        Look();
    }

    void Look() { if (Bytes + Names > Most) throw new Declining(TooMuch); }

    public static long Of(string text) => 24 + 2L * text.Length;

    /// <summary>A step of the formula is done: of all that was taken since it began only its result is left.</summary>
    public void Keep(long before, in Value result)
    {
        long taken = Bytes - before;
        if (taken == 0 && result.Kind != ValueKind.Text) return;
        Bytes = before + result.Kind switch
        {
            ValueKind.Text => Of(result.Text!),
            ValueKind.Array => result.AsArray.Size(taken),
            // A function may hold whatever was in sight where it was written.
            ValueKind.Error when result.IsFunction => taken,
            _ => 0,
        };
        Look();
    }

    /// <summary>A LET is done: its names go, but for the array it gives.</summary>
    public void EndLet(long before, in Value result)
    {
        long taken = Names - before;
        if (taken == 0 || result.IsFunction) return;
        Names = before;
        if (result.Kind == ValueKind.Array) Take(result.AsArray.Size(taken));
    }
}

/// <summary>
/// Thrown by a calculation that was asked to stop (Workbook.Stop). What it had not worked out is still to be worked
/// out, and no formula's result counts as calculated until a calculation has run to its end.
/// </summary>
public sealed class CalculationStopped() : InvalidOperationException("The calculation was stopped.");
