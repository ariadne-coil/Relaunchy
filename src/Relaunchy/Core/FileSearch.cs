// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Relaunchy.Platform;
using Relaunchy.Sdk;

namespace Relaunchy.Core;

/// <param name="Items">What was found, best first.</param>
/// <param name="SearchText">The part of the input that the names were matched against, for underlining.</param>
/// <param name="IsPath">True when Tab and backslash should complete the input as a path.</param>
internal sealed record FileSearchResult(List<CatItem> Items, string SearchText, bool IsPath);

/// <summary>Browses the file system from the input line: "C:\win", "~\doc", "\\server\share" and "\" for the drives.</summary>
internal static class FileSearch
{
    public const string Owner = "$file";
    private const int MaxItems = 2000;

    public static bool LooksLikePath(string text) =>
        text.Contains('\\') || text.StartsWith('~') || text.StartsWith('/') || text is [_, ':'] && char.IsAsciiLetter(text[0]) ||
        text is [_, ':', '/', ..] && char.IsAsciiLetter(text[0]);

    /// <summary>Can take long for network paths, so it belongs on a worker thread.</summary>
    public static FileSearchResult Search(string text, bool showHidden, bool browseNetwork, CancellationToken cancel)
    {
        string path = text.Replace('/', '\\');
        if (path.StartsWith('~')) path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + (path is ['~', '\\', ..] ? path[1..] : "\\" + path[1..]);
        if (path == "\\") return new(Drives(), "", false);
        if (path is [_, ':']) path += "\\";

        if (path.StartsWith(@"\\"))
        {
            if (!browseNetwork) return new([], "", false);
            var parts = path[2..].Split('\\');
            if (parts.Length == 1) return new(Filter(KnownServers().Select(s => Item(@"\\" + s, s)), parts[0], sort: true), parts[0], true);
            if (parts.Length == 2) return new(Filter(Shares(parts[0]).Select(s => Item($@"\\{parts[0]}\{s}", s)), parts[1], sort: true), parts[1], true);
        }

        int slash = path.LastIndexOf('\\');
        if (slash < 0) return new([], "", false);
        string directory = path[..(slash + 1)], filePart = path[(slash + 1)..];
        if (!Path.IsPathFullyQualified(directory) || !Directory.Exists(directory)) return new([], "", false);

        var folders = new List<CatItem>();
        var files = new List<CatItem>();
        bool wildcard = filePart.AsSpan().ContainsAny('*', '?');
        string search = filePart.ToLowerInvariant();
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = showHidden ? 0 : FileAttributes.Hidden };
        foreach (var entry in new DirectoryInfo(directory).EnumerateFileSystemInfos("*", options))
        {
            cancel.ThrowIfCancellationRequested();
            bool match = wildcard ? FileSystemName.MatchesSimpleExpression(filePart + "*", entry.Name) : Matcher.Matches(entry.Name.ToLowerInvariant(), search);
            if (!match) continue;
            bool isFolder = (entry.Attributes & FileAttributes.Directory) != 0;
            var list = isFolder ? folders : files;
            list.Add(Item(entry.FullName, entry.Name));
        }
        var items = folders.OrderBy(i => i.ShortName, NaturalComparer.Instance).Concat(files.OrderBy(i => i.ShortName, NaturalComparer.Instance)).Take(MaxItems).ToList();

        if (filePart.Length == 0)
        {
            // The folder itself comes first, so that Enter opens it.
            string name = new DirectoryInfo(directory).Name;
            items.Insert(0, Item(directory, name.Length > 0 ? name : directory));
        }
        else if (!wildcard) items.Sort((a, b) => Matcher.Compare(a, b, search));
        return new(items, wildcard ? "" : filePart, true);
    }

    private static CatItem Item(string path, string name) => new(path, name, Owner);

    private static List<CatItem> Filter(IEnumerable<CatItem> items, string text, bool sort)
    {
        string search = text.ToLowerInvariant();
        var list = items.Where(i => Matcher.Matches(i.LowName, search)).ToList();
        if (sort) list.Sort((a, b) => Matcher.Compare(a, b, search));
        return list;
    }

    private static List<CatItem> Drives()
    {
        var drives = new List<CatItem>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            string label = "";
            // Asking an unreachable network drive for its label can take half a minute.
            try { if (drive.DriveType != DriveType.Network && drive.IsReady) label = drive.VolumeLabel; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            drives.Add(Item(drive.Name, label.Length > 0 ? $"{label} ({drive.Name.TrimEnd('\\')})" : drive.Name));
        }
        return drives;
    }

    /// <summary>
    /// Servers this user has connected to. Scanning the network for computers relied on SMB 1, which Windows 11 does
    /// not have any more, and typing a server's name works whether it is listed or not.
    /// </summary>
    private static IEnumerable<string> KnownServers()
    {
        var servers = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var mounts = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\MountPoints2"))
            foreach (var name in mounts?.GetSubKeyNames() ?? [])
                if (name.StartsWith("##") && name[2..].Split('#') is [{ Length: > 0 } server, ..]) servers.Add(server);
        using var network = Registry.CurrentUser.OpenSubKey("Network");
        foreach (var letter in network?.GetSubKeyNames() ?? [])
        {
            using var drive = network!.OpenSubKey(letter);
            if (drive?.GetValue("RemotePath") is string remote && remote.TrimStart('\\').Split('\\') is [{ Length: > 0 } server, ..]) servers.Add(server);
        }
        return servers;
    }

    private static IEnumerable<string> Shares(string server)
    {
        const int MAX_PREFERRED_LENGTH = -1;
        var shares = new List<string>();
        if (Native.NetShareEnum(@"\\" + server, 1, out var buffer, MAX_PREFERRED_LENGTH, out int read, out _, IntPtr.Zero) != 0) return shares;
        try
        {
            int size = Marshal.SizeOf<Native.SHARE_INFO_1>();
            for (int i = 0; i < read; i++)
            {
                var share = Marshal.PtrToStructure<Native.SHARE_INFO_1>(buffer + i * size);
                if ((share.type & 0xFF) == 0 && !share.name.EndsWith('$')) shares.Add(share.name);
            }
        }
        finally { Native.NetApiBufferFree(buffer); }
        return shares;
    }
}
