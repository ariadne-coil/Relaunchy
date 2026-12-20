// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;

namespace Relaunchy.Core;

/// <summary>A small log file next to the settings. Errors are always written; details only with /log.</summary>
internal static class Log
{
    private const long MaxSize = 1024 * 1024;
    private static readonly Lock Gate = new();
    private static string? _file;

    public static bool Verbose { get; set; }

    public static void Open(string file)
    {
        _file = file;
        try { if (File.Exists(file) && new FileInfo(file).Length > MaxSize) File.Move(file, file + ".old", true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static void Info(string message) { if (Verbose) Write("info ", message); }
    public static void Error(string message, Exception? e = null) => Write("ERROR", e is null ? message : $"{message}: {e}");

    private static void Write(string level, string message)
    {
        if (_file is null) return;
        lock (Gate)
        {
            // Logging must never be what takes the launcher down.
            try { File.AppendAllText(_file, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}{Environment.NewLine}"); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
