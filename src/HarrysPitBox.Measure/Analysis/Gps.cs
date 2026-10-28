// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace SetupCoach.Core.Analysis;

/// <summary>GPS in local metres: iRacing's Lat / Lon are real-world, so a run's positions can be laid over a map, and
/// two runs measured from one origin can be compared point for point.</summary>
public static class Gps
{
    /// <summary>(lat, lon) to measure positions from: the run's mean GPS position, or null without GPS.</summary>
    public static (double Lat, double Lon)? Origin(RunAnalysis r) =>
        r.S.Has("Lat") ? (r.S["Lat"].Average(), r.S["Lon"].Average()) : null;

    /// <summary>One GPS point in local metres (x east, y north) around <paramref name="o"/>, as Xy does it.</summary>
    public static (double X, double Y) ToLocal((double Lat, double Lon) o, double lat, double lon) =>
        ((lon - o.Lon) * 111320 * Math.Cos(o.Lat * Math.PI / 180), (lat - o.Lat) * 110540);

    /// <summary>Local x/y in metres around <paramref name="at"/>, or null without GPS.</summary>
    public static (double[] X, double[] Y)? Xy(RunAnalysis r, (double Lat, double Lon)? at)
    {
        if (!r.S.Has("Lat") || at is not { } o) return null;
        double k = Math.Cos(o.Lat * Math.PI / 180);
        return ([.. r.S["Lon"].Select(lo => (lo - o.Lon) * 111320 * k)], [.. r.S["Lat"].Select(la => (la - o.Lat) * 110540)]);
    }
}
