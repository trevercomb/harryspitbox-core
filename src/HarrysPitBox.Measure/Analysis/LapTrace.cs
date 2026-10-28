// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace SetupCoach.Core.Analysis;

/// <summary>
/// One clean lap resampled onto a fixed grid of lap distance (N bins of LapDistPct), so two laps can
/// be compared point for point and replayed side by side: time since the line, speed, pedals,
/// steering and, with GPS, position. Gaps in the grid are filled by linear interpolation.
/// </summary>
public sealed class LapTrace
{
    public const int N = 1000;

    public int Lap { get; }
    public double LapTime { get; }
    /// <summary>Seconds since the lap started, at each bin; Time[N] is the lap time.</summary>
    public double[] Time { get; } = new double[N + 1];
    public double[] Kph { get; } = new double[N];
    public double[] Throttle { get; } = new double[N];
    public double[] Brake { get; } = new double[N];
    /// <summary>Steering wheel angle in degrees; positive is turning left (iRacing's sign).</summary>
    public double[] SteerDeg { get; } = new double[N];
    public double[]? X { get; }
    /// <summary>Bins where all four wheels were off the track (PlayerTrackSurface 0); all false in older files.</summary>
    public bool[] Off { get; } = new bool[N];
    public double[]? Y { get; }

    LapTrace(int lap, double lapTime, bool gps)
    {
        Lap = lap;
        LapTime = lapTime;
        if (gps) { X = new double[N]; Y = new double[N]; }
    }

    /// <summary>A clean lap of <paramref name="r"/>; <paramref name="pos"/> from Gps.Xy (one origin
    /// for every lap that will be drawn together), or null without GPS.</summary>
    public static LapTrace From(RunAnalysis r, int lap, (double[] X, double[] Y)? pos)
    {
        var s = r.S;
        var idx = r.Split.Clean.Concat(r.Split.OffTrack).First(l => l.Lap == lap).Indices;
        var pct = s["LapDistPct"]; var time = s["SessionTime"]; var speed = s["Speed"];
        var throttle = s["Throttle"]; var brake = s["Brake"]; var steer = s["SteeringWheelAngle"];
        var surface = s.Has("PlayerTrackSurface") ? s["PlayerTrackSurface"] : null;
        var t = new LapTrace(lap, r.LapTimes.TryGetValue(lap, out var lt) ? lt : time[idx[^1]] - time[idx[0]], pos is not null);

        // The first sample in each bin, keeping only forward progress (the lap's first samples can
        // still read ~0.999 just after the line).
        var have = new bool[N];
        int last = -1;
        double t0 = time[idx[0]];
        foreach (var i in idx)
        {
            int b = Math.Min((int)(pct[i] * N), N - 1);
            if (surface is not null && surface[i] == 0 && b >= 0) t.Off[b] = true;
            if (b <= last || (last < 0 && b > N / 20)) continue;
            last = b;
            have[b] = true;
            t.Time[b] = time[i] - t0;
            t.Kph[b] = speed[i] * 3.6;
            t.Throttle[b] = throttle[i];
            t.Brake[b] = brake[i];
            t.SteerDeg[b] = steer[i] * 180 / Math.PI;
            if (pos is { } p) { t.X![b] = p.X[i]; t.Y![b] = p.Y[i]; }
        }
        t.Time[N] = t.LapTime;
        var arrays = new List<double[]> { t.Kph, t.Throttle, t.Brake, t.SteerDeg };
        if (t.X is not null) { arrays.Add(t.X); arrays.Add(t.Y!); }
        Fill(have, t.Time, arrays);
        return t;
    }

    /// <summary>One piece of the ideal lap: lap distance <see cref="From"/> to <see cref="To"/>, taken from
    /// <see cref="Lap"/> (<see cref="Source"/>, which may be from another run), which did it in <see cref="Seconds"/>;
    /// <see cref="BestLapSeconds"/> is the best lap's time there.</summary>
    public sealed record IdealPiece(double From, double To, int Lap, double Seconds, double BestLapSeconds, LapTrace Source);

