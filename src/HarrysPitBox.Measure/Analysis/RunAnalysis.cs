// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.Text.RegularExpressions;
using SetupCoach.Core.Feel;
using SetupCoach.Core.Telemetry;

namespace SetupCoach.Core.Analysis;

/// <summary>A corner as lap fractions: start, end, apex and where its exit phase ends. Start can be
/// greater than end when the corner crosses the start/finish line.</summary>
public sealed record Corner(double Start, double End, double Apex, double ExitEnd);

/// <summary>Balance for one corner phase on one clean lap.</summary>
public sealed record PhaseRow(int Lap, double LapTime, string Corner, Phase Phase, double Us, double Slip,
                              double Kph, double Throttle, double Brake, int Samples);

/// <summary>A corner phase averaged over the clean laps.</summary>
public sealed record PhaseSummary(double Us, double Sd, double Slip, double Kph, double Throttle, double Brake, int N);

/// <summary>How often the rear stepped out in a phase, on all laps on track.</summary>
public sealed record Moments(int Laps, int Count, int Big, IReadOnlyList<int> BigLaps, double Worst, double Typical,
                             IReadOnlyList<int> LapList, IReadOnlyList<int> MomentLaps)
{
    /// <summary>Each counted lap's worst oversteer slip there (deg): for comparing the start of a run with the end.</summary>
    public IReadOnlyDictionary<int, double> WorstByLap { get; init; } = new Dictionary<int, double>();

    /// <summary>A pattern, not a one-off: 2+ moments on 20%+ of laps, or 2+ big slides on 10%+ of laps.</summary>
    public bool ReadsLoose => (Big >= 2 && (double)Big / Laps >= 0.1) || (Count >= 2 && (double)Count / Laps >= 0.2);
}

/// <summary>
/// One session analysed: clean laps, the corner map, balance per corner phase per lap, and the
/// slides. Port of balance.analyze and its helpers; the Python prototype is the spec.
///
/// Understeer angle US = (steer − straight-line steer) / steering ratio − wheelbase × yaw rate /
/// speed, in degrees; positive is tight. Corners come from curvature averaged over clean laps.
/// </summary>
public sealed partial class RunAnalysis
{
    public const int Bins = 1000;
    public const double MinRadius = 350;
    /// <summary>The exit phase ends where curvature falls below this share of the corner threshold.</summary>
    public const double ExitCurv = 0.35;
    /// <summary>Sideslip past the session's typical lap that counts as the rear stepping out.</summary>
    public const double MomentDeg = 3.0;
    /// <summary>… and as a big slide: a spin or a big save.</summary>
    public const double BigSlideDeg = 10.0;

    public static readonly string[] Optional = ["LFtempM", "RFtempM", "LRtempM", "RRtempM", "Lat", "Lon", "Gear", "RPM", "LongAccel", "PlayerTrackSurface",
        // The tyres over the run (TyreRun): the rest of each tread's surface temperatures, hot pressures, fuel.
        "LFtempL", "LFtempR", "RFtempL", "RFtempR", "LRtempL", "LRtempR", "RRtempL", "RRtempR",
        "LFpressure", "RFpressure", "LRpressure", "RRpressure", "FuelLevel"];
    public static readonly Phase[] Phases = [Phase.Entry, Phase.Mid, Phase.Exit];

    public string Path { get; }
    public Samples S { get; }
    public string CarPath { get; }
    public double Wheelbase { get; }
    /// <summary>The car isn't in Harry's tables yet: Cars.TypicalWheelbase / TypicalSteeringRatio stood in.</summary>
    public bool WheelbaseGuessed { get; private init; }
    public bool RatioGuessed { get; private init; }
    public double Ratio { get; }
    public LapSplit Split { get; }
    public double Steer0 { get; }
    public double Slip0 { get; }
    public IReadOnlyList<Corner> Corners { get; }
    public IReadOnlyList<PhaseRow> Rows { get; }
    public int Hz => S.TickRate;
    public IReadOnlyList<int> CleanLaps => [.. Split.Clean.Select(l => l.Lap)];

