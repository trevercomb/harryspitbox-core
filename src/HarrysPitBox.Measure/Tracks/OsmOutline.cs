// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.Net.Http;
using System.Text.Json;

namespace SetupCoach.Core.Tracks;

/// <summary>
/// The track's real shape from OpenStreetMap (© OpenStreetMap contributors, ODbL): the raceway ways
/// around the track, of which only those that follow the driven GPS line are kept (Charlotte's
/// map also has the roval's infield, pit lane, karting and dirt tracks). iRacing's GPS is real-world,
/// so the two line up as they are. The iRacing ovals' raceways ship with the app (Tracks/Data, built by
/// app/tools/TrackOutlines); other tracks are fetched once from the Overpass API and cached. The map
/// falls back to the GPS line when neither has the track or OSM doesn't cover it well.
/// </summary>
public static class OsmOutline
{
    public const string Credit = "Track outline © OpenStreetMap contributors";
    /// <summary>A way counts as this track when this share of its points lie this close to the GPS line.</summary>
    const double NearM = 25, NearShare = 0.8;
    /// <summary>The outline replaces the GPS band when it covers this share of the lap.</summary>
    public const double GoodCoverage = 0.9;
    /// <summary>… and when the typical gap between the line and the outline is at most this. The big ovals
    /// sit ~3 m apart (the racing line inside the centreline); Lanier's OSM way is 10-12 m off, not the
    /// racing surface, and a 25 m tolerance alone let it through on a bullring.</summary>
    public const double MaxMedianGapM = 6;

    public static bool Fits(double coverage, double medianGap) => coverage >= GoodCoverage && medianGap <= MaxMedianGapM;

    static readonly HttpClient Http = MakeClient();

