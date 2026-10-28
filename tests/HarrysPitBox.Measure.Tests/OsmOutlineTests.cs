// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using SetupCoach.Core.Analysis;
using SetupCoach.Core.Tracks;
using static SetupCoach.Core.Tests.TelemetryFiles;

namespace SetupCoach.Core.Tests;

/// <summary>Charlotte's OSM raceways (osm_charlotte.json, saved from Overpass) against the driven line:
/// the oval's pieces are kept, the infield, karting and dirt tracks aren't, and they cover the lap.</summary>
public class OsmOutlineTests
{
    [TelemetryFact(Charlotte + "01-15-20")]
    public void CharlotteOvalMatchesTheGpsLine()
    {
        var ways = OsmOutline.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "osm_charlotte.json")));
        Assert.True(ways.Count > 20);  // oval, roval, pit lane, karting, dirt, quarter mile...
        var r = RunAnalysis.Open(PathOf(Charlotte + "01-15-20"));
        var origin = Gps.Origin(r)!.Value;
        var best = LapTrace.From(r, r.LapTimes.MinBy(kv => kv.Value).Key, Gps.Xy(r, origin));
        var (kept, coverage, gap) = OsmOutline.Matching(ways, (lat, lon) => Gps.ToLocal(origin, lat, lon), best.X!, best.Y!);
        Assert.True(OsmOutline.Fits(coverage, gap), $"coverage {coverage:P0}, gap {gap:F1} m");
        Assert.InRange(kept.Count, 1, ways.Count / 2);
    }

    /// <summary>The outline shipped with the app is found from the run's GPS centre and fits the line too.</summary>
    [TelemetryFact(Charlotte + "01-15-20")]
    public void ShippedCharlotteOutline()
    {
        var r = RunAnalysis.Open(PathOf(Charlotte + "01-15-20"));
        var origin = Gps.Origin(r)!.Value;
        var file = OsmOutline.Bundled(origin.Lat, origin.Lon);
        Assert.NotNull(file);
        Assert.EndsWith("charlotte-motor-speedway.json", file);
        var best = LapTrace.From(r, r.LapTimes.MinBy(kv => kv.Value).Key, Gps.Xy(r, origin));
        var (_, coverage, _) = OsmOutline.Matching(OsmOutline.Parse(File.ReadAllText(file)),
            (lat, lon) => Gps.ToLocal(origin, lat, lon), best.X!, best.Y!);
        Assert.InRange(coverage, OsmOutline.GoodCoverage, 1.0);
    }

    [Fact]
    public void NothingShippedInTheMiddleOfNowhere() => Assert.Null(OsmOutline.Bundled(0, 0));

    /// <summary>Lanier's OSM way runs ~12 m outside the driven line: the map must fall back to GPS.</summary>
    [TelemetryFact("legends ford34c_lanier 2026-07-04 04-04-12")]
    public void LanierOutlineDoesNotFit()
    {
        var r = RunAnalysis.Open(PathOf("legends ford34c_lanier 2026-07-04 04-04-12"));
        var origin = Gps.Origin(r)!.Value;
        var best = LapTrace.From(r, r.LapTimes.MinBy(kv => kv.Value).Key, Gps.Xy(r, origin));
        var (_, coverage, gap) = OsmOutline.Matching(OsmOutline.Parse(File.ReadAllText(OsmOutline.Bundled(origin.Lat, origin.Lon)!)),
            (lat, lon) => Gps.ToLocal(origin, lat, lon), best.X!, best.Y!);
        Assert.False(OsmOutline.Fits(coverage, gap));
    }
}