    /// <summary>The track's names for the corners ("Big Bend"), from the shipped outlines; null where there's none.</summary>
    public IReadOnlyList<string?> CornerNames => _cornerNames ??= Tracks.CornerNames.For(this);
    IReadOnlyList<string?>? _cornerNames;

    RunAnalysis(string path, Samples s, double wheelbase, double ratio, LapSplit split, IReadOnlyList<Corner>? corners)
    {
        Path = path;
        S = s;
        CarPath = SessionYaml.PlayerCarPath(s.SessionInfo);
        Wheelbase = wheelbase;
        Ratio = ratio;
        Split = split;
        (Steer0, Slip0) = StraightLine();
        Corners = corners ?? FindCorners(1 / MinRadius, 0.01);
        Rows = BuildRows();
    }

    /// <summary>Analyse a session; pass <paramref name="corners"/> to measure it on another session's map.</summary>
    public static RunAnalysis Open(string path, IReadOnlyList<Corner>? corners = null, double? wheelbase = null, double? steerRatio = null)
    {
        var s = Samples.Load(IbtFile.Open(path), Optional);
        var car = SessionYaml.PlayerCarPath(s.SessionInfo);
        var knownWb = wheelbase ?? Cars.Wheelbase(car);
        var knownRatio = steerRatio ?? SteeringRatio(s.SessionInfo) ?? Cars.SteeringRatio(car);
        var wb = knownWb ?? Cars.TypicalWheelbase;
        var ratio = knownRatio ?? Cars.TypicalSteeringRatio;
        var split = Laps.Split(s);
        if (split.Clean.Count == 0)
        {
            var why = string.Join(", ", split.Rejected.Select(r => $"lap {r.Key} {r.Value}"));
            throw new AnalysisException($"No clean laps ({(why.Length > 0 ? why : "no laps recorded")}).");
        }
        return new RunAnalysis(path, s, wb, ratio, split, corners) { WheelbaseGuessed = knownWb is null, RatioGuessed = knownRatio is null };
    }

    /// <summary>Both sessions measured on the corner map of whichever has more clean laps.</summary>
    public static (RunAnalysis A, RunAnalysis B) OnSharedMap(RunAnalysis a, RunAnalysis b) =>
        b.Split.Clean.Count > a.Split.Clean.Count
            ? (new RunAnalysis(a.Path, a.S, a.Wheelbase, a.Ratio, a.Split, b.Corners) { WheelbaseGuessed = a.WheelbaseGuessed, RatioGuessed = a.RatioGuessed }, b)
            : (a, new RunAnalysis(b.Path, b.S, b.Wheelbase, b.Ratio, b.Split, a.Corners) { WheelbaseGuessed = b.WheelbaseGuessed, RatioGuessed = b.RatioGuessed });

    [GeneratedRegex(@"SteeringRatio:\s*([\d.]+)\s*:\s*1")]
    private static partial Regex SteeringRatioLine();

    static double? SteeringRatio(string session)
    {
        var m = SteeringRatioLine().Match(SessionYaml.Block(session, "CarSetup"));
        return m.Success ? double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : null;
    }

    public static double Along(double pct, double start) => Mod(pct - start, 1.0);
    static double Mod(double x, double m) { var r = x % m; return r < 0 ? r + m : r; }

    public static Phase? PhaseOf(double pct, Corner c)
    {
        double x = Along(pct, c.Start), length = Along(c.End, c.Start), ap = Along(c.Apex, c.Start);
        double half = 0.2 * length;
        if (x >= Along(c.ExitEnd, c.Start)) return null;
        return x < ap - half ? Phase.Entry : x <= ap + half ? Phase.Mid : Phase.Exit;
    }

    public double Sideslip(int i) => Math.Atan2(S["VelocityY"][i], S["VelocityX"][i]) * 180 / Math.PI;

    IEnumerable<int> CleanIndices => Split.Clean.SelectMany(l => l.Indices);

    (double, double) StraightLine()
    {
        var speed = S["Speed"]; var yaw = S["YawRate"];
        var idx = CleanIndices.Where(i => speed[i] > 20 && Math.Abs(yaw[i] / speed[i]) < 1.0 / 1500).ToList();
        if (idx.Count == 0) return (0, 0);
        return (Laps.Median(idx.Select(i => S["SteeringWheelAngle"][i])), Laps.Median(idx.Select(Sideslip)));
    }

