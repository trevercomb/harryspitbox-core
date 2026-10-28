// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using SetupCoach.Core.Feel;
using SetupCoach.Core.Telemetry;

namespace SetupCoach.Core.Analysis;

/// <summary>Names for places on a lap: "off Turn 2" on an oval, "into Corner 1 (Big Bend)" on a road course.</summary>
public static class CornerWords
{
    /// <summary>{"C1": (1, 2), "C2": (3, 4)} on an oval: its two longest corners are Turns 1-2 and 3-4;
    /// any other corner is the dogleg. Null off ovals.</summary>
    public static IReadOnlyDictionary<string, (int First, int Second)>? OvalTurns(RunAnalysis r)
    {
        if (!SessionYaml.Value(r.S.SessionInfo, "Category").Contains("oval", StringComparison.OrdinalIgnoreCase))
            return null;
        var longest = Enumerable.Range(0, r.Corners.Count)
            .OrderByDescending(i => RunAnalysis.Along(r.Corners[i].ExitEnd, r.Corners[i].Start)).Take(2).OrderBy(i => i).ToList();
        if (longest.Count < 2) return null;
        return new Dictionary<string, (int, int)> { [$"C{longest[0] + 1}"] = (1, 2), [$"C{longest[1] + 1}"] = (3, 4) };
    }

    /// <summary>"off Turn 2" for an oval's Turns 1-2 exit, "off the dogleg", or "C3 entry" off ovals.</summary>
    public static string Where(int nCorners, string corner, Phase phase, IReadOnlyDictionary<string, (int First, int Second)>? turns,
                               IReadOnlyList<string?>? names = null)
    {
        if (turns is null && nCorners == 2)
            turns = new Dictionary<string, (int, int)> { ["C1"] = (1, 2), ["C2"] = (3, 4) };
        if (turns is not null && turns.TryGetValue(corner, out var t))
            return phase switch
            {
                Phase.Entry => $"into Turn {t.First}",
                Phase.Mid => $"the middle of {t.First}-{t.Second}",
                _ => $"off Turn {t.Second}",
            };
        if (turns is not null)
            return phase switch { Phase.Entry => "into the dogleg", Phase.Mid => "through the dogleg", _ => "off the dogleg" };
        // Off ovals (road courses): corners by number in lap order. These aren't the track's official turn numbers.
        var n = corner.TrimStart('C');
        // The track's own name for it, when the outline has one: "into Corner 1 (Big Bend)".
        var named = names is not null && int.TryParse(n, out var i) && i >= 1 && i <= names.Count && names[i - 1] is { } nm ? $" ({nm})" : "";
        return phase switch
        {
            Phase.Entry => $"into Corner {n}{named}",
            Phase.Mid => $"the middle of Corner {n}{named}",
            _ => $"out of Corner {n}{named}",
        };
    }
}
