#nullable enable
using System;
using System.Globalization;

namespace StatsDirect.Formulas;

/// <summary>
/// CELL and FORMULATEXT, as far as the engine is told
/// what they ask. A cell's place, what it holds and its formula it knows. The file's name, how a cell is formatted,
/// aligned or protected, how wide its column is and which cell was changed last it is not told: there CELL is not
/// calculated, and the file's own result stays on view.
/// </summary>
internal static partial class FunctionTable
{
    /// <summary>The longest formula FORMULATEXT gives; a longer one is #N/A.</summary>
    const int LongestFormulaText = 8192;

    /// <summary>
    /// A cell's formula as FORMULATEXT gives it: with its equals sign, and in braces where it is an old array formula,
    /// which every cell of its range shows. A cell without one is #N/A; so is a cell that a new array formula fills.
    /// </summary>
    static Value FormulaTextAt(Sheet sheet, int row, int col)
    {
        string? text = sheet.GetFormula(row, col);
        bool braces = text != null && sheet.GetFormulaKind(row, col) == FormulaKind.Fixed;
        if (text == null)
        {
            var filled = sheet.Spills.Count == 0 ? null : sheet.SpillAt(row, col);
            if (filled == null || sheet.GetFormulaKind(filled.Row, filled.Col) != FormulaKind.Fixed) return NA;
            text = sheet.GetFormula(filled.Row, filled.Col);
            if (text == null) return NA;
            braces = true;
        }
        text = braces ? "{=" + text + "}" : "=" + text;
        return text.Length > LongestFormulaText ? NA : Value.Str(text);
    }

    /// <summary>Every cell of an old array formula holds the formula; the cells that a new one fills hold none.</summary>
    static bool HoldsFormula(Sheet sheet, int row, int col) =>
        sheet.HasFormula(row, col) || (sheet.Spills.Count != 0 && sheet.SpillAt(row, col) is { } filled && sheet.GetFormulaKind(filled.Row, filled.Col) == FormulaKind.Fixed);

    static void RegisterCellFacts()
    {
        Reg("FORMULATEXT", 1, 1, (ctx, call) =>
        {
            bool reference = ctx.AreaOf(call.Args[0], out var area, out Value v);
            if (ctx.Blocked) return Value.Empty;
            if (!reference) return v.IsError ? v : NA;
            if (area.Rows == 1 && area.Cols == 1) return FormulaTextAt(area.Sheet, area.Row0, area.Col0);
            // Of several cells Excel answers for each. What an ordinary formula shows of that has not been checked.
            if (ctx.Ordinary) return ctx.Decline("FORMULATEXT of several cells in a formula that is not an array formula");
            if (area.TooLargeForArray) return NotCalculatedHere;
            var result = new ArrayValue(area.Rows, area.Cols);
            for (int r = 0; r < area.Rows; r++)
            {
                ctx.Tick();
                for (int c = 0; c < area.Cols; c++)
                {
                    Value text = FormulaTextAt(area.Sheet, area.Row0 + r, area.Col0 + c);
                    if (text.Kind == ValueKind.Text) ctx.Holding.Take(Holding.Of(text.Text!));
                    result.Set(r * area.Cols + c, text);
                }
            }
            return Value.Arr(result);
        });
        Reg("CELL", 1, 2, (ctx, call) =>
        {
            Value kind = One(ctx, call.Args[0]);
            if (ctx.Blocked) return Value.Empty;
            if (!ToText(kind, out string asked, out var error)) return error;
            // Without a reference CELL answers for the cell that was changed last.
            if (call.Args.Length < 2) return ctx.Decline("CELL without a reference: which cell was changed last the engine is not told");
            if (call.Args[1] is MissingNode) return VALUE;  // written and left empty
            bool reference = ctx.AreaOf(call.Args[1], out var area, out Value v);
            if (ctx.Blocked) return Value.Empty;
            if (!reference) return v.IsError ? v : VALUE;
            // The first cell of the reference.
            var sheet = area.Sheet;
            int row = area.Row0, col = area.Col0;
            string info = asked.ToLowerInvariant();
            switch (info)
            {
                case "address":
                    // On another worksheet the address begins with the workbook's file name.
                    if (!ReferenceEquals(sheet, ctx.Sheet)) return ctx.Decline("CELL(\"address\") of a cell on another worksheet: the file's name is not told to the engine");
                    return Value.Str("$" + ColumnLetters(col) + "$" + (row + 1).ToString(CultureInfo.InvariantCulture));
                case "col": return Value.Num(col + 1);
                case "row": return Value.Num(row + 1);
                case "contents":
                {
                    Value held = ctx.ReadCell(sheet, row, col);
                    return ctx.Blocked ? Value.Empty : held;
                }
                case "type":
                {
                    Value held = ctx.ReadCell(sheet, row, col);
                    if (ctx.Blocked) return Value.Empty;
                    // What this engine could not work out may be of either kind.
                    if (held.Error is ErrorCode.Unsupported or ErrorCode.Circular) return held;
                    return Value.Str(held.Kind == ValueKind.Empty ? "b" : held.Kind == ValueKind.Text ? "l" : "v");
                }
                case "filename": case "format": case "color": case "parentheses": case "prefix": case "protect": case "width":
                    return ctx.Decline("CELL(\"" + info + "\"): the file's name, and how a cell is formatted, aligned and protected, are not told to the engine");
                default: return VALUE;
            }
        });
        // Excel works CELL out afresh every time. FORMULATEXT too here: a formula's text changes when a worksheet is
        // renamed or rows move, though no cell it reads does.
        Volatile("CELL FORMULATEXT");
    }
}
