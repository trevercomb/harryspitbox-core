// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using SetupCoach.Core.Analysis;
using SetupCoach.Core.Telemetry;
using static SetupCoach.Core.Tests.TelemetryFiles;

namespace SetupCoach.Core.Tests;

/// <summary>A run attached to feedback carries no names, member ids or subsession ids, and is still a run Harry can read.</summary>
public class IbtPrivacyTests
{
    const string Homestead = "trucks silverado2019_homestead oval 2026-07-04 17-26-39";

    [TelemetryFact(Homestead)]
    public void ScrubbedRunHasNoIdentityAndStillWorks()
    {
        var original = File.ReadAllBytes(PathOf(Homestead));
        var before = IbtFile.ReadSessionInfo(PathOf(Homestead));
        var user = SessionYaml.PlayerValue(before, "UserName");
        Assert.False(string.IsNullOrWhiteSpace(user));   // the file really had a name in it

        var tmp = Path.Combine(Path.GetTempPath(), "harry-scrub-test.ibt");
        try
        {
            int n = IbtPrivacy.ScrubCopy(PathOf(Homestead), tmp);
            Assert.True(n >= 3);
            var after = IbtFile.ReadSessionInfo(tmp);
            Assert.DoesNotContain(user, after);
            Assert.DoesNotContain(SessionYaml.PlayerValue(before, "UserID"), after.Replace(SessionYaml.Value(before, "TrackID"), ""));
            Assert.Matches(@"^0+$", SessionYaml.Value(after, "SubSessionID") is { Length: > 0 } sub ? sub : "0");
            Assert.Equal(original.Length, new FileInfo(tmp).Length);
            // Still the same run for Harry: car, track, setup and the analysis.
            Assert.Equal(SessionYaml.PlayerCarPath(before), SessionYaml.PlayerCarPath(after));
            Assert.Equal(SessionYaml.Value(before, "TrackName"), SessionYaml.Value(after, "TrackName"));
            Assert.Equal(RunAnalysis.Open(PathOf(Homestead)).LapTimes, RunAnalysis.Open(tmp).LapTimes);
        }
        finally { File.Delete(tmp); }
    }
}
