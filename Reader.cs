// Windows PowerShell compiles this short-lived reader using the installed .NET
// Framework. It needs no downloaded SQLite library, server or database copy.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

public sealed class RS3Reader
{
    const int TailBytes = 128 * 1024;
    const int MaxFiles = 20;
    readonly DateTime now = DateTime.UtcNow;
    readonly Dictionary<string, Regex> rules = new Dictionary<string, Regex>();
    readonly HashSet<string> messages;
    readonly List<LogFile> logs = new List<LogFile>();
    readonly HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    int unreadable;

    RS3Reader(string folder)
    {
        messages = new HashSet<string>(File.ReadAllLines(Path.Combine(folder, "messages.txt")));
        foreach (string rule in File.ReadAllLines(Path.Combine(folder, "filters.txt")))
        {
            if (rule.Length == 0 || rule.StartsWith("#")) continue;
            int sep = rule.IndexOf('=');
            string key = rule.Substring(0, sep);
            RegexOptions flags = RegexOptions.CultureInvariant;
            if (key != "record") flags |= RegexOptions.IgnoreCase;
            rules.Add(key, new Regex(rule.Substring(sep + 1), flags, TimeSpan.FromSeconds(1)));
        }
        foreach (string key in new[] { "record", "root", "skip", "logdir", "logfile", "private" })
            if (!rules.ContainsKey(key)) throw new InvalidDataException("Missing reader filter.");
    }

