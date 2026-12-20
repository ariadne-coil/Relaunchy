// SPDX-License-Identifier: GPL-2.0-or-later
using System.Text;
using System.Windows;
using Relaunchy.Core;
using Relaunchy.Sdk;
using Relaunchy.UI;

namespace Relaunchy.Plugins;

/// <summary>The user's own commands, with "$$" standing for what is typed after Tab: "cmd ► ipconfig /all".</summary>
internal sealed class RunnerPlugin : Plugin
{
    private sealed record Command(string Name, string File, string Arguments);

    private volatile List<Command> _commands = [];
    private RowEditor? _editor;

    public override string Id => "runner";
    public override string Name => "Runner";
    public override string Description => "Your own commands. In the arguments, $$ stands for what you type after pressing Tab.";

    public override void Init()
    {
        if (!Host.Settings.GetBool("runner/configured") && Host.Settings.GetArray("runner/cmds").Count == 0)
            Host.Settings.SetArray("runner/cmds", [new Dictionary<string, string> { ["name"] = "cmd", ["file"] = @"%SystemRoot%\System32\cmd.exe", ["args"] = "/K $$" }]);
        Host.Settings.Set("runner/configured", true);
        _commands = [.. Host.Settings.GetArray("runner/cmds").Select(r => new Command(r.GetValueOrDefault("name", ""), r.GetValueOrDefault("file", ""), r.GetValueOrDefault("args", "")))
            .Where(c => c.Name.Length > 0 && c.File.Length > 0)];
    }

    public override IEnumerable<CatItem> GetCatalog(CancellationToken cancel) => _commands.Select(c =>
        new CatItem(c.File + "%%%" + c.Arguments, c.Name, Id, IconFor(c.File)) { Detail = $"{c.File} {c.Arguments}".Trim() });

    private static string IconFor(string file) => file.Contains("://") ? "res:web" : file.Contains('\\') ? file : "res:runner";

    public override void GetResults(IReadOnlyList<InputData> input, List<CatItem> results)
    {
        if (input.Count < 2 || input[0].TopResult is not { Owner: "runner" } command || input[^1].Text.Length == 0) return;
        results.Insert(0, new CatItem(input[^1].Text, input[^1].Text, Id, command.Icon) { Detail = "Run with this text", Usage = int.MaxValue });
    }

    public override LaunchAction Launch(IReadOnlyList<InputData> input, CatItem item)
    {
        var parts = item.FullPath.Split("%%%", 2);
        var values = input.Skip(1).Select(Value).ToList();
        string file = Fill(parts[0], values), arguments = parts.Length > 1 ? Fill(parts[1], values) : "";
        // Nothing asked for the remaining ones, so they go to the end like on a command line.
        if (values.Count > 0) arguments = (arguments + " " + string.Join(' ', values)).Trim();
        if (file.Contains("://")) file = new Uri(file).AbsoluteUri;
        Host.Run(file, arguments);
        return LaunchAction.Handled;
    }

    /// <summary>What a segment stands for: the path shown in the output when it is one, otherwise the text as typed.</summary>
    private static string Value(InputData segment) =>
        segment is { TopResult: { Owner: FileSearch.Owner } file } && segment.HasLabel(InputList.FileLabel) ? file.FullPath : segment.Text;

    /// <summary>Replaces each "$$" by the next value. The last one takes all that are left.</summary>
    private static string Fill(string text, List<string> values)
    {
        var pieces = text.Split("$$");
        var result = new StringBuilder(pieces[0]);
        for (int i = 1; i < pieces.Length; i++)
        {
            int take = i == pieces.Length - 1 ? values.Count : Math.Min(1, values.Count);
            result.AppendJoin(' ', values.Take(take)).Append(pieces[i]);
            values.RemoveRange(0, take);
        }
        return result.ToString().Trim();
    }

    public override FrameworkElement CreateOptions() =>
        _editor = new RowEditor(Host.Settings.GetArray("runner/cmds"), [new("Name", "name", 1), new("Program or address", "file", 2.4), new("Arguments", "args", 1.6)]);

    public override void SaveOptions() => Host.Settings.SetArray("runner/cmds", _editor!.Rows.Where(r => r["name"].Trim().Length > 0));
}
