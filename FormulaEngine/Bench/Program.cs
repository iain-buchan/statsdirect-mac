using System.Buffers;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using StatsDirect.Formulas;
using static BenchCases;

// Timings of the formula engine.
//
//   Bench                      every case
//   Bench patients             the cases whose name starts with "patients"
//   Bench patients-z:20000     one case at one size (the way to time a first opening in a new process)
//   Bench --out results.tsv    also writes the table as tab-separated values
//   Bench --list               the names
//
// "Open" is what has to be done when a workbook comes in: take in the values and the formulas, and work every formula
// out. "Edit" is one typed value and the recalculation that follows.

static class Bench
{

    static readonly CultureInfo Plain = CultureInfo.InvariantCulture;
    static readonly List<string> Table = [];
    static bool firstInProcess = true;


    // ---- running one case ----

    static Workbook Fill(Case c, out Sheet[] sheets)
    {
        var book = new Workbook();
        sheets = new Sheet[c.Sheets.Length];
        for (int i = 0; i < sheets.Length; i++) sheets[i] = book.AddSheet(c.Sheets[i]);
        book.BeginLoad();
        foreach (ref readonly var p in CollectionsMarshal.AsSpan(c.Puts)) Apply(sheets, p);
        book.EndLoad();
        return book;
    }

    static void Apply(Sheet[] sheets, in Put p)
    {
        var sheet = sheets[p.Sheet];
        if (p.Text == null) sheet.SetNumber(p.Row, p.Col, p.Number);
        else if (p.Formula) sheet.SetFormula(p.Row, p.Col, p.Text);
        else sheet.SetText(p.Row, p.Col, p.Text);
    }

