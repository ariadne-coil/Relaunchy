// SPDX-License-Identifier: GPL-2.0-or-later
using System.IO;

namespace Relaunchy.Core;

/// <summary>A folder to scan for the catalog.</summary>
internal sealed record CatalogDirectory(string Path, string[] Types, bool IncludeDirectories, bool IncludeExecutables, int Depth);

internal enum ListStyle { NameAndPath = 0, PathOnly = 1, NameOnly = 2 }

/// <summary>Named access to the settings. The key names are the ones Launchy 2.5 uses wherever it has the setting.</summary>
internal sealed class AppSettings(IniFile ini)
{
    public const string DefaultHotkey = "CapsLock";
    public const string DefaultSkin = "Quicksilver";

    public IniFile Ini { get; } = ini;

    private static int Clamp(int value, int min, int max) => Math.Clamp(value, min, max);

    // Hotkeys. "hotkeys/..." are Relaunchy's own; Launchy has a single numeric "GenOps/hotkey".
    public string Hotkey { get => Ini.GetString("hotkeys/activate", DefaultHotkey); set => Ini.Set("hotkeys/activate", value); }
    public string Hotkey2 { get => Ini.GetString("hotkeys/activate2"); set => Ini.Set("hotkeys/activate2", value); }
    public string RescanKey { get => Ini.GetString("hotkeys/rescan", "F5"); set => Ini.Set("hotkeys/rescan", value); }
    public string ReloadSkinKey { get => Ini.GetString("hotkeys/reloadSkin", "Shift+F5"); set => Ini.Set("hotkeys/reloadSkin", value); }
    public string OptionsKey { get => Ini.GetString("hotkeys/options", "Ctrl+,"); set => Ini.Set("hotkeys/options", value); }
    public string RunAsAdminKey { get => Ini.GetString("hotkeys/runAsAdmin", "Ctrl+Shift+Enter"); set => Ini.Set("hotkeys/runAsAdmin", value); }
    public bool IgnoreHotkeyInFullScreen { get => Ini.GetBool("hotkeys/ignoreInFullScreen"); set => Ini.Set("hotkeys/ignoreInFullScreen", value); }

    public string Skin { get => Ini.GetString("GenOps/skin", DefaultSkin); set => Ini.Set("GenOps/skin", value); }
    public int SkinScale { get => Clamp(Ini.GetInt("GenOps/skinScale", 100), 50, 400); set => Ini.Set("GenOps/skinScale", value); }
    public bool AlwaysShow { get => Ini.GetBool("GenOps/alwaysshow"); set => Ini.Set("GenOps/alwaysshow", value); }
    public bool AlwaysOnTop { get => Ini.GetBool("GenOps/alwaystop", true); set => Ini.Set("GenOps/alwaystop", value); }
    public bool HideOnLostFocus { get => Ini.GetBool("GenOps/hideiflostfocus", true); set => Ini.Set("GenOps/hideiflostfocus", value); }
    public bool ShowTrayIcon { get => Ini.GetBool("GenOps/showtrayicon", true); set => Ini.Set("GenOps/showtrayicon", value); }

    /// <summary>Bit 0 centres horizontally, bit 1 vertically.</summary>
    public int AlwaysCenter { get => Ini.GetInt("GenOps/alwayscenter", 3) & 3; set => Ini.Set("GenOps/alwayscenter", value); }
    public bool FollowMouseScreen { get => Ini.GetBool("GenOps/followMouseScreen", true); set => Ini.Set("GenOps/followMouseScreen", value); }
    public bool DragNeedsShift { get => Ini.GetInt("GenOps/dragmode") == 1; set => Ini.Set("GenOps/dragmode", value ? 1 : 0); }
    public int PositionX { get => Ini.GetInt("Display/x", int.MinValue); set => Ini.Set("Display/x", value); }
    public int PositionY { get => Ini.GetInt("Display/y", int.MinValue); set => Ini.Set("Display/y", value); }

    public bool UnderlineMatches { get => Ini.GetBool("GenOps/decoratetext"); set => Ini.Set("GenOps/decoratetext", value); }
    public int AutoSuggestDelay { get => Clamp(Ini.GetInt("GenOps/autoSuggestDelay", 300), 0, 10000); set => Ini.Set("GenOps/autoSuggestDelay", value); }
    public int VisibleResults { get => Clamp(Ini.GetInt("GenOps/numviewable", 5), 1, 40); set => Ini.Set("GenOps/numviewable", value); }
    public int MaxResults { get => Clamp(Ini.GetInt("GenOps/numresults", 20), 1, 500); set => Ini.Set("GenOps/numresults", value); }
    public int MaxHistory { get => Clamp(Ini.GetInt("GenOps/maxitemsinhistory", 20), 0, 500); set => Ini.Set("GenOps/maxitemsinhistory", value); }
    public ListStyle ListStyle { get => (ListStyle)Clamp(Ini.GetInt("GenOps/condensedView"), 0, 2); set => Ini.Set("GenOps/condensedView", (int)value); }

    public int Opacity { get => Clamp(Ini.GetInt("GenOps/opaqueness", 100), 15, 100); set => Ini.Set("GenOps/opaqueness", value); }
    public int FadeIn { get => Clamp(Ini.GetInt("GenOps/fadein"), 0, 2000); set => Ini.Set("GenOps/fadein", value); }
    public int FadeOut { get => Clamp(Ini.GetInt("GenOps/fadeout", 20), 0, 2000); set => Ini.Set("GenOps/fadeout", value); }

