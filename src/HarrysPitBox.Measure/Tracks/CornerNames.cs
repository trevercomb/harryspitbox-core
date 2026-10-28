// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text.Json;
using System.Text.RegularExpressions;
using SetupCoach.Core.Analysis;

namespace SetupCoach.Core.Tracks;

/// <summary>
/// The track's own names for Harry's corners, from the shipped OpenStreetMap outlines: many road courses are mapped as
/// named pieces ("Big Bend", "The Corkscrew", "Turn 19"). Each corner takes the name of the piece nearest its apex,
/// within 40 m. Pieces that aren't corners (the whole track, pit lane, straights, karting and short layouts) are skipped.
/// © OpenStreetMap contributors (ODbL), like the outlines.
/// </summary>
public static partial class CornerNames
{
    [GeneratedRegex(@"\b(pit|pits|pitlane|lane|kart|karting|course|skid ?pad|straight|autocross|short|support|moto|motorcycle|penalty|layout|track|racetrack|drag ?strip|run-?off|loop)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NotACorner();

    public const double MaxGapM = 40;

    /// <summary>A name per corner of <paramref name="r"/> (null where there isn't one), or all null off the map.</summary>
    public static IReadOnlyList<string?> For(RunAnalysis r, string? folder = null)
    {
        var none = new string?[r.Corners.Count];
        if (r.Corners.Count == 0 || Gps.Origin(r) is not { } origin || !r.S.Has("Lat") || r.Split.Best is not { } best) return none;
        var named = new List<(string Name, (double X, double Y)[] Points)>();
        foreach (var file in OsmOutline.BundledNear(origin.Lat, origin.Lon, folder))
        {
            try { named.AddRange(Named(File.ReadAllText(file), origin)); }
            catch (IOException) { }
            catch (JsonException) { }
        }
        if (named.Count == 0) return none;

        // Each apex's position on the best lap.
        var lat = r.S["Lat"]; var lon = r.S["Lon"]; var pct = r.S["LapDistPct"];
        var names = new string?[r.Corners.Count];
        for (int n = 0; n < r.Corners.Count; n++)
        {
            double apex = r.Corners[n].Apex;
            int at = best.Indices.MinBy(i => Math.Abs(RunAnalysis.Along(pct[i], apex) is var d && d > 0.5 ? 1 - d : RunAnalysis.Along(pct[i], apex)));
            var p = Gps.ToLocal(origin, lat[at], lon[at]);
            var (name, gap) = named.Select(w => (w.Name, Gap: Distance(p, w.Points))).MinBy(w => w.Gap);
            names[n] = gap <= MaxGapM ? name : null;
        }
        return names;
    }

    /// <summary>The corner-like named pieces of an outline file, in metres from <paramref name="origin"/>.</summary>
    static IEnumerable<(string, (double X, double Y)[])> Named(string json, (double Lat, double Lon) origin)
    {
        using var doc = JsonDocument.Parse(json);
        string track = doc.RootElement.TryGetProperty("name", out var tn) ? tn.GetString() ?? "" : "";
        var list = new List<(string, (double, double)[])>();
        foreach (var el in doc.RootElement.GetProperty("elements").EnumerateArray())
        {
            if (!el.TryGetProperty("geometry", out var g) || !el.TryGetProperty("tags", out var tags)
                || !tags.TryGetProperty("name", out var nm) || nm.GetString() is not { Length: > 0 } name) continue;
            if (NotACorner().IsMatch(name) || string.Equals(name, track, StringComparison.OrdinalIgnoreCase)) continue;
            var pts = g.EnumerateArray().Select(q => Gps.ToLocal(origin, q.GetProperty("lat").GetDouble(), q.GetProperty("lon").GetDouble())).ToArray();
            // A piece longer than a kilometre is a whole layout, not a corner.
            double length = pts.Zip(pts.Skip(1), (a, b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y))).Sum();
            if (pts.Length >= 2 && length <= 1000) list.Add((name, pts));
        }
        return list;
    }

    static double Distance((double X, double Y) p, (double X, double Y)[] line)
    {
        double best = double.MaxValue;
        for (int i = 0; i + 1 < line.Length; i++)
        {
            var (a, b) = (line[i], line[i + 1]);
            double dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
            double t = len2 == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len2, 0, 1);
            double ex = a.X + t * dx - p.X, ey = a.Y + t * dy - p.Y;
            best = Math.Min(best, Math.Sqrt(ex * ex + ey * ey));
        }
        return best;
    }
}