    static double Median(List<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted.Count == 0 ? double.NaN : sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) / 2;
    }

    static string Ms(double ms) => ms >= 100 ? ms.ToString("F0", Plain) : ms >= 10 ? ms.ToString("F1", Plain) : ms >= 1 ? ms.ToString("F2", Plain) : ms.ToString("F3", Plain);

    static void Run(Case c)
    {
        bool first = firstInProcess;
        firstInProcess = false;
        long before = GC.GetTotalMemory(true);

        var watch = Stopwatch.StartNew();
        var book = Fill(c, out var sheets);
        double fillFirst = watch.Elapsed.TotalMilliseconds;
        watch.Restart();
        int calculated = book.Recalculate();
        double calcFirst = watch.Elapsed.TotalMilliseconds;
        long held = GC.GetTotalMemory(true) - before;
        long formulas = book.FormulaCellCount;
        int definitions = book.FormulaDefinitionCount;
        int cells = c.Puts.Count;

        // Edits: five of each kind, the median taken.
        var editLines = new List<(string What, double Ms, int Cells, double JsonMs, long JsonBytes, double ScreenMs, long ScreenBytes, double Settled)>();
        var buffer = new ArrayBufferWriter<byte>(1 << 16);
        foreach (var (what, make) in c.Edits)
        {
            var times = new List<double>();
            var json = new List<double>();
            var screen = new List<double>();
            int recalculated = 0;
            long bytes = 0, screenBytes = 0;
            for (int k = 0; k < 5; k++)
            {
                var put = make(k);
                watch.Restart();
                Apply(sheets, put);
                recalculated = book.Recalculate();
                times.Add(watch.Elapsed.TotalMilliseconds);
                buffer.ResetWrittenCount();
                watch.Restart();
                ReaderJson.WriteChanges(book, buffer);
                json.Add(watch.Elapsed.TotalMilliseconds);
                bytes = buffer.WrittenCount;
                // The short form: which cells changed, and the values of the 50 rows by 20 columns a page shows.
                buffer.ResetWrittenCount();
                watch.Restart();
                ReaderJson.WriteChangedRuns(book, buffer);
                ReaderJson.WriteWindow(sheets[put.Sheet], 0, 0, 50, 20, buffer);
                screen.Add(watch.Elapsed.TotalMilliseconds);
                screenBytes = buffer.WrittenCount;
            }
            // BENCH_SETTLED=1: thirty more edits, and the median of the last ten: the engine's code long since compiled.
            double settled = double.NaN;
            if (Environment.GetEnvironmentVariable("BENCH_SETTLED") == "1")
            {
                var later = new List<double>();
                for (int k = 5; k < 35; k++)
                {
                    var put = make(k);
                    watch.Restart();
                    Apply(sheets, put);
                    book.Recalculate();
                    later.Add(watch.Elapsed.TotalMilliseconds);
                }
                settled = Median(later.GetRange(20, 10));
            }
            editLines.Add((what, Median(times), recalculated, Median(json), bytes, Median(screen), screenBytes, settled));
        }
        Peek(book);
        GC.KeepAlive(book);
        book = null!;
        sheets = null!;

        // Later openings, with the engine's code already compiled: what a second workbook costs.
        var fills = new List<double>();
        var calcs = new List<double>();
        int repeats = cells > 600000 ? 2 : 4;
        for (int i = 0; i < repeats; i++)
        {
            GC.Collect();
            watch.Restart();
            var again = Fill(c, out _);
            fills.Add(watch.Elapsed.TotalMilliseconds);
            watch.Restart();
            again.Recalculate();
            calcs.Add(watch.Elapsed.TotalMilliseconds);
        }
        double fill = Median(fills), calc = Median(calcs);

        Console.WriteLine($"{c.Name} {c.Size:N0}: {c.Detail}");
        Console.WriteLine($"    {cells:N0} cells, {formulas:N0} formulas of {definitions:N0} kinds; {calculated:N0} worked out at opening; {held / 1048576.0:F1} MB kept ({(double)held / cells:F0} bytes a cell)");
        Console.WriteLine($"    open: {Ms(fill + calc)} ms (take in {Ms(fill)}, work out {Ms(calc)}); the first time{(first ? " in a new process" : "")}: {Ms(fillFirst + calcFirst)} ms");
        foreach (var e in editLines)
            Console.WriteLine($"    edit {e.What}: {Ms(e.Ms)} ms, {e.Cells:N0} formulas worked out; telling the page every changed value: {Ms(e.JsonMs)} ms, {e.JsonBytes / 1024.0:F0} KB; " +
                              $"what changed and one screen of values: {Ms(e.ScreenMs)} ms, {e.ScreenBytes / 1024.0:F1} KB" +
                              (double.IsNaN(e.Settled) ? "" : $"; the same edit after thirty more: {Ms(e.Settled)} ms"));
        Console.WriteLine();
        foreach (var e in editLines)
            Table.Add(string.Join('\t', c.Name, c.Size.ToString(Plain), cells.ToString(Plain), formulas.ToString(Plain), definitions.ToString(Plain),
                (fill + calc).ToString("F3", Plain), fill.ToString("F3", Plain), calc.ToString("F3", Plain),
                first ? (fillFirst + calcFirst).ToString("F3", Plain) : "", (fillFirst + calcFirst).ToString("F3", Plain),
                e.What, e.Ms.ToString("F4", Plain), e.Cells.ToString(Plain), e.JsonMs.ToString("F4", Plain), e.JsonBytes.ToString(Plain),
                (held / 1048576.0).ToString("F2", Plain), e.ScreenMs.ToString("F4", Plain), e.ScreenBytes.ToString(Plain), double.IsNaN(e.Settled) ? "" : e.Settled.ToString("F4", Plain)));
    }

    /// <summary>BENCH_PEEK=sheet,column,row;... (counted from 0): prints those cells, to compare the values of two builds.</summary>
    static void Peek(Workbook book)
    {
        string? peek = Environment.GetEnvironmentVariable("BENCH_PEEK");
        if (string.IsNullOrEmpty(peek)) return;
        var line = new StringBuilder("    values:");
        foreach (string item in peek.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = item.Split(',');
            var sheet = book.Sheets[int.Parse(parts[0], Plain)];
            int col = int.Parse(parts[1], Plain), row = int.Parse(parts[2], Plain);
            var v = sheet.GetValue(row, col);
            string shown = v.IsNumber ? v.Number.ToString("R", Plain) : v.IsText ? "\"" + v.Text + "\"" : v.IsEmpty ? "(empty)" : v.IsError ? Value.ErrorText(v.Error) : v.ToString() ?? "";
            line.Append(' ').Append(shown).Append(sheet.IsUsable(row, col) ? "" : " [view]").Append(';');
        }
        Console.WriteLine(line.ToString());
    }

    // ---- opening and closing again and again ----

    static void Switching()
    {
        var c = Patients(20000, true);
        var times = new List<double>();
        var kept = new List<long>();
        var watch = new Stopwatch();
        long start = GC.GetTotalMemory(true);
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        long setBefore = process.WorkingSet64;
        const int rounds = 30;
        for (int i = 0; i < rounds; i++)
        {
            watch.Restart();
            var book = Fill(c, out var sheets);
            book.Recalculate();
            Apply(sheets, c.Edits[0].Make(i));
            book.Recalculate();
            times.Add(watch.Elapsed.TotalMilliseconds);
            book = null!;
            sheets = null!;
            kept.Add(GC.GetTotalMemory(true) - start);
        }
        process.Refresh();
        long setAfter = process.WorkingSet64;
        Console.WriteLine($"switching: a workbook of 20,000 rows with z scores (100,002 formulas) opened, edited once and closed, {rounds} times over");
        Console.WriteLine($"    each round: {Ms(Median(times))} ms (median; the first {Ms(times[0])} ms, the slowest later one {Ms(times.Skip(1).Max())} ms)");
        Console.WriteLine($"    memory still held after closing, beyond the start: {kept[0] / 1024.0:F0} KB after the first, {kept[^1] / 1024.0:F0} KB after the last (most {kept.Max() / 1024.0:F0} KB)");
        Console.WriteLine($"    the process: {setBefore / 1048576.0:F0} MB before, {setAfter / 1048576.0:F0} MB after");
        Console.WriteLine();
        Table.Add(string.Join('\t', "switching", "20000", "", "100002", "", Median(times).ToString("F3", Plain), "", "", "", times[0].ToString("F3", Plain),
            "kept after closing (KB): first, last, most", kept[0] / 1024.0 + "", kept[^1] / 1024.0 + "", kept.Max() / 1024.0 + "", "", ""));
    }

    // ---- the reader's reply: saved results kept until an input changes ----

    static byte[] AsReaderReply(Case c)
    {
        var book = Fill(c, out var sheets);
        book.Recalculate();
        var output = new ArrayBufferWriter<byte>(1 << 20);
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WriteString("id", "bench");
            writer.WriteString("name", "Bench.xlsx");
            writer.WriteStartArray("sheets");
            foreach (var sheet in sheets)
            {
                writer.WriteStartObject();
                writer.WriteString("name", sheet.Name);
                writer.WriteNumber("rows", sheet.RowCount);
                writer.WriteNumber("columns", sheet.ColumnCount);
                writer.WriteStartArray("cells");
                for (int r = 0; r < sheet.RowCount; r++)
                    for (int col = 0; col < sheet.ColumnCount; col++)
                    {
                        var v = sheet.GetValue(r, col);
                        string? formula = sheet.GetFormula(r, col);
                        if (v.IsEmpty && formula == null) continue;
                        writer.WriteStartObject();
                        writer.WriteNumber("col", col);
                        writer.WriteNumber("row", r);
                        writer.WriteString("text", v.IsNumber ? v.Number.ToString("R", Plain) : v.IsText ? v.Text : v.IsError ? Value.ErrorText(v.Error) : v.IsEmpty ? "" : v.Boolean ? "TRUE" : "FALSE");
                        writer.WriteString("kind", v.IsNumber ? "number" : v.IsText ? "text" : v.IsError ? "error" : v.IsEmpty ? "blank" : "boolean");
                        writer.WriteString("formula", formula ?? "");
                        writer.WriteEndObject();
                    }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartObject("calculation");
            writer.WriteString("mode", "auto");
            writer.WriteStartArray("names");
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return output.WrittenSpan.ToArray();
    }

    static void Reply(string title, byte[] reply, Func<Workbook, int>? edit)
    {
        var loads = new List<double>();
        var checks = new List<double>();
        var edits = new List<double>();
        var lazyOpens = new List<double>();
        int formulas = 0, cells = 0, differences = 0, recalculated = 0;
        var watch = new Stopwatch();
        for (int i = 0; i < 6; i++)
        {
            GC.Collect();
            watch.Restart();
            var report = ReaderJson.Load(reply, FormulaKind.Ordinary);
            double load = watch.Elapsed.TotalMilliseconds;
            watch.Restart();
            int atOpening = report.Workbook.Recalculate();
            double lazy = load + watch.Elapsed.TotalMilliseconds;
            formulas = report.Formulas; cells = report.Cells;
            if (edit != null)
            {
                // Without the check: an edit works out only what reads the edited cell; every other result stays the file's.
                watch.Restart();
                recalculated = edit(report.Workbook);
                double e = watch.Elapsed.TotalMilliseconds;
                if (i > 0) edits.Add(e);
            }
            var second = ReaderJson.Load(reply, FormulaKind.Ordinary);
            second.Workbook.Recalculate();
            watch.Restart();
            differences = second.Workbook.VerifySaved().Count;
            double check = watch.Elapsed.TotalMilliseconds;
            if (i == 0) continue;       // the first round compiles the code
            loads.Add(load); lazyOpens.Add(lazy); checks.Add(check);
            _ = atOpening;
        }
        Console.WriteLine($"{title}: {reply.Length / 1048576.0:F1} MB of JSON, {cells:N0} cells, {formulas:N0} formulas with their saved results");
        Console.WriteLine($"    read and place, nothing worked out (saved results shown for viewing): {Ms(Median(lazyOpens))} ms");
        Console.WriteLine($"    check every saved result against a calculation here: {Ms(Median(checks))} ms more; {differences:N0} differences");
        if (edit != null) Console.WriteLine($"    an edit before any check: {Ms(Median(edits))} ms, {recalculated:N0} formulas worked out");
        Console.WriteLine();
        Table.Add(string.Join('\t', "reply: " + title, "", cells.ToString(Plain), formulas.ToString(Plain), "", Median(lazyOpens).ToString("F3", Plain), "", "", "", "",
            "check saved results (ms), differences, edit before check (ms), formulas", Median(checks).ToString("F3", Plain), differences.ToString(Plain),
            edit != null ? Median(edits).ToString("F4", Plain) : "", recalculated.ToString(Plain), ""));
    }

    static void Replies()
    {
        foreach (int n in new[] { 20000, 100000 })
        {
            var c = Patients(n, true);
            Reply($"reader's reply, {n:N0} rows with z scores", AsReaderReply(c), book =>
            {
                book.Sheets[0].SetNumber(1, 1, 97);
                return book.Recalculate();
            });
        }
        string? folder = Environment.GetEnvironmentVariable("FORMULA_TEST_FILES");
        if (string.IsNullOrEmpty(folder)) return;
        foreach (string name in new[] { "Patients 20000 z.json", "Excel saved 3 redone.json", "Measurements.json" })
        {
            string path = Path.Combine(folder, name);
            if (File.Exists(path)) Reply("the real reader's reply for " + Path.GetFileNameWithoutExtension(name), File.ReadAllBytes(path), null);
        }
    }

    static int Main(string[] args)
    {
        string? outPath = null;
        var wanted = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--out" && i + 1 < args.Length) outPath = args[++i];
            else if (args[i] == "--list")
            {
                foreach (var (name, sizes, _) in Cases) Console.WriteLine(name + ": " + string.Join(' ', sizes));
                Console.WriteLine("switching\nreplies");
                return 0;
            }
            else wanted.Add(args[i]);
        }
        bool Wants(string name, int size) =>
            wanted.Count == 0 || wanted.Any(w => w.Contains(':') ? w == name + ":" + size.ToString(Plain) : name.StartsWith(w, StringComparison.Ordinal));

        Console.WriteLine($".NET {Environment.Version}, {RuntimeInformation.ProcessArchitecture}, {Environment.ProcessorCount} processors; one thread is used. Times are medians.");
        Console.WriteLine();
        foreach (var (name, sizes, make) in Cases)
        {
            foreach (int size in sizes)
                if (Wants(name, size)) Run(make(size));
            // A size that is not on the list: name:size runs it all the same.
            foreach (string w in wanted)
                if (w.StartsWith(name + ":", StringComparison.Ordinal) && int.TryParse(w[(name.Length + 1)..], NumberStyles.None, Plain, out int other) && !sizes.Contains(other))
                    Run(make(other));
        }
        if (wanted.Count == 0 || wanted.Contains("switching")) Switching();
        if (wanted.Count == 0 || wanted.Contains("replies")) Replies();

        if (outPath != null)
        {
            var text = new StringBuilder("case\tsize\tcells\tformulas\tkinds\topen_ms\ttake_in_ms\twork_out_ms\tfirst_open_new_process_ms\tfirst_open_ms\tedit\tedit_ms\tformulas_worked_out\tjson_ms\tjson_bytes\tmb_kept\tscreen_ms\tscreen_bytes\tsettled_edit_ms\n");
            foreach (string line in Table) text.Append(line).Append('\n');
            bool append = File.Exists(outPath) && new FileInfo(outPath).Length > 0;
            if (append) File.AppendAllText(outPath, string.Join('\n', Table) + "\n");
            else File.WriteAllText(outPath, text.ToString());
        }
        return 0;
    }
}
