// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using static Relaunchy.Platform.Native;

namespace Relaunchy.Platform;

/// <summary>An entry of the shell's "all apps" folder.</summary>
/// <param name="Name">Display name, localised by Windows.</param>
/// <param name="AppId">Application user model id. For packaged apps this is "family!app".</param>
/// <param name="Family">Package family name, empty for classic desktop programs.</param>
/// <param name="InstallPath">Where the package is installed, when Windows tells.</param>
internal sealed record ShellApp(string Name, string AppId, string Family, string InstallPath)
{
    public bool IsPackaged => Family.Length > 0;
}

/// <summary>Enumerates virtual shell folders. Every method has to run on an STA thread.</summary>
internal static class ShellFolders
{
    public const string AppsFolder = "shell:AppsFolder";
    public const string AppsPrefix = AppsFolder + "\\";
    public const string ControlPanel = "shell:::{26EE0668-A00A-44D7-9371-BEB064C98683}\\0";

    /// <summary>
    /// Everything the Start menu can launch. This is the list Windows itself keeps, so it has every Store app that has
    /// a Start entry, under its localised name, and leaves out background-only packages.
    /// </summary>
    public static List<ShellApp> GetApps(CancellationToken cancel = default)
    {
        var apps = new List<ShellApp>();
        foreach (var item in Enumerate(AppsFolder, cancel))
        {
            try
            {
                if (item.GetDisplayName(SIGDN.NormalDisplay, out var name) != 0 || string.IsNullOrWhiteSpace(name)) continue;
                if (item.GetString(PKEY_AppUserModel_ID, out var id) != 0 || string.IsNullOrEmpty(id))
                    if (item.GetDisplayName(SIGDN.ParentRelativeParsing, out id) != 0 || string.IsNullOrEmpty(id)) continue;

                item.GetString(PKEY_AppUserModel_PackageFamilyName, out var family);
                item.GetString(PKEY_AppUserModel_PackageInstallPath, out var path);
                // Some Windows builds leave the family property empty; the id has the same information.
                if (string.IsNullOrEmpty(family) && LooksPackaged(id)) family = id[..id.IndexOf('!')];
                apps.Add(new ShellApp(name.Trim(), id, family ?? "", path ?? ""));
            }
            finally { Marshal.FinalReleaseComObject(item); }
        }
        return apps;
    }

    /// <summary>True for ids of the form "Publisher.Name_13charhash!App".</summary>
    public static bool LooksPackaged(string appId)
    {
        int bang = appId.IndexOf('!');
        int underscore = bang > 0 ? appId.LastIndexOf('_', bang) : -1;
        return underscore > 0 && bang - underscore - 1 == 13 && !appId.Contains('\\');
    }

    /// <summary>The classic Control Panel items, as (name, parsing name).</summary>
    public static List<(string Name, string Path)> GetControlPanelItems(CancellationToken cancel = default)
    {
        var items = new List<(string, string)>();
        foreach (var item in Enumerate(ControlPanel, cancel))
        {
            try
            {
                if (item.GetDisplayName(SIGDN.NormalDisplay, out var name) == 0 && !string.IsNullOrWhiteSpace(name) &&
                    item.GetDisplayName(SIGDN.DesktopAbsoluteParsing, out var path) == 0 && !string.IsNullOrEmpty(path))
                    items.Add((name.Trim(), "shell:" + path));
            }
            finally { Marshal.FinalReleaseComObject(item); }
        }
        return items;
    }

    private static IEnumerable<IShellItem2> Enumerate(string folderName, CancellationToken cancel)
    {
        if (SHCreateItemFromParsingName(folderName, null, IID_IShellItem2, out var folder) != 0) yield break;
        if (((IShellItem2)folder).BindToHandler(null, BHID_EnumItems, IID_IEnumShellItems, out var enumerator) != 0) yield break;
        var items = (IEnumShellItems)enumerator;
        while (!cancel.IsCancellationRequested && items.Next(1, out var item, out uint fetched) == 0 && fetched == 1)
            yield return item;
        Marshal.FinalReleaseComObject(enumerator);
        Marshal.FinalReleaseComObject(folder);
    }

    /// <summary>The path a .lnk file points to, or an empty string when it points to something that is not a file.</summary>
    public static string ResolveLink(string lnk) => ReadLink(lnk).Target;

    /// <summary>The target of a .lnk file, its arguments and the file it takes its icon from, each empty when there is none.</summary>
    public static (string Target, string Arguments, string IconFile) ReadLink(string lnk)
    {
        if (!lnk.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || !File.Exists(lnk)) return ("", "", "");
        object link = new ShellLinkObject();
        try
        {
            ((IPersistFile)link).Load(lnk, 0);
            StringBuilder path = new(1024), arguments = new(4096), icon = new(1024);
            if (((IShellLinkW)link).GetPath(path, path.Capacity, IntPtr.Zero, 0) != 0) path.Clear();
            if (((IShellLinkW)link).GetArguments(arguments, arguments.Capacity) != 0) arguments.Clear();
            if (((IShellLinkW)link).GetIconLocation(icon, icon.Capacity, out _) != 0) icon.Clear();
            return (Environment.ExpandEnvironmentVariables(path.ToString()), arguments.ToString(), Environment.ExpandEnvironmentVariables(icon.ToString()));
        }
        catch (Exception e) when (e is COMException or IOException or UnauthorizedAccessException) { return ("", "", ""); }
        finally { Marshal.FinalReleaseComObject(link); }
    }
}