    static double Mean(IReadOnlyList<double> xs) => xs.Count == 0 ? double.NaN : xs.Sum() / xs.Count;

    IReadOnlyList<Corner> FindCorners(double minCurv, double minLen)
    {
        var speed = S["Speed"]; var yaw = S["YawRate"]; var pct = S["LapDistPct"];
        var acc = new double[Bins]; var cnt = new int[Bins];
        foreach (var i in CleanIndices)
        {
            if (speed[i] > 5)
            {
                int b = Math.Min((int)(pct[i] * Bins), Bins - 1);
                acc[b] += Math.Abs(yaw[i] / speed[i]);
                cnt[b]++;
            }
        }
        var curv0 = new double[Bins];
        for (int k = 0; k < Bins; k++) curv0[k] = cnt[k] > 0 ? acc[k] / cnt[k] : 0;
        // Work on the lap as a circle, starting from its straightest point, so no corner is cut by the line.
        var circ = new double[Bins];
        for (int k = 0; k < Bins; k++)
        {
            double sum = 0;
            for (int d = -5; d <= 5; d++) sum += curv0[(int)Mod(k + d, Bins)];
            circ[k] = sum / 11;
        }
        int start = Array.IndexOf(circ, circ.Min());
        var curv = new double[Bins];
        for (int k = 0; k < Bins; k++) curv[k] = curv0[(k + start) % Bins];
        double peak = curv.OrderBy(x => x).ElementAt((int)(0.95 * Bins));
        double thr = Math.Max(minCurv, 0.5 * peak);
        var hot = curv.Select(c => c > thr).ToArray();
        // Close gaps of up to 1% of the lap, or where the curvature never drops below 60% of the threshold.
        int gap = Bins / 100;
        for (int i = 0; i < Bins;)
        {
            if (!hot[i])
            {
                int j = i;
                while (j < Bins && !hot[j]) j++;
                if (0 < i && j < Bins && (j - i <= gap || curv[i..j].Min() > 0.6 * thr))
                    for (int k = i; k < j; k++) hot[k] = true;
                i = j;
            }
            else i++;
        }
        var smooth = new double[Bins];
        for (int k = 0; k < Bins; k++)
        {
            int lo = Math.Max(k - 5, 0), hi = Math.Min(k + 6, Bins);
            smooth[k] = Mean(curv[lo..hi]);
        }
        var corners = new List<Corner>();
        for (int i = 0; i < Bins;)
        {
            if (hot[i])
            {
                int j = i;
                while (j < Bins && hot[j]) j++;
                if ((double)(j - i) / Bins >= minLen)
                {
                    var seg = smooth[i..j];
                    int apex = i + Array.IndexOf(seg, seg.Max());
                    // The car is still turning while it accelerates away: the exit runs on until the
                    // radius opens past ~3x the threshold radius (at most half the corner's length again).
                    int k = j;
                    while (k < Math.Min(Bins, j + (j - i) / 2) && !hot[k] && smooth[k] > ExitCurv * thr) k++;
                    double F(double x) => Mod(x + start, Bins) / Bins;
                    corners.Add(new Corner(F(i), F(j), F(apex + 0.5), F(k)));
                }
                i = j;
            }
            else i++;
        }
        return [.. corners.OrderBy(c => c.Start).ThenBy(c => c.End)];  // C1 = first corner after the line
    }

