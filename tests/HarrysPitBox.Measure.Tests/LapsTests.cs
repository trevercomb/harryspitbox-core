// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using SetupCoach.Core.Analysis;
using SetupCoach.Core.Telemetry;
using static SetupCoach.Core.Tests.TelemetryFiles;

namespace SetupCoach.Core.Tests;

/// <summary>The clean-lap split must match the Python prototype (balance.split_laps) exactly.</summary>
public class LapsTests
{
    const string Run1015 = Charlotte + "01-15-20";
    const string Run0315 = Charlotte + "03-15-15";
    const string Homestead = "trucks silverado2019_homestead oval 2026-07-04 17-26-39";

    static LapSplit Split(string stem) => Laps.Split(Samples.Load(IbtFile.Open(PathOf(stem))));

    [TelemetryFact(Run1015)]
    public void ReadsHeaderAndSession()
    {
        var ibt = IbtFile.Open(PathOf(Run1015));
        Assert.Equal(60, ibt.TickRate);
        Assert.Equal(23430, ibt.RecordCount);
        Assert.Equal("ARCA Chevrolet SS", SessionYaml.Value(ibt.SessionInfo, "CarScreenName"));
        Assert.Equal("stockcars2 arcachevy25", SessionYaml.PlayerCarPath(ibt.SessionInfo));
        Assert.Equal(IbtType.Double, ibt.Channels["Lat"].Type);
    }

    [TelemetryFact(Run1015)]
    public void TenLapRun()
    {
        var s = Split(Run1015);
        Assert.Equal([4, 5, 6, 7, 8, 9, 10, 11, 12, 13], s.Clean.Select(l => l.Lap));
        Assert.Equal(8, s.Best!.Lap);
        Assert.Equal(29.70, s.Best.Time, 2);
        Assert.Equal("incomplete", s.Rejected[3]);
    }

    [TelemetryFact(Run0315)]
    public void SpinsAreSlowLapsNotClean()
    {
        var s = Split(Run0315);
        Assert.Equal([1, 2, 5, 6, 7], s.Clean.Select(l => l.Lap));
        Assert.Equal(29.933, s.Best!.Time, 3);
        Assert.Equal("pit road", s.Rejected[4]);
        Assert.Equal("contact (lateral spike > 5 g)", s.Rejected[11]);
        Assert.StartsWith("slow lap (44.8 s", s.Rejected[3]);
    }

    [TelemetryFact(Homestead)]
    public void HomesteadTruck()
    {
        var s = Split(Homestead);
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 19], s.Clean.Select(l => l.Lap));
        Assert.Equal(35.483, s.Best!.Time, 3);
        Assert.StartsWith("slow lap (39.5 s", s.Rejected[18]);
    }
}