    static HttpClient MakeClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(40) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("HarrysPitBox/0.1");
        return h;
    }

    /// <summary>Every raceway way (lat/lon points) within 1.5 km of a point, parsed from Overpass JSON.</summary>
    public static IReadOnlyList<(double Lat, double Lon)[]> Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var ways = new List<(double, double)[]>();
        foreach (var el in doc.RootElement.GetProperty("elements").EnumerateArray())
            if (el.TryGetProperty("geometry", out var g))
                ways.Add([.. g.EnumerateArray().Select(p => (p.GetProperty("lat").GetDouble(), p.GetProperty("lon").GetDouble()))]);
        return ways;
    }

    /// <summary>Outlines shipped with the app: Tracks/Data/index.json lists each track's file and centre.</summary>
    public static string BundledFolder => Path.Combine(AppContext.BaseDirectory, "Tracks", "Data");

    /// <summary>The shipped outline nearest (lat, lon), if one is within 3 km.</summary>
    public static string? Bundled(double lat, double lon, string? folder = null) => BundledNear(lat, lon, folder).FirstOrDefault();

    /// <summary>Every shipped outline whose centre is within 3 km, nearest first: tracks that sit side by side
    /// (Lanier and Road Atlanta, an oval and its road course) all come back, and Matching keeps the roads the
    /// driver actually followed.</summary>
    public static IReadOnlyList<string> BundledNear(double lat, double lon, string? folder = null)
    {
        folder ??= BundledFolder;
        var index = Path.Combine(folder, "index.json");
        if (!File.Exists(index)) return [];
        using var doc = JsonDocument.Parse(File.ReadAllText(index));
        var near = new List<(double M, string File)>();
        foreach (var t in doc.RootElement.GetProperty("tracks").EnumerateArray())
        {
            double la = t.GetProperty("lat").GetDouble(), lo = t.GetProperty("lon").GetDouble();
            double dx = (lo - lon) * 111320 * Math.Cos(lat * Math.PI / 180), dy = (la - lat) * 110540;
            double m = Math.Sqrt(dx * dx + dy * dy);
            if (m < 3000) near.Add((m, Path.Combine(folder, t.GetProperty("file").GetString()!)));
        }
        return [.. near.OrderBy(n => n.M).Select(n => n.File).Distinct()];
    }

    /// <summary>The raceways around a track: shipped with the app, else cached, else from Overpass (null
    /// if none has them). <paramref name="key"/> names the cache file, e.g. the iRacing track name.</summary>
    public static async Task<IReadOnlyList<(double Lat, double Lon)[]>?> Load(string key, double lat, double lon, string cacheFolder,
                                                                             CancellationToken ct = default)
    {
        var shipped = BundledNear(lat, lon).Where(File.Exists).ToList();
        if (shipped.Count > 0)
        {
            var all = new List<(double Lat, double Lon)[]>();
            foreach (var f in shipped) all.AddRange(Parse(await File.ReadAllTextAsync(f, ct)));
            return all;
        }
        var safe = string.Concat(key.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_'));
        var file = Path.Combine(cacheFolder, $"{safe}.json");
        if (File.Exists(file))
        {
            try { return Parse(await File.ReadAllTextAsync(file, ct)); }
            catch (JsonException) { File.Delete(file); }  // a damaged cache: fetch again
        }
        if (await Fetch(lat, lon, ct) is not { } json) return null;
        Directory.CreateDirectory(cacheFolder);
        await File.WriteAllTextAsync(file, json, ct);
        return Parse(json);
    }

    /// <summary>Overpass JSON for the raceways within 1.5 km of a point, or null after three tries
    /// (Overpass asks for backoff when it's busy).</summary>
    public static async Task<string?> Fetch(double lat, double lon, CancellationToken ct = default, int radiusM = 1500)
    {
        var query = string.Create(CultureInfo.InvariantCulture,
            $"[out:json][timeout:25];way(around:{radiusM},{lat:F5},{lon:F5})[\"highway\"=\"raceway\"];out tags geom;");
        for (int attempt = 0, wait = 2; attempt < 3; attempt++, wait *= 2)
        {
            try
            {
                using var resp = await Http.PostAsync("https://overpass-api.de/api/interpreter",
                    new FormUrlEncodedContent([new KeyValuePair<string, string>("data", query)]), ct);
                if (resp.IsSuccessStatusCode)
                {
                    var json = await resp.Content.ReadAsStringAsync(ct);
                    Parse(json);  // throws on a bad answer
                    return json;
                }
            }
            catch (HttpRequestException) { }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested) { }  // timed out
            catch (JsonException) { }
            catch (KeyNotFoundException) { }
            await Task.Delay(TimeSpan.FromSeconds(wait), ct);
        }
        return null;
    }

    /// <summary>The ways that follow the driven line, in the same local metres as the line (x east,
    /// y north), and the share of the line they cover.</summary>
    public static (IReadOnlyList<(double X, double Y)[]> Ways, double Coverage, double MedianGap) Matching(
        IReadOnlyList<(double Lat, double Lon)[]> ways, Func<double, double, (double X, double Y)> toLocal, double[] lineX, double[] lineY)
    {
        double Near(double x, double y)
        {
            double best = double.MaxValue;
            for (int i = 0; i < lineX.Length; i++)
            {
                double dx = lineX[i] - x, dy = lineY[i] - y, d = dx * dx + dy * dy;
                if (d < best) best = d;
            }
            return Math.Sqrt(best);
        }
        var kept = new List<(double X, double Y)[]>();
        foreach (var w in ways)
        {
            var pts = w.Select(p => toLocal(p.Lat, p.Lon)).ToArray();
            if (pts.Length >= 2 && pts.Count(p => Near(p.X, p.Y) <= NearM) >= NearShare * pts.Length) kept.Add(pts);
        }
        // Coverage: the share of the line within reach of a kept way; and the typical gap between them.
        var gaps = new double[lineX.Length];
        for (int i = 0; i < lineX.Length; i++)
            gaps[i] = kept.Count == 0 ? double.MaxValue : kept.Min(w => SegmentDistance(w, lineX[i], lineY[i]));
        Array.Sort(gaps);
        int covered = gaps.Count(g => g <= NearM);
        return (kept, lineX.Length == 0 ? 0 : (double)covered / lineX.Length, gaps.Length == 0 ? double.MaxValue : gaps[gaps.Length / 2]);
    }

    static double SegmentDistance((double X, double Y)[] w, double x, double y)
    {
        double best = double.MaxValue;
        for (int i = 0; i + 1 < w.Length; i++)
        {
            double ax = w[i].X, ay = w[i].Y, dx = w[i + 1].X - ax, dy = w[i + 1].Y - ay;
            double len2 = dx * dx + dy * dy;
            double t = len2 == 0 ? 0 : Math.Clamp(((x - ax) * dx + (y - ay) * dy) / len2, 0, 1);
            double px = ax + t * dx - x, py = ay + t * dy - y;
            best = Math.Min(best, px * px + py * py);
        }
        return Math.Sqrt(best);
    }
}
