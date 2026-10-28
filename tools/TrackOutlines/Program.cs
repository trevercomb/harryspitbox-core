// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

// Builds the track outlines that ship with the app (src/SetupCoach.Core/Tracks/Data) from
// OpenStreetMap: for each track, its location from Nominatim, then every raceway within 1.5 km from
// Overpass, slimmed to names and points. Run by hand when the track list changes; it pauses between
// requests so the public servers aren't hammered (Nominatim: 1 request per second at most).
//
//     dotnet run --project tools/TrackOutlines [-- "Only This Speedway"]   (or -- --roads: just the road courses)
//     dotnet run --project tools/TrackOutlines -- --check run1.ibt run2.ibt ...
//     dotnet run --project tools/TrackOutlines -- --reformat     (rewrite the shipped files in the readable layout)
// Entries are a name (looked up on Nominatim), "Name|search words" when the plain name finds the
// wrong place, or "Name@lat,lon". --check measures how much of each run's best lap the shipped
// outline covers (the app uses it at 90%+).
//
// The output is a derived database of OpenStreetMap data: © OpenStreetMap contributors, ODbL 1.0.
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using SetupCoach.Core.Analysis;
using SetupCoach.Core.Tracks;

// --reformat: rewrite the shipped outlines in the readable layout (Pretty, below), no network needed.
if (args is ["--reformat"])
{
    var dir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/HarrysPitBox.Measure/Tracks/Data"));
    int n = 0;
    foreach (var f in Directory.EnumerateFiles(dir, "*.json").Where(f => Path.GetFileName(f) != "index.json"))
    {
        File.WriteAllText(f, Pretty(JsonNode.Parse(File.ReadAllText(f))!.AsObject()));
        n++;
    }
    Console.WriteLine($"Reformatted {n} outlines in {dir}");
    return;
}

