// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using SetupCoach.Core.Telemetry;

namespace SetupCoach.Core.Analysis;

/// <summary>
/// Harry on the driver's upshifts: the RPM of each one, against iRacing's own shift light for the car, and what the car
/// did either side of it: how hard it pulled just before (in the old gear, full throttle) and just after (in the new
/// one). Pulling harder before means there was more left in that gear. The gear reads 0 for a moment mid-shift, so a
/// shift is the last gear before the 0 to the next one up.
/// </summary>
public static class Shifts
{
    /// <summary>One upshift: from <see cref="From"/> to the next gear at <see cref="Rpm"/>; <see cref="GBefore"/> and
    /// <see cref="GAfter"/> are the forward acceleration (g) just before and just after, at full throttle, if measured.</summary>
    public sealed record Upshift(int Lap, int From, double Rpm, double Pct, double? GBefore, double? GAfter);

    public sealed record Lights(double? Shift, double? Redline);

    public static Lights LightsOf(RunAnalysis r)
    {
        static double? Num(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;
        return new(Num(SessionYaml.Value(r.S.SessionInfo, "DriverCarSLShiftRPM")), Num(SessionYaml.Value(r.S.SessionInfo, "DriverCarRedLine")));
    }

    public static IReadOnlyList<Upshift> Of(RunAnalysis r)
    {
        var s = r.S;
        if (!s.Has("Gear") || !s.Has("RPM")) return [];
        var gear = s["Gear"]; var rpm = s["RPM"]; var pct = s["LapDistPct"]; var thr = s["Throttle"]; var brake = s["Brake"];
        var accel = s.Has("LongAccel") ? s["LongAccel"] : null;
        int before = s.TickRate / 3, after = s.TickRate, settle = s.TickRate / 6;  // 0.33 s before, 1 s after, 0.17 s to settle
        var list = new List<Upshift>();
        foreach (var lap in r.Split.Clean.Concat(r.Split.OffTrack).OrderBy(l => l.Lap))
        {
            var idx = lap.Indices;
            int lastK = -1;
            for (int k = 0; k < idx.Length; k++)
            {
                int g = (int)gear[idx[k]];
                if (g <= 0) continue;
                if (lastK >= 0 && g == (int)gear[idx[lastK]] + 1)
                {
                    // Acceleration in the old gear just before the lift, and in the new one once it has bitten.
                    double? Mean(IEnumerable<int> ks, int inGear)
                    {
                        if (accel is null) return null;
                        var v = ks.Where(j => j >= 0 && j < idx.Length).Select(j => idx[j])
                            .Where(i => (int)gear[i] == inGear && thr[i] > 0.9 && brake[i] < 0.05).Select(i => accel[i] / 9.81).ToList();
                        return v.Count >= s.TickRate / 12 ? v.Average() : null;
                    }
                    var gBefore = Mean(Enumerable.Range(lastK - before, before), g - 1);
                    var gAfter = Mean(Enumerable.Range(k + settle, after), g);
                    list.Add(new Upshift(lap.Lap, g - 1, rpm[idx[lastK]], pct[idx[k]], gBefore, gAfter));
                }
                lastK = k;
            }
        }
        return list;
    }

    static string Ord(int g) => g switch { 1 => "1st", 2 => "2nd", 3 => "3rd", _ => $"{g}th" };
    static string Rpm(double v) => (Math.Round(v / 50) * 50).ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>Harry's lines: the overall picture (short-shifting against the light), then gear by gear.</summary>
    public static IReadOnlyList<string> Lines(RunAnalysis r, IReadOnlyList<Upshift> ups)
    {
        if (ups.Count == 0) return [];
        var lights = LightsOf(r);
        var lines = new List<string>();
        double median = Laps.Median(ups.Select(u => u.Rpm));
        if (lights.Shift is { } light && median < light - 700)
            lines.Add($"You're shifting early: most of your upshifts come around {Rpm(median)} rpm, and iRacing's shift light for this car " +
                      $"is at {Rpm(light)} rpm{(lights.Redline is { } red ? $" (redline {Rpm(red)})" : "")}. Every early shift gives away " +
                      "acceleration on the straight after it: try holding each gear to the light.");
        else if (lights.Shift is { } l2)
            lines.Add($"Your upshifts come around {Rpm(median)} rpm, with iRacing's shift light at {Rpm(l2)} rpm: about right.");
        foreach (var g in ups.GroupBy(u => u.From).OrderBy(g => g.Key))
        {
            var rpms = g.Select(u => u.Rpm).ToList();
            string head = $"{Ord(g.Key)} to {Ord(g.Key + 1)}: {(rpms.Count == 1 ? $"at {Rpm(rpms[0])} rpm" : $"{rpms.Count} shifts, around {Rpm(Laps.Median(rpms))} rpm")}";
            if (rpms.Count > 1 && rpms.Max() - rpms.Min() > 1000)
                head += $" (anywhere from {Rpm(rpms.Min())} to {Rpm(rpms.Max())}: pick one point and repeat it)";
            var measured = g.Where(u => u.GBefore is not null && u.GAfter is not null).ToList();
            if (measured.Count > 0)
            {
                double b = measured.Average(u => u.GBefore!.Value), a = measured.Average(u => u.GAfter!.Value);
                head += b > a + 0.02
                    ? $". The car pulled {b:F2} g just before and {a:F2} g just after: it had more to give in {Ord(g.Key)}, so hold it longer."
                    : $". The car pulled {b:F2} g just before and {a:F2} g just after: {Ord(g.Key + 1)} took over well there.";
            }
            else head += ".";
            lines.Add(head);
        }
        return lines;
    }
}
