// SPDX-License-Identifier: GPL-2.0-or-later
using System.Windows;
using System.Windows.Controls;
using Relaunchy.Sdk;

namespace HelloPlugin;

/// <summary>
/// A small plugin that shows the three things most plugins do: add items to the catalog ("hello"), take text after Tab
/// ("hello", Tab, "Ada"), and answer to what is being typed ("guid").
/// </summary>
public sealed class HelloPlugin : Plugin
{
    private const string Label = "hello.greeting";
    private string _greeting = "Hello";
    private TextBox? _box;

    public override string Id => "hello";
    public override string Name => "Hello";
    public override string Description => "An example for writing plugins. Try \"hello\", Tab, a name; or \"guid\".";

    // Runs at the start, and again after the options were changed.
    public override void Init() => _greeting = Host.Settings.GetString("hello/greeting", "Hello");

    // A fixed item. It gets ranked, remembered and counted like any program.
    public override IEnumerable<CatItem> GetCatalog(CancellationToken cancel) =>
        [new CatItem("hello:greet", "Hello", Id, "res:user") { Detail = "Greets somebody. Press Tab and type a name" }];

    public override void GetLabels(IReadOnlyList<InputData> input)
    {
        if (input.Count > 0 && input[0].TopResult?.Owner == Id) input[0].Labels.Add(Label);
    }

    // Runs for every key press, so it must be quick. For anything slow there is GetResultsAsync.
    public override void GetResults(IReadOnlyList<InputData> input, List<CatItem> results)
    {
        if (input.Count == 1 && input[0].Text.Trim().Equals("guid", StringComparison.OrdinalIgnoreCase))
        {
            string id = Guid.NewGuid().ToString();
            results.Insert(0, new CatItem("hello:guid:" + id, id, Id, "res:copy") { Detail = "Copy this new GUID to the clipboard" });
        }
        else if (input.Count == 2 && input[0].HasLabel(Label) && input[1].Text.Trim() is { Length: > 0 } name)
            results.Insert(0, new CatItem("hello:greet", $"{_greeting}, {name}!", Id, "res:user") { Detail = "Show this as a notification" });
    }

    public override LaunchAction Launch(IReadOnlyList<InputData> input, CatItem item)
    {
        const string guid = "hello:guid:";
        if (item.FullPath.StartsWith(guid)) Host.CopyToClipboard(item.FullPath[guid.Length..]);
        else Host.Notify(input.Count > 1 && input[1].Text.Trim() is { Length: > 0 } name ? $"{_greeting}, {name}!" : $"{_greeting}!");
        return LaunchAction.Handled;
    }

    public override FrameworkElement CreateOptions()
    {
        _box = new TextBox { Text = _greeting, Width = 200, HorizontalAlignment = HorizontalAlignment.Left };
        return new StackPanel { Children = { new TextBlock { Text = "Greeting", Margin = new Thickness(0, 0, 0, 6) }, _box } };
    }

    public override void SaveOptions()
    {
        if (_box is not null) Host.Settings.Set("hello/greeting", _box.Text);
    }
}
