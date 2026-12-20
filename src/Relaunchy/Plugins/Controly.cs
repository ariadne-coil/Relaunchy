// SPDX-License-Identifier: GPL-2.0-or-later
using System.Windows;
using System.Windows.Controls;
using Relaunchy.Core;
using Relaunchy.Platform;
using Relaunchy.Sdk;
using Relaunchy.UI;

namespace Relaunchy.Plugins;

/// <summary>The Control Panel, the pages of Windows Settings, and Relaunchy's own commands.</summary>
internal sealed class ControlyPlugin : Plugin
{
    private const string Own = "Relaunchy.controly";
    private static readonly (string Name, LaunchAction Action, string Icon)[] Commands =
        [("Options", LaunchAction.ShowOptions, "settings"), ("Rebuild Catalog", LaunchAction.RebuildCatalog, "rebuild"), ("Exit", LaunchAction.Exit, "exit")];

    private CheckBox? _controlPanel, _settings;

    public override string Id => "controly";
    public override string Name => "Controly";
    public override string Description => "Finds Control Panel items and pages of Windows Settings. \"Relaunchy\" followed by Tab controls Relaunchy itself.";

    public override IEnumerable<CatItem> GetCatalog(CancellationToken cancel)
    {
        yield return new CatItem(Own, "Relaunchy", Id, "res:relaunchy") { Detail = "Press Tab for options, rebuilding the catalog and exit" };

        var names = new HashSet<string>(StringComparer.CurrentCultureIgnoreCase);
        if (Host.Settings.GetBool("controly/controlPanel", true))
            foreach (var (name, path) in ShellFolders.GetControlPanelItems(cancel))
            {
                names.Add(name);
                yield return new CatItem(path, name) { Detail = "Control Panel" };
            }
        if (!Host.Settings.GetBool("controly/settingsPages", true)) yield break;
        foreach (var (name, page) in SettingsPages)
            yield return new CatItem("ms-settings:" + page, names.Contains(name) ? name + " settings" : name, "", "res:settings") { Detail = "Windows Settings" };
    }

    public override void GetResults(IReadOnlyList<InputData> input, List<CatItem> results)
    {
        if (input.Count != 2 || input[0].TopResult is not { FullPath: Own }) return;
        string search = input[1].Text.ToLowerInvariant();
        // The numbers keep the order. Otherwise the shortest name would come first, and Enter would close the program.
        int order = Commands.Length;
        foreach (var (name, _, icon) in Commands)
            if (Matcher.Matches(name.ToLowerInvariant(), search)) results.Add(new CatItem(name + ".controly", name, Id, "res:" + icon) { Detail = "Relaunchy", Usage = order-- });
    }

    public override LaunchAction Launch(IReadOnlyList<InputData> input, CatItem item)
    {
        string? choice = input.Count > 1 ? input[1].TopResult?.ShortName : null;
        foreach (var (name, action, _) in Commands) if (name == choice) return action;
        return LaunchAction.ShowOptions;
    }

    public override FrameworkElement CreateOptions()
    {
        var form = new Form();
        _controlPanel = form.Check("Control Panel items", Host.Settings.GetBool("controly/controlPanel", true));
        _settings = form.Check("Pages of Windows Settings", Host.Settings.GetBool("controly/settingsPages", true));
        return form;
    }

    public override void SaveOptions()
    {
        Host.Settings.Set("controly/controlPanel", _controlPanel!.IsChecked == true);
        Host.Settings.Set("controly/settingsPages", _settings!.IsChecked == true);
    }

    private static readonly (string Name, string Page)[] SettingsPages =
    [
        ("Display", "display"), ("Night light", "nightlight"), ("Graphics settings", "display-advancedgraphics"), ("Sound", "sound"), ("Volume mixer", "apps-volume"),
        ("Notifications", "notifications"), ("Focus", "quiethours"), ("Power & battery", "powersleep"), ("Storage", "storagesense"), ("Nearby sharing", "crossdevice"),
        ("Multitasking", "multitasking"), ("Activation", "activation"), ("Troubleshoot", "troubleshoot"), ("Recovery", "recovery"), ("Projecting to this PC", "project"),
        ("Remote Desktop settings", "remotedesktop"), ("Clipboard", "clipboard"), ("About this PC", "about"), ("Optional features", "optionalfeatures"), ("For developers", "developers"),
        ("Bluetooth & devices", "bluetooth"), ("Printers & scanners", "printers"), ("Mouse", "mousetouchpad"), ("Touchpad", "devices-touchpad"), ("Pen & Windows Ink", "pen"),
        ("AutoPlay", "autoplay"), ("USB", "usb"), ("Cameras", "camera"),
        ("Network & internet", "network-status"), ("Wi-Fi", "network-wifi"), ("Ethernet", "network-ethernet"), ("VPN", "network-vpn"), ("Mobile hotspot", "network-mobilehotspot"),
        ("Airplane mode", "network-airplanemode"), ("Proxy", "network-proxy"), ("Data usage", "datausage"),
        ("Personalization", "personalization"), ("Background", "personalization-background"), ("Colors", "colors"), ("Themes", "themes"), ("Lock screen", "lockscreen"),
        ("Start menu settings", "personalization-start"), ("Taskbar", "taskbar"), ("Font settings", "fonts"),
        ("Installed apps", "appsfeatures"), ("Default apps", "defaultapps"), ("Offline maps", "maps"), ("Video playback", "videoplayback"), ("Startup apps", "startupapps"),
        ("Your account info", "yourinfo"), ("Email & accounts", "emailandaccounts"), ("Sign-in options", "signinoptions"), ("Other users", "otherusers"), ("Windows Backup settings", "backup"),
        ("Access work or school", "workplace"),
        ("Date & time", "dateandtime"), ("Language & region", "regionlanguage"), ("Typing", "typing"), ("Speech", "speech"),
        ("Game Bar settings", "gaming-gamebar"), ("Captures", "gaming-gamedvr"), ("Game Mode", "gaming-gamemode"),
        ("Accessibility", "easeofaccess"), ("Text size", "easeofaccess-display"), ("Magnifier settings", "easeofaccess-magnifier"), ("Color filters", "easeofaccess-colorfilter"),
        ("Contrast themes", "easeofaccess-highcontrast"), ("Narrator settings", "easeofaccess-narrator"), ("Accessibility keyboard", "easeofaccess-keyboard"),
        ("Privacy & security", "privacy"), ("Windows Security", "windowsdefender"), ("Find my device", "findmydevice"), ("Location privacy", "privacy-location"),
        ("Camera privacy", "privacy-webcam"), ("Microphone privacy", "privacy-microphone"), ("Searching Windows", "cortana-windowssearch"),
        ("Windows Update", "windowsupdate"), ("Update history", "windowsupdate-history"), ("Windows Insider Program", "windowsinsider"),
    ];
}
