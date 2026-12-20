// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using Relaunchy.Core;
using Relaunchy.Platform;
using Relaunchy.Sdk;

namespace Relaunchy.Plugins;

/// <summary>Things to do with an item other than opening it. Press Tab after the item to see them.</summary>
internal sealed class VerbyPlugin : Plugin
{
    private const string AnyFile = "file", Folder = "folder", Link = "link", StoreApp = "store app", DesktopApp = "desktop app";

    private const string RunAsAdmin = "Run as administrator", RunAsUser = "Run as a different user", OpenContaining = "Open containing folder",
        OpenShortcut = "Open shortcut folder", CopyPath = "Copy path to clipboard", FileProperties = "File properties",
        FolderProperties = "Directory properties", OpenInstallation = "Open installation folder", AppSettings = "App settings", CopyAppId = "Copy app ID to clipboard";

    public override string Id => "verby";
    public override string Name => "Verby";
    public override string Description => "More actions for programs, files and Store apps. Press Tab after an item to choose one.";

    private string _path = "", _kind = "";

    /// <summary>Finds out what an item is. Remembers the last answer, because this is asked for every letter typed after it.</summary>
    private string KindOf(CatItem item)
    {
        if (item.Owner is not ("" or FileSearch.Owner)) return "";
        if (item.FullPath == _path) return _kind;
        string path = _path = item.FullPath;
        return _kind =
            path.StartsWith(ShellFolders.AppsPrefix, StringComparison.OrdinalIgnoreCase) ? ShellFolders.LooksPackaged(path[ShellFolders.AppsPrefix.Length..]) ? StoreApp : DesktopApp
            : path.StartsWith(@"\\") || !Path.IsPathFullyQualified(path) ? "" // asking a network drive could take seconds
            : path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Link
            : Directory.Exists(path) ? Folder : File.Exists(path) ? AnyFile : "";
    }

    public override void GetResults(IReadOnlyList<InputData> input, List<CatItem> results)
    {
        if (input.Count != 2 || input[0].TopResult is not { } noun) return;
        string kind = KindOf(noun);
        bool program = Path.GetExtension(noun.FullPath).ToLowerInvariant() is ".exe" or ".bat" or ".cmd" or ".msi" or ".com";
        (string Verb, string Icon)[] verbs =
            kind == Link ? [(RunAsAdmin, "admin"), (RunAsUser, "user"), (OpenContaining, "folder"), (OpenShortcut, "folder"), (CopyPath, "copy"), (FileProperties, "properties")]
            : kind == StoreApp ? [(RunAsAdmin, "admin"), (OpenInstallation, "folder"), (AppSettings, "settings"), (CopyAppId, "copy")]
            : kind == DesktopApp ? [(RunAsAdmin, "admin"), (CopyAppId, "copy")]
            : kind == Folder ? [(CopyPath, "copy"), (FolderProperties, "properties")]
            : kind == AnyFile ? [.. program ? [(RunAsAdmin, "admin"), (RunAsUser, "user")] : Array.Empty<(string, string)>(), (OpenContaining, "folder"), (CopyPath, "copy"), (FileProperties, "properties")]
            : [];
        if (verbs.Length == 0) return;

        string text = input[1].Text, search = text.ToLowerInvariant();
        foreach (var (verb, icon) in verbs)
            if (Matcher.Matches(verb.ToLowerInvariant(), search))
                results.Add(new CatItem(verb + ".verby", verb, Id, "res:" + icon) { Detail = noun.ShortName, Usage = Host.Settings.GetInt(UsageKey(verb)) });

        // Whatever else is typed is an argument for the program, so that always has to be the first choice.
        results.Insert(0, new CatItem("Run.verby", text, Id, noun.Icon.Length > 0 ? noun.Icon : noun.FullPath)
        {
            Detail = text.Length > 0 ? $"Open {noun.ShortName} with this text as argument" : $"Open {noun.ShortName}", Usage = int.MaxValue,
        });
        input[0].Owner = Id;
    }

    private static string UsageKey(string verb) => "verby/" + verb.Replace(" ", "");

    public override LaunchAction Launch(IReadOnlyList<InputData> input, CatItem item)
    {
        if (input.Count != 2 || input[1].TopResult is not { Owner: "verby" } choice || choice.FullPath == "Run.verby") return LaunchAction.LaunchItem;
        string path = item.FullPath, target = ShellFolders.ResolveLink(path) is { Length: > 0 } t ? t : path;
        string appId = path.StartsWith(ShellFolders.AppsPrefix, StringComparison.OrdinalIgnoreCase) ? path[ShellFolders.AppsPrefix.Length..] : "";
        switch (choice.ShortName)
        {
            case RunAsAdmin: Host.Run(path, "", "runas"); break;
            case RunAsUser: Host.Run(target, "", "runasuser"); break;
            case OpenContaining: Host.Run("explorer.exe", $"/select,\"{target}\""); break;
            case OpenShortcut: Host.Run("explorer.exe", $"/select,\"{path}\""); break;
            case CopyPath: Host.CopyToClipboard(target); break;
            case FileProperties or FolderProperties: Host.Run(path, "", "properties"); break;
            case CopyAppId: Host.CopyToClipboard(appId); break;
            case AppSettings: Host.Run("ms-settings:appsfeatures-app?" + appId.Split('!')[0]); break;
            case OpenInstallation: OpenInstallFolder(appId); break;
            default: return LaunchAction.LaunchItem;
        }
        Host.Settings.Set(UsageKey(choice.ShortName), Host.Settings.GetInt(UsageKey(choice.ShortName)) + 1);
        return LaunchAction.Handled;
    }

    private void OpenInstallFolder(string appId)
    {
        // Looking through the apps takes a moment and needs an STA thread.
        var thread = new Thread(() =>
        {
            try
            {
                string path = ShellFolders.GetApps().FirstOrDefault(a => a.AppId == appId)?.InstallPath ?? "";
                if (Directory.Exists(path)) Host.Run(path);
                else Host.Notify("Windows does not say where this app is installed.");
            }
            catch (Exception e) { Host.Log($"Installation folder of {appId}: {e}"); }
        }) { IsBackground = true, Name = "Verby" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
    }
}
