// SPDX-License-Identifier: GPL-2.0-or-later
using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using Relaunchy.Core;
using static Relaunchy.Platform.Native;

namespace Relaunchy.Platform;

/// <summary>
/// Starts programs, documents, URLs and Store apps. The work happens on a separate STA thread, because a launch can
/// block for seconds on a sleeping disk, a virus scanner or an elevation prompt.
/// </summary>
internal sealed class ProgramLauncher
{
    private sealed record Job(string File, string Arguments, string Verb);

    private readonly BlockingCollection<Job> _jobs = [];
    private int _idle;

    /// <summary>A launch failed. Raised on a worker thread with a message for the user.</summary>
    public event Action<string>? Failed;

    public void Run(string file, string arguments = "", string verb = "")
    {
        const int ASFW_ANY = -1;
        // Only possible while we have the focus, so this must happen before the window hides.
        AllowSetForegroundWindow(ASFW_ANY);
        _jobs.Add(new Job(file, arguments, verb));
        // A launch that hangs, such as an unanswered elevation prompt, must not hold up the next one.
        if (Volatile.Read(ref _idle) < _jobs.Count) StartWorker();
    }

    private void StartWorker()
    {
        var thread = new Thread(Work) { IsBackground = true, Name = "Launch" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }

    private void Work()
    {
        while (true)
        {
            Interlocked.Increment(ref _idle);
            bool got = _jobs.TryTake(out var job, TimeSpan.FromSeconds(30));
            Interlocked.Decrement(ref _idle);
            if (!got)
            {
                // A job may have been added in the very moment this worker gave up.
                if (_jobs.Count == 0) return;
                continue;
            }
            try
            {
                Execute(job!);
                Log.Info($"Launched {job!.File} {job.Arguments} {job.Verb}");
            }
            catch (Win32Exception e) when (e.NativeErrorCode == 1223) { } // the user answered No to the elevation prompt
            catch (Exception e)
            {
                Log.Error($"Could not launch {job!.File}", e);
                Failed?.Invoke($"Could not start \"{job.File}\".\n{e.Message}");
            }
        }
    }

    private static void Execute(Job job)
    {
        if (job.File.StartsWith(ShellFolders.AppsPrefix, StringComparison.OrdinalIgnoreCase) && job.Verb.Length == 0)
        {
            string id = job.File[ShellFolders.AppsPrefix.Length..];
            if (ShellFolders.LooksPackaged(id) && ActivateStoreApp(id, job.Arguments)) return;
        }
        ShellExecute(job.File, job.Arguments, job.Verb);
    }

    /// <summary>Starts a packaged app the way the Start menu does, including arguments for those that take any.</summary>
    private static bool ActivateStoreApp(string appId, string arguments)
    {
        object manager = new ApplicationActivationManager();
        try
        {
            int hr = ((IApplicationActivationManager)manager).ActivateApplication(appId, arguments.Length > 0 ? arguments : null, 0, out int pid);
            if (hr != 0) { Log.Info($"ActivateApplication {appId}: 0x{hr:X8}, trying the shell"); return false; }
            Log.Info($"Activated {appId}, process {pid}");
            return true;
        }
        finally { Marshal.FinalReleaseComObject(manager); }
    }

    private static void ShellExecute(string file, string arguments, string verb)
    {
        const uint ASYNCOK = 0x100000, NO_UI = 0x400, INVOKEIDLIST = 0xC, SHOWNORMAL = 1;
        if (!file.Contains("://")) file = Environment.ExpandEnvironmentVariables(file);
        bool isPath = Path.IsPathFullyQualified(file);
        if (isPath && !File.Exists(file) && !Directory.Exists(file)) throw new FileNotFoundException("The file does not exist any more.");

        // Without any window of its own Windows reports success for a shortcut to nowhere. So there it may ask what to do with it.
        bool quiet = !isPath || !IsBrokenShortcut(file);
        var info = new SHELLEXECUTEINFOW
        {
            cbSize = Marshal.SizeOf<SHELLEXECUTEINFOW>(),
            fMask = (quiet ? ASYNCOK | NO_UI : 0) | (verb == "properties" ? INVOKEIDLIST : 0),
            lpVerb = verb.Length > 0 ? verb : null,
            lpFile = file,
            lpParameters = arguments.Length > 0 ? Environment.ExpandEnvironmentVariables(arguments) : null,
            lpDirectory = WorkingDirectory(file, isPath),
            nShow = (int)SHOWNORMAL,
        };
        if (!ShellExecuteExW(ref info)) throw new Win32Exception(Marshal.GetLastWin32Error());

        // The properties window belongs to this thread and needs somebody to pump its messages.
        if (verb == "properties") PumpWhileWindowsOpen();
    }

    private static bool IsBrokenShortcut(string file)
    {
        if (!file.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return false;
        string target = Environment.ExpandEnvironmentVariables(ShellFolders.ReadLink(file).Target ?? "");
        return Path.IsPathFullyQualified(target) && !File.Exists(target) && !Directory.Exists(target);
    }

    /// <summary>
    /// Programs expect to start in their own folder, but nobody wants a command prompt in System32. A shortcut brings its
    /// own setting, which wins over this.
    /// </summary>
    internal static string? WorkingDirectory(string file, bool isPath)
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows) + "\\";
        return isPath && File.Exists(file) && !file.StartsWith(windows, StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(file) : profile;
    }

    private static void PumpWhileWindowsOpen()
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        timer.Tick += (_, _) =>
        {
            bool any = false;
            EnumThreadWindows(GetCurrentThreadId(), (w, _) => { if (IsWindowVisible(w)) any = true; return !any; }, IntPtr.Zero);
            if (!any) frame.Continue = false;
        };
        timer.Start();
        System.Windows.Threading.Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private delegate bool EnumProc(IntPtr window, IntPtr param);
    [DllImport("user32")] private static extern bool EnumThreadWindows(uint thread, EnumProc callback, IntPtr param);

    /// <summary>Opens a folder in Explorer with the file selected.</summary>
    public void ShowInFolder(string file) => Run("explorer.exe", $"/select,\"{file}\"");
}
