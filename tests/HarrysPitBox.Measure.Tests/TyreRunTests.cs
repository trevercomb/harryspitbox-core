// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using SetupCoach.Core.Analysis;
using static SetupCoach.Core.Tests.TelemetryFiles;

namespace SetupCoach.Core.Tests;

/// <summary>The tyres over a run (TyreRun), built on the Xfinity Camaro's two long runs at Martinsville (2026-10-31): wedge
/// 53.8%, then 53.3%.</summary>
public class TyreRunTests
{
    const string Before = "stockcars2 camaro2019_martinsville 2026-10-31 01-51-37", After = "stockcars2 camaro2019_martinsville 2026-10-31 02-36-48";

    /// <summary>Fast on new tyres, slow in the middle, back late: stretches describe it, a straight line doesn't.</summary>
    [TelemetryFact(After)]
    public void MartinsvilleDipsAndComesBack()
    {
        var t = TyreRun.Of(RunAnalysis.Open(PathOf(After)))!;
        Assert.Equal((1, 3), (t.Best!.From, t.Best.To));
        Assert.Equal((10, 12), (t.Slowest!.From, t.Slowest.To));
        Assert.Equal((17, 19), (t.Last!.From, t.Last.To));
        Assert.Null(t.Falloff);
        Assert.Contains(TyreRun.Lines(t), l => l.StartsWith("Not a straight fall-off"));
        Assert.InRange(t.FuelPerLap!.Value, 0.4, 0.6);
        Assert.Equal(4, t.Laps[0].Pressure.Count);
    }

    /// <summary>53.3% against 53.8%: quicker lap for lap, and the LF 10 C+ cooler late in the run.</summary>
    [TelemetryFact(Before, After)]
    public void LessWedgeAgainstMore()
    {
        var now = TyreRun.Of(RunAnalysis.Open(PathOf(After)))!;
        var before = TyreRun.Of(RunAnalysis.Open(PathOf(Before)))!;
        var lines = TyreRun.Against(now, before, "that run");
        Assert.Contains(lines, l => l.StartsWith("Lap for lap (the same lap of each run): this run was quicker"));
        Assert.True(before.Change(l => l.Temp, "LF")!.Value.Late - now.Change(l => l.Temp, "LF")!.Value.Late > 10);
    }

    /// <summary>Charlotte, 10 laps: a fade a straight line does describe.</summary>
    [TelemetryFact(Charlotte + "01-15-20")]
    public void CharlotteFallsOff() =>
        Assert.InRange(TyreRun.Of(RunAnalysis.Open(PathOf(Charlotte + "01-15-20")))!.Falloff!.Value, 0.05, 0.15);
}
