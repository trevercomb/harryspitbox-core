// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace SetupCoach.Core.Analysis;

/// <summary>
/// The tyres over a run, lap by lap: each clean lap's time, every tyre's surface temperature (the mean of its inside,
/// middle and outside readings over the lap on track) and hot pressure at the end of the lap, and the fuel on board.
/// The run is described by stretches of 3 laps in a row (the best, the slowest, the last), because a run often doesn't
/// fall off in a straight line (Martinsville: fast on new tyres, slow in the middle, back again late). The least-squares
/// slope of lap time on lap number is quoted only where a line fits (R² 0.4+: Charlotte's 10-lap fade is 0.44). Steadiness is the typical change from one
/// lap to the next (the median, consecutive laps only), so a slow trend like tyre wear doesn't count against the driver. Fuel burns off as the
/// run goes on and a lighter car is faster, so the falloff measured here is the tyres net of the fuel.
/// Tread wear isn't used: iRacing only updates it at a pit stop.
/// </summary>
public static class TyreRun
{
    public const int MinLaps = 6, Stretch = 3;
    public static readonly string[] Tyres = ["LF", "RF", "LR", "RR"];

    /// <summary>One clean lap. Temp in °C, Pressure in kPa (hot, end of the lap), Fuel in litres at the start of the lap.</summary>
    public sealed record Lap(int Number, double Time, IReadOnlyDictionary<string, double> Temp,
                             IReadOnlyDictionary<string, double> Pressure, double? Fuel);

    /// <summary>A run of <see cref="Stretch"/> clean laps in a row (by lap number) and their mean time.</summary>
    public sealed record Run3(int From, int To, double Mean);

    /// <summary>SlopePerLap in seconds per lap (+ = slower each lap) and R2, how well that line fits (0-1); LapToLap = the
    /// typical change (s) from one lap to the next; FuelPerLap in litres.</summary>
    public sealed record Result(IReadOnlyList<Lap> Laps, double SlopePerLap, double R2, double LapToLap,
                                Run3? Best, Run3? Slowest, Run3? Last, double? FuelPerLap)
    {
        /// <summary>The slope, when a straight line describes the run.</summary>
        public double? Falloff => R2 >= 0.4 ? SlopePerLap : null;

        /// <summary>The last stretch against the best one (s), when they aren't the same laps.</summary>
        public double? LastVsBest => Best is { } b && Last is { } l && l.From != b.From ? l.Mean - b.Mean : null;

        /// <summary>A tyre's mean over the first and the last <see cref="Stretch"/> clean laps, or null.</summary>
        public (double Early, double Late)? Change(Func<Lap, IReadOnlyDictionary<string, double>> pick, string tyre)
        {
            var early = Laps.Take(Stretch).Select(pick).Where(d => d.ContainsKey(tyre)).Select(d => d[tyre]).ToList();
            var late = Laps.TakeLast(Stretch).Select(pick).Where(d => d.ContainsKey(tyre)).Select(d => d[tyre]).ToList();
            return early.Count > 0 && late.Count > 0 ? (early.Average(), late.Average()) : null;
        }
    }

