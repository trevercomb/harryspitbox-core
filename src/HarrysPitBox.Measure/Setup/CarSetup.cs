// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.Text.RegularExpressions;
using SetupCoach.Core.Telemetry;

namespace SetupCoach.Core.Setup;

/// <summary>One setting that differs between two setups. Tag: "" (the driver changed it), "derived"
/// (the garage calculates it), "knock-on?" (a reading that moves when a perch or spring changes, or a preload that drifted).</summary>
public sealed record SetupDiffRow(string Key, string Before, string After, string Tag);

/// <summary>A change as the driver would say it: "Wedge 52.3% → 51.8%". Rule: the rules.py id it maps to.</summary>
public sealed record SetupChange(string Rule, double Delta, string Text);

/// <summary>The garage setup from the session info's CarSetup block. Port of compare.flatten_setup /
/// setup_diff and history.describe_changes.</summary>
public static partial class CarSetup
{
    /// <summary>Values the sim reports after running, not settings the driver chose.</summary>
    static readonly string[] Measured = ["LastHotPressure", "LastTempsOMI", "LastTempsIMO", "TreadRemaining", "UpdateCount"];
    /// <summary>Values the garage calculates from other settings.</summary>
    static readonly string[] Derived = ["CornerWeight", "NoseWeight", "CrossWeight", "RideHeight"];
    /// <summary>Settings that change the car's static attitude, and readings that move with it.</summary>
    static readonly string[] Attitude = ["SpringPerchOffset", "SpringRate", "BallastForward"];
    /// <summary>Readings that move with those (by leaf ending: "Preload" covers the ARB and truck-arm preloads).</summary>
    static readonly string[] KnockOn = ["Camber", "Caster", "ToeIn", "TrackBar", "LinkSlack", "Preload"];
    /// <summary>A preload moving less than this (Nm) between runs is the reading drifting, not the driver: the same setup read
    /// 5.3 and 5.4 Nm in October and December 2026.</summary>
    const double PreloadDrift = 0.5;
    /// <summary>Change how the car feels, not its balance.</summary>
    static readonly string[] FeelOnly = ["SteeringRatio", "SteeringOffset"];

    [GeneratedRegex(@"(?<![\d.])-0(\.0+)?(?![\d.])")]
    private static partial Regex NegZero();

    /// <summary>"Chassis.LeftFront.SpringRate" → "1400 N/mm", in file order.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> Flatten(string sessionInfo)
    {
        var outList = new List<KeyValuePair<string, string>>();
        var stack = new List<(int Indent, string Key)>();
        var lines = SessionYaml.Block(sessionInfo, "CarSetup").Split('\n').Skip(1);
        foreach (var line in lines)
        {
            var t = line.Trim();
            if (t.Length == 0 || t == "...") continue;
            int indent = line.Length - line.TrimStart().Length;
            int colon = t.IndexOf(':');
            if (colon < 0) continue;
            var key = t[..colon];
            var value = t[(colon + 1)..].Trim();
            while (stack.Count > 0 && stack[^1].Indent >= indent) stack.RemoveAt(stack.Count - 1);
            if (value.Length > 0)
                outList.Add(new(string.Join('.', stack.Select(s => s.Key).Append(key)), value));
            else
                stack.Add((indent, key));
        }
        return outList;
    }

    static string Leaf(string key) => key[(key.LastIndexOf('.') + 1)..];

