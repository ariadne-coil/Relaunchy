// SPDX-License-Identifier: GPL-2.0-or-later
using Relaunchy.Sdk;

namespace Relaunchy.Plugins;

/// <summary>
/// "gcalc ► 20 miles in km" asks Google. The original read the answer out of the result page, which Google no longer
/// serves to programs, so this opens the answer in the browser.
/// </summary>
internal sealed class GCalcPlugin : Plugin
{
    public override string Id => "gcalc";
    public override string Name => "GCalc";
    public override string Description => "Opens Google's calculator: gcalc, Tab, then for example \"20 miles in km\".";

    public override IEnumerable<CatItem> GetCatalog(CancellationToken cancel) => [new CatItem("GCalc.gcalc", "GCalc", Id, "res:gcalc") { Detail = "Google calculator" }];

    public override void GetResults(IReadOnlyList<InputData> input, List<CatItem> results)
    {
        if (input.Count != 2 || input[0].TopResult is not { Owner: "gcalc" } || input[1].Text.Trim().Length == 0) return;
        results.Insert(0, new CatItem(input[1].Text + ".gcalc", input[1].Text, Id, "res:gcalc") { Detail = "Calculate with Google", Usage = int.MaxValue });
    }

    public override LaunchAction Launch(IReadOnlyList<InputData> input, CatItem item)
    {
        string query = string.Join(' ', input.Skip(1).Select(s => s.Text)).Trim();
        Host.Run("https://www.google.com/search?q=" + Uri.EscapeDataString(query.Length > 0 ? query : "calculator"));
        return LaunchAction.Handled;
    }
}
