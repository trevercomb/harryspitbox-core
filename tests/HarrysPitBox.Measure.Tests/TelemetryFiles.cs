// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace SetupCoach.Core.Tests;

/// <summary>
/// The driver's real sessions, which the tests run on (they aren't in the repo). The folder is
/// SETUPCOACH_TELEMETRY, else Documents\iRacing\telemetry under OneDrive or the profile.
/// </summary>
public static class TelemetryFiles
{
    public const string Charlotte = "stockcars2 arcachevy25_charlotte 2025 oval 2026-10-24 ";

    public static string? Folder { get; } = FindFolder();

    static string? FindFolder()
    {
        var env = Environment.GetEnvironmentVariable("SETUPCOACH_TELEMETRY");
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var d in new[] { env, Path.Combine(home, "OneDrive", "Documents", "iRacing", "telemetry"),
                                  Path.Combine(home, "Documents", "iRacing", "telemetry") })
            if (!string.IsNullOrEmpty(d) && Directory.Exists(d)) return d;
        return null;
    }

    public static string PathOf(string stem) => Path.Combine(Folder!, stem + ".ibt");

    public static bool Have(params string[] stems) => Folder is not null && stems.All(s => File.Exists(PathOf(s)));
}

/// <summary>A test on the driver's real sessions: skipped when those files aren't on this machine.</summary>
public sealed class TelemetryFactAttribute : FactAttribute
{
    public TelemetryFactAttribute(params string[] stems)
    {
        if (!TelemetryFiles.Have(stems))
            Skip = "the driver's telemetry files aren't on this machine";
    }
}