    public static IReadOnlyList<SetupDiffRow> Diff(IReadOnlyList<KeyValuePair<string, string>> a,
                                                   IReadOnlyList<KeyValuePair<string, string>> b, bool showMeasured = false)
    {
        var da = a.ToDictionary(p => p.Key, p => p.Value);
        var db = b.ToDictionary(p => p.Key, p => p.Value);
        var keys = a.Select(p => p.Key).Concat(b.Select(p => p.Key).Where(k => !da.ContainsKey(k)));
        var rows = new List<SetupDiffRow>();
        foreach (var key in keys)
        {
            var leaf = Leaf(key);
            if (!showMeasured && Measured.Contains(leaf)) continue;
            var va = da.GetValueOrDefault(key, "-");
            var vb = db.GetValueOrDefault(key, "-");
            // The garage sometimes writes "-0 mm" for zero; don't report that as a change.
            if (NegZero().Replace(va, "0$1") != NegZero().Replace(vb, "0$1"))
                rows.Add(new(key, va, vb, Derived.Contains(leaf) ? "derived" : ""));
        }
        if (rows.Any(r => Attitude.Contains(Leaf(r.Key))))
            rows = [.. rows.Select(r => r.Tag == "" && KnockOn.Any(Leaf(r.Key).EndsWith) ? r with { Tag = "knock-on?" } : r)];
        return [.. rows.Select(r => r.Tag == "" && Leaf(r.Key).EndsWith("Preload", StringComparison.Ordinal)
            && Math.Abs(Number(r.After) - Number(r.Before)) < PreloadDrift ? r with { Tag = "knock-on?" } : r)];
    }

    /// <summary>What the driver changed, in their terms: a perch change shown as the wedge it made.</summary>
    public static IReadOnlyList<SetupChange> Changes(IReadOnlyList<KeyValuePair<string, string>> a,
                                                     IReadOnlyList<KeyValuePair<string, string>> b)
    {
        var rows = Diff(a, b);
        var real = rows.Where(r => r.Tag == "").ToList();
        var cross = rows.FirstOrDefault(r => r.Key.EndsWith("CrossWeight", StringComparison.Ordinal));
        var outList = new List<SetupChange>();
        var used = new HashSet<string>();
        var perches = real.Where(r => r.Key.EndsWith("SpringPerchOffset", StringComparison.Ordinal)).ToList();
        if (cross is not null && perches.Count > 0)
        {
            double d = Number(cross.After) - Number(cross.Before);
            used.UnionWith(perches.Select(p => p.Key));
            outList.Add(new("wedge", d, $"Wedge {cross.Before} → {cross.After}"));
        }
        var bars = real.Where(r => r.Key.EndsWith("TrackBar", StringComparison.Ordinal)).ToList();
        if (bars.Count > 0)
        {
            double d = bars.Average(r => Number(r.After) - Number(r.Before));
            used.UnionWith(bars.Select(r => r.Key));
            outList.Add(new("trackbar", d, "Track bar " + string.Join(", ", bars.Select(r => $"{Corner(r.Key)} {r.Before} → {r.After}"))));
        }
        foreach (var r in real.Where(r => !used.Contains(r.Key)))
        {
            var leaf = Leaf(r.Key);
            string rule = r.Key.EndsWith("FrontArb.Diameter", StringComparison.Ordinal) ? "front_bar"
                        : FeelOnly.Contains(leaf) ? "feel-only" : "other";
            outList.Add(new(rule, Number(r.After) - Number(r.Before), $"{Words(leaf)} {r.Before} → {r.After}"));
        }
        return outList;
    }

    /// <summary>51.8 from "51.8%", -146 from "-146 mm"; NaN when there's no number.</summary>
    public static double Number(string value)
    {
        var first = value.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
        first = first.TrimEnd('%').Replace("+", "");
        int colon = first.IndexOf(':');  // "14:1"
        if (colon > 0) first = first[..colon];
        return double.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : double.NaN;
    }

    /// <summary>"Chassis.LeftRear.TrackBar" → "LR".</summary>
    static string Corner(string key)
    {
        var parts = key.Split('.');
        var c = parts.Length >= 2 ? parts[^2] : key;
        return c switch { "LeftFront" => "LF", "RightFront" => "RF", "LeftRear" => "LR", "RightRear" => "RR", _ => c };
    }

    /// <summary>"SteeringRatio" → "Steering ratio".</summary>
    static string Words(string leaf)
    {
        var w = Regex.Replace(leaf, "(?<=[a-z])([A-Z])", " $1").ToLowerInvariant();
        return char.ToUpperInvariant(w[0]) + w[1..];
    }
}
