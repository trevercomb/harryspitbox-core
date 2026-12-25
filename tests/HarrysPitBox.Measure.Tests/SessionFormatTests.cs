// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;
using SetupCoach.Core.Analysis;
using SetupCoach.Core.Setup;
using SetupCoach.Core.Telemetry;
using static SetupCoach.Core.Tests.TelemetryFiles;

namespace SetupCoach.Core.Tests;

/// <summary>Since 2027 Season 1 iRacing writes the session info as UTF-8, names in quotes and setup angles as "+4.5°"
/// (it was "+4.5 deg"). Checked on a real run from after the change, and on a run from before converted with more values
/// quoted than iRacing does.</summary>
public class SessionFormatTests
{
    const string Martinsville = "stockcars2 camaro2019_martinsville 2026-10-31 02-36-48";
    /// <summary>The same car and setup after the change (build 2026.12.16.02).</summary>
    const string NewMartinsville = "stockcars2 camaro2019_martinsville 2026-12-24 22-18-55";

    static string Decode(string s) => SessionYaml.Decode(Encoding.UTF8.GetBytes(s));

    [Fact]
    public void QuotesComeOffValues()
    {
        Assert.Equal("CarSetup:\n CrossWeight: 53.3%\n Ratio: 14:1\n N: 5\n Empty: \n",
                     Decode("CarSetup:\n CrossWeight: \"53.3%\"\n Ratio: '14:1'\n N: 5\n Empty: \"\"\n"));
        Assert.Equal(" - Name: a: b\r\n X: 1", Decode(" - Name: \"a: b\"\r\n X: 1"));
        Assert.Equal(" A: say \"hi\" \\ é\n B: it's", Decode(" A: \"say \\\"hi\\\" \\\\ \\xE9\"\n B: 'it''s'"));
        // One value stays on one line, whatever it holds; a quote inside a plain value isn't quoting.
        Assert.Equal(" A: x Fake: 1", Decode(" A: \"x\\nFake: 1\""));
        Assert.Equal(" A: \"Bob\" Smith", Decode(" A: \"Bob\" Smith"));
    }

    [Fact]
    public void DegreeSignsReadAsBefore()
    {
        Assert.Equal(" Camber: -4.9 deg\n Offset: +6 deg\r\n Temp: 20°C", Decode(" Camber: -4.9°\n Offset: +6°\r\n Temp: 20°C"));
        Assert.Equal(" Camber: -4.9 deg", SessionYaml.Decode(Encoding.Latin1.GetBytes(" Camber: -4.9°")));
    }

