using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

// A StatsDirect R session file (<name>.sdrsession), format version 1, the same on Windows and on the Mac. Windows is the
// master of the format: its specification is StatsDirectUI/R/Interactive/R-SESSION-FILE.md in the engine repository, and the
// reader here follows its reader (RSessionFile.cs beside that file) rule for rule and word for word, so that both
// platforms open and refuse the same files (tests/InteractiveRWindows/SessionFiles there are run against both).
// The native host passes file paths, never the contents of R's variables, through this entry.
//
// Request {"rSession": {"write": {"destination": "<new file>", "entries": [{"name": "script.R", "file": "<path>"}
//          | {"name": "session.json", "text": "<UTF-8 text>"}, …]}}}
//   writes the archive as a new file (it never replaces one: the host installs it where the user chose) and answers
//   {"sha256": "<hex of the file>", "bytes": <its length>}.
// Request {"rSession": {"read": {"file": "<session file>", "folder": "<the host's private folder>"}}}
//   checks the file, copies what it names into the folder under names of the reader's own choosing (an entry's name is never
//   a path on disk) and answers {"sha256", "title", "savedUtc", "platform", "appVersion", "rVersion", "packages": […],
//   "script": "<text>", "entries": [console entries, a chart's "file" in the folder], "workspace": "<path>" | null,
//   "data": "<path>" | null}.
// Either answers {"error": "<message>"} when the file is refused; nothing in it has then been loaded or run.
public static class RSessionFile {
    public const string Format = "statsdirect-r-session";
    public const int Version = 1;
    public const string ManifestEntry = "session.json", ConsoleEntry = "console.json", WorkspaceEntry = "workspace.RData", DataEntry = "script.worksheet-data.csv";
    const int ConsoleEntryLimit = 500;
    const long ManifestLimit = 1024 * 1024, ScriptLimit = 8L * 1024 * 1024, ConsoleLimit = 24L * 1024 * 1024,
        ChartLimit = 20L * 1024 * 1024, WorkspaceLimit = 2L * 1024 * 1024 * 1024, DataLimit = 2L * 1024 * 1024 * 1024;
    const string NewerMessage = "This R session was saved by a newer StatsDirect.";
    const string NotASession = "This file is not a StatsDirect R session.";
    const string Damaged = "This R session file is damaged and was not opened.";
    static readonly UTF8Encoding Utf8 = new(false, true);
    static readonly Regex PackageName = new(@"\A[A-Za-z][A-Za-z0-9.]{0,99}\z", RegexOptions.CultureInvariant);
    static readonly JsonSerializerOptions json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static string Execute(JsonElement request) {
        if (request.ValueKind == JsonValueKind.Object && request.TryGetProperty("write", out var write)) return Write(write);
        if (request.ValueKind == JsonValueKind.Object && request.TryGetProperty("read", out var read)) return Read(read);
        throw new Exception("The R session request names neither a file to write nor one to read.");
    }

    /// The names an R package can have, of those a session file gives, each once; anything else is left out.
    public static List<string> PackageNames(IEnumerable<string> names) =>
        names.Where(name => PackageName.IsMatch(name)).Distinct(StringComparer.Ordinal).Take(500).ToList();

    /// Whether an archive's entry has a name a session can hold: a relative path of plain names with forward slashes.
    public static bool IsSafeName(string name) {
        if (string.IsNullOrEmpty(name) || name.Length > 240 || name[0] == '/' || name.Contains('\\') || name.Contains(':') || name.Any(char.IsControl)) return false;
        string[] parts = name.Split('/');
        // a folder's own entry ends in a slash
        for (int i = 0; i < parts.Length; i++)
            if (parts[i].Length == 0 ? i != parts.Length - 1 : parts[i] is "." or ".." || parts[i].EndsWith('.') || parts[i].EndsWith(' ')) return false;
        return true;
    }

    static string TooLarge(string name) => name == WorkspaceEntry
        ? "R's variables are larger than an R session file holds (2 GB), so the session was not saved."
        : "The session was not saved: " + name + " is larger than an R session file holds.";