    /// <summary>Minutes between automatic scans, 0 to turn them off.</summary>
    public int RescanMinutes { get => Clamp(Ini.GetInt("GenOps/updatetimer", 10), 0, 24 * 60); set => Ini.Set("GenOps/updatetimer", value); }
    public bool ShowHiddenFiles { get => Ini.GetBool("GenOps/showHiddenFiles"); set => Ini.Set("GenOps/showHiddenFiles", value); }
    public bool BrowseNetwork { get => Ini.GetBool("GenOps/showNetwork", true); set => Ini.Set("GenOps/showNetwork", value); }

    public bool IndexStoreApps { get => Ini.GetBool("GenOps/indexStoreApps", true); set => Ini.Set("GenOps/indexStoreApps", value); }
    public bool IndexDesktopApps { get => Ini.GetBool("GenOps/indexDesktopApps"); set => Ini.Set("GenOps/indexDesktopApps", value); }

    public string ProxyHost { get => Ini.GetString("WebProxy/hostAddress"); set => Ini.Set("WebProxy/hostAddress", value); }
    public int ProxyPort { get => Ini.GetInt("WebProxy/port"); set => Ini.Set("WebProxy/port", value); }

    // ---- catalog directories -----------------------------------------------------------------------------------

    public List<CatalogDirectory> Directories
    {
        get
        {
            if (!Ini.Contains("directories/size")) return DefaultDirectories();
            var list = new List<CatalogDirectory>();
            int size = Ini.GetInt("directories/size");
            for (int i = 1; i <= size; i++)
            {
                string key = $"directories/{i}/", path = Ini.GetString(key + "name");
                if (path.Length > 0)
                    list.Add(new CatalogDirectory(path, Ini.GetList(key + "types"), Ini.GetBool(key + "indexDirs"), Ini.GetBool(key + "indexExes"), Ini.GetInt(key + "depth", 100)));
            }
            return list;
        }
        set
        {
            Ini.Remove("directories");
            for (int i = 0; i < value.Count; i++)
            {
                string key = $"directories/{i + 1}/";
                Ini.Set(key + "name", value[i].Path);
                Ini.SetList(key + "types", value[i].Types);
                Ini.Set(key + "indexDirs", value[i].IncludeDirectories);
                Ini.Set(key + "indexExes", value[i].IncludeExecutables);
                Ini.Set(key + "depth", value[i].Depth);
            }
            Ini.Set("directories/size", value.Count);
        }
    }

    public static List<CatalogDirectory> DefaultDirectories()
    {
        string[] types = ["*.lnk", "*.url", "*.appref-ms"];
        return
        [
            new(@"%ProgramData%\Microsoft\Windows\Start Menu", types, false, true, 100),
            new(@"%AppData%\Microsoft\Windows\Start Menu", types, false, true, 100),
            new(@"%AppData%\Microsoft\Internet Explorer\Quick Launch", types, false, true, 100),
        ];
    }

    // ---- plugins -----------------------------------------------------------------------------------------------

    public bool IsPluginEnabled(string id) => Ini.GetBool("plugins/" + id, true);
    public void SetPluginEnabled(string id, bool enabled) => Ini.Set("plugins/" + id, enabled);
}

/// <summary>Where the program and its settings live.</summary>
internal sealed class AppPaths
{
    public const string IniName = "relaunchy.ini";

    public string ProgramDirectory { get; } = AppContext.BaseDirectory.TrimEnd('\\');
    public string Profile { get; }
    public bool IsPortable { get; private set; }

    /// <param name="profile">Keeps several independent configurations apart.</param>
    /// <param name="overrideDirectory">Use this folder for the settings, whatever else exists. For tests.</param>
    public AppPaths(string profile = "", string? overrideDirectory = null)
    {
        Profile = string.Concat(profile.Split(Path.GetInvalidFileNameChars()));
        _override = overrideDirectory;
        IsPortable = overrideDirectory is null && File.Exists(Path.Combine(DirectoryFor(true), IniName));
    }

    private readonly string? _override;

    private string DirectoryFor(bool portable)
    {
        string dir = _override ?? (portable ? Path.Combine(ProgramDirectory, "data")
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Relaunchy"));
        return Profile.Length > 0 ? Path.Combine(dir, "profiles", Profile) : dir;
    }

    public string DataDirectory => DirectoryFor(IsPortable);
    public string IniFile => Path.Combine(DataDirectory, IniName);
    public string CatalogFile => Path.Combine(DataDirectory, "catalog.bin");
    public string HistoryFile => Path.Combine(DataDirectory, "history.json");
    public string LogFile => Path.Combine(DataDirectory, "relaunchy.log");
    public string UserSkins => Path.Combine(DataDirectory, "skins");
    public string UserPlugins => Path.Combine(DataDirectory, "plugins");

    /// <summary>Folders searched for skins, the user's own first. Skins of an installed Launchy work as they are.</summary>
    public IEnumerable<string> SkinDirectories =>
    [
        UserSkins,
        Path.Combine(ProgramDirectory, "skins"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Launchy", "skins"),
    ];

    /// <summary>Copies the settings to the other location and switches over. The old copies stay when that fails.</summary>
    public void SetPortable(bool portable)
    {
        if (portable == IsPortable || _override is not null) return;
        string from = DataDirectory, to = DirectoryFor(portable);
        Directory.CreateDirectory(to);
        foreach (var name in new[] { "catalog.bin", "history.json", IniName })
            if (File.Exists(Path.Combine(from, name))) File.Copy(Path.Combine(from, name), Path.Combine(to, name), true);
        // The portable ini is what marks portable mode, so going back means moving it out of the way.
        if (!portable) File.Move(Path.Combine(from, IniName), Path.Combine(from, IniName + ".old"), true);
        IsPortable = portable;
    }
}