    /// <summary>The run's tyres, or null with fewer than <see cref="MinLaps"/> clean laps.</summary>
    public static Result? Of(RunAnalysis r)
    {
        var clean = r.Split.Clean.OrderBy(l => l.Lap).ToList();
        if (clean.Count < MinLaps) return null;
        var s = r.S;
        var laps = new List<Lap>();
        foreach (var l in clean)
        {
            var temp = new Dictionary<string, double>();
            var press = new Dictionary<string, double>();
            foreach (var t in Tyres)
            {
                var parts = new[] { "L", "M", "R" }.Where(p => s.Has($"{t}temp{p}")).Select(p => s[$"{t}temp{p}"]).ToList();
                if (parts.Count > 0) temp[t] = l.Indices.Average(i => parts.Average(c => c[i]));
                if (s.Has($"{t}pressure")) press[t] = s[$"{t}pressure"][l.Indices[^1]];
            }
            double? fuel = s.Has("FuelLevel") ? s["FuelLevel"][l.Indices[0]] : null;
            laps.Add(new Lap(l.Lap, l.Time, temp, press, fuel));
        }

        // Least squares of time on lap number, and how much of the spread it explains.
        double mx = laps.Average(l => l.Number), my = laps.Average(l => l.Time);
        double sxx = laps.Sum(l => (l.Number - mx) * (l.Number - mx));
        double syy = laps.Sum(l => (l.Time - my) * (l.Time - my));
        double sxy = laps.Sum(l => (l.Number - mx) * (l.Time - my));
        double slope = sxx > 0 ? sxy / sxx : 0;
        double r2 = sxx > 0 && syy > 0 ? sxy * sxy / (sxx * syy) : 0;
        var steps = new List<double>();
        for (int i = 0; i + 1 < laps.Count; i++)
            if (laps[i + 1].Number == laps[i].Number + 1) steps.Add(Math.Abs(laps[i + 1].Time - laps[i].Time));
        steps.Sort();

        // Stretches of consecutive lap numbers only: a lap thrown out (a slide, traffic) breaks the stretch.
        var stretches = new List<Run3>();
        for (int i = 0; i + Stretch <= laps.Count; i++)
            if (laps[i + Stretch - 1].Number - laps[i].Number == Stretch - 1)
                stretches.Add(new Run3(laps[i].Number, laps[i + Stretch - 1].Number, laps.Skip(i).Take(Stretch).Average(l => l.Time)));

        // Fuel per lap: the median drop between consecutive clean laps.
        var drops = new List<double>();
        for (int i = 0; i + 1 < laps.Count; i++)
            if (laps[i + 1].Number == laps[i].Number + 1 && laps[i].Fuel is { } a && laps[i + 1].Fuel is { } b && a - b > 0)
                drops.Add(a - b);
        drops.Sort();
        return new Result(laps, slope, r2, steps.Count > 0 ? steps[steps.Count / 2] : 0, stretches.MinBy(x => x.Mean),
                          stretches.MaxBy(x => x.Mean), stretches.Count > 0 ? stretches[^1] : null, drops.Count > 0 ? drops[drops.Count / 2] : null);
    }

    static string Laps3(Run3 s) => $"laps {s.From}-{s.To}";
    static string Sec(double v) => v.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
    static string Signed(double v) => (v >= 0 ? "+" : "") + Sec(v);

    /// <summary>Harry's lines for one run: the stretches, the falloff where a line fits, steadiness, tyres, pressures, fuel.</summary>
    public static IReadOnlyList<string> Lines(Result t)
    {
        var lines = new List<string>();
        if (t.Best is { } best)
        {
            var parts = new List<string> { $"Your best 3 laps in a row: {Laps3(best)}, {Sec(best.Mean)} s" };
            if (t.Slowest is { } slow && slow.From != best.From)
                parts.Add($"the slowest 3: {Laps3(slow)}, {Sec(slow.Mean)} s ({Signed(slow.Mean - best.Mean)} s)");
            if (t.Last is { } last && last.From != best.From && last.From != t.Slowest?.From)
                parts.Add($"the last 3: {Laps3(last)}, {Sec(last.Mean)} s ({Signed(last.Mean - best.Mean)} s)");
            lines.Add(string.Join("; ", parts) + ".");
        }
        if (t.Falloff is { } f && Math.Abs(f) >= 0.02)
            lines.Add(f > 0 ? $"Falling off about {Sec(f)} s a lap over the run." : $"Getting faster by about {Sec(-f)} s a lap over the run.");
        else if (t.Best is not null && t.Slowest is not null && t.Last is { } l && t.Slowest.From != t.Best.From
                 && l.Mean < t.Slowest.Mean - 0.2 && t.Slowest.From > t.Best.From)
            lines.Add("Not a straight fall-off: the laps slowed in the middle of the run and came back at the end.");
        lines.Add($"From one lap to the next your times typically changed by {Sec(t.LapToLap)} s" +
                  (t.LapToLap <= 0.15 ? ": very steady." : t.LapToLap <= 0.3 ? "." : ": a lot of that is driving, not the tyres."));
        var temps = Tyres.Select(ty => (ty, c: t.Change(l => l.Temp, ty))).Where(x => x.c is not null).ToList();
        if (temps.Count > 0)
            lines.Add("Tyre surface temperatures, first 3 laps to last 3: " +
                      string.Join(", ", temps.Select(x => $"{x.ty} {x.c!.Value.Early:F0} C to {x.c.Value.Late:F0} C")) + ".");
        var press = Tyres.Select(ty => (ty, c: t.Change(l => l.Pressure, ty))).Where(x => x.c is not null).ToList();
        if (press.Count > 0)
            lines.Add("Hot pressures, first 3 laps to last 3: " +
                      string.Join(", ", press.Select(x => $"{x.ty} {x.c!.Value.Early:F0} kPa to {x.c.Value.Late:F0} kPa")) + ".");
        if (t.FuelPerLap is { } fuel)
            lines.Add($"Fuel: {fuel:F2} L a lap. The car gets lighter as it burns off, which on its own makes the late laps a little quicker.");
        return lines;
    }

