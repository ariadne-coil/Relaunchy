# Writing plugins

A plugin is a .NET 10 class library with a public class that derives from `Relaunchy.Sdk.Plugin`. Copy the DLL, along with any libraries it needs, into a folder of its own under `%AppData%\Relaunchy\plugins` and restart Relaunchy. It appears under Options, Plugins, where it can be switched off.

[samples/HelloPlugin](../samples/HelloPlugin) is a complete example. Build it with `dotnet build samples\HelloPlugin -c Release`.

Only install plugins you trust. A plugin is a program and can do anything that you can do.

## What a plugin can do

| Method | When it runs | Use |
|---|---|---|
| `Init` | At the start and after its options were changed | Read the settings |
| `GetCatalog` | On every scan, on a background thread | Add fixed items, such as bookmarks |
| `GetLabels` | For every key press | Mark a part of the input, to recognise it later |
| `GetResults` | For every key press | Add results that depend on the text |
| `GetResultsAsync` | For every key press | The same for slow things, such as the network |
| `Launch` | When one of its items is launched | Do it |
| `CreateOptions`, `SaveOptions` | In the options dialog | Offer settings |

`GetLabels` and `GetResults` run while the user types, so they must be done within a few milliseconds. Results of `GetResultsAsync` are added when they arrive, unless the text has changed by then; watch the `CancellationToken`.

## Input

The text is split where the user pressed Tab. `google`, Tab, `red cats` arrives as two `InputData`. The first one has the best match for `google` in `TopResult`. To find out whether that is an item of your plugin, compare `TopResult.Owner` with your `Id`.

## Items

`new CatItem(fullPath, shortName, owner, icon)`:

- `fullPath`: what to launch. For items that the plugin launches itself this can be any text, best with a prefix like `hello:`
- `shortName`: what the user types and sees
- `owner`: your `Id`, so that `Launch` is called. Empty for files that Relaunchy should launch itself
- `icon`: a file, `file,index` for an icon inside of a program, `res:name` for a built-in one (`calcy`, `web`, `runner`, `admin`, `user`, `folder`, `copy`, `settings`, ...), or empty for the icon that Windows has for `fullPath`
- `Detail`: the second line in the list

`Launch` returns `LaunchAction.Handled`, or `LaunchItem` to let Relaunchy launch the item normally.

## Services

`Host` offers the settings file, starting programs, the clipboard, notifications and the log. Errors thrown by a plugin are caught and written to `relaunchy.log` in the settings folder.