    [TelemetryFact(Martinsville, NewMartinsville)]
    public void ARealNewRunComparesWithOneFromBefore()
    {
        var raw = File.ReadAllBytes(PathOf(NewMartinsville));
        int len = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(16)), off = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(20));
        var asWritten = Encoding.UTF8.GetString(raw, off, len);
        Assert.Contains("CarPath: \"stockcars2 camaro2019\"", asWritten);   // it really is the new format
        Assert.Contains("Camber: +4.5°", asWritten);

        string before = IbtFile.ReadSessionInfo(PathOf(Martinsville)), now = IbtFile.ReadSessionInfo(PathOf(NewMartinsville));
        Assert.DoesNotContain("\"", now);
        Assert.DoesNotContain("°", now);
        foreach (var key in new[] { "TrackName", "TrackDisplayName", "CarScreenName", "Category" })
            Assert.Equal(SessionYaml.Value(before, key), SessionYaml.Value(now, key));
        // The driver changed nothing: all that moved is a reading, by 0.1 Nm.
        var moved = Assert.Single(CarSetup.Diff(CarSetup.Flatten(before), CarSetup.Flatten(now)));
        Assert.Equal("Chassis.RightRear.TruckArmPreload", moved.Key);
        Assert.Empty(CarSetup.Changes(CarSetup.Flatten(before), CarSetup.Flatten(now)));   // so it isn't called a change
        var run = RunAnalysis.Open(PathOf(NewMartinsville));
        Assert.Equal("stockcars2 camaro2019", run.CarPath);
        Assert.False(run.WheelbaseGuessed);

        string user = SessionYaml.PlayerValue(now, "UserName"), id = SessionYaml.PlayerValue(now, "UserID");
        Assert.True(user.Length > 3 && id.Length > 3);
        IbtPrivacy.Scrub(raw);
        var scrubbed = SessionYaml.Decode(raw.AsSpan(off, len));
        Assert.All(user.Split(' ', StringSplitOptions.RemoveEmptyEntries), w => Assert.DoesNotContain(w, scrubbed));
        Assert.DoesNotContain(id, scrubbed);
        Assert.Equal("stockcars2 camaro2019", SessionYaml.PlayerCarPath(scrubbed));
    }

    [Fact]
    public void ABigPreloadChangeIsStillTheDrivers()
    {
        static KeyValuePair<string, string>[] Preload(string v) => [new("Chassis.RightRear.TruckArmPreload", v)];
        Assert.Empty(CarSetup.Changes(Preload("5.3 Nm"), Preload("5.4 Nm")));
        Assert.Equal("Truck arm preload 5.3 Nm → 9.0 Nm", Assert.Single(CarSetup.Changes(Preload("5.3 Nm"), Preload("9.0 Nm"))).Text);
    }

    [Fact]
    public void ReadsUtf8AndLatin1()
    {
        const string track = " TrackDisplayName: Autódromo José Carlos Pace\n";
        Assert.Equal(track, SessionYaml.Decode(Encoding.UTF8.GetBytes(track + "\0junk")));
        Assert.Equal(track, SessionYaml.Decode(Encoding.Latin1.GetBytes(track)));
    }

    [TelemetryFact(Martinsville)]
    public void ANewFormatRunReadsTheSameAsBefore()
    {
        var old = File.ReadAllBytes(PathOf(Martinsville));
        var before = IbtFile.ReadSessionInfo(PathOf(Martinsville));
        foreach (bool numbersToo in new[] { false, true })   // more than iRacing quotes today
        {
            var tmp = Path.Combine(Path.GetTempPath(), $"harry-format-test-{numbersToo}.ibt");
            try
            {
                File.WriteAllBytes(tmp, NewFormat(old, numbersToo));
                Assert.Contains("\"53.3%\"", Encoding.UTF8.GetString(File.ReadAllBytes(tmp)));   // it really is quoted
                Assert.Equal(before, IbtFile.ReadSessionInfo(tmp));
                Assert.Equal(before, IbtFile.Open(tmp).SessionInfo);
                Assert.Empty(CarSetup.Diff(CarSetup.Flatten(before), CarSetup.Flatten(IbtFile.ReadSessionInfo(tmp)), showMeasured: true));
                RunAnalysis a = RunAnalysis.Open(PathOf(Martinsville)), b = RunAnalysis.Open(tmp);
                Assert.Equal("stockcars2 camaro2019", b.CarPath);
                Assert.False(b.WheelbaseGuessed);
                Assert.Equal(a.LapTimes, b.LapTimes);
            }
            finally { File.Delete(tmp); }
        }
    }

    [TelemetryFact(Martinsville)]
    public void ANewFormatRunIsScrubbed()
    {
        var before = IbtFile.ReadSessionInfo(PathOf(Martinsville));
        string user = SessionYaml.PlayerValue(before, "UserName"), id = SessionYaml.PlayerValue(before, "UserID");
        Assert.True(user.Length > 3 && id.Length > 3);
        foreach (bool numbersToo in new[] { false, true })
        {
            var bytes = NewFormat(File.ReadAllBytes(PathOf(Martinsville)), numbersToo);
            int size = bytes.Length;
            Assert.True(IbtPrivacy.Scrub(bytes) >= 3);
            Assert.Equal(size, bytes.Length);
            int len = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(16)), off = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(20));
            var after = SessionYaml.Decode(bytes.AsSpan(off, len));
            Assert.DoesNotContain(user, after);
            Assert.Matches("^x+$", SessionYaml.PlayerValue(after, "UserName"));
            Assert.Matches("^0+$", SessionYaml.PlayerValue(after, "UserID"));
            Assert.Equal(SessionYaml.PlayerCarPath(before), SessionYaml.PlayerCarPath(after));
        }
    }

    /// <summary>A run from before, with its session info rewritten the new way (longer, so the samples move along).</summary>
    static byte[] NewFormat(byte[] ibt, bool numbersToo)
    {
        int I(int at) => BinaryPrimitives.ReadInt32LittleEndian(ibt.AsSpan(at));
        int len = I(16), off = I(20), buf = I(52);
        var text = Encoding.Latin1.GetString(ibt, off, len).TrimEnd('\0');
        var quoted = Regex.Replace(text, @"^([ \t]*(?:- )?\w+: )(\S.*?)([ \r]*)$", m =>
            m.Groups[2].Value is ['"', .., '"'] ? m.Value   // the old format already quoted a few (CarNumber, FrequencyName...)
            : !numbersToo && double.TryParse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture, out _) ? m.Value
            : $"{m.Groups[1].Value}\"{m.Groups[2].Value.Replace("\\", "\\\\").Replace("\"", "\\\"")}\"{m.Groups[3].Value}", RegexOptions.Multiline);
        var yaml = Encoding.UTF8.GetBytes(Regex.Replace(quoted, @"(?<=\d) deg\b", "°") + "\0");
        byte[] result = [.. ibt.AsSpan(0, off), .. yaml, .. ibt.AsSpan(off + len)];
        Assert.True(buf >= off + len);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(16), yaml.Length);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(52), buf + yaml.Length - len);
        return result;
    }
}