if (args is ["--check", ..])
{
    foreach (var ibt in args[1..])
    {
        var r = RunAnalysis.Open(ibt);
        var origin = Gps.Origin(r)!.Value;
        var best = LapTrace.From(r, r.LapTimes.MinBy(kv => kv.Value).Key, Gps.Xy(r, origin));
        var file = OsmOutline.Bundled(origin.Lat, origin.Lon, Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/HarrysPitBox.Measure/Tracks/Data")));
        if (file is null) { Console.WriteLine($"none   {Path.GetFileName(ibt)} (GPS {origin.Lat:F4},{origin.Lon:F4})"); continue; }
        var (kept, coverage, gap) = OsmOutline.Matching(OsmOutline.Parse(File.ReadAllText(file)),
            (la, lo) => Gps.ToLocal(origin, la, lo), best.X!, best.Y!);
        Console.WriteLine($"{coverage,5:P0} gap {gap,5:F1} m  {Path.GetFileName(ibt)} -> {Path.GetFileName(file)}, {kept.Count} ways (GPS {origin.Lat:F4},{origin.Lon:F4})");
    }
    return;
}

// Road courses iRacing has (the most raced first): searched over 3 km, since they run 5-13 km.
string[] Roads =
[
    "Circuit de Spa-Francorchamps", "Autodromo Nazionale Monza", "Michelin Raceway Road Atlanta@34.1458,-83.8113",
    "Watkins Glen International", "WeatherTech Raceway Laguna Seca", "Sebring International Raceway", "Suzuka Circuit",
    "Road America", "Mid-Ohio Sports Car Course", "Virginia International Raceway", "Lime Rock Park",
    "Summit Point Motorsports Park", "Okayama International Circuit", "Circuit of the Americas", "Sonoma Raceway",
    "Brands Hatch", "Silverstone Circuit", "Donington Park", "Oulton Park@53.1795,-2.6125", "Snetterton Circuit", "Knockhill Racing Circuit",
    "Circuit de Barcelona-Catalunya", "Autodromo Enzo e Dino Ferrari|Imola circuit", "Mugello Circuit", "Red Bull Ring",
    "Hungaroring", "Circuit Zandvoort", "Circuit Paul Ricard", "Autodromo Jose Carlos Pace|Interlagos", "Mount Panorama Circuit@-33.4475,149.5600",
    "Fuji Speedway", "Mobility Resort Motegi|Twin Ring Motegi", "Tsukuba Circuit@36.1506,139.9200", "Autodromo Hermanos Rodriguez",
    "Canadian Tire Motorsport Park", "Circuit Gilles Villeneuve", "Phillip Island Grand Prix Circuit", "Sandown Raceway",
    "Circuit Zolder", "Motorsport Arena Oschersleben", "Circuito de Navarra", "Rudskogen Motorsenter", "Winton Motor Raceway",
    "Circuit de Ledenon", "Algarve International Circuit", "Misano World Circuit", "Barber Motorsports Park",
    "Portland International Raceway", "Thruxton Circuit", "Hockenheimring", "Circuit Ricardo Tormo", "Circuito de Jerez",
    "Nurburgring Grand Prix|Nürburgring GP-Strecke", "Circuit de la Sarthe@47.9560,0.2070",
];

string[] tracks =
[
    // Paved ovals iRacing has.
    "Atlanta Motor Speedway", "Auto Club Speedway", "Bristol Motor Speedway", "Charlotte Motor Speedway",
    "Chicagoland Speedway", "Concord Speedway|Concord Speedway, Midland, North Carolina", "Darlington Raceway", "Daytona International Speedway",
    "Dover Motor Speedway", "World Wide Technology Raceway", "Homestead-Miami Speedway", "Indianapolis Motor Speedway",
    "Iowa Speedway", "Irwindale Speedway", "Kansas Speedway", "Kentucky Speedway", "Las Vegas Motor Speedway",
    "Langley Speedway", "Lanier National Speedway@34.153,-83.811", "Lucas Oil Indianapolis Raceway Park|Lucas Oil Raceway, Brownsburg, Indiana", "Martinsville Speedway",
    "Michigan International Speedway", "The Milwaukee Mile|Milwaukee Mile, West Allis", "Myrtle Beach Speedway@33.7452,-78.9485", "Nashville Superspeedway",
    "Nashville Fairgrounds Speedway", "New Hampshire Motor Speedway", "North Wilkesboro Speedway", "Oxford Plains Speedway",
    "Phoenix Raceway", "Pocono Raceway", "Richmond Raceway|Richmond Raceway, Richmond, Virginia", "Rockingham Speedway", "Southern National Motorsports Park@35.6074,-78.0525",
    "South Boston Speedway", "Stafford Motor Speedway|Stafford Speedway, Stafford Springs, Connecticut", "Talladega Superspeedway", "Texas Motor Speedway",
    "Thompson Speedway Motorsports Park", "Five Flags Speedway", "Hickory Motor Speedway", "Kern County Raceway Park",
    "USA International Speedway|USA International Speedway, Lakeland, Florida", "Bowman Gray Stadium",
    // Dirt ovals.
    "Eldora Speedway", "Knoxville Raceway", "Williams Grove Speedway", "Volusia Speedway Park", "Lincoln Speedway",
    "Fairbury Speedway", "Port Royal Speedway", "Kokomo Speedway", "Cedar Lake Speedway", "Limaland Motorsports Park|Limaland, Lima, Ohio",
    "Weedsport Speedway", "Lernerville Speedway", "Huset's Speedway", "Federated Auto Parts Raceway at I-55",
    .. Roads,
];
if (args is ["--roads"]) tracks = Roads;
else if (args.Length > 0) tracks = args;

var outDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../src/HarrysPitBox.Measure/Tracks/Data"));
Directory.CreateDirectory(outDir);
var indexFile = Path.Combine(outDir, "index.json");
var index = File.Exists(indexFile)
    ? JsonNode.Parse(File.ReadAllText(indexFile))!["tracks"]!.AsArray().Select(n => n!.DeepClone()).ToList()
    : [];

using var http = new HttpClient();
http.DefaultRequestHeaders.UserAgent.ParseAdd("HarrysPitBox-TrackOutlines/0.1 (one-off build of race track outlines)");
var c = CultureInfo.InvariantCulture;
var failed = new List<string>();

foreach (var entry in tracks)
{
    // "Name@lat,lon" where Nominatim doesn't know the name (coordinates from the driver's own GPS);
    // "Name|search words" where the plain name finds the wrong place.
    var at = entry.Split('@');
    var name = at[0].Split('|')[0];
    var search = at[0].Contains('|') ? at[0].Split('|')[1] : name;
    double lat, lon;
    if (at.Length == 2)
    {
        var ll = at[1].Split(',');
        (lat, lon) = (double.Parse(ll[0], c), double.Parse(ll[1], c));
    }
    else
    {
        await Task.Delay(1500);
        var url = $"https://nominatim.openstreetmap.org/search?format=jsonv2&limit=1&q={Uri.EscapeDataString(search)}";
        var found = JsonNode.Parse(await http.GetStringAsync(url))!.AsArray();
        if (found.Count == 0) { Console.WriteLine($"?? {name}: not found"); failed.Add(name); continue; }
        (lat, lon) = (double.Parse(found[0]!["lat"]!.GetValue<string>(), c), double.Parse(found[0]!["lon"]!.GetValue<string>(), c));
    }

    await Task.Delay(5000);
    // Road courses can be 5-13 km long: a wider net, so the whole circuit comes back.
    var json = await OsmOutline.Fetch(lat, lon, radiusM: Roads.Contains(entry) ? 3000 : 1500);
    if (json is null) { Console.WriteLine($"!! {name}: Overpass gave nothing"); failed.Add(name); continue; }

    // Slim: way names and points (6 decimals, ~0.1 m), in the shape OsmOutline.Parse reads.
    var ways = new JsonArray();
    foreach (var el in JsonNode.Parse(json)!["elements"]!.AsArray())
    {
        if (el?["geometry"] is not JsonArray g) continue;
        var pts = new JsonArray();
        foreach (var p in g)
            pts.Add(new JsonObject { ["lat"] = Math.Round(p!["lat"]!.GetValue<double>(), 6), ["lon"] = Math.Round(p["lon"]!.GetValue<double>(), 6) });
        var way = new JsonObject { ["type"] = "way", ["geometry"] = pts };
        if (el["tags"]?["name"] is { } n) way["tags"] = new JsonObject { ["name"] = n.GetValue<string>() };
        ways.Add(way);
    }
    if (ways.Count == 0) { Console.WriteLine($"-- {name}: no raceways mapped at {lat:F4},{lon:F4}"); failed.Add(name); continue; }

    var slug = string.Concat(name.ToLowerInvariant().Select(ch => char.IsLetterOrDigit(ch) ? ch : '-')).Trim('-');
    var file = $"{slug}.json";
    var doc = new JsonObject
    {
        ["copyright"] = "© OpenStreetMap contributors. Available under the Open Database License (ODbL) 1.0: https://opendatacommons.org/licenses/odbl/",
        ["name"] = name,
        ["elements"] = ways,
    };
    File.WriteAllText(Path.Combine(outDir, file), Pretty(doc));
    index.RemoveAll(t => t?["name"]?.GetValue<string>() == name);
    index.Add(new JsonObject { ["name"] = name, ["file"] = file, ["lat"] = Math.Round(lat, 5), ["lon"] = Math.Round(lon, 5) });
    var names = ways.Select(w => w?["tags"]?["name"]?.GetValue<string>()).OfType<string>().Distinct().Take(4);
    Console.WriteLine($"ok {name}: {ways.Count} ways at {lat:F4},{lon:F4} ({string.Join("; ", names)})");
}

var sorted = new JsonArray([.. index.OrderBy(t => t!["name"]!.GetValue<string>())]);
File.WriteAllText(indexFile, new JsonObject { ["tracks"] = sorted }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine($"\n{tracks.Length - failed.Count} of {tracks.Length} written to {outDir}");
if (failed.Count > 0) Console.WriteLine("Missing: " + string.Join(", ", failed));

// An outline as people read it: one key per line, each way's points one per line ({ "lat": 35.35, "lon": -80.68 }), and
// "©" as itself, not \u00A9. (Fully indented, every lat and lon on its own line, would be about 5 times the size.)
static string Pretty(JsonObject doc)
{
    var plain = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    string J(JsonNode? n) => n?.ToJsonString(plain) ?? "null";
    var sb = new StringBuilder("{\n");
    foreach (var (key, value) in doc)
    {
        if (key != "elements") { sb.Append($"  {J(JsonValue.Create(key))}: {J(value)},\n"); continue; }
        sb.Append("  \"elements\": [\n");
        var ways = value!.AsArray();
        for (int w = 0; w < ways.Count; w++)
        {
            var way = ways[w]!.AsObject();
            sb.Append("    {\n");
            sb.Append($"      \"type\": {J(way["type"])},\n");
            if (way["tags"] is JsonObject tags)
                sb.Append($"      \"tags\": {{ {string.Join(", ", tags.Select(t => $"{J(JsonValue.Create(t.Key))}: {J(t.Value)}"))} }},\n");
            sb.Append("      \"geometry\": [\n");
            var pts = way["geometry"]!.AsArray();
            for (int i = 0; i < pts.Count; i++)
                sb.Append($"        {{ \"lat\": {J(pts[i]!["lat"])}, \"lon\": {J(pts[i]!["lon"])} }}{(i + 1 < pts.Count ? "," : "")}\n");
            sb.Append("      ]\n");
            sb.Append($"    }}{(w + 1 < ways.Count ? "," : "")}\n");
        }
        sb.Append("  ]\n");
    }
    var text = sb.ToString();
    return text.EndsWith(",\n") ? text[..^2] + "\n}\n" : text + "}\n";
}
