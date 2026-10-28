// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using SetupCoach.Core.Feel;
using SetupCoach.Core.Telemetry;

namespace SetupCoach.Core.Analysis;

/// <summary>Lap-to-lap spread (SD) of the driver's inputs at one corner; null with too few laps or no lift.</summary>
public sealed record InputSpread(double? LiftM, double? PickupM, double? VminKph, int N, int Lifted);

/// <summary>Whether a run is consistent enough to judge a setup change, and where the spread looks like the driver.</summary>
public sealed record ConsistencyReport(
    IReadOnlyDictionary<(string Corner, Phase Phase), PhaseSummary> Summary,
    double? Resolution,
    IReadOnlyList<string> Problems,
    IReadOnlyList<((string Corner, Phase Phase) Key, double Sd)> Noisy,
    IReadOnlyDictionary<(string Corner, Phase Phase), double> PaceLinked,
    IReadOnlyDictionary<(string Corner, Phase Phase), double> R)
{
    public bool Consistent => Problems.Count == 0;
}

/// <summary>
/// Is this run consistent enough to judge a setup change? Car or driver? Port of consistency.py.
///
/// Resolution: a change only counts when it beats 0.5° and the lap-to-lap spread, so each phase's SD
/// is the smallest change the run can show there; the run's figure is the median over phases.
/// Pace link: when a phase's per-lap balance follows its speed (|r| ≥ 0.7), the spread is likely the
/// driver, not the car. The cut-offs (5 laps, 1.0°, 0.7) are first guesses.
/// </summary>
public static class Consistency
{
    public const int MinLaps = 5;
    public const double NoisyDeg = 1.0;
    public const double PaceR = 0.7;
    const double Lift = 0.8, Pickup = 0.8, Brake = 0.1;

    /// <summary>The track's length in metres from the session info ("2.39 km" or miles).</summary>
    public static double TrackMetres(string session)
    {
        var v = SessionYaml.Value(session, "TrackLength").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (v.Length == 0) return 0;
        return double.Parse(v[0], CultureInfo.InvariantCulture) * (v.Length > 1 && v[1] == "km" ? 1000 : 1609.34);
    }

    /// <summary>Pearson correlation, or null when either side doesn't vary.</summary>
    public static double? Correlation(IReadOnlyList<double> x, IReadOnlyList<double> y)
    {
        double mx = x.Average(), my = y.Average(), sxy = 0, sxx = 0, syy = 0;
        for (int i = 0; i < x.Count; i++)
        {
            sxy += (x[i] - mx) * (y[i] - my);
            sxx += (x[i] - mx) * (x[i] - mx);
            syy += (y[i] - my) * (y[i] - my);
        }
        return sxx == 0 || syy == 0 ? null : sxy / Math.Sqrt(sxx * syy);
    }

    /// <summary>Per corner: lap-to-lap spread of where the driver lifts or brakes, where they're back
    /// to throttle (only on laps they lifted), and the minimum speed.</summary>
    public static IReadOnlyDictionary<string, InputSpread> CornerInputs(RunAnalysis r)
    {
        var s = r.S;
        var pct = s["LapDistPct"]; var throttle = s["Throttle"]; var brake = s["Brake"]; var speed = s["Speed"];
        double metres = TrackMetres(s.SessionInfo);
        var outMap = new Dictionary<string, InputSpread>();
        for (int n = 0; n < r.Corners.Count; n++)
        {
            var c = r.Corners[n];
            double length = RunAnalysis.Along(c.End, c.Start), ap = RunAnalysis.Along(c.Apex, c.Start);
            double Pos(int i) => RunAnalysis.Along(pct[i], c.Start - 0.05);  // 0 = 5% of a lap before the corner
            var lifts = new List<double>(); var pickups = new List<double>(); var vmins = new List<double>();
            foreach (var lap in r.Split.Clean)
            {
                // Sorted by track position: for a corner across the line, the lap's samples are out of order.
                var before = lap.Indices.Where(i => Pos(i) < ap + 0.05).OrderBy(Pos).ToList();
                var after = lap.Indices.Where(i => Pos(i) >= ap + 0.05 && Pos(i) < length + 0.10).OrderBy(Pos).ToList();
                if (before.Count == 0 || after.Count == 0) continue;
                int lift = before.FirstOrDefault(i => throttle[i] < Lift || brake[i] > Brake, -1);
                if (lift >= 0)
                {
                    lifts.Add(pct[lift] * metres);
                    int pick = after.FirstOrDefault(i => throttle[i] > Pickup, -1);
                    if (pick >= 0) pickups.Add(pct[pick] * metres);
                }
                vmins.Add(before.Concat(after).Min(i => speed[i]) * 3.6);
            }
            double? Sd(List<double> xs) => xs.Count > 2 ? RunAnalysis.StDev(xs) : null;
            outMap[$"C{n + 1}"] = new InputSpread(Sd(lifts), Sd(pickups), Sd(vmins), vmins.Count, lifts.Count);
        }
        return outMap;
    }

    /// <summary>Per corner phase: correlation between each lap's balance and its speed.</summary>
    public static IReadOnlyDictionary<(string Corner, Phase Phase), double> PaceLink(RunAnalysis r)
    {
        var outMap = new Dictionary<(string, Phase), double>();
        for (int n = 0; n < r.Corners.Count; n++)
            foreach (var p in RunAnalysis.Phases)
            {
                var sel = r.Rows.Where(x => x.Corner == $"C{n + 1}" && x.Phase == p).ToList();
                if (sel.Count < 3) continue;
                if (Correlation([.. sel.Select(x => x.Us)], [.. sel.Select(x => x.Kph)]) is { } c)
                    outMap[($"C{n + 1}", p)] = c;
            }
        return outMap;
    }

    public static ConsistencyReport Assess(RunAnalysis r)
    {
        var summ = r.Summarize();
        var sds = summ.Values.Where(s => s.N > 1).Select(s => s.Sd).ToList();
        var link = PaceLink(r);
        double? resolution = sds.Count > 0 ? Math.Max(0.5, Laps.Median(sds)) : null;
        var problems = new List<string>();
        if (r.Split.Clean.Count < MinLaps)
            problems.Add($"only {r.Split.Clean.Count} clean lap{(r.Split.Clean.Count == 1 ? "" : "s")} (want {MinLaps}+)");
        if (resolution is null)
            problems.Add("too few laps to measure spread");
        else if (resolution > NoisyDeg)
            problems.Add($"laps too varied: only changes over {resolution.Value.ToString("F1", CultureInfo.InvariantCulture)} deg can show");
        return new ConsistencyReport(
            summ, resolution, problems,
            [.. summ.Where(kv => kv.Value.Sd > NoisyDeg).Select(kv => (kv.Key, kv.Value.Sd)).OrderByDescending(x => x.Sd)],
            link.Where(kv => Math.Abs(kv.Value) >= PaceR && summ[kv.Key].Sd > 0.5).ToDictionary(kv => kv.Key, kv => kv.Value),
            link);
    }

    /// <summary>Lap-to-lap spread worth pointing out: lift point (m) and minimum speed (km/h). First guesses.</summary>
    /// <summary>Spreads of lift point (m) and minimum speed (km/h) worth mentioning in "car or driver?".</summary>
    public const double LiftSpreadM = 10, VminSpreadKph = 5;

}
