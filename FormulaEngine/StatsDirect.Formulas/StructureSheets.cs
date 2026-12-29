#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace StatsDirect.Formulas;

// Worksheets renamed, added and removed.
//
// No cell moves, so the cells are left alone; what changes is what the formulas say and what they find. Every formula
// is lifted out as text, as for rows and columns (Structure.cs), reworded where the change asks for it, and seated
// again. A formula whose text is as it was is taken over as it was read, unless what it finds may now be another
// thing: one that named a worksheet which was not there is read anew when a worksheet arrives or gets another name,
// and one that reads a worksheet which leaves is read anew when it leaves.
//
// - A renamed worksheet has its new name in every reference: in the formulas, in the names, in what formulas
//   remember for the taking back of a change (Memo), and in the formulas that wait in the records of such changes.
//   Taking a rename back is a rename.
// - A deleted worksheet leaves #REF! where its name stood, for good. No change to rows and columns made before can
//   be taken back afterwards, in any worksheet, and what the formulas remembered for that is let go. Excel does the
//   same, and so does the worksheet page.
// - A worksheet taken out may be put back: this is a worksheet that was added, when the adding is taken back and
//   made again. The formulas that name it keep their text and give #REF! while it is out. It takes no part in
//   anything meanwhile but the rewriting of formulas, so that its own read as they should when it returns.
//
// Nothing is calculated by these steps. What may give another result is marked for the next Recalculate.

public sealed partial class Workbook
{
    /// <summary>Worksheets taken out that may be put back.</summary>
    readonly List<Sheet> shelved = [];
    int sheetIds;

    /// <summary>The worksheets that were taken out and may be put back.</summary>
    public IReadOnlyList<Sheet> SheetsTakenOut => shelved;

    void Own(Sheet sheet)
    {
        if (!ReferenceEquals(sheet.Workbook, this)) throw new ArgumentException("The worksheet belongs to another workbook.", nameof(sheet));
        if (sheet.Gone || sheet.Shelf != null) throw new ArgumentException("The worksheet is not in the workbook.", nameof(sheet));
    }

    void NotLoading()
    {
        if (Loading) throw new InvalidOperationException("Worksheets change only once the workbook has been read.");
    }