    static string Write(JsonElement request) {
        string destination = Text(request, "destination") ?? throw new Exception("The R session has no file to be written to.");
        if (!request.TryGetProperty("entries", out var list) || list.ValueKind != JsonValueKind.Array) throw new Exception("The R session has nothing to write.");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // CreateNew fails for a file that is already there, and such a file is never removed by the clean-up below.
        bool created = false, complete = false;
        try {
            using (var output = new FileStream(destination, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)) {
                created = true;
                using var zip = new ZipArchive(output, ZipArchiveMode.Create, true, Encoding.UTF8);
                foreach (var item in list.EnumerateArray()) {
                    string name = Text(item, "name");
                    if (!IsSafeName(name) || name.EndsWith('/')) throw new Exception("The R session could not be written: an entry has a name a session does not use.");
                    if (!seen.Add(name)) throw new Exception("The R session could not be written: two entries share the name " + name + ".");
                    long limit = name == WorkspaceEntry ? WorkspaceLimit : name == ConsoleEntry ? ConsoleLimit : name == ManifestEntry ? ManifestLimit
                        : name.StartsWith("charts/", StringComparison.Ordinal) ? ChartLimit : name.EndsWith(".R", StringComparison.Ordinal) ? ScriptLimit : DataLimit;
                    // R has compressed its variables already
                    var level = name == WorkspaceEntry ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
                    if (Text(item, "file") is string file) {
                        using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        if (input.Length > limit) throw new Exception(TooLarge(name));
                        using var entry = zip.CreateEntry(name, level).Open();
                        input.CopyTo(entry);
                    } else if (Text(item, "text") is string text) {
                        var bytes = new UTF8Encoding(false).GetBytes(text);
                        if (bytes.LongLength > limit) throw new Exception(name == ConsoleEntry
                            ? "The Console's output is too large to save in an R session. Clear the Console's output, then save the session again." : TooLarge(name));
                        using var entry = zip.CreateEntry(name, level).Open();
                        entry.Write(bytes, 0, bytes.Length);
                    } else throw new Exception("The R session could not be written: " + name + " has no contents.");
                }
            }
            string hash;
            long length;
            using (var written = new FileStream(destination, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                hash = Convert.ToHexString(SHA256.HashData(written)).ToLowerInvariant();
                length = written.Length;
            }
            complete = true;
            return JsonSerializer.Serialize(new { sha256 = hash, bytes = length }, json);
        } finally {
            // A file half written is no session: only the one this call made is removed.
            if (created && !complete) try { File.Delete(destination); } catch (Exception) { }
        }
    }

    static Exception Refused(string why) => new Exception("This R session file was not opened: " + why + ".");

    static string Read(JsonElement request) {
        string file = Text(request, "file") ?? throw new Exception("No R session file was named.");
        string folder = Text(request, "folder") ?? throw new Exception("No folder was given for the R session's files.");
        // The hash is of the bytes that are then read: nothing can write to the file while it is open here
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        string hash = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        stream.Position = 0;
        ZipArchive zip;
        try { zip = new ZipArchive(stream, ZipArchiveMode.Read, true, Encoding.UTF8); }
        catch (InvalidDataException) { throw new Exception(NotASession); }
        using (zip) {
            try { return Read(zip, folder, hash); }
            catch (InvalidDataException) { throw new Exception(Damaged); }
            catch (JsonException) { throw new Exception(Damaged); }
            // A value of a kind the reader did not expect, anywhere in a file from elsewhere, is a damaged file and never an error of the program's
            catch (InvalidOperationException) { throw new Exception(Damaged); }
        }
    }

    static string Read(ZipArchive zip, string folder, string hash) {
        var byName = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries) {
            string name = entry.FullName;
            if (!IsSafeName(name)) throw Refused("it holds an entry whose name is not one a session uses");
            if (entry.IsEncrypted) throw Refused("it holds an encrypted entry");
            // The upper sixteen bits are the Unix file mode, where a writer gave one: a symbolic link is refused
            if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000) throw Refused("it holds a link");
            if (!byName.TryAdd(name, entry)) throw Refused("it holds two entries with the same name");
        }
        if (!byName.TryGetValue(ManifestEntry, out var manifestEntry)) throw new Exception(NotASession);
        using var manifest = JsonDocument.Parse(ReadBytes(manifestEntry, ManifestLimit));
        var root = manifest.RootElement;
        if (root.ValueKind != JsonValueKind.Object || Text(root, "format") != Format) throw new Exception(NotASession);
        // Only the format and its version decide: the application's own version differs between the platforms
        // (a version that is not a number, such as the text "1", is not a session's)
        if (!root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out int number) || number < 1) throw new Exception(NotASession);
        if (number > Version) throw new Exception(NewerMessage);

        ZipArchiveEntry Named(string property, bool required) {
            string name = Text(root, property);
            if (name == null) return required ? throw Refused("it does not say where its " + property + " is") : null;
            return byName.TryGetValue(name, out var found) && !name.EndsWith('/') ? found : throw Refused("its " + property + " is missing");
        }

        Directory.CreateDirectory(folder);
        // The Mac's editor holds LF line ends; CRLF from a Windows writer is accepted.
        string script = Lines(Decode(ReadBytes(Named("script", true), ScriptLimit)));
        var entries = new List<Dictionary<string, object>>();
        using (var console = JsonDocument.Parse(ReadBytes(Named("console", true), ConsoleLimit))) {
            if (console.RootElement.ValueKind != JsonValueKind.Object || !console.RootElement.TryGetProperty("entries", out var list)
                || list.ValueKind != JsonValueKind.Array) throw Refused("its Console record is not one a session holds");
            if (list.GetArrayLength() > ConsoleEntryLimit) throw Refused("its Console record is longer than a session holds");
            int charts = 0;
            foreach (var item in list.EnumerateArray()) {
                if (item.ValueKind != JsonValueKind.Object) continue;
                var entry = new Dictionary<string, object>();
                switch (Text(item, "type")) {
                    case "input": entry["type"] = "input"; entry["text"] = Lines(Text(item, "text") ?? ""); entry["prompt"] = Text(item, "prompt") ?? "> "; break;
                    case "output": entry["type"] = "output"; entry["text"] = Lines(Text(item, "text") ?? ""); entry["stream"] = Text(item, "stream") == "stderr" ? "stderr" : "stdout"; break;
                    case "notice": entry["type"] = "notice"; entry["text"] = Lines(Text(item, "text") ?? ""); break;
                    case "chart":
                        string name = Text(item, "entry"), mime = Text(item, "mime");
                        if (name == null || mime is not ("image/svg+xml" or "image/png")) throw Refused("it holds a chart of a kind a session never holds");
                        if (!byName.TryGetValue(name, out var chart) || name.EndsWith('/')) throw Refused("one of its charts is missing");
                        // A chart is only ever shown as a picture, so nothing inside an SVG runs or is fetched
                        string chartFile = Path.Combine(folder, "chart-" + (++charts).ToString("0000", CultureInfo.InvariantCulture) + (mime == "image/png" ? ".png" : ".svg"));
                        Extract(chart, chartFile, ChartLimit);
                        entry["type"] = "chart"; entry["file"] = chartFile; entry["mime"] = mime; entry["label"] = Text(item, "label") ?? "";
                        break;
                    default: continue;   // an entry of a kind this version does not know is left out
                }
                if (item.TryGetProperty("run", out var r) && r.ValueKind == JsonValueKind.Number && r.TryGetInt64(out long n)) entry["run"] = n;
                entries.Add(entry);
            }
        }

        string workspace = null, data = null;
        if (Named("workspace", false) is ZipArchiveEntry workspaceEntry) {
            workspace = Path.Combine(folder, WorkspaceEntry);
            Extract(workspaceEntry, workspace, WorkspaceLimit);
        }
        if (Named("data", false) is ZipArchiveEntry dataEntry) {
            data = Path.Combine(folder, DataEntry);
            Extract(dataEntry, data, DataLimit);
        }

        string platform = "", appVersion = "", rVersion = "";
        var packages = new List<string>();
        if (root.TryGetProperty("app", out var app) && app.ValueKind == JsonValueKind.Object) { platform = Text(app, "platform") ?? ""; appVersion = Text(app, "version") ?? ""; }
        if (root.TryGetProperty("r", out var rInfo) && rInfo.ValueKind == JsonValueKind.Object) {
            rVersion = Text(rInfo, "version") ?? "";
            if (rInfo.TryGetProperty("packages", out var names) && names.ValueKind == JsonValueKind.Array)
                packages.AddRange(names.EnumerateArray().Where(p => p.ValueKind == JsonValueKind.String).Select(p => p.GetString()));
        }
        return JsonSerializer.Serialize(new Dictionary<string, object> {
            ["sha256"] = hash, ["title"] = Text(root, "title") ?? "", ["savedUtc"] = Text(root, "savedUtc"), ["platform"] = platform,
            ["appVersion"] = appVersion, ["rVersion"] = rVersion, ["packages"] = PackageNames(packages), ["script"] = script, ["entries"] = entries,
            ["workspace"] = workspace, ["data"] = data
        }, json);
    }

    static string Text(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    static string Lines(string text) => text.Replace("\r\n", "\n");

    static string Decode(byte[] bytes) {
        int start = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
        try { return Utf8.GetString(bytes, start, bytes.Length - start); }
        catch (DecoderFallbackException) { throw new Exception("This R session file was not opened: its Script is not text."); }
    }

    // The limit is on the bytes read, whatever size the archive claims for the entry
    static byte[] ReadBytes(ZipArchiveEntry entry, long limit) {
        using var from = entry.Open();
        using var to = new MemoryStream();
        Copy(from, to, limit, entry.FullName);
        return to.ToArray();
    }

    static void Extract(ZipArchiveEntry entry, string file, long limit) {
        bool complete = false;
        try {
            using (var from = entry.Open())
            using (var to = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None)) Copy(from, to, limit, entry.FullName);
            complete = true;
        } finally { if (!complete) try { File.Delete(file); } catch (Exception) { } }
    }

    static void Copy(Stream from, Stream to, long limit, string name) {
        byte[] buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = from.Read(buffer, 0, buffer.Length)) > 0) {
            if ((total += read) > limit) throw Refused(name + " is larger than a session holds");
            to.Write(buffer, 0, read);
        }
    }
}
