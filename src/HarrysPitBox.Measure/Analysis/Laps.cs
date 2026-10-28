// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using SetupCoach.Core.Telemetry;

namespace SetupCoach.Core.Analysis;

/// <summary>The channels the analysis uses, read once from a file. Optional ones are null when absent.</summary>
public sealed class Samples
{
    public static readonly string[] Required =
    [
        "Lap", "LapDistPct", "SessionTime", "Speed", "SteeringWheelAngle", "YawRate",
        "VelocityX", "VelocityY", "LatAccel", "Throttle", "Brake", "OnPitRoad", "IsOnTrack",
    ];

    public required string SessionInfo { get; init; }
    public required int TickRate { get; init; }
    public required int Count { get; init; }
    public required IReadOnlyDictionary<string, double[]> Channels { get; init; }

    public double[] this[string name] => Channels[name];
    public bool Has(string name) => Channels.ContainsKey(name);

    /// <summary>Reads the required channels plus any of <paramref name="optional"/> the file has.</summary>
    public static Samples Load(IbtFile ibt, params string[] optional)
    {
        var ch = new Dictionary<string, double[]>(StringComparer.Ordinal);
        foreach (var n in Required) ch[n] = ibt.Read(n);
        foreach (var n in optional) if (ibt.Has(n)) ch[n] = ibt.Read(n);
        return new Samples { SessionInfo = ibt.SessionInfo, TickRate = ibt.TickRate, Count = ibt.RecordCount, Channels = ch };
    }
}

/// <summary>A lap's sample indices, in time order.</summary>
public sealed record LapSamples(int Lap, int[] Indices, double Time);

public sealed record LapSplit(IReadOnlyList<LapSamples> Clean, IReadOnlyDictionary<int, string> Rejected)
{
    /// <summary>Complete laps rejected only for going off the track: not for balance or the best lap, but their
    /// on-track pieces still count for the ideal lap, and they can be replayed to see where it went wrong.</summary>
    public IReadOnlyList<LapSamples> OffTrack { get; init; } = [];

    public LapSamples? Best => Clean.Count == 0 ? null : Clean.MinBy(l => l.Time);
}

/// <summary>Clean laps: complete, driven on track and off pit road, no contact, not slow. Port of balance.split_laps.</summary>
public static class Laps
{
    /// <summary>A lateral spike above this (m/s², about 5 g) is contact.</summary>
    public const double ContactAccel = 50;
    /// <summary>A lap more than 7% slower than the session's median clean lap isn't clean.</summary>
    public const double SlowLap = 1.07;

    public static LapSplit Split(Samples s)
    {
        var lapCh = s["Lap"];
        var byLap = new SortedDictionary<int, List<int>>();
        for (int i = 0; i < s.Count; i++)
        {
            int lap = (int)lapCh[i];
            if (!byLap.TryGetValue(lap, out var list)) byLap[lap] = list = [];
            list.Add(i);
        }

        var pct = s["LapDistPct"]; var pit = s["OnPitRoad"]; var onTrack = s["IsOnTrack"];
        var lat = s["LatAccel"]; var time = s["SessionTime"];
        // All four wheels off (PlayerTrackSurface 0) for over a second: a cut chicane or a trip through the grass isn't a
        // lap to learn from (IsOnTrack only says the car is out of the garage). A brush of the apron or a kerb is kept.
        // Older files without the channel skip the check.
        var surface = s.Has("PlayerTrackSurface") ? s["PlayerTrackSurface"] : null;
        var clean = new List<LapSamples>();
        var offTrack = new List<LapSamples>();
        var rejected = new Dictionary<int, string>();
        foreach (var (lap, idx) in byLap)
        {
            string? why = null;
            if (lap < 1) why = "out lap";
            else if (idx.Min(i => pct[i]) > 0.02 || idx.Max(i => pct[i]) < 0.98) why = "incomplete";
            else if (idx.Any(i => pit[i] != 0)) why = "pit road";
            else if (!idx.All(i => onTrack[i] != 0)) why = "off track / in garage";
            else if (surface is not null && idx.Count(i => surface[i] == 0) > s.TickRate)
            {
                why = "off the track for over a second";
                offTrack.Add(new LapSamples(lap, [.. idx], time[idx[^1]] - time[idx[0]]));
            }
            else if (idx.Max(i => Math.Abs(lat[i])) > ContactAccel) why = "contact (lateral spike > 5 g)";
            if (why is null) clean.Add(new LapSamples(lap, [.. idx], time[idx[^1]] - time[idx[0]]));
            else rejected[lap] = why;
        }

        // A spin or a big save that stays on track, off pit road and off the wall passes all of the
        // above but costs seconds, and its sideways laps would scramble the corner map.
        if (clean.Count >= 3)
        {
            double limit = SlowLap * Median(clean.Select(l => l.Time));
            foreach (var l in clean.Where(l => l.Time > limit).ToList())
            {
                rejected[l.Lap] = $"slow lap ({l.Time:F1} s: spin, save or traffic)";
                clean.Remove(l);
            }
        }
        return new LapSplit(clean, rejected) { OffTrack = offTrack };
    }

    public static double Median(IEnumerable<double> values)
    {
        var v = values.OrderBy(x => x).ToArray();
        if (v.Length == 0) return double.NaN;
        return v.Length % 2 == 1 ? v[v.Length / 2] : (v[v.Length / 2 - 1] + v[v.Length / 2]) / 2;
    }
}
