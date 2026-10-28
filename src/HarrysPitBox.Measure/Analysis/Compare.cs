// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace SetupCoach.Core.Analysis;

/// <summary>How a corner phase changed between two runs. Port of compare.phase_verdict / moment_change / fisher_p.</summary>
public static class Compare
{
    /// <summary>Clean laps a phase needs in both sessions before its change is judged.</summary>
    public const int MinLapsVerdict = 3;

    /// <summary>
    /// (verdict, pace): the average counts only when it moved more than 0.5° and more than the lap-to-lap
    /// spread; moments can stand in for it or qualify it. Pace is true when the speed through the phase
    /// changed by more than 3%.
    /// </summary>
    public static (string Verdict, bool Pace) PhaseVerdict(PhaseSummary x, PhaseSummary y, Moments? mx, Moments? my)
    {
        double d = y.Us - x.Us;
        if (Math.Min(x.N, y.N) < MinLapsVerdict)
            return ("too few laps", false);  // one or two laps have no spread to beat
        string verdict = Math.Abs(d) > 0.5 && Math.Abs(d) > Math.Max(x.Sd, y.Sd)
            ? (d > 0 ? "tighter" : "looser") : "no clear change";
        var snaps = MomentChange(mx, my);
        if (snaps is not null && verdict == "no clear change")
            verdict = snaps;
        else if (snaps is not null && snaps.Contains("looser") != (verdict == "looser"))
            verdict += ", but " + snaps.Split(" (", 2)[1].TrimEnd(')');
        return (verdict, Math.Abs(y.Kph - x.Kph) > 0.03 * x.Kph);
    }

    /// <summary>
    /// "looser (more moments)" when the share of laps with a moment rose with Fisher p &lt; 0.05;
    /// "possibly …" when p &lt; 0.2; 2+ more big slides on 15%+ more of laps is "possibly looser
    /// (more big slides)". The same for tighter / fewer. Null otherwise.
    /// </summary>
    public static string? MomentChange(Moments? x, Moments? y)
    {
        if (x is null || y is null) return null;
        double rx = (double)x.Count / x.Laps, ry = (double)y.Count / y.Laps;
        double p = FisherP(x.Count, x.Laps, y.Count, y.Laps);
        foreach (var (word, d, more, less) in new[] { ("looser (more", ry - rx, y, x), ("tighter (fewer", rx - ry, x, y) })
        {
            if (d > 0 && p < 0.05) return $"{word} moments)";
            if (d > 0 && p < 0.2) return $"possibly {word} moments)";
            if (more.Big - less.Big >= 2 && (double)more.Big / more.Laps - (double)less.Big / less.Laps >= 0.15)
                return $"possibly {word} big slides)";
        }
        return null;
    }

    /// <summary>Two-sided Fisher exact p for a/n against b/m.</summary>
    public static double FisherP(int a, int n, int b, int m)
    {
        int k = a + b, total = n + m;
        double Pmf(int x) => Comb(n, x) * Comb(m, k - x) / Comb(total, k);
        int lo = Math.Max(0, k - m), hi = Math.Min(k, n);
        double p0 = Pmf(a), sum = 0;
        for (int x = lo; x <= hi; x++)
        {
            double px = Pmf(x);
            if (px <= p0 * (1 + 1e-9)) sum += px;
        }
        return Math.Min(1.0, sum);
    }

    static double Comb(int n, int k)
    {
        if (k < 0 || k > n) return 0;
        double r = 1;
        for (int i = 1; i <= k; i++) r = r * (n - k + i) / i;
        return r;
    }
}