    // Use the system DLL only, including when running from a downloaded folder.
    static class Sql
    {
        const string Library = "winsqlite3.dll";
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_open_v2(byte[] file, out IntPtr db, int flags, IntPtr vfs);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int length, out IntPtr stmt, IntPtr tail);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_step(IntPtr stmt);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern IntPtr sqlite3_column_text(IntPtr stmt, int column);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_column_bytes(IntPtr stmt, int column);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_finalize(IntPtr stmt);
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
        public static extern int sqlite3_close(IntPtr db);
    }

    static bool Linked(string path)
    {
        for (string p = path; !String.IsNullOrEmpty(p); p = Path.GetDirectoryName(p))
            if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0) return true;
        return false;
    }

    string Diagnostics(string path)
    {
        // A developer build and an installed plugin can have different IDs.
        // Keep the database query narrow and accept only known diagnostic lines.
        const string query = @"SELECT CAST(Value AS TEXT) FROM DataStore
            WHERE Key = 'diagnostics.v1' AND length(CAST(Value AS BLOB)) <= 2048
              AND instr(CAST(Value AS TEXT), '[BetterUI - Grim Gem and Portal ') = 1
            LIMIT 16;";
        const string failed = "Read failed. Quit RuneScape and retry.";
        IntPtr db = IntPtr.Zero, stmt = IntPtr.Zero;
        try
        {
            if (!File.Exists(path)) return "Database not found.";
            if (Linked(path)) return "Skipped linked database.";
            foreach (string ext in new[] { "-wal", "-shm", "-journal" })
                if (File.Exists(path + ext) && Linked(path + ext)) return "Skipped linked database.";

            const int readOnly = 1, row = 100, done = 101;
            if (Sql.sqlite3_open_v2(Encoding.UTF8.GetBytes(path + "\0"), out db, readOnly, IntPtr.Zero) != 0)
                return failed;
            if (Sql.sqlite3_prepare_v2(db, Encoding.UTF8.GetBytes(query + "\0"), -1, out stmt, IntPtr.Zero) != 0)
                return failed;
            var records = new List<string>();
            int rc;
            while ((rc = Sql.sqlite3_step(stmt)) == row)
            {
                IntPtr raw = Sql.sqlite3_column_text(stmt, 0);
                int length = Sql.sqlite3_column_bytes(stmt, 0);
                if (raw == IntPtr.Zero || length < 1 || length > 2048) continue;
                var bytes = new byte[length];
                Marshal.Copy(raw, bytes, 0, length);
                foreach (string line in Encoding.UTF8.GetString(bytes).Split('\n'))
                {
                    if (line.Length > 256) continue;
                    Match match = rules["record"].Match(line);
                    if (match.Success && messages.Contains(match.Groups[1].Value)) records.Add(line);
                }
            }
            if (rc != done) return failed;
            return records.Count == 0 ? "No recognised saved diagnostics." : String.Join(Environment.NewLine, records);
        }
        catch (DllNotFoundException) { return "Windows SQLite is unavailable."; }
        catch (EntryPointNotFoundException) { return "Windows SQLite is incompatible."; }
        catch (IOException) { return failed; }
        catch (UnauthorizedAccessException) { return failed; }
        finally
        {
            if (stmt != IntPtr.Zero) Sql.sqlite3_finalize(stmt);
            if (db != IntPtr.Zero) Sql.sqlite3_close(db);
        }
    }

    sealed class LogFile
    {
        public string Path, Source;
        public DateTime Modified;
    }

    // Start only at a Jagex or RuneScape application folder. Never follow links
    // or descend into launcher web caches, browser storage or profile data.
    void Scan(DirectoryInfo dir, string source, bool inLogs, int depth)
    {
        if (depth > 12 || !seen.Add(dir.FullName)) return;
        try
        {
            if (!dir.Exists || Linked(dir.FullName)) return;
            foreach (FileSystemInfo entry in dir.EnumerateFileSystemInfos())
            {
                string name = entry.Name;
                if (name.StartsWith(".") || rules["skip"].IsMatch(name) ||
                    (entry.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                string lower = name.ToLowerInvariant();
                if (entry is DirectoryInfo)
                {
                    string group = lower.Contains("launcher") ? "Launcher" :
                        lower == "runescape-beta" ? "RuneScape-BETA" :
                        lower == "runescape" ? "RuneScape" : source;
                    Scan((DirectoryInfo)entry, group, inLogs || rules["logdir"].IsMatch(name), depth + 1);
                    continue;
                }
                if (!rules["logfile"].IsMatch(name) && !(inLogs && lower.EndsWith(".txt"))) continue;
                if (!inLogs && depth != 0 && !Regex.IsMatch(lower, @"^(rs2client|runescape|launcher)[._-]") &&
                    !Regex.IsMatch(dir.Name, @"^(RuneScape(-BETA)?|launcher)$", RegexOptions.IgnoreCase)) continue;
                DateTime modified = entry.LastWriteTimeUtc;
                if (modified > now || modified < now.AddHours(-72) || ((FileInfo)entry).Length == 0) continue;
                logs.Add(new LogFile { Path = entry.FullName, Source = source, Modified = modified });
            }
        }
        catch (IOException) { unreadable++; }
        catch (UnauthorizedAccessException) { unreadable++; }
    }

    void Discover(string root)
    {
        if (String.IsNullOrEmpty(root) || !Directory.Exists(root)) return;
        try
        {
            if (Linked(root)) return;
            foreach (var dir in new DirectoryInfo(root).EnumerateDirectories())
                if (rules["root"].IsMatch(dir.Name) && !rules["skip"].IsMatch(dir.Name))
                    Scan(dir, dir.Name.ToLowerInvariant().Contains("launcher") ? "Launcher" : "Jagex", false, 0);
        }
        catch (IOException) { unreadable++; }
        catch (UnauthorizedAccessException) { unreadable++; }
    }

    string Excerpt(string path)
    {
        try
        {
            if (Linked(path)) return null;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new BinaryReader(stream))
            {
                long offset = Math.Max(0, stream.Length - TailBytes);
                stream.Position = offset;
                var bytes = reader.ReadBytes(TailBytes);
                if (Array.IndexOf(bytes, (byte)0) >= 0) return null;
                string[] lines = Encoding.UTF8.GetString(bytes).Split('\n');
                var output = new StringBuilder();
                // A clipped first line could lose the marker identifying sensitive data.
                for (int i = offset > 0 ? 1 : 0; i < lines.Length; i++)
                {
                    string line = lines[i].TrimEnd('\r');
                    if (line.Length <= 1024 && !String.IsNullOrWhiteSpace(line) && !rules["private"].IsMatch(line))
                        output.AppendLine(line);
                }
                return output.ToString();
            }
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    static string Utc(DateTime t) { return t.ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture); }

    string Export()
    {
        string home = Environment.GetEnvironmentVariable("USERPROFILE");
        string common = Environment.GetEnvironmentVariable("ProgramData");
        if (String.IsNullOrEmpty(home) || String.IsNullOrEmpty(common)) throw new IOException("Profile unavailable.");
        string jagex = Environment.GetEnvironmentVariable("RS3_JAGEX_ROOT");
        if (String.IsNullOrEmpty(jagex)) jagex = Path.Combine(common, "Jagex");
        jagex = jagex.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!Path.IsPathRooted(jagex) || !String.Equals(Path.GetFileName(jagex), "Jagex", StringComparison.OrdinalIgnoreCase))
            throw new IOException("Choose an absolute Jagex folder.");
        string root = Path.Combine(home, "RS3 Log Reports");
        Directory.CreateDirectory(root);
        if (Linked(root)) throw new IOException("Cannot save reports through links.");
        string folder = Path.Combine(root, now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
            + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(folder);
        using (var summary = new StreamWriter(Path.Combine(folder, "BetterUI.txt")))
        {
            summary.WriteLine("BetterUI - Grim Gem and Portal | Windows | " + Utc(now));
            foreach (string client in new[] { "RuneScape", "RuneScape-BETA" })
            {
                string path = Path.Combine(jagex, client, "plugins", "PluginData.db");
                string result = Diagnostics(path);
                summary.WriteLine();
                summary.WriteLine("[" + client + "]");
                summary.WriteLine(result);
                Console.WriteLine(client + " - " + (result.StartsWith("[") ? "Saved diagnostics found." : result));
            }
        }

        Scan(new DirectoryInfo(jagex), "Jagex", false, 0);
        Discover(common);
        Discover(Environment.GetEnvironmentVariable("ProgramFiles"));
        Discover(Environment.GetEnvironmentVariable("ProgramFiles(x86)"));
        Discover(Environment.GetEnvironmentVariable("LOCALAPPDATA"));
        Discover(Environment.GetEnvironmentVariable("APPDATA"));
        Scan(new DirectoryInfo(Path.Combine(home, "Jagex")), "Jagex", false, 0);
        logs.Sort((a, b) => a.Modified == b.Modified ? String.CompareOrdinal(a.Path, b.Path) : b.Modified.CompareTo(a.Modified));
        using (var report = new StreamWriter(Path.Combine(folder, "Jagex-review.txt")))
        {
            report.WriteLine("Private. Review before sharing. Sensitive lines may remain.");
            report.WriteLine("Windows | " + Utc(now) + " | last 72 hours | up to 128 KiB per file");
            int saved = 0, empty = 0;
            foreach (LogFile file in logs)
            {
                if (saved >= MaxFiles) break;
                string body = Excerpt(file.Path);
                if (body == null) { unreadable++; continue; }
                if (body.Length == 0) { empty++; continue; }
                report.WriteLine();
                report.WriteLine("--- " + file.Source + " #" + (++saved) + " | modified " + Utc(file.Modified) + " ---");
                report.Write(body);
            }
            string counts = "Recent candidates: " + logs.Count + ". Excerpts: " + saved +
                ". Filtered: " + empty + ". Unreadable or binary: " + unreadable + ".";
            report.WriteLine();
            report.WriteLine(counts);
            Console.WriteLine(counts);
        }
        Console.WriteLine("Start with BetterUI.txt. Never share PluginData.db. Nothing was uploaded.");
        return folder;
    }

    public static string Run(string folder) { return new RS3Reader(folder).Export(); }
}
