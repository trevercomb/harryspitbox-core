// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using SetupCoach.Core.Feel;

namespace SetupCoach.Core.Analysis;

/// <summary>
/// Where the driver left the track: every stretch with all four wheels off (PlayerTrackSurface 0) for a quarter second
/// or more, on any complete lap, placed at a corner and phase. Grouped by place, each with the usual reason a driver
/// goes off there. Coaching, not setup: a car that goes off in the same place lap after lap is being driven past
/// what it has there.
/// </summary>
public static class OffTrack
{
    /// <summary>One trip off the track. <see cref="Phase"/> is null when it started after the corner's exit (running
    /// out of road on the way to the next one).</summary>
    public sealed record Excursion(int Lap, int Corner, Phase? Phase, double Pct, double Seconds);

    public const double MinSeconds = 0.25;

    public static IReadOnlyList<Excursion> Of(RunAnalysis r)
    {
        var s = r.S;
        if (!s.Has("PlayerTrackSurface") || r.Corners.Count == 0) return [];
        var surface = s["PlayerTrackSurface"]; var pct = s["LapDistPct"];
        var list = new List<Excursion>();
        foreach (var lap in r.Split.Clean.Concat(r.Split.OffTrack).OrderBy(l => l.Lap))
        {
            var idx = lap.Indices;
            for (int k = 0; k < idx.Length; k++)
            {
                if (surface[idx[k]] != 0) continue;
                int end = k;
                while (end + 1 < idx.Length && surface[idx[end + 1]] == 0) end++;
                double seconds = (double)(end - k + 1) / s.TickRate;
                if (seconds >= MinSeconds)
                {
                    double p = pct[idx[k]];
                    var (corner, phase) = Place(r.Corners, p);
                    list.Add(new Excursion(lap.Lap, corner, phase, p, seconds));
                }
                k = end;
            }
        }
        return list;
    }

    /// <summary>The corner and phase at lap distance <paramref name="p"/>, or the last corner it's past the exit of.</summary>
    static (int Corner, Phase? Phase) Place(IReadOnlyList<Corner> corners, double p)
    {
        for (int n = 0; n < corners.Count; n++)
            if (RunAnalysis.PhaseOf(p, corners[n]) is { } ph) return (n, ph);
        int after = Enumerable.Range(0, corners.Count).MinBy(n => RunAnalysis.Along(p, corners[n].ExitEnd));
        return (after, null);
    }

    /// <summary>Harry's lines, most laps first, then most time off: where, which laps, for how long, and the usual reason.</summary>
    public static IReadOnlyList<string> Lines(RunAnalysis r, IReadOnlyList<Excursion> trips)
    {
        var turns = CornerWords.OvalTurns(r);
        var lines = new List<string>();
        var explained = new HashSet<Phase?>();
        foreach (var g in trips.GroupBy(t => (t.Corner, t.Phase)).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Sum(t => t.Seconds)))
        {
            var (corner, phase) = g.Key;
            string where = phase is { } ph ? CornerWords.Where(r.Corners.Count, $"C{corner + 1}", ph, turns, r.CornerNames)
                : "after " + CornerWords.Where(r.Corners.Count, $"C{corner + 1}", Phase.Exit, turns, r.CornerNames).Replace("out of ", "").Replace("off ", "");
            var laps = g.Select(t => t.Lap).Distinct().ToList();
            string lapText = laps.Count == 1 ? $"lap {laps[0]}" : $"laps {string.Join(", ", laps[..^1])} and {laps[^1]}";
            string secs = string.Join(" and ", g.Select(t => $"{t.Seconds:F1} s"));
            string why = phase switch
            {
                Phase.Entry => "Usually too much speed in, or braking too late: brake a touch earlier and let the car settle before you turn.",
                Phase.Mid => "Usually more speed than the car has grip for in the middle: a little less in, so you can hold the line.",
                Phase.Exit => "Usually the power too early or too hard, or too much speed through the middle: squeeze the throttle on, and use all the exit, not more.",
                _ => "Running out of road after the corner: you're carrying more speed out than the track has room for; ease the exit.",
            };
            // The reason once per kind of place (entry, middle, exit), on its first line: six lines saying it twice read as noise.
            if (!explained.Add(phase)) why = "";
            lines.Add($"{char.ToUpperInvariant(where[0])}{where[1..]}: off the track on {lapText} ({secs}).{(why.Length > 0 ? " " + why : "")}");
        }
        return lines;
    }
}