    /// <summary>Why no worksheet can have this name, whatever the others are called; or null.</summary>
    public static string? SheetNameMalformed(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 31 || name[0] == '\'' || name[^1] == '\'')
            return "A worksheet's name has 1 to 31 characters, and no apostrophe at either end.";
        foreach (char c in name)
            if (c < ' ' || c is '[' or ']' or ':' or '*' or '?' or '/' or '\\') return "A worksheet's name cannot hold any of [ ] : * ? / \\.";
        return null;
    }

    /// <summary>Why a worksheet cannot have this name, or null. <paramref name="except"/>: the worksheet that is to have it.</summary>
    public string? SheetNameRefused(string? name, Sheet? except = null)
    {
        if (SheetNameMalformed(name) is { } why) return why;
        var other = FindSheet(name!);
        return other != null && !ReferenceEquals(other, except) ? "Another worksheet has that name." : null;
    }

    /// <summary>
    /// Gives a worksheet another name. Every reference to it reads the new name, and no result changes but that of a
    /// formula which named a worksheet of the new name while there was none. Null when it is done; otherwise why
    /// not, and nothing has changed.
    /// </summary>
    public string? RenameSheet(Sheet sheet, string name)
    {
        Own(sheet);
        NotLoading();
        if (sheet.Name == name) return null;
        if (SheetNameRefused(name, sheet) is { } why) return why;
        Calc.Recalculate();
        string was = sheet.Name;
        string? Reword(string text) => StructureText.Renamed(text, was, name);
        RewordWaiting(Reword);
        var pieces = new List<FormulaPiece>();
        foreach (var piece in Lift(null, default, null))
            Reworded(piece, Reword, pieces, markChanged: false, mark: piece.From!.NamesMissingSheet);
        byName.Remove(was);
        sheet.Name = name;
        byName[name] = sheet;
        Finish(pieces, static d => d.NamesMissingSheet, gone: null);
        return null;
    }

    /// <summary>
    /// A new, empty worksheet at a place among the others, counted from zero. A formula that named a worksheet of
    /// this name while there was none reads it from now on. Null when it is done; otherwise why not.
    /// </summary>
    public string? InsertSheet(int index, string name, out Sheet? sheet)
    {
        sheet = null;
        NotLoading();
        if (index < 0 || index > sheets.Count) return "There is no such place among the worksheets.";
        if (SheetNameRefused(name) is { } why) return why;
        Calc.Recalculate();
        var pieces = Lifted(static d => d.NamesMissingSheet);
        sheet = new Sheet(this, name, index, sheetIds++);
        sheets.Insert(index, sheet);
        byName[name] = sheet;
        Renumber();
        Finish(pieces, static d => d.NamesMissingSheet, gone: null);
        return null;
    }

    /// <summary>
    /// Deletes a worksheet, for good. Every reference to it reads #REF! where its name stood. No change to rows and
    /// columns made before can be taken back or made again afterwards, in any worksheet, and a worksheet taken out
    /// before cannot be put back. Null when it is done; otherwise why not, and nothing has changed.
    /// </summary>
    public string? DeleteSheet(Sheet sheet)
    {
        Own(sheet);
        NotLoading();
        if (sheets.Count < 2) return "A workbook keeps at least one worksheet.";
        Calc.Recalculate();
        string name = sheet.Name;
        // What formulas remembered for the taking back of a change goes with the records: they read as they show.
        string? Reword(string text)
        {
            string shown = StructureText.Shown(text);
            return StructureText.WithoutSheet(shown, name) ?? (shown == text ? null : shown);
        }
        foreach (var names in NameTables())
            foreach (string defined in names.Keys.ToArray())
                if (Reword(names[defined]) is { } now) names[defined] = now;
        var pieces = new List<FormulaPiece>();
        foreach (var piece in Lift(null, default, null))
            if (!ReferenceEquals(piece.Sheet, sheet)) Reworded(piece, Reword, pieces, markChanged: true, mark: piece.From!.UsesNames);
        sheets.Remove(sheet);
        byName.Remove(name);
        Renumber();
        sheet.Gone = true;
        CircularCells -= CircularOn(sheet);
        WithoutFormulas(sheet);
        foreach (var other in sheets) ForgetStructureHistory(other);
        Replaced.Clear();
        foreach (var other in shelved) other.Gone = true;
        shelved.Clear();
        Finish(pieces, readAnew: null, gone: sheet);
        return null;
    }

    /// <summary>
    /// Takes a worksheet out of the workbook so that it can be put back: its cells and its formulas are kept. The
    /// formulas that name it keep their text and give #REF! while it is out. Null when it is done; otherwise why not.
    /// </summary>
    public string? TakeOutSheet(Sheet sheet)
    {
        Own(sheet);
        NotLoading();
        if (sheets.Count < 2) return "A workbook keeps at least one worksheet.";
        Calc.Recalculate();
        var pieces = new List<FormulaPiece>();
        var shelf = new List<FormulaPiece>();
        foreach (var piece in Lift(null, default, null))
        {
            if (ReferenceEquals(piece.Sheet, sheet)) shelf.Add(piece with { From = null, Mark = false });
            // A formula that uses a name may use one of the worksheet's own, which goes with it; such a name may be a
            // number, or cells of another worksheet, and then no reference says so (Codex's review of 19080dc2, finding 14).
            else pieces.Add(Reads(piece.From!, sheet) || piece.From!.UsesNames ? piece with { Mark = true } : piece);
        }
        sheets.Remove(sheet);
        byName.Remove(sheet.Name);
        Renumber();
        shelved.Add(sheet);
        sheet.Shelf = shelf;
        CircularCells -= CircularOn(sheet);
        // Its formulas are text on the shelf now. The cells keep their values and their marks.
        WithoutFormulas(sheet);
        Finish(pieces, d => Reads(d, sheet), gone: sheet);
        return null;
    }

    /// <summary>
    /// Puts a worksheet that was taken out back at a place among the others, counted from zero. Its formulas are
    /// worked out again, and so are those that name it. Null when it is done; otherwise why not.
    /// </summary>
    public string? PutBackSheet(Sheet sheet, int index)
    {
        if (!ReferenceEquals(sheet.Workbook, this)) throw new ArgumentException("The worksheet belongs to another workbook.", nameof(sheet));
        NotLoading();
        if (sheet.Gone || sheet.Shelf == null) return "That worksheet cannot be put back.";
        if (index < 0 || index > sheets.Count) return "There is no such place among the worksheets.";
        if (FindSheet(sheet.Name) != null) return "Another worksheet has that name.";
        Calc.Recalculate();
        var pieces = Lifted(static d => d.NamesMissingSheet || d.UsesNames);
        foreach (var piece in sheet.Shelf) pieces.Add(piece with { Mark = true });
        sheet.Shelf = null;
        shelved.Remove(sheet);
        sheets.Insert(index, sheet);
        byName[sheet.Name] = sheet;
        Renumber();
        CircularCells += CircularOn(sheet);
        Finish(pieces, static d => d.NamesMissingSheet, gone: null);
        return null;
    }

    // ---- how ----

    void Renumber()
    {
        for (int i = 0; i < sheets.Count; i++) sheets[i].Index = i;
    }

    /// <summary>
    /// A worksheet that leaves the workbook: no cell of it says that it holds a formula any more, and nobody is
    /// listed as reading it. Its values stay.
    /// </summary>
    static void WithoutFormulas(Sheet sheet)
    {
        foreach (var column in sheet.Columns)
        {
            if (column?.Formulas == null) continue;
            Array.Clear(column.Formulas);
            column.FormulaCount = 0;
        }
        sheet.Dependents = new DependentsOfColumn?[8];
        sheet.DependentsOfManyColumns.Clear();
    }

    static int CircularOn(Sheet sheet)
    {
        int circular = 0;
        foreach (var column in sheet.Columns)
            if (column != null) circular += column.CircularCount;
        return circular;
    }

    /// <summary>
    /// Whether the formula names the worksheet in a reference: one of its own, or one of a name it uses (a name is
    /// read into the formula that uses it, with its references).
    /// </summary>
    static bool Reads(FormulaDefinition definition, Sheet sheet)
    {
        foreach (var reference in definition.Refs)
            if (ReferenceEquals(reference.OnSheet, sheet)) return true;
        return false;
    }

    /// <summary>Every formula as it stands. Those for which <paramref name="mark"/> holds may give another result.</summary>
    List<FormulaPiece> Lifted(Func<FormulaDefinition, bool> mark)
    {
        var pieces = Lift(null, default, null);
        for (int i = 0; i < pieces.Count; i++)
            if (mark(pieces[i].From!)) pieces[i] = pieces[i] with { Mark = true };
        return pieces;
    }

    /// <summary>
    /// A run of a formula with its text reworded. The rewording touches the names of worksheets, and what a formula
    /// remembered, so a run that was one formula is one formula still; should that ever not hold, each row is
    /// reworded by itself.
    /// </summary>
    /// <param name="markChanged">A formula whose text changes may give another result.</param>
    /// <param name="mark">The formula may give another result whether its text changes or not.</param>
    static void Reworded(in FormulaPiece piece, Func<string, string?> reword, List<FormulaPiece> output, bool markChanged, bool mark)
    {
        int more = piece.Row1 - piece.Row0;
        string? first = reword(piece.Text);
        if (more == 0)
        {
            output.Add(first == null ? (mark ? piece with { Mark = true } : piece) : piece with { Text = first, Mark = piece.Mark || mark || markChanged });
            return;
        }
        string lastWas = FormulaKey.Shifted(piece.Text, more, 0);
        string? last = reword(lastWas);
        if (first == null && last == null)
        {
            output.Add(mark ? piece with { Mark = true } : piece);
            return;
        }
        string head = first ?? piece.Text;
        if ((last ?? lastWas) == FormulaKey.Shifted(head, more, 0))
        {
            output.Add(piece with { Text = head, Mark = piece.Mark || mark || markChanged });
            return;
        }
        for (int r = piece.Row0; r <= piece.Row1; r++)
        {
            string was = r == piece.Row0 ? piece.Text : FormulaKey.Shifted(piece.Text, r - piece.Row0, 0);
            string? now = reword(was);
            output.Add(piece with { Row0 = r, Row1 = r, Text = now ?? was, Mark = piece.Mark || mark || (markChanged && now != null) });
        }
    }

    /// <summary>Rewords what is not seated: the names, the formulas that wait in records, and those on shelves.</summary>
    void RewordWaiting(Func<string, string?> reword)
    {
        foreach (var names in NameTables())
            foreach (string defined in names.Keys.ToArray())
                if (reword(names[defined]) is { } now) names[defined] = now;
        foreach (var sheet in sheets.Concat(shelved))
        {
            if (sheet.Shelf != null) sheet.Shelf = All(sheet.Shelf);
            foreach (var record in sheet.StructureDone)
                if (record.Attic != null && record.Attic.Formulas.Count > 0) record.Attic.Formulas = All(record.Attic.Formulas);
        }

        List<FormulaPiece> All(List<FormulaPiece> waiting)
        {
            var output = new List<FormulaPiece>(waiting.Count);
            foreach (var piece in waiting) Reworded(piece, reword, output, markChanged: false, mark: false);
            return output;
        }
    }

    /// <summary>Seats the formulas, tells the calculator, and marks what may give another result.</summary>
    void Finish(List<FormulaPiece> pieces, Func<FormulaDefinition, bool>? readAnew, Sheet? gone)
    {
        var marks = Seat(pieces, readAnew);
        Calc.SheetsChanged(gone);
        foreach (var (placement, row0, row1) in marks) Calc.MarkRows(placement, row0, row1);
    }
}