    /// <summary>This run's tyres against an earlier run's at the same track (<paramref name="label"/> names it: "your run at
    /// 1:51 AM (wedge 53.8%)"): the best and last stretches, and each tyre's temperature late in the run.</summary>
    public static IReadOnlyList<string> Against(Result now, Result before, string label)
    {
        var lines = new List<string>();
        if (now.Best is { } nb && before.Best is { } bb)
            lines.Add($"Best 3 in a row: {Sec(nb.Mean)} s, against {Sec(bb.Mean)} s on {label} ({Signed(nb.Mean - bb.Mean)} s).");
        // Lap for lap: the same lap of each run (the 5th clean-run lap against the 5th), where both have it.
        var mine = now.Laps.ToDictionary(l => l.Number - now.Laps[0].Number, l => l.Time);
        var pairs = before.Laps.Select(l => (k: l.Number - before.Laps[0].Number, t: l.Time))
                          .Where(p => mine.ContainsKey(p.k)).Select(p => mine[p.k] - p.t).ToList();
        if (pairs.Count >= MinLaps)
        {
            double mean = pairs.Average();
            lines.Add(mean <= 0
                ? $"Lap for lap (the same lap of each run): this run was quicker on {pairs.Count(d => d < 0)} of {pairs.Count}, by {Sec(-mean)} s on average."
                : $"Lap for lap (the same lap of each run): this run was slower on {pairs.Count(d => d > 0)} of {pairs.Count}, by {Sec(mean)} s on average.");
        }
        if (now.LastVsBest is { } nl && before.LastVsBest is { } bl)
            lines.Add($"The last 3 laps were {Sec(nl)} s off this run's best 3, against {Sec(bl)} s on {label}: " +
                      (nl < bl - 0.15 ? "this run held its pace better." : nl > bl + 0.15 ? "this run fell away more." : "about the same."));
        var late = Tyres.Select(ty => (ty, a: now.Change(l => l.Temp, ty), b: before.Change(l => l.Temp, ty)))
                        .Where(x => x.a is not null && x.b is not null && Math.Abs(x.a.Value.Late - x.b.Value.Late) >= 5).ToList();
        if (late.Count > 0)
            lines.Add("Late in the run, against that run: " +
                      string.Join(", ", late.Select(x => $"{x.ty} {x.a!.Value.Late:F0} C against {x.b!.Value.Late:F0} C")) + ".");
        if (now.Laps.Count < before.Laps.Count * 0.75 || before.Laps.Count < now.Laps.Count * 0.75)
            lines.Add($"The runs weren't the same length ({now.Laps.Count} and {before.Laps.Count} clean laps), so the late laps aren't at the same point.");
        return lines;
    }
}