    IReadOnlyList<PhaseRow> BuildRows()
    {
        var speed = S["Speed"]; var pct = S["LapDistPct"]; var steer = S["SteeringWheelAngle"]; var yaw = S["YawRate"];
        var thr = S["Throttle"]; var brk = S["Brake"];
        var rows = new List<PhaseRow>();
        foreach (var lap in Split.Clean.OrderBy(l => l.Lap))
        {
            double lapTime = Math.Round(lap.Time, 3);
            for (int n = 0; n < Corners.Count; n++)
            {
                var byPhase = Phases.ToDictionary(p => p, _ => new List<int>());
                foreach (var i in lap.Indices)
                    if (speed[i] > 5 && PhaseOf(pct[i], Corners[n]) is { } ph) byPhase[ph].Add(i);
                foreach (var (phase, pi) in byPhase)
                {
                    if (pi.Count < Hz / 10) continue;
                    var us = pi.Select(i => ((steer[i] - Steer0) / Ratio - Wheelbase * yaw[i] / speed[i]) * 180 / Math.PI).ToList();
                    var beta = pi.Select(i => Sideslip(i) - Slip0).ToList();
                    rows.Add(new PhaseRow(lap.Lap, lapTime, $"C{n + 1}", phase,
                        Math.Round(Mean(us), 2), Math.Round(Mean(beta), 2),
                        Math.Round(Mean(pi.Select(i => speed[i]).ToList()) * 3.6, 1),
                        Math.Round(Mean(pi.Select(i => thr[i]).ToList()), 2),
                        Math.Round(Mean(pi.Select(i => brk[i]).ToList()), 2), pi.Count));
                }
            }
        }
        return rows;
    }

    /// <summary>Clean lap → its time, rounded to the millisecond (balance.analyze's lap_times).</summary>
    public IReadOnlyDictionary<int, double> LapTimes => Rows.GroupBy(r => r.Lap).ToDictionary(g => g.Key, g => g.First().LapTime);

    public IReadOnlyDictionary<(string Corner, Phase Phase), PhaseSummary> Summarize()
    {
        var outMap = new Dictionary<(string, Phase), PhaseSummary>();
        for (int n = 0; n < Corners.Count; n++)
            foreach (var p in Phases)
            {
                var sel = Rows.Where(r => r.Corner == $"C{n + 1}" && r.Phase == p).ToList();
                if (sel.Count == 0) continue;
                var us = sel.Select(r => r.Us).ToList();
                outMap[($"C{n + 1}", p)] = new PhaseSummary(Mean(us), us.Count > 1 ? StDev(us) : 0,
                    Mean(sel.Select(r => r.Slip).ToList()), Mean(sel.Select(r => r.Kph).ToList()),
                    Mean(sel.Select(r => r.Throttle).ToList()), Mean(sel.Select(r => r.Brake).ToList()), sel.Count);
            }
        return outMap;
    }

    public static double StDev(IReadOnlyList<double> xs)
    {
        double m = xs.Average();
        return Math.Sqrt(xs.Sum(x => (x - m) * (x - m)) / (xs.Count - 1));
    }

    /// <summary>Per corner, +1 for a left turn, −1 for a right turn (mean yaw rate on clean laps).</summary>
    public IReadOnlyList<int> TurnSigns()
    {
        var yaw = S["YawRate"]; var pct = S["LapDistPct"];
        var clean = CleanIndices.ToList();
        return [.. Corners.Select(c => Mean(clean.Where(i => PhaseOf(pct[i], c) is not null).Select(i => yaw[i]).ToList()) > 0 ? 1 : -1)];
    }

    bool OnTrackAtSpeed(int i) => S["Speed"][i] >= 20 && S["IsOnTrack"][i] != 0 && S["OnPitRoad"][i] == 0;

    /// <summary>How often the rear stepped out, per corner phase, on ALL laps on track: each lap's worst
    /// oversteer sideslip against the session's typical (median) lap.</summary>
    public IReadOnlyDictionary<(string Corner, Phase Phase), Moments> Moments()
    {
        var turn = TurnSigns();
        var pct = S["LapDistPct"]; var lapCh = S["Lap"];
        var peaks = new Dictionary<(string, Phase), Dictionary<int, List<double>>>();
        var order = new List<(string, Phase)>();
        for (int i = 0; i < S.Count; i++)
        {
            if (!OnTrackAtSpeed(i)) continue;
            for (int n = 0; n < Corners.Count; n++)
            {
                if (PhaseOf(pct[i], Corners[n]) is not { } ph) continue;
                double over = -(Sideslip(i) - Slip0) * turn[n];
                var key = ($"C{n + 1}", ph);
                if (!peaks.TryGetValue(key, out var laps)) { peaks[key] = laps = []; order.Add(key); }
                int lap = (int)lapCh[i];
                if (!laps.TryGetValue(lap, out var list)) laps[lap] = list = [];
                list.Add(over);
            }
        }
        var outMap = new Dictionary<(string, Phase), Moments>();
        foreach (var key in order)
        {
            var laps = peaks[key];
            var counted = laps.Where(kv => kv.Value.Count >= Hz / 10).Select(kv => kv.Key).OrderBy(l => l).ToList();
            if (counted.Count == 0) continue;
            var worst = counted.Select(l => laps[l].Max()).ToList();
            double typical = Laps.Median(worst);
            var big = counted.Where(l => laps[l].Max() > typical + BigSlideDeg).ToList();
            outMap[key] = new Moments(counted.Count, worst.Count(w => w > typical + MomentDeg), big.Count, big,
                worst.Max(), typical, counted, [.. counted.Where(l => laps[l].Max() > typical + MomentDeg)])
            { WorstByLap = counted.ToDictionary(l => l, l => laps[l].Max()) };
        }
        return outMap;
    }

