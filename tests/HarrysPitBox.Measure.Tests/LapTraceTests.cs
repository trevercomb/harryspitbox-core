// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using SetupCoach.Core.Analysis;
using SetupCoach.Core.Feel;
using static SetupCoach.Core.Tests.TelemetryFiles;

namespace SetupCoach.Core.Tests;

/// <summary>Laps on the replay grid: time runs forward, the lookups invert, and the section losses add up.</summary>
public class LapTraceTests
{
    [TelemetryFact(Charlotte + "01-15-20")]
    public void BestAndWorstLapOnOneGrid()
    {
        var r = RunAnalysis.Open(PathOf(Charlotte + "01-15-20"));
        var pos = Gps.Xy(r, Gps.Origin(r));
        var laps = r.CleanLaps.Select(l => LapTrace.From(r, l, pos)).ToList();
        foreach (var t in laps)
        {
            for (int b = 1; b <= LapTrace.N; b++) Assert.True(t.Time[b] >= t.Time[b - 1], $"lap {t.Lap} bin {b}");
            Assert.Equal(t.LapTime, t.Time[LapTrace.N]);
            Assert.Equal(0.5, t.PctAt(t.TimeAt(0.5)), 3);
            Assert.NotNull(t.X);
            Assert.InRange(t.Kph.Min(), 150, 350);  // ARCA at Charlotte: never slow on a clean lap
        }
        var best = laps.MinBy(t => t.LapTime)!;
        var worst = laps.MaxBy(t => t.LapTime)!;
        Assert.Equal(worst.LapTime - best.LapTime, worst.LossBySection(best).Sum(s => s.Lost), 6);
        // Same track, so the line never strays more than a track width from the best lap's.
        Assert.InRange(worst.LineAgainst(best)!.Max(Math.Abs), 0, 20);
    }

    /// <summary>The ideal lap (2026-10-26): each piece between corner exits from the lap fastest there, on
    /// track. At Lime Rock every lap went off somewhere (an incident each lap: laps 1 and 2 for 27 s and 8 s, laps 4 and 5 in Corner 2),
    /// so only lap 3 is clean, but the other laps' on-track pieces still count. Before the off-track check, lap 2's cut
    /// chicane made a 66.7 s "ideal" out of a 72.6 s best.</summary>
    [TelemetryFact("mx5 mx52016_limerock 2019 gp 2026-10-26 01-37-22")]
    public void IdealLapStitchesTheFastestOnTrackPieces()
    {
        var r = RunAnalysis.Open(PathOf("mx5 mx52016_limerock 2019 gp 2026-10-26 01-37-22"));
        Assert.Equal([3], r.CleanLaps);
        Assert.Equal([1, 2, 4, 5], r.Split.OffTrack.Select(l => l.Lap));
        var pos = Gps.Xy(r, Gps.Origin(r));
        var laps = r.CleanLaps.Concat(r.Split.OffTrack.Select(l => l.Lap)).Select(l => LapTrace.From(r, l, pos)).ToList();
        var best = laps.Single(t => t.Lap == 3);
        var (ideal, pieces) = LapTrace.Ideal(laps, r.Corners.Select(c => c.ExitEnd));
        Assert.Equal(r.Corners.Count + 1, pieces.Count);  // between the corner exits, plus the run to the line
        Assert.Equal(ideal.LapTime, pieces.Sum(p => p.Seconds), 6);
        Assert.InRange(best.LapTime - ideal.LapTime, 0.05, 3);
        Assert.Contains(pieces, p => p.Lap != 3);
        foreach (var p in pieces)  // never a piece the lap left the track in
        {
            var from = laps.Single(t => t.Lap == p.Lap);
            Assert.False(from.Off.Skip((int)Math.Round(p.From * LapTrace.N)).Take((int)Math.Round((p.To - p.From) * LapTrace.N)).Any(o => o) && p.Lap != 3);
        }
        for (int b = 1; b <= LapTrace.N; b++) Assert.True(ideal.Time[b] >= ideal.Time[b - 1], $"bin {b}");
        Assert.Equal(0.5, ideal.PctAt(ideal.TimeAt(0.5)), 3);
    }

    /// <summary>Where the driver left the track at Lime Rock: every lap went off somewhere (an incident a lap).</summary>
    [TelemetryFact("mx5 mx52016_limerock 2019 gp 2026-10-26 01-37-22")]
    public void FindsWhereTheCarLeftTheTrack()
    {
        var r = RunAnalysis.Open(PathOf("mx5 mx52016_limerock 2019 gp 2026-10-26 01-37-22"));
        var trips = OffTrack.Of(r);
        var lines = OffTrack.Lines(r, trips);
        // Corner 2's exit on laps 4 and 5 is the pattern (the driver agreed: catching the rear off Corner 2), first because
        // it ties with Corner 3 on laps (2) and has the most time off; lap 1's trip through the grass out of Corner 1 is there too.
        Assert.StartsWith("Out of Corner 2 (The Lefthander): off the track on laps 4 and 5 (2.7 s and 3.0 s). Usually the power too early", lines[0]);
        Assert.Contains(trips, t => t is { Lap: 1, Corner: 0, Phase: Phase.Exit } && t.Seconds > 20);
        Assert.DoesNotContain(trips, t => t.Seconds < OffTrack.MinSeconds);
    }
}
