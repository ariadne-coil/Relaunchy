// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Relaunchy.Plugins;

/// <param name="Keyword">The short name that searches with this bookmark, empty for most.</param>
internal sealed record Bookmark(string Name, string Url, string Keyword = "");

/// <summary>Reads the bookmarks of the installed browsers. Their files are only ever read.</summary>
internal static partial class Bookmarks
{
    public static IEnumerable<Bookmark> All(bool firefox, bool chrome, bool edge, Action<string> log)
    {
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var marks = new List<Bookmark>();
        void Try(string what, Action action) { try { action(); } catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException or ExternalException) { log($"Bookmarks of {what}: {e.Message}"); } }

        var chromium = new List<string>();
        if (chrome) chromium.AddRange([@"Google\Chrome", @"BraveSoftware\Brave-Browser", "Vivaldi", "Chromium"]);
        if (edge) chromium.Add(@"Microsoft\Edge");
        foreach (var browser in chromium)
            if (Path.Combine(local, browser, "User Data") is var root && Directory.Exists(root))
                foreach (var profile in Directory.GetDirectories(root).Where(p => File.Exists(Path.Combine(p, "Bookmarks"))))
                    Try(browser, () => marks.AddRange(ReadChromium(File.ReadAllBytes(Path.Combine(profile, "Bookmarks")))));

        if (firefox && Path.Combine(roaming, @"Mozilla\Firefox\Profiles") is var profiles && Directory.Exists(profiles))
            foreach (var profile in Directory.GetDirectories(profiles).Where(p => File.Exists(Path.Combine(p, "places.sqlite"))))
                Try("Firefox", () => marks.AddRange(ReadFirefox(Path.Combine(profile, "places.sqlite"))));

        return marks.Where(m => m.Name.Trim().Length > 0 || m.Keyword.Length > 0);
    }

    internal static List<Bookmark> ReadChromium(byte[] json)
    {
        var marks = new List<Bookmark>();
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.TryGetProperty("roots", out var roots) && roots.ValueKind == JsonValueKind.Object)
            foreach (var root in roots.EnumerateObject()) Walk(root.Value);
        return marks;

        void Walk(JsonElement node)
        {
            if (node.ValueKind != JsonValueKind.Object) return;
            if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
                foreach (var child in children.EnumerateArray()) Walk(child);
            else if (node.TryGetProperty("url", out var url) && node.TryGetProperty("name", out var name) && IsWebAddress(url.GetString()))
                marks.Add(new Bookmark(name.GetString() ?? "", url.GetString()!));
        }
    }

    // Bookmarks can hold scripts and browser-internal addresses, which only work inside the browser.
    private static bool IsWebAddress(string? url) =>
        url is not null && (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    private static List<Bookmark> ReadFirefox(string file)
    {
        var marks = new List<Bookmark>();
        // "immutable" opens the database without locks, so it works while Firefox runs and cannot disturb it.
        string uri = "file:" + Uri.EscapeDataString(file.Replace('\\', '/')).Replace("%2F", "/").Replace("%3A", ":") + "?immutable=1";
        const int READONLY = 1, URI = 0x40;
        int error = sqlite3_open_v2(uri, out var db, READONLY | URI, null);
        try
        {
            if (error != 0) throw new IOException($"SQLite error {error}");
            Query(db, "SELECT b.title, p.url FROM moz_bookmarks b JOIN moz_places p ON b.fk = p.id WHERE b.type = 1 AND b.title IS NOT NULL",
                (title, url) => { if (IsWebAddress(url) && !url.Contains("%s")) marks.Add(new Bookmark(title, url)); });
            Query(db, "SELECT k.keyword, p.url FROM moz_keywords k JOIN moz_places p ON k.place_id = p.id",
                (keyword, url) => { if (IsWebAddress(url)) marks.Add(new Bookmark("", url, keyword)); });
        }
        finally { sqlite3_close_v2(db); }
        return marks;
    }

    private static void Query(IntPtr db, string sql, Action<string, string> row)
    {
        int error = sqlite3_prepare_v2(db, sql, -1, out var statement, IntPtr.Zero);
        if (error != 0) throw new IOException($"SQLite error {error}");
        try
        {
            while (sqlite3_step(statement) == 100)
                row(Marshal.PtrToStringUTF8(sqlite3_column_text(statement, 0)) ?? "", Marshal.PtrToStringUTF8(sqlite3_column_text(statement, 1)) ?? "");
        }
        finally { sqlite3_finalize(statement); }
    }

    // The copy of SQLite that comes with Windows.
    private const string Sqlite = "winsqlite3";
    [LibraryImport(Sqlite, StringMarshalling = StringMarshalling.Utf8)] private static partial int sqlite3_open_v2(string file, out IntPtr db, int flags, string? vfs);
    [LibraryImport(Sqlite, StringMarshalling = StringMarshalling.Utf8)] private static partial int sqlite3_prepare_v2(IntPtr db, string sql, int length, out IntPtr statement, IntPtr tail);
    [LibraryImport(Sqlite)] private static partial int sqlite3_step(IntPtr statement);
    [LibraryImport(Sqlite)] private static partial IntPtr sqlite3_column_text(IntPtr statement, int column);
    [LibraryImport(Sqlite)] private static partial int sqlite3_finalize(IntPtr statement);
    [LibraryImport(Sqlite)] private static partial int sqlite3_close_v2(IntPtr db);
}