    /// <summary>Road-wheel angle against the turn, past straight-line steer, that counts as a catch.</summary>
    public const double CatchDeg = 0.5;

    /// <summary>Laps with a catch (countersteer) per corner phase, on all laps on track.</summary>
    public IReadOnlyDictionary<(string Corner, Phase Phase), int> Catches()
    {
        var turn = TurnSigns();
        var pct = S["LapDistPct"]; var steer = S["SteeringWheelAngle"]; var lapCh = S["Lap"];
        var outMap = new Dictionary<(string, Phase), HashSet<int>>();
        for (int i = 0; i < S.Count; i++)
        {
            if (!OnTrackAtSpeed(i)) continue;
            for (int n = 0; n < Corners.Count; n++)
                if (PhaseOf(pct[i], Corners[n]) is { } ph && (steer[i] - Steer0) / Ratio * 180 / Math.PI * turn[n] < -CatchDeg)
                {
                    var key = ($"C{n + 1}", ph);
                    if (!outMap.TryGetValue(key, out var set)) outMap[key] = set = [];
                    set.Add((int)lapCh[i]);
                }
        }
        return outMap.ToDictionary(kv => kv.Key, kv => kv.Value.Count);
    }

    /// <summary>rad/s of road-wheel steering rate below which the wheel counts as still.</summary>
    const double Reversal = 0.002;

    /// <summary>Corner → mean steering reversals per entry on clean laps.</summary>
    public IReadOnlyDictionary<string, double> EntryCorrections()
    {
        var pct = S["LapDistPct"]; var steer = S["SteeringWheelAngle"];
        var outMap = new Dictionary<string, double>();
        for (int n = 0; n < Corners.Count; n++)
        {
            var counts = new List<double>();
            foreach (var lap in Split.Clean)
            {
                var sw = lap.Indices.Where(i => PhaseOf(pct[i], Corners[n]) == Phase.Entry).Select(i => steer[i] / Ratio).ToList();
                var signs = new List<int>();
                for (int k = 0; k + 1 < sw.Count; k++)
                {
                    double d = (sw[k + 1] - sw[k]) * Hz;
                    int sgn = d > Reversal ? 1 : d < -Reversal ? -1 : 0;
                    if (sgn != 0) signs.Add(sgn);
                }
                int rev = 0;
                for (int k = 0; k + 1 < signs.Count; k++) if (signs[k] != signs[k + 1]) rev++;
                counts.Add(rev);
            }
            if (counts.Count > 0) outMap[$"C{n + 1}"] = counts.Average();
        }
        return outMap;
    }

    /// <summary>Mean surface temperature (°C) of a tyre ("RR"…) over a lap on track, or null.</summary>
    public double? LapTemp(string tyre, int lap)
    {
        var ch = $"{tyre}tempM";
        if (!S.Has(ch)) return null;
        var lapCh = S["Lap"]; var on = S["IsOnTrack"]; var pit = S["OnPitRoad"]; var t = S[ch];
        var vals = new List<double>();
        for (int i = 0; i < S.Count; i++)
            if ((int)lapCh[i] == lap && on[i] != 0 && pit[i] == 0) vals.Add(t[i]);
        return vals.Count > 0 ? vals.Average() : null;
    }
}

public sealed class AnalysisException(string message) : Exception(message);
