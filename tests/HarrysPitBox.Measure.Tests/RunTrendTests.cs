// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using SetupCoach.Core.Analysis;
using SetupCoach.Core.Feel;
using static SetupCoach.Core.Tests.TelemetryFiles;

namespace SetupCoach.Core.Tests;

/// <summary>A long run's start against its end (RunTrend), built after a tester's 30-lap Tundra run at Homestead went
/// loose off the exits from lap 20 while Harry's read called every corner calm (2026-10-27).</summary>
public class RunTrendTests
{
    /// <summary>Charlotte, 13 laps: the middle of Turns 1-2 went 0.7 deg looser as the RR went from 69 to 88 C.</summary>
    [TelemetryFact(Charlotte + "01-15-20")]
    public void CharlotteGoesLooserLate()
    {
        var c = Assert.Single(RunTrend.Of(RunAnalysis.Open(PathOf(Charlotte + "01-15-20"))));
        Assert.Equal(("C1", Phase.Mid, true), (c.Corner, c.Phase, c.Looser));
        Assert.Equal("RR", c.Tyre);
        Assert.InRange(c.TempLate!.Value - c.TempEarly!.Value, 15, 25);
    }

    /// <summary>Southern National Legends, 18 laps: tighter late on both entries.</summary>
    [TelemetryFact("legends ford34c_southernnational 2026-06-18 01-54-51")]
    public void SouthernNationalGoesTighterLate() =>
        Assert.All(RunTrend.Of(RunAnalysis.Open(PathOf("legends ford34c_southernnational 2026-06-18 01-54-51"))), c => Assert.False(c.Looser));

    /// <summary>Steady long runs stay quiet: Daytona Cup car, 44 laps; Lanier Legends, 37 laps.</summary>
    [TelemetryFact("stockcars chevymontecarlo03_daytona oval 2026-07-04 04-38-41", "legends ford34c_lanier 2026-07-04 04-04-12")]
    public void SteadyLongRunsStayQuiet()
    {
        Assert.Empty(RunTrend.Of(RunAnalysis.Open(PathOf("stockcars chevymontecarlo03_daytona oval 2026-07-04 04-38-41"))));
        Assert.Empty(RunTrend.Of(RunAnalysis.Open(PathOf("legends ford34c_lanier 2026-07-04 04-04-12"))));
    }
}