    /// <summary>
    /// The ideal lap: each piece of the lap (between <paramref name="cuts"/>, lap distances such as the corner
    /// exits, where the car is on a straight) from whichever lap was fastest there, stitched into one lap that
    /// can be replayed like any other. Its Lap is 0. A piece where a lap had all four wheels off doesn't count for that
    /// lap (the best lap's is used if every lap went off there). Pieces from different laps don't always add up exactly (a
    /// fast exit carries speed onto the next straight), as with any ideal lap.
    /// </summary>
    public static (LapTrace Trace, IReadOnlyList<IdealPiece> Pieces) Ideal(IReadOnlyCollection<LapTrace> laps, IEnumerable<double> cuts)
    {
        if (laps.Count == 0) throw new ArgumentException("No laps.", nameof(laps));
        var best = laps.MinBy(l => l.LapTime)!;
        var bins = cuts.Select(c => (int)Math.Round(Math.Clamp(c, 0, 1) * N)).Append(0).Append(N).Distinct().Order().ToList();
        var gps = laps.All(l => l.X is not null);
        var pieces = new List<IdealPiece>();
        var t = new LapTrace(0, 0, gps);
        for (int k = 0; k + 1 < bins.Count; k++)
        {
            int a = bins[k], b = bins[k + 1];
            double Span(LapTrace l) => l.Time[b] - l.Time[a];
            // Only pieces driven on the track: a cut chicane is fast and not a lap anyone can copy.
            var onTrack = laps.Where(l => !l.Off.AsSpan(a, Math.Min(b, N) - a).Contains(true)).ToList();
            var from = onTrack.Count > 0 ? onTrack.MinBy(Span)! : best;
            for (int i = a; i <= b; i++)
            {
                t.Time[i] = t.Time[a] + from.Time[i] - from.Time[a];
                if (i == N) break;
                t.Kph[i] = from.Kph[i]; t.Throttle[i] = from.Throttle[i]; t.Brake[i] = from.Brake[i]; t.SteerDeg[i] = from.SteerDeg[i];
                if (gps) { t.X![i] = from.X![i]; t.Y![i] = from.Y![i]; }
            }
            pieces.Add(new IdealPiece((double)a / N, (double)b / N, from.Lap, Span(from), Span(best), from));
        }
        var ideal = new LapTrace(0, t.Time[N], gps);
        Array.Copy(t.Time, ideal.Time, N + 1);
        foreach (var (src, dst) in new[] { (t.Kph, ideal.Kph), (t.Throttle, ideal.Throttle), (t.Brake, ideal.Brake), (t.SteerDeg, ideal.SteerDeg) })
            Array.Copy(src, dst, N);
        if (gps) { Array.Copy(t.X!, ideal.X!, N); Array.Copy(t.Y!, ideal.Y!, N); }
        return (ideal, pieces);
    }

    /// <summary>Linear interpolation across the bins without a sample; the ends copy the nearest one.</summary>
    static void Fill(bool[] have, double[] time, List<double[]> arrays)
    {
        int first = Array.IndexOf(have, true);
        if (first < 0) return;
        for (int b = 0; b < first; b++)
        {
            time[b] = time[first] * b / Math.Max(first, 1);
            foreach (var a in arrays) a[b] = a[first];
        }
        int prev = first;
        for (int b = first + 1; b <= N; b++)
        {
            if (b < N && !have[b]) continue;
            for (int k = prev + 1; k < b; k++)
            {
                double f = (double)(k - prev) / (b - prev);
                time[k] = time[prev] + (time[b] - time[prev]) * f;
                foreach (var a in arrays) a[k] = b < N ? a[prev] + (a[b] - a[prev]) * f : a[prev];
            }
            prev = b;
        }
    }

    /// <summary>Lap distance (0–1) reached <paramref name="seconds"/> into the lap.</summary>
    public double PctAt(double seconds)
    {
        if (seconds <= 0) return 0;
        if (seconds >= Time[N]) return 1;
        int lo = 0, hi = N;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) / 2;
            if (Time[mid] <= seconds) lo = mid; else hi = mid;
        }
        double span = Time[hi] - Time[lo];
        return (lo + (span > 0 ? (seconds - Time[lo]) / span : 0)) / N;
    }

    /// <summary>Seconds into the lap at lap distance <paramref name="pct"/> (0–1).</summary>
    public double TimeAt(double pct)
    {
        double x = Math.Clamp(pct, 0, 1) * N;
        int b = Math.Min((int)x, N - 1);
        return Time[b] + (Time[b + 1] - Time[b]) * (x - b);
    }

    /// <summary>Value of a per-bin channel at lap distance <paramref name="pct"/>.</summary>
    public static double At(double[] a, double pct)
    {
        double x = Math.Clamp(pct, 0, 1) * N;
        int b = Math.Min((int)x, N - 1);
        return b + 1 < N ? a[b] + (a[b + 1] - a[b]) * (x - b) : a[b];
    }

    /// <summary>Metres left (+) or right (−) of <paramref name="reference"/>'s path, per bin; null without GPS.</summary>
    public double[]? LineAgainst(LapTrace reference)
    {
        if (X is null || reference.X is null) return null;
        var o = new double[N];
        for (int b = 0; b < N; b++)
        {
            int n = (b + 1) % N;
            double dx = reference.X[n] - reference.X[b], dy = reference.Y![n] - reference.Y[b];
            double len = Math.Sqrt(dx * dx + dy * dy);
            if (len == 0) { o[b] = b > 0 ? o[b - 1] : 0; continue; }
            o[b] = (dx * (Y![b] - reference.Y[b]) - dy * (X[b] - reference.X[b])) / len;
        }
        return o;
    }

    /// <summary>Where this lap lost time to <paramref name="reference"/>: sections of the lap (in
    /// <paramref name="sections"/> equal parts) and the seconds lost in each (negative = gained).</summary>
    public IReadOnlyList<(double From, double To, double Lost)> LossBySection(LapTrace reference, int sections = 40)
    {
        var outList = new List<(double, double, double)>();
        for (int k = 0; k < sections; k++)
        {
            int a = k * N / sections, b = (k + 1) * N / sections;
            double lost = (Time[b] - reference.Time[b]) - (Time[a] - reference.Time[a]);
            outList.Add(((double)a / N, (double)b / N, lost));
        }
        return outList;
    }
}
