// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace SetupCoach.Core.Telemetry;

/// <summary>
/// Just enough of the session info YAML, without a YAML library: top-level blocks, first value of
/// a key, and the player's driver entry. Same approach as the Python prototype (yaml_block,
/// yaml_value, player_car_path).
/// </summary>
public static class SessionYaml
{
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
