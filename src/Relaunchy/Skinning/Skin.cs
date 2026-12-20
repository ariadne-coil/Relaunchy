// SPDX-License-Identifier: GPL-2.0-or-later
// Loading follows LaunchyWidget::applySkin in Launchy's main.cpp, Copyright (C) 2007-2010 Josh Karlin, Simon Capewell.
using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Relaunchy.Core;
using FilePaths = System.IO.Path;

namespace Relaunchy.Skinning;

/// <summary>The parts a scroll bar consists of.</summary>
internal sealed record ScrollBarStyle(double Width, SkinStyle Track, SkinStyle Handle, SkinStyle Up, SkinStyle Down, double UpHeight, double DownHeight);

/// <summary>An animation shown while the catalog is being scanned.</summary>
internal sealed record Spinner(ImageSource[] Frames, TimeSpan Delay);

/// <summary>
/// A skin folder: "style.qss" plus images, in the format of Launchy 2.x. Skins from Launchy 2.0 that keep their
/// layout in "misc.txt" load too. As an extension, "frame@2x.png" and "frame@3x.png" are used on high-DPI screens.
/// </summary>
internal sealed class Skin
{
    private static readonly string[] ListTypes = ["QListWidget", "QListView", "QAbstractItemView", "QAbstractScrollArea", "QFrame", "QWidget"];
    private static readonly string[] ButtonTypes = ["QPushButton", "QAbstractButton", "QWidget"];
    private static readonly string[] LabelTypes = ["QLabel", "QFrame", "QWidget"];

    public string Name { get; }
    public string Folder { get; }
    public string Author { get; private set; } = "";
    public Size WindowSize { get; private set; }
    public ImageSource? Frame { get; private set; }
    public Spinner? Spinner { get; private set; }

    public SkinStyle Window { get; private set; } = new();
    public SkinStyle Input { get; private set; } = new();
    public SkinStyle Output { get; private set; } = new();
    public SkinStyle OutputIcon { get; private set; } = new();
    public SkinStyle SpinnerBox { get; private set; } = new();
    public SkinStyle List { get; private set; } = new();
    public SkinStyle Item { get; private set; } = new();
    public SkinStyle SelectedItem { get; private set; } = new();
    public SkinStyle Path { get; private set; } = new();
    public Brush SelectedPathBrush { get; private set; } = Brushes.White;
    public ScrollBarStyle ScrollBar { get; private set; } = null!;

    /// <summary>Normal, hovered and pressed looks of the two buttons.</summary>
    public SkinStyle[] OptionsButton { get; private set; } = [];
    public SkinStyle[] CloseButton { get; private set; } = [];

    /// <summary>Whether icons are drawn on something light: in the output field, in the list and in its selected row.</summary>
    public bool OutputIconOnLight { get; private set; } = true;
    public bool ListOnLight { get; private set; } = true;
    public bool SelectionOnLight { get; private set; }

    private readonly double _scale;

    private Skin(string folder, double scale)
    {
        Folder = folder;
        Name = new DirectoryInfo(folder).Name;
        _scale = scale;
    }

    // ---- finding -----------------------------------------------------------------------------------------------

    public static string? Find(string name, IEnumerable<string> directories) =>
        name.Length == 0 || name.IndexOfAny(FilePaths.GetInvalidFileNameChars()) >= 0 ? null
        : directories.Select(d => FilePaths.Combine(d, name)).FirstOrDefault(d => File.Exists(FilePaths.Combine(d, "style.qss")));

