// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using SetupCoach.Core.Analysis;
using SetupCoach.Core.Tracks;
using static SetupCoach.Core.Tests.TelemetryFiles;

namespace SetupCoach.Core.Tests;

/// <summary>Corner names from the shipped OpenStreetMap outlines, matched to each corner's apex.</summary>
public class CornerNamesTests
{
    /// <summary>Lime Rock's outline is mapped corner by corner; every one of Harry's 5 corners gets its name.</summary>
    [TelemetryFact("mx5 mx52016_limerock 2019 gp 2026-10-26 01-37-22")]
    public void LimeRock()
    {
        var r = RunAnalysis.Open(PathOf("mx5 mx52016_limerock 2019 gp 2026-10-26 01-37-22"));
        var names = CornerNames.For(r);
        Assert.Equal(["Big Bend", "The Lefthander", "South Chicane", "West Bend", "Diving Turn"], names);
    }
}

