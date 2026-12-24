// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

namespace SetupCoach.Core.Telemetry;

/// <summary>
/// Makes a copy of a run safe to send: the session info names every driver in the session (iRacing name, member
/// id, team, club, paint and helmet designs) and the subsession id that ties a race to iRacing's public results. All
/// of those are overwritten in place, value by value, with filler of the same length, so the file stays a valid .ibt
/// (offsets unchanged) and keeps everything Harry needs: the car, track, setup and every telemetry channel.
/// </summary>
public static partial class IbtPrivacy
{
    /// <summary>Keys whose values identify a person (or a race whose results name them).</summary>
    [GeneratedRegex(@"^(\s*(?:UserName|AbbrevName|Initials|UserID|DriverUserID|TeamName|TeamID|ClubName|ClubID|DivisionName|" +
                    @"DivisionID|CarDesignStr|HelmetDesignStr|SuitDesignStr|SubSessionID|SessionID|LeagueID|CarNumberDesignStr)\s*:[ \t]*)(.*?)\s*$",
                    RegexOptions.Multiline)]
    private static partial Regex Identifying();

    static readonly Encoding Latin1 = Encoding.Latin1;

    /// <summary>Scrubs <paramref name="ibt"/> (a whole .ibt read into memory) in place; returns how many values it blanked.</summary>
    public static int Scrub(byte[] ibt)
    {
        int len = BinaryPrimitives.ReadInt32LittleEndian(ibt.AsSpan(16));
        int off = BinaryPrimitives.ReadInt32LittleEndian(ibt.AsSpan(20));
        if (len <= 0 || off <= 0 || off + len > ibt.Length) throw new InvalidDataException("Not an iRacing telemetry file.");
        var yaml = Latin1.GetString(ibt, off, len);
        int count = 0;
        foreach (Match m in Identifying().Matches(yaml))
        {
            int at = m.Groups[2].Index;
            var value = m.Groups[2].Value;
            // Since 2027 Season 1 the strings are quoted: the quotes stay, what's between them goes.
            if (value.Length >= 2 && value[0] is '"' or '\'' && value[^1] == value[0]) (at, value) = (at + 1, value[1..^1]);
            if (value.Length == 0) continue;
            // Same length, so nothing after it moves: digits become 0, anything else x.
            var filler = value.All(char.IsDigit) ? new string('0', value.Length) : new string('x', value.Length);
            Latin1.GetBytes(filler, 0, filler.Length, ibt, off + at);
            count++;
        }
        return count;
    }

    /// <summary>A scrubbed copy of the run at <paramref name="ibtPath"/>, written to <paramref name="destination"/>.</summary>
    public static int ScrubCopy(string ibtPath, string destination)
    {
        var bytes = File.ReadAllBytes(ibtPath);
        int n = Scrub(bytes);
        File.WriteAllBytes(destination, bytes);
        return n;
    }
}
