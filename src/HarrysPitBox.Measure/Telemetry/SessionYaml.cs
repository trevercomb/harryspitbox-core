// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SetupCoach.Core.Telemetry;

/// <summary>
/// Just enough of the session info YAML, without a YAML library: top-level blocks, first value of
/// a key, and the player's driver entry. Same approach as the Python prototype (yaml_block,
/// yaml_value, player_car_path).
/// </summary>
public static partial class SessionYaml
{
    static readonly UTF8Encoding StrictUtf8 = new(false, throwOnInvalidBytes: true);

    /// <summary>
    /// The session info as text, the same whichever way iRacing wrote it. Up to 2026 Season 4 it was latin-1 with plain
    /// values; since 2027 Season 1 (December 2026) it's UTF-8, with quotes around names (car, track, driver) and angles in the
    /// setup as "+4.5°", not "+4.5 deg", unless app.ini says otherwise. Both are put back to the older form here, so
    /// everything that reads values sees one form, and runs from before and after compare.
    /// </summary>
    public static string Decode(ReadOnlySpan<byte> raw)
    {
        int end = raw.IndexOf((byte)0);
        if (end >= 0) raw = raw[..end];
        string text;
        try { text = StrictUtf8.GetString(raw); }
        catch (DecoderFallbackException) { text = Encoding.Latin1.GetString(raw); }
        text = QuotedValue().Replace(text, m => m.Groups[1].Value +
            (m.Groups[2].Success ? Unescape(m.Groups[2].Value) : m.Groups[3].Value.Replace("''", "'")));
        return DegreeSign().Replace(text, " deg");
    }

    /// <summary>The sign after a number, as in "+4.5°" (not "20°C").</summary>
    [GeneratedRegex(@"(?<=\d)°(?!\w)")]
    private static partial Regex DegreeSign();

    /// <summary>`key: "value"` or `key: 'value'`, the whole value quoted.</summary>
    [GeneratedRegex(@"^([ \t]*(?:-[ \t]+)?[^\s:""'][^:\n""']*:[ \t]*)(?:""(.*)""|'(.*)')(?=[ \t\r]*$)", RegexOptions.Multiline)]
    private static partial Regex QuotedValue();

    [GeneratedRegex(@"\\(?:x([0-9A-Fa-f]{2})|u([0-9A-Fa-f]{4})|([""\\/ntr]))")]
    private static partial Regex Escape();

    /// <summary>YAML's double-quote escapes. A line break or other control character becomes a space, so one value stays on
    /// one line.</summary>
    static string Unescape(string s) => Escape().Replace(s, m =>
    {
        if (m.Groups[3].Success) return m.Groups[3].Value is "n" or "t" or "r" ? " " : m.Groups[3].Value;
        var hex = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        var c = (char)int.Parse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return char.IsControl(c) ? " " : c.ToString();
    });

    /// <summary>The top-level `key:` block, up to the next top-level key.</summary>
    public static string Block(string yaml, string key)
    {
        var lines = yaml.Split('\n');
        var outLines = new List<string>();
        bool inside = false;
        foreach (var raw in lines)
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith(key + ":", StringComparison.Ordinal)) inside = true;
            else if (inside && line.Length > 0 && !char.IsWhiteSpace(line[0]) && line != "...") break;
            if (inside) outLines.Add(line);
        }
        return string.Join('\n', outLines);
    }

    /// <summary>The value of the first line `key: value`, anywhere in the text; "" if absent.</summary>
    public static string Value(string yaml, string key)
    {
        foreach (var raw in yaml.Split('\n'))
        {
            var s = raw.Trim();
            if (s.StartsWith(key + ":", StringComparison.Ordinal))
                return s[(key.Length + 1)..].Trim();
        }
        return "";
    }

    /// <summary>The player's CarPath (e.g. "stockcars2 arcachevy25"), from their DriverInfo entry.</summary>
    public static string PlayerCarPath(string yaml) => PlayerValue(yaml, "CarPath");

    /// <summary>A value from the player's own DriverInfo entry ("IRating", "LicString", "CarPath"…); "" if absent.</summary>
    public static string PlayerValue(string yaml, string key)
    {
        var idx = Value(yaml, "DriverCarIdx");
        var drivers = Block(yaml, "DriverInfo").Split("- CarIdx:");
        foreach (var entry in drivers.Skip(1))
        {
            var firstLine = entry.Split('\n')[0].Trim();
            if (firstLine == idx)
                return Value(entry, key);
        }
        return "";
    }
}
