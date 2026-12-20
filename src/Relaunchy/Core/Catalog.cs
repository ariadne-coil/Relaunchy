// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.IO.Compression;
using Relaunchy.Sdk;

namespace Relaunchy.Core;

/// <summary>
/// All known items. The UI thread searches while a background thread rebuilds: a scan collects its items separately
/// and then swaps them in, so a search never waits for a scan and never sees half of one.
/// </summary>
internal sealed class Catalog
{
    private const int FileVersion = 1;
    private readonly Lock _lock = new();
    private Dictionary<CatItem, CatItem> _items = [];

    public int Count { get { lock (_lock) return _items.Count; } }

    public List<CatItem> Snapshot() { lock (_lock) return [.. _items.Values]; }

    /// <summary>The best matches for a text, best first.</summary>
    public List<CatItem> Search(string text, int max)
    {
        string search = text.ToLowerInvariant();
        if (search.Length == 0) return [];
        var matches = new List<CatItem>();
        lock (_lock)
            foreach (var item in _items.Values)
                if (Matcher.Matches(item.LowName, search)) matches.Add(item);
        matches.Sort((a, b) => Matcher.Compare(a, b, search));
        return matches.Take(max).Select(i => i.Clone()).ToList();
    }

    /// <summary>Replaces the contents with the result of a scan. Launch counts carry over.</summary>
    public void Replace(IEnumerable<CatItem> scanned)
    {
        var fresh = new Dictionary<CatItem, CatItem>();
        foreach (var item in scanned) fresh.TryAdd(item, item);
        lock (_lock)
        {
            foreach (var old in _items.Values)
                if (old.Usage != 0 && fresh.TryGetValue(old, out var item)) item.Usage = old.Usage;
            _items = fresh;
        }
    }

    public void IncrementUsage(CatItem item) => ChangeUsage(item, u => u < 0 ? 1 : u + 1);

    /// <summary>Shift+Delete: the item sorts below everything that was not demoted, and lower each time.</summary>
    public void Demote(CatItem item) => ChangeUsage(item, u => u > 0 ? -1 : u - 1);

    private void ChangeUsage(CatItem item, Func<int, int> change)
    {
        lock (_lock) if (_items.TryGetValue(item, out var stored)) stored.Usage = change(stored.Usage);
    }

    // ---- file --------------------------------------------------------------------------------------------------

    public bool Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return false;
            using var reader = new BinaryReader(new GZipStream(File.OpenRead(file), CompressionMode.Decompress));
            if (reader.ReadInt32() != FileVersion) return false;
            int count = reader.ReadInt32();
            var items = new Dictionary<CatItem, CatItem>();
            for (int i = 0; i < count; i++)
            {
                var item = new CatItem(reader.ReadString(), reader.ReadString(), reader.ReadString(), reader.ReadString())
                { Detail = reader.ReadString(), Usage = reader.ReadInt32() };
                items.TryAdd(item, item);
            }
            lock (_lock) _items = items;
            return true;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or FormatException)
        {
            Log.Error("Could not read the catalog, it will be rebuilt", e);
            return false;
        }
    }

    public void Save(string file)
    {
        var items = Snapshot();
        using var buffer = new MemoryStream();
        using (var writer = new BinaryWriter(new GZipStream(buffer, CompressionLevel.Fastest, leaveOpen: true)))
        {
            writer.Write(FileVersion);
            writer.Write(items.Count);
            foreach (var i in items)
            {
                writer.Write(i.FullPath); writer.Write(i.ShortName); writer.Write(i.Owner); writer.Write(i.Icon);
                writer.Write(i.Detail); writer.Write(i.Usage);
            }
        }
        SafeFile.WriteAllBytes(file, buffer.ToArray());
    }
}
