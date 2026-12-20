// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Relaunchy.Core;
using Relaunchy.Sdk;

namespace Relaunchy.Platform;

/// <summary>
/// Loads icons in the background and keeps them in memory. The newest request is served first, because it belongs to
/// what is on the screen now.
/// </summary>
internal sealed class IconService(Dispatcher dispatcher, Func<string, ImageSource?> findResource)
{
    private const int Workers = 3, MaxWorkers = 10, MaxCached = 600;
    private static readonly TimeSpan StuckAfter = TimeSpan.FromSeconds(3);

    private readonly record struct Key(string Source, int Size, bool OnLight);
    private sealed class Request(Key key, CatItem item) { public readonly Key Key = key; public readonly CatItem Item = item; public Action<ImageSource>? Done; }

    private readonly Lock _lock = new();
    private readonly LinkedList<Request> _queue = new();
    private readonly Dictionary<Key, Request> _waiting = [];
    private readonly Dictionary<Key, (ImageSource Image, LinkedListNode<Key> Age)> _cache = [];
    private readonly LinkedList<Key> _ages = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly Dictionary<int, DateTime> _busySince = [];
    private int _workers;

    /// <summary>
    /// Returns the icon when it is in memory. Otherwise returns null and calls <paramref name="done"/> on the UI
    /// thread once it has been loaded.
    /// </summary>
    /// <param name="item">The item to get the icon for.</param>
    /// <param name="size">Edge length in physical pixels.</param>
    /// <param name="onLight">Whether the icon will be drawn on a light background.</param>
    /// <param name="done">Receives the icon.</param>
    public ImageSource? Get(CatItem item, int size, bool onLight, Action<ImageSource> done)
    {
        string source = item.Icon.Length > 0 ? item.Icon : item.FullPath;
        if (source.StartsWith("res:") && findResource(source[4..]) is { } vector) return vector;

        var key = new Key(source, size, onLight);
        lock (_lock)
        {
            if (_cache.TryGetValue(key, out var hit)) { _ages.Remove(hit.Age); _ages.AddFirst(hit.Age); return hit.Image; }
            if (_waiting.TryGetValue(key, out var same)) { same.Done += done; return null; }
            var request = new Request(key, item) { Done = done };
            _waiting[key] = request;
            _queue.AddFirst(request);

            // An icon on a sleeping or unreachable drive can block a worker for a long time. Others take over then.
            var now = DateTime.UtcNow;
            int stuck = _busySince.Values.Count(since => now - since > StuckAfter);
            if (_workers - stuck < Workers && _workers < MaxWorkers) StartWorker();
        }
        _signal.Release();
        return null;
    }

    public void Clear() { lock (_lock) { _cache.Clear(); _ages.Clear(); } }

    private void StartWorker()
    {
        _workers++;
        var thread = new Thread(Work) { IsBackground = true, Name = "Icons", Priority = ThreadPriority.BelowNormal };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private void Work()
    {
        int id = Environment.CurrentManagedThreadId;
        while (true)
        {
            _signal.Wait();
            Request request;
            lock (_lock)
            {
                if (_queue.First is not { } first) continue;
                request = first.Value;
                _queue.RemoveFirst();
                _busySince[id] = DateTime.UtcNow;
            }
            ImageSource? image = null;
            try { image = Load(request.Key, request.Item); }
            catch (Exception e) { Log.Info($"No icon for {request.Key.Source}: {e.Message}"); }

            Action<ImageSource>? done;
            lock (_lock)
            {
                _busySince.Remove(id);
                _waiting.Remove(request.Key);
                done = request.Done;
                if (image is not null)
                {
                    _cache[request.Key] = (image, _ages.AddFirst(request.Key));
                    if (_cache.Count > MaxCached) { _cache.Remove(_ages.Last!.Value); _ages.RemoveLast(); }
                }
            }
            if (image is not null && done is not null) dispatcher.BeginInvoke(DispatcherPriority.Render, () => done(image));
        }
    }

    private static ImageSource? Load(Key key, CatItem item)
    {
        string source = Environment.ExpandEnvironmentVariables(key.Source);
        BitmapSource? image = null;

        int comma = source.LastIndexOf(',');
        if (item.Icon.Length > 0 && comma > 0 && int.TryParse(source[(comma + 1)..], out int index)) image = ShellIcons.FromResource(source[..comma], index, key.Size);
        else if (item.Icon.Length > 0 && Path.GetExtension(source).ToLowerInvariant() is ".png" or ".ico" or ".jpg" or ".jpeg" or ".gif" or ".bmp" && File.Exists(source))
            image = ShellIcons.FromImageFile(source, key.Size);

        // Shortcuts often outlive the icon file they name. The shell then shows a blank page, but the program has an icon too.
        if (item.Icon.Length == 0 && ShellFolders.ReadLink(source) is { IconFile.Length: > 0, Target.Length: > 0 } link && !File.Exists(link.IconFile) && File.Exists(link.Target))
            source = link.Target;

        image ??= ShellIcons.FromShell(source, key.Size);
        if (image is null && source.Contains("://")) image = ShellIcons.ForFileType("link.url", directory: false);
        image ??= ShellIcons.ForFileType(source, directory: source.EndsWith('\\'));
        return image is null ? null : IconContrast.Adapt(image, key.OnLight);
    }
}

/// <summary>
/// Some Store apps only have a plain white icon, meant for the dark task bar. On a light skin it would be invisible,
/// and a plain black one would be on a dark skin. Such single-colour icons get inverted.
/// </summary>
internal static class IconContrast
{
    private const double Share = 0.97;

    public static BitmapSource Adapt(BitmapSource image, bool onLight)
    {
        var source = image.Format == PixelFormats.Pbgra32 ? image : new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
        int stride = source.PixelWidth * 4;
        var pixels = new byte[stride * source.PixelHeight];
        source.CopyPixels(pixels, stride, 0);

        int visible = 0, clashing = 0;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int alpha = pixels[i + 3];
            if (alpha < 48) continue;
            visible++;
            int min = Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2])) * 255 / alpha;
            int max = Math.Max(pixels[i], Math.Max(pixels[i + 1], pixels[i + 2])) * 255 / alpha;
            if (onLight ? min > 225 : max < 40) clashing++;
        }
        // An icon that fills its whole square is a white tile with nothing on it, or a photo. Leave those alone.
        if (visible == 0 || clashing < visible * Share || visible > pixels.Length / 4 * 0.95) return image;

        for (int i = 0; i < pixels.Length; i += 4)
            for (int c = 0; c < 3; c++) pixels[i + c] = (byte)Math.Max(0, pixels[i + 3] - pixels[i + c]);
        var result = BitmapSource.Create(source.PixelWidth, source.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, pixels, stride);
        result.Freeze();
        return result;
    }
}
