// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using SetupCoach.Core.Analysis;
using SetupCoach.Core.Feel;
using static SetupCoach.Core.Tests.TelemetryFiles;

namespace SetupCoach.Core.Tests;

/// <summary>What the real runs proved about comparing runs (check.py's quiet, wedge and corners checks).</summary>
public class CompareTests
{
    const string Lanier = "legends ford34c_lanier 2026-07-0";

    static Dictionary<(string Corner, Phase Phase), string> Verdicts(string before, string after, double? ratio = null)
    {
        var (a, b) = RunAnalysis.OnSharedMap(RunAnalysis.Open(PathOf(before), steerRatio: ratio), RunAnalysis.Open(PathOf(after), steerRatio: ratio));
        var (sa, sb, ma, mb) = (a.Summarize(), b.Summarize(), a.Moments(), b.Moments());
        return sa.Keys.Where(sb.ContainsKey).ToDictionary(k => k,
            k => Compare.PhaseVerdict(sa[k], sb[k], ma.GetValueOrDefault(k), mb.GetValueOrDefault(k)).Verdict);
    }

    /// <summary>Same setup, or only the steering ratio changed: nothing may change.</summary>
    [Theory]
    [InlineData("trucks silverado2019_homestead oval 2026-07-01 03-03-23", "trucks silverado2019_homestead oval 2026-07-04 17-26-39", null)]
    [InlineData(Lanier + "2 02-05-09", Lanier + "4 04-04-12", 12.0)]
    [InlineData(Charlotte + "01-15-20", Charlotte + "01-24-26", null)]  // 10:1 -> 14:1
    [InlineData("trucks silverado_daytona oval 2026-09-10 02-10-31", "trucks silverado_daytona oval 2026-09-10 02-45-17", null)]  // 12:1 -> 14:1
    public void QuietPairsStayQuiet(string before, string after, double? ratio)
    {
        if (!Have(before, after)) return;  // the driver's files aren't on this machine
        var moved = Verdicts(before, after, ratio).Where(kv => kv.Value is not ("no clear change" or "too few laps"))
                                                  .Select(kv => $"{kv.Key} {kv.Value}");
        Assert.Empty(moved);
    }

    /// <summary>Charlotte, wedge 52.3 -> 51.8%: off Turn 2 must come out looser.</summary>
    [TelemetryFact(Charlotte + "01-24-26", Charlotte + "01-50-10")]
    public void WedgeOutIsLooserOffTwo() =>
        Assert.Contains("looser", Verdicts(Charlotte + "01-24-26", Charlotte + "01-50-10")[("C1", Phase.Exit)]);

    /// <summary>The ovals keep their two main corners, Turns 1-2 and 3-4.</summary>
    [Theory]
    [InlineData(Charlotte + "03-44-10", null)]
    [InlineData(Lanier + "4 04-04-12", 12.0)]
    public void OvalsHaveTwoMainCorners(string run, double? ratio)
    {
        if (!Have(run)) return;
        var turns = CornerWords.OvalTurns(RunAnalysis.Open(PathOf(run), steerRatio: ratio));
        Assert.NotNull(turns);
        Assert.Equal([(1, 2), (3, 4)], turns.Values.OrderBy(t => t.First));
    }
}