    public static List<string> Names(IEnumerable<string> directories) =>
        [.. directories.Where(Directory.Exists).SelectMany(Directory.GetDirectories)
            .Where(d => File.Exists(FilePaths.Combine(d, "style.qss"))).Select(d => FilePaths.GetFileName(d))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>Installs a skin from a .zip file, which may hold the files directly or in a folder.</summary>
    /// <returns>The name of the new skin.</returns>
    public static string Install(string zipFile, string skinDirectory)
    {
        using var zip = ZipFile.OpenRead(zipFile);
        var style = zip.Entries.Where(e => e.Name.Equals("style.qss", StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.FullName.Length).FirstOrDefault()
            ?? throw new InvalidDataException("The file does not contain a style.qss, so it is not a Launchy skin.");
        string root = style.FullName[..^style.Name.Length];
        string name = root.TrimEnd('/', '\\').Split('/', '\\').Last();
        if (name.Length == 0 || name.StartsWith('.')) name = FilePaths.GetFileNameWithoutExtension(zipFile);
        string target = FilePaths.GetFullPath(FilePaths.Combine(skinDirectory, name));
        Directory.CreateDirectory(target);
        foreach (var entry in zip.Entries)
        {
            if (entry.Name.Length == 0 || !entry.FullName.StartsWith(root, StringComparison.Ordinal)) continue;
            string file = FilePaths.GetFullPath(FilePaths.Combine(target, entry.FullName[root.Length..]));
            // An archive can name files "..\..\something". They must not end up outside the skin's own folder.
            if (!file.StartsWith(target + "\\", StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(FilePaths.GetDirectoryName(file)!);
            entry.ExtractToFile(file, overwrite: true);
        }
        return name;
    }

    // ---- loading -----------------------------------------------------------------------------------------------

    /// <param name="folder">The skin's folder.</param>
    /// <param name="scale">Physical pixels per unit, to choose between images of different resolution.</param>
    public static Skin Load(string folder, double scale)
    {
        var skin = new Skin(folder, scale);
        skin.Load();
        return skin;
    }

    private string FilePath(string name) => FilePaths.Combine(Folder, name.Replace('/', '\\'));

    private void Load()
    {
        var sheet = QssSheet.Parse(File.ReadAllText(FilePath("style.qss")));
        SkinStyle Get(string[] types, string id, string sub = "", params string[] states) => SkinStyle.From(sheet.Match(types, id, sub, states), LoadImage);

        Window = Get(["LaunchyWidget", "QWidget"], "launchy");
        Input = Get(["QLineEdit", "QWidget"], "input");
        Output = Get(LabelTypes, "output");
        OutputIcon = Get(LabelTypes, "outputIcon");
        SpinnerBox = Get(LabelTypes, "workingAnimation");
        List = Get(ListTypes, "alternatives");
        Item = Get(ListTypes, "alternatives", "item");
        SelectedItem = Get(ListTypes, "alternatives", "item", "selected");
        Path = Get(LabelTypes, "alternativesPath");
        var selectedPath = Get(LabelTypes, "alternativesPath", "", "selected");
        OptionsButton = [Get(ButtonTypes, "opsButton"), Get(ButtonTypes, "opsButton", "", "hover"), Get(ButtonTypes, "opsButton", "", "hover", "pressed")];
        CloseButton = [Get(ButtonTypes, "closeButton"), Get(ButtonTypes, "closeButton", "", "hover"), Get(ButtonTypes, "closeButton", "", "hover", "pressed")];
        LoadScrollBar(sub => Get(["QScrollBar", "QAbstractSlider", "QWidget"], "altScroll", sub, "vertical"));

        if (File.Exists(FilePath("misc.txt"))) LoadLegacyLayout(File.ReadAllLines(FilePath("misc.txt")), selectedPath);

        SelectedItem.Background ??= List.SelectionBackground ?? SystemColors.HighlightBrush;
        // An item style for all rows also colours the selected one, unless the skin says otherwise.
        if (SelectedItem.Foreground is null || SelectedItem.Foreground.ToString() == Item.Foreground?.ToString())
            SelectedItem.Foreground = List.SelectionForeground ?? SelectedItem.Foreground ?? SystemColors.HighlightTextBrush;
        List.Foreground ??= SystemColors.WindowTextBrush;
        List.Background ??= SystemColors.WindowBrush;
        Path.Foreground ??= List.Foreground;
        Path.FontFamily ??= List.FontFamily;
        Path.FontSize ??= Math.Max(9, (List.FontSize ?? 12) - 1);
        SelectedPathBrush = selectedPath.Foreground is { } p && p.ToString() != Path.Foreground.ToString() ? p : SelectedItem.Foreground;

        LoadFrame();
        WindowSize = Frame is not null ? new Size(Frame.Width, Frame.Height) : Window.Geometry?.Size ?? new Size(700, 110);
        if (File.Exists(FilePath("author.txt"))) Author = File.ReadAllText(FilePath("author.txt")).Trim();
        Spinner = LoadSpinner();
        ListOnLight = IsLight(List.Background);
        SelectionOnLight = IsLight(SelectedItem.Background);
        OutputIconOnLight = MeasureOutputBackground();
    }

    private void LoadScrollBar(Func<string, SkinStyle> get)
    {
        SkinStyle track = get(""), handle = get("handle"), up = get("sub-line"), down = get("add-line"), page = get("add-page");
        // In Qt the space above and below the handle are separate parts, and "image" belongs to the whole bar.
        track.Background = page.Background ?? track.Background;
        track.BackgroundImage = page.BackgroundImage ?? track.BackgroundImage ?? track.Image;
        track.Image = null;
        track.Margin = default; // its purpose is to make room for the arrow buttons
        bool plain = handle.Background is null && handle.BackgroundImage is null && handle.BorderImage is null && track.BackgroundImage is null;
        ScrollBar = new ScrollBarStyle(track.Width ?? (plain ? 10 : 16), track, handle, up, down, plain ? 0 : up.Height ?? 0, plain ? 0 : down.Height ?? 0);
    }

    /// <summary>Skins for Launchy 2.0 keep positions and a few colours in lines such as "input=10,20,300,18".</summary>
    private void LoadLegacyLayout(string[] lines, SkinStyle selectedPath)
    {
        foreach (var line in lines)
        {
            if (line.StartsWith(';') || line.Split('=') is not [var rawKey, var rawValue]) continue;
            string value = rawValue.Trim();
            var rect = QssValue.Rectangle(value);
            switch (rawKey.Trim().ToLowerInvariant())
            {
                case "input": Input.Geometry = rect; break;
                case "output": Output.Geometry = rect; break;
                case "icon": OutputIcon.Geometry = rect; break;
                case "alternatives": List.Geometry = rect; break;
                case "boundary": Window.Geometry = rect; break;
                case "optionsbutton": foreach (var b in OptionsButton) b.Geometry = rect; break;
                case "closebutton": foreach (var b in CloseButton) b.Geometry = rect; break;
                case "inputalignment": Input.SetAlignment(value); break;
                case "outputalignment": Output.SetAlignment(value); break;
                case "droppathcolor": Path.Foreground = LegacyColor(value) ?? Path.Foreground; break;
                case "droppathselcolor": selectedPath.Foreground = LegacyColor(value) ?? selectedPath.Foreground; break;
                case "droppathfamily": Path.FontFamily = QssValue.Family(value); break;
                case "droppathsize": Path.FontSize = QssValue.Number(value) * 96 / 72; break;
                case "droppathweight": Path.FontWeight = QssValue.Weight(value); break;
                case "droppathitalics": Path.FontStyle = value == "1" ? FontStyles.Italic : FontStyles.Normal; break;
            }
        }
        static Brush? LegacyColor(string text) => QssValue.Brush(text) ?? (text.Split(',').Length is 3 or 4 ? QssValue.Brush($"rgba({text})") : null);
    }

    private void LoadFrame()
    {
        if (LoadImage("frame.png") is { } frame) { Frame = frame; return; }
        if (LoadImage("background.png") is BitmapSource background)
        {
            if (LoadImage("mask.png") is BitmapSource mask) background = ApplyMask(background, mask);
            if (LoadImage("alpha.png") is { } border)
            {
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.DrawImage(background, new Rect(0, 0, background.Width, background.Height));
                    dc.DrawImage(border, new Rect(0, 0, border.Width, border.Height));
                }
                var target = new RenderTargetBitmap(background.PixelWidth, background.PixelHeight, background.DpiX, background.DpiY, PixelFormats.Pbgra32);
                target.Render(visual);
                target.Freeze();
                background = target;
            }
            Frame = background;
        }
        // The "_nc" files are for Windows versions without window compositing. Better those than nothing.
        else if (LoadImage("background_nc.png") is BitmapSource plain) Frame = LoadImage("mask_nc.png") is BitmapSource mask ? ApplyMask(plain, mask) : plain;
    }

    /// <summary>Black areas of the mask stay, white ones get cut out.</summary>
    private static BitmapSource ApplyMask(BitmapSource image, BitmapSource mask)
    {
        var (pixels, stride) = Pixels(image);
        var (cut, cutStride) = Pixels(mask);
        for (int y = 0; y < image.PixelHeight; y++)
            for (int x = 0; x < image.PixelWidth; x++)
            {
                int m = y * cutStride + x * 4;
                bool keep = x < mask.PixelWidth && y < mask.PixelHeight && cut[m + 3] > 127 && cut[m] + cut[m + 1] + cut[m + 2] < 3 * 128;
                if (!keep) Array.Clear(pixels, y * stride + x * 4, 4);
            }
        var result = BitmapSource.Create(image.PixelWidth, image.PixelHeight, image.DpiX, image.DpiY, PixelFormats.Pbgra32, null, pixels, stride);
        result.Freeze();
        return result;
    }

    private static (byte[] Data, int Stride) Pixels(BitmapSource image)
    {
        var source = new FormatConvertedBitmap(image, PixelFormats.Pbgra32, null, 0);
        int stride = source.PixelWidth * 4;
        var data = new byte[stride * source.PixelHeight];
        source.CopyPixels(data, stride, 0);
        return (data, stride);
    }

    /// <summary>Loads an image of the skin, in the best resolution there is for the screen. Null when it is missing.</summary>
    private ImageSource? LoadImage(string name)
    {
        if (FilePaths.GetExtension(name).Length == 0) return null;
        string file = FilePath(name);
        int[] factors = _scale > 2 ? [3, 2, 1] : _scale > 1 ? [2, 3, 1] : [1];
        foreach (int factor in factors)
        {
            string candidate = factor == 1 ? file : FilePaths.ChangeExtension(file, null) + $"@{factor}x" + FilePaths.GetExtension(file);
            if (!File.Exists(candidate)) continue;
            try { return Decode(File.ReadAllBytes(candidate), 96 * factor); }
            catch (Exception e) when (e is NotSupportedException or IOException or FormatException or UnauthorizedAccessException) { Log.Error($"Skin image {candidate}", e); }
        }
        return null;
    }

    /// <summary>Decodes with a fixed DPI value. The one in the file often is arbitrary and would change the size.</summary>
    private static BitmapSource Decode(byte[] data, double dpi)
    {
        var frame = BitmapFrame.Create(new MemoryStream(data), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var (pixels, stride) = Pixels(frame);
        var image = BitmapSource.Create(frame.PixelWidth, frame.PixelHeight, dpi, dpi, PixelFormats.Pbgra32, null, pixels, stride);
        image.Freeze();
        return image;
    }

    // ---- spinner -----------------------------------------------------------------------------------------------

    private Spinner? LoadSpinner()
    {
        try
        {
            string mng = FilePath("spinner.mng"), gif = FilePath("spinner.gif");
            if (File.Exists(mng)) return ReadMng(File.ReadAllBytes(mng));
            if (!File.Exists(gif)) return null;
            var decoder = new GifBitmapDecoder(new MemoryStream(File.ReadAllBytes(gif)), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            return new Spinner([.. decoder.Frames], TimeSpan.FromMilliseconds(80));
        }
        catch (Exception e) { Log.Error($"Spinner of skin {Name}", e); return null; }
    }

    /// <summary>
    /// Launchy's spinners are MNG files, which are little more than PNG images one after the other. This reads the
    /// images and the delay between them.
    /// </summary>
    internal static Spinner? ReadMng(byte[] data)
    {
        if (data.Length < 8 || data[0] != 0x8A || data[1] != 'M') return null;
        ReadOnlySpan<byte> pngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        var frames = new List<ImageSource>();
        MemoryStream? png = null;
        int ticksPerSecond = 100, delay = 10;
        for (int pos = 8; pos + 12 <= data.Length;)
        {
            int length = (int)Read32(data, pos);
            if (length < 0 || length > data.Length - pos - 12) break;
            string type = System.Text.Encoding.ASCII.GetString(data, pos + 4, 4);
            int body = pos + 8;
            switch (type)
            {
                case "MHDR" when length >= 12 && Read32(data, body + 8) is > 0 and < 100000 and var ticks: ticksPerSecond = (int)ticks; break;
                case "FRAM" when length > 1:
                    // Framing mode, a name ending in NUL, four change flags, then the delay if the first flag is set.
                    int flags = Array.IndexOf(data, (byte)0, body + 1, length - 1) + 1;
                    if (flags > 0 && flags + 8 <= body + length && data[flags] != 0) delay = (int)Math.Min(100000, Read32(data, flags + 4));
                    break;
                case "IHDR": png = new MemoryStream(); png.Write(pngSignature); break;
            }
            png?.Write(data, pos, 12 + length);
            if (type == "IEND" && png is not null) { frames.Add(Decode(png.ToArray(), 96)); png = null; }
            pos += 12 + length;
        }
        return frames.Count == 0 ? null : new Spinner([.. frames], TimeSpan.FromMilliseconds(Math.Clamp(1000.0 * delay / ticksPerSecond, 20, 1000)));
    }

    private static uint Read32(byte[] d, int i) => (uint)(d[i] << 24 | d[i + 1] << 16 | d[i + 2] << 8 | d[i + 3]);

    // ---- brightness --------------------------------------------------------------------------------------------

    private static double Luminance(double r, double g, double b) => (0.299 * r + 0.587 * g + 0.114 * b) / 255;

    private static bool IsLight(Brush? brush) => brush switch
    {
        SolidColorBrush s => Luminance(s.Color.R, s.Color.G, s.Color.B) > 0.5,
        GradientBrush g => g.GradientStops.Average(s => Luminance(s.Color.R, s.Color.G, s.Color.B)) > 0.5,
        _ => true,
    };

    /// <summary>Looks at the frame where the icon goes, because the style sheet says nothing about that.</summary>
    private bool MeasureOutputBackground()
    {
        if (OutputIcon.Geometry is not { } box) return true;
        if (Frame is not BitmapSource frame) return IsLight(Window.Background);
        double factor = frame.PixelWidth / frame.Width;
        var (pixels, stride) = Pixels(frame);
        double sum = 0;
        int count = 0;
        for (int y = Math.Max(0, (int)(box.Top * factor)); y < Math.Min(frame.PixelHeight, box.Bottom * factor); y++)
            for (int x = Math.Max(0, (int)(box.Left * factor)); x < Math.Min(frame.PixelWidth, box.Right * factor); x++)
            {
                int i = y * stride + x * 4;
                if (pixels[i + 3] < 64) continue;
                sum += Luminance(pixels[i + 2], pixels[i + 1], pixels[i]) * 255 / pixels[i + 3];
                count++;
            }
        return count == 0 || sum / count > 0.5;
    }
}
