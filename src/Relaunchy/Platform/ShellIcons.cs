// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static Relaunchy.Platform.Native;

namespace Relaunchy.Platform;

/// <summary>Loads icons at an exact pixel size. Slow, so only called from icon worker threads.</summary>
internal static class ShellIcons
{
    private const int SIIGBF_ICONONLY = 4, SIIGBF_SCALEUP = 0x100;

    /// <summary>The icon the shell shows for a file, folder, "shell:AppsFolder\id" or any other parsing name.</summary>
    public static BitmapSource? FromShell(string parsingName, int size)
    {
        if (SHCreateItemFromParsingName(parsingName, null, IID_IShellItemImageFactory, out var item) != 0) return null;
        try
        {
            int hr = ((IShellItemImageFactory)item).GetImage(new SIZE(size, size), SIIGBF_ICONONLY | SIIGBF_SCALEUP, out var bitmap);
            if (hr != 0 || bitmap == IntPtr.Zero) return null;
            try { return FromBitmap(bitmap); }
            finally { DeleteObject(bitmap); }
        }
        finally { Marshal.FinalReleaseComObject(item); }
    }

    /// <summary>The generic icon for a file type, which works for files that do not exist.</summary>
    public static BitmapSource? ForFileType(string path, bool directory)
    {
        const uint ICON = 0x100, USEFILEATTRIBUTES = 0x10;
        var info = new SHFILEINFOW();
        SHGetFileInfoW(path, directory ? 0x10u : 0x80u, ref info, Marshal.SizeOf<SHFILEINFOW>(), ICON | USEFILEATTRIBUTES);
        return FromIconHandle(info.hIcon);
    }

    /// <summary>An icon resource out of an .exe, .dll or .ico file.</summary>
    public static BitmapSource? FromResource(string file, int index, int size)
    {
        uint found = PrivateExtractIconsW(file, index, size, size, out var icon, out _, 1, 0);
        return found is 0 or 0xFFFFFFFF ? null : FromIconHandle(icon);
    }

    /// <summary>Any image WPF can decode. For .ico files the frame closest to the wanted size is used.</summary>
    public static BitmapSource? FromImageFile(string file, int size)
    {
        using var stream = File.OpenRead(file);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames.OrderBy(f => f.PixelWidth >= size ? f.PixelWidth - size : 10000 + size - f.PixelWidth).First();
        if (frame.PixelWidth > size * 2)
        {
            double factor = (double)size / Math.Max(frame.PixelWidth, frame.PixelHeight);
            frame = new TransformedBitmap(frame, new ScaleTransform(factor, factor));
        }
        // Copying detaches the result from the decoder and drops the file's own DPI value.
        var plain = new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0);
        var pixels = new byte[plain.PixelWidth * 4 * plain.PixelHeight];
        plain.CopyPixels(pixels, plain.PixelWidth * 4, 0);
        return Freeze(BitmapSource.Create(plain.PixelWidth, plain.PixelHeight, 96, 96, PixelFormats.Pbgra32, null, pixels, plain.PixelWidth * 4));
    }

    private static BitmapSource? FromIconHandle(IntPtr icon)
    {
        if (icon == IntPtr.Zero) return null;
        try { return Freeze(Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions())); }
        finally { DestroyIcon(icon); }
    }

    private static BitmapSource? FromBitmap(IntPtr bitmap)
    {
        if (GetObjectW(bitmap, Marshal.SizeOf<BITMAP>(), out var info) == 0 || info.bmWidth <= 0 || info.bmHeight == 0) return null;
        int width = info.bmWidth, height = Math.Abs(info.bmHeight), stride = width * 4;
        // A negative height asks for rows top-down, whatever order the bitmap uses. CreateBitmapSourceFromHBitmap
        // would lose the alpha channel, which is how icons end up with black boxes around them.
        var header = new BITMAPINFOHEADER { biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = width, biHeight = -height, biPlanes = 1, biBitCount = 32 };
        var pixels = new byte[stride * height];
        IntPtr dc = GetDC(IntPtr.Zero);
        try { if (GetDIBits(dc, bitmap, 0, (uint)height, pixels, ref header, 0) == 0) return null; }
        finally { ReleaseDC(IntPtr.Zero, dc); }

        bool hasAlpha = false;
        for (int i = 3; i < pixels.Length && !hasAlpha; i += 4) hasAlpha = pixels[i] != 0;
        // Very old icons come without an alpha channel at all; treat those as opaque, not as invisible.
        if (!hasAlpha) for (int i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        return Freeze(BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, pixels, stride));
    }

    private static BitmapSource Freeze(BitmapSource source)
    {
        source.Freeze();
        return source;
    }
}
