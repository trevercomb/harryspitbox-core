// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using SetupCoach.Core.Analysis;
using static SetupCoach.Core.Tests.TelemetryFiles;

namespace SetupCoach.Core.Tests;

/// <summary>Upshifts on the first road-course run (MX-5, Lime Rock): the gear reads 0 mid-shift, the driver short-shifts
/// (around 4,900 rpm against iRacing's 7,200 rpm shift light), and the car pulls harder before the shift than after.</summary>
public class ShiftsTests
{
    [TelemetryFact("mx5 mx52016_limerock 2019 gp 2026-10-26 01-37-22")]
    public void ShortShiftingInTheMx5()
    {
        var r = RunAnalysis.Open(PathOf("mx5 mx52016_limerock 2019 gp 2026-10-26 01-37-22"));
        var ups = Shifts.Of(r);
        var lines = Shifts.Lines(r, ups);
        Assert.Equal(17, ups.Count);
        Assert.Equal(7200, Shifts.LightsOf(r).Shift);
        Assert.StartsWith("You're shifting early: most of your upshifts come around 4,900 rpm", lines[0]);
    }

    /// <summary>An oval run in top gear all the way: no shifts, nothing to say.</summary>
    [TelemetryFact(Charlotte + "03-44-10")]
    public void NoShiftsOnAnOval()
    {
        var r = RunAnalysis.Open(PathOf(Charlotte + "03-44-10"));
        Assert.Empty(Shifts.Lines(r, Shifts.Of(r)));
    }
}
