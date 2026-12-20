// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.Windows;
using Relaunchy.Core;
using Relaunchy.Platform;

namespace Relaunchy;

/// <summary>What the command line asks for.</summary>
internal sealed record CommandLine(StartupCommand Command, string Profile, string? DataDirectory, bool Multiple, bool Verbose, bool Help, bool Background)
{
    public const string Usage = """
        Relaunchy.exe [options]

        /show            Show the launcher. This is also what a second start without options does.
        /options         Open the options.
        /rescan          Rebuild the catalog.
        /rescue          Go back to the default skin, the default size and the middle of the screen.
        /exit            Close the running Relaunchy.
        /background      Start without showing anything, and do nothing when it runs already.

        /profile <name>  Use separate settings under this name.
        /data <folder>   Keep the settings in this folder.
        /multiple        Start even when Relaunchy runs already.
        /log             Write details to relaunchy.log.
        """;

    public static CommandLine Parse(string[] args)
    {
        var result = new CommandLine(StartupCommand.None, "", null, false, false, false, false);
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : "";
            result = args[i].TrimStart('/', '-').ToLowerInvariant() switch
            {
                "show" => result with { Command = result.Command | StartupCommand.Show },
                "options" => result with { Command = result.Command | StartupCommand.Options },
                "rescan" => result with { Command = result.Command | StartupCommand.Rescan },
                "rescue" => result with { Command = result.Command | StartupCommand.ResetPosition | StartupCommand.ResetSkin | StartupCommand.Show },
                "exit" => result with { Command = result.Command | StartupCommand.Exit },
                "background" => result with { Background = true },
                "profile" => result with { Profile = Next() },
                "data" => result with { DataDirectory = Next() is { Length: > 0 } folder ? Path.GetFullPath(folder) : null },
                "multiple" => result with { Multiple = true },
                "log" => result with { Verbose = true },
                _ => result with { Help = true },
            };
        }
        return result;
    }
}

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var command = CommandLine.Parse(args);
        if (command.Help) { MessageBox.Show(CommandLine.Usage, "Relaunchy", MessageBoxButton.OK, MessageBoxImage.Information); return 2; }

        if (Environment.ProcessPath is { Length: >= 260 })
        {
            // Parts of Windows that every program needs fail in odd ways then, so it is better not to start at all.
            MessageBox.Show("Windows cannot run Relaunchy from here, because the path of its folder is too long. Please move it to a folder with a shorter path.", "Relaunchy", MessageBoxButton.OK, MessageBoxImage.Error);
            return 3;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Fatal error", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log.Error("Background task", e.Exception); e.SetObserved(); };

        string scope = command.Profile + (command.DataDirectory is { } folder ? "@" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(folder.ToLowerInvariant())))[..12] : "");
        using var instance = new SingleInstance(scope);
        if (!instance.IsFirst && !command.Multiple)
        {
            if (command.Background) return 0;
            return instance.Send(command.Command == StartupCommand.None ? StartupCommand.Show : command.Command) ? 0 : 1;
        }
        if ((command.Command & StartupCommand.Exit) != 0) return 0;
        return new App(command, instance).Run();
    }
}
