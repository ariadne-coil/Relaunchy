# Relaunchy

The open source keystroke launcher for Windows 11, in the spirit of Launchy 2.5. Press **Caps Lock**, type a few letters, press Enter.

Relaunchy is written anew in C#. It behaves like the original Launchy, reads its skins and takes over its settings, and adds what today's Windows needs: Microsoft Store apps, sharp icons at every display scale, and a hotkey that also works with Caps Lock.

![Relaunchy with the Quicksilver skin](docs/relaunchy.png)

## Install

Download `Relaunchy-…-setup.exe` from the [latest release](https://github.com/ariadne-coil/Relaunchy/releases/latest) and run it. It installs for your user only, needs no administrator rights, and brings everything it needs. Relaunchy is made for Windows 11 (64 bit).

The installer is not signed with a paid certificate, so Windows may say that it protected your PC. Choose *More info*, then *Run anyway*.

To update, run the installer of the new version; your settings stay. To remove Relaunchy, use the list of installed apps in Windows. The settings stay in `%AppData%\Relaunchy` until you delete that folder.

The zip file on the same page is the program without an installer: unpack it anywhere and run `Relaunchy.exe`.

If Launchy has been used on this PC, the first start takes over its settings: folders, hotkey, Weby sites, Runner commands and more. Launchy's own files are only read. If Launchy is still running, exit it, so that the two do not compete for the same hotkey.

## Use

| Keys | What they do |
|---|---|
| Caps Lock | Open or close Relaunchy. Shift + Caps Lock still switches capitals on and off |
| letters | Search. `ffx` finds Firefox. What you pick comes first the next time |
| Enter | Launch. With Ctrl + Shift: as administrator |
| Tab | Add text or an action: `google` Tab `red cats`, `notepad` Tab `C:\notes.txt` |
| Shift + Tab | Go back one step |
| Down, Up | Open the list and move in it. With nothing typed: the history |
| Shift + Delete | Push the selected item down the list, or remove it from the history |
| `C:\`, `~`, `\\` | Browse folders, your own folder, the network. Tab or `\` completes a name |
| Ctrl + `,` | Options |
| F5, Shift + F5 | Scan for programs again, reload the skin |
| Esc | Close the list, then the window |

All of these hotkeys can be changed in the options, and Relaunchy can have two of them. Games that use Caps Lock themselves get it back with "Leave the hotkeys alone while a game or video fills the screen". The key then does only what the game does with it, and capitals stay off.

### Microsoft Store apps

All installed Store apps are in the catalog from the start. They launch the same way as from the Start menu. After Tab they offer their settings page, running as administrator, copying the app ID and opening the installation folder. To leave them out: Options, Catalog.

### Plugins

These come with Relaunchy and can be switched off one by one:

- **Calcy**: `(3+4)*2.5^2`, `sqrt(2)`, `0xFF`. Enter copies the result.
- **Weby**: web searches, bookmarks of the installed browsers, web addresses. One search can be the default for text that matches nothing else. A site can have an address for suggestions, which show up while you type; none has one at first, because that sends every letter to the site.
- **Runner**: your own commands, with `$$` for what you type after Tab.
- **Verby**: actions after Tab, such as open the folder, run as administrator, copy the path, properties.
- **Controly**: Control Panel items, and Relaunchy's own commands (`relaunchy`, Tab).
- **GCalc**: asks Google's calculator in the browser.

More can be written in any .NET language: see [docs/plugins.md](docs/plugins.md).

### Skins

*Quicksilver*, the default, is drawn after Launchy's QuickSilver2. *Quicksilver Wide* and *Quicksilver Dark* come along. Skins made for Launchy work too: Options, Skins, Install takes their zip file. To make your own, see [docs/skins.md](docs/skins.md).

### Command line

```
Relaunchy.exe [/show] [/options] [/rescan] [/rescue] [/exit] [/background]
              [/profile name] [/data folder] [/multiple] [/log]
```

When Relaunchy is running already, the first five are passed on to it. `/rescue` brings back a window that got lost: default skin, full size, middle of the screen. `/data` keeps all settings in another folder, `/profile` uses a second set of settings next to the normal one.

Settings are in `%AppData%\Relaunchy`, or in the folder `data` next to the program with portable mode (Options, General).

## What is different from Launchy

- Plugins made for Launchy are native Qt 4 libraries and cannot be loaded. The ones that came with Launchy are built in.
- There is no check for updates.
- GCalc opens the browser, because Google no longer gives its results to other programs.
- `\\` lists the servers you have used, not the whole network neighbourhood, which Windows no longer provides.
- The same shortcut in several places of the Start menu is listed once.

## Build

With the .NET 10 SDK:

```powershell
.\scripts\build.ps1
```

This runs the tests and puts the program into `dist`. Nothing is downloaded: the project uses no packages. The result needs the .NET 10 Desktop Runtime, which is part of the SDK.

`-SelfContained` includes the runtime, as the releases do, and downloads it from nuget.org. `-Installer` also makes the installer and needs [Inno Setup 6](https://jrsoftware.org/isinfo.php).

To publish a release, change the version in `Directory.Build.props` and the text in `docs/release-notes.md`, then push a tag such as `v1.0.1`. GitHub builds it, tests it, installs and uninstalls it once, and puts it on the releases page.

| Folder | Contents |
|---|---|
| `src/Relaunchy` | The program: `Core` (catalog, search, settings), `Platform` (Windows), `Skinning`, `UI`, `Plugins` |
| `src/Relaunchy.Sdk` | What plugins are written against |
| `tests/Relaunchy.Tests` | Tests. Set `RELAUNCHY_TEST_SKINS` to a folder with more skins to try them as well |
| `samples/HelloPlugin` | An example plugin |
| `tools/SkinGen` | Draws the pictures of the bundled skins and the icon |
| `installer` | The Inno Setup script. `scripts/test-installer.ps1` tries it out on the build machine |

## License

GNU General Public License, version 2 or later: see [LICENSE](LICENSE). Relaunchy follows the behaviour of [Launchy](https://www.launchy.net) by Josh Karlin, Simon Capewell and contributors, whose source was published under the same license. All pictures were drawn for Relaunchy.
