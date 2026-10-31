// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using SetupCoach.Core.Feel;

namespace SetupCoach.Core.Analysis;

/// <summary>
/// How the car changed over a long run: the first third of the clean laps against the last third, per corner phase.
/// Slides are measured against the run's typical lap, so a car that goes loose gradually (the tyres going off over 30
/// laps) never stands out there; this compares the start of the run with the end instead. Looser late = the balance
/// moved 0.5 deg+ looser, or the worst rear slide grew 1 deg+, beyond the lap-to-lap noise (twice its standard error).
/// </summary>
public static class RunTrend
{
    public const int MinLaps = 10;
    public const double BalanceDeg = 0.5, SlideDeg = 1.0;

    /// <summary>One phase that changed: <see cref="DBalance"/> (deg, negative = looser) and <see cref="DSlide"/> (deg, more =
    /// looser) late against early, the laps compared, and the outside rear tyre's temperature then and now, if recorded.</summary>
    public sealed record Change(string Corner, Phase Phase, bool Looser, double DBalance, double DSlide,
                                int EarlyFrom, int EarlyTo, int LateFrom, int LateTo, string Tyre, double? TempEarly, double? TempLate,
                                double? TimeEarly = null, double? TimeLate = null);

    public static IReadOnlyList<Change> Of(RunAnalysis r)
    {
        var clean = r.CleanLaps.OrderBy(l => l).ToList();
        if (clean.Count < MinLaps) return [];
        int third = clean.Count / 3;
        var early = clean.Take(third).ToList();
        var late = clean.Skip(clean.Count - third).ToList();
        var turn = r.TurnSigns();
        var moments = r.Moments();
        var list = new List<Change>();
        for (int n = 0; n < r.Corners.Count; n++)
            foreach (var p in RunAnalysis.Phases)
            {
                var corner = $"C{n + 1}";
                var rows = r.Rows.Where(x => x.Corner == corner && x.Phase == p).ToList();
                var (dUs, seUs) = Diff(rows.Where(x => early.Contains(x.Lap)).Select(x => x.Us), rows.Where(x => late.Contains(x.Lap)).Select(x => x.Us));
                double dSlide = 0, seSlide = double.PositiveInfinity;
                if (moments.TryGetValue((corner, p), out var m))
                    (dSlide, seSlide) = Diff(early.Where(m.WorstByLap.ContainsKey).Select(l => m.WorstByLap[l]),
                                             late.Where(m.WorstByLap.ContainsKey).Select(l => m.WorstByLap[l]));
                bool looserBalance = dUs <= -BalanceDeg && -dUs > 2 * seUs;
                bool looserSlides = dSlide >= SlideDeg && dSlide > 2 * seSlide;
                bool tighter = dUs >= BalanceDeg && dUs > 2 * seUs && !looserSlides;
                if (!looserBalance && !looserSlides && !tighter) continue;
                var tyre = turn[n] > 0 ? "RR" : "LR";  // the outside rear: right rear in a left turn
                double? Temp(IEnumerable<int> laps)
                {
                    var t = laps.Select(l => r.LapTemp(tyre, l)).Where(v => v is not null).Select(v => v!.Value).ToList();
                    return t.Count > 0 ? t.Average() : null;
                }
                double? Time(IEnumerable<int> laps)
                {
                    var t = laps.Where(r.LapTimes.ContainsKey).Select(l => r.LapTimes[l]).Order().ToList();
                    return t.Count > 0 ? t[t.Count / 2] : null;
                }
                list.Add(new Change(corner, p, !tighter, double.IsNaN(dUs) ? 0 : dUs, dSlide, early[0], early[^1], late[0], late[^1],
                                    tyre, Temp(early), Temp(late), Time(early), Time(late)));
            }
        return list;
    }

    /// <summary>Harry's words for a change: "the car got looser as the run went on: in laps 21-30 against laps 1-10, the
    /// rear slid 2.3 deg further, with the RR at 97 C against 82 C early on (the tyres going off, most likely)."</summary>
    public static string Text(Change c)
    {
        string laps = $"in laps {c.LateFrom}-{c.LateTo} against laps {c.EarlyFrom}-{c.EarlyTo}";
        if (!c.Looser)
            return $"the car got tighter as the run went on: {laps}, the balance moved {c.DBalance:F1} deg tighter.";
        var what = new List<string>();
        if (c.DSlide >= SlideDeg) what.Add($"the rear slid {c.DSlide:F1} deg further");
        if (c.DBalance <= -BalanceDeg) what.Add($"the balance moved {-c.DBalance:F1} deg looser");
        var heat = c.TempEarly is { } te && c.TempLate is { } tl && tl - te >= 3
            ? $", with the {c.Tyre} at {tl:F0} C against {te:F0} C early on" : "";
        // Laps getting faster late means the tyres were coming in (a run started on cold tyres), not going off.
        bool faster = c.TimeEarly is { } a && c.TimeLate is { } b && b < a - 0.05;
        var why = faster ? $" (your laps got faster, {c.TimeEarly:F2} to {c.TimeLate:F2} s, so the tyres were coming in, not going off)"
                         : " (the tyres going off, most likely)";
        return $"the car got looser as the run went on: {laps}, {string.Join(" and ", what)}{heat}{why}.";
    }

    /// <summary>Late minus early, and its standard error; NaN / infinity with fewer than 3 laps a side.</summary>
    static (double Diff, double Se) Diff(IEnumerable<double> earlyValues, IEnumerable<double> lateValues)
    {
        var e = earlyValues.ToList(); var l = lateValues.ToList();
        if (e.Count < 3 || l.Count < 3) return (double.NaN, double.PositiveInfinity);
        double me = e.Average(), ml = l.Average();
        double ve = e.Sum(v => (v - me) * (v - me)) / (e.Count - 1), vl = l.Sum(v => (v - ml) * (v - ml)) / (l.Count - 1);
        return (ml - me, Math.Sqrt(ve / e.Count + vl / l.Count));
    }
}
