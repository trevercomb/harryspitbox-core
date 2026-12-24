// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was
// not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Buffers.Binary;
using System.Text;

namespace SetupCoach.Core.Telemetry;

/// <summary>A channel's description from the file's variable headers.</summary>
public sealed record IbtChannel(string Name, IbtType Type, int Offset, int Count, string Description, string Unit);

/// <summary>irsdk_VarType.</summary>
public enum IbtType { Char = 0, Bool = 1, Int = 2, BitField = 3, Float = 4, Double = 5 }

/// <summary>
/// An iRacing telemetry file (.ibt): the session info YAML, the channel list, and fixed-size sample
/// records at 60 Hz (the tick rate in the header).
///
/// Layout: a 112-byte irsdk_header (10 ints, 2 pad ints, 4 varBufs of 4 ints), a 32-byte disk
/// sub-header (start date, start time, end time, lap count, record count), the session YAML
/// (latin-1, or UTF-8 with quoted strings since 2027 Season 1), 144-byte variable headers, then the records from varBuf[0].bufOffset.
/// Same reading as the Python prototype's ibt_dump.read_ibt.
/// </summary>
public sealed class IbtFile
{
    const int HeaderSize = 112;
    const int VarHeaderSize = 144;

    readonly byte[] _data;
    readonly int _bufOffset, _bufLen;

    public string Path { get; }
    public int TickRate { get; }
    public string SessionInfo { get; }
    public IReadOnlyDictionary<string, IbtChannel> Channels { get; }
    public int RecordCount { get; }

    IbtFile(string path, byte[] data)
    {
        Path = path;
        _data = data;
        var h = data.AsSpan();
        int I(int index) => BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(index * 4));
        TickRate = I(2);
        int sessionLen = I(4), sessionOff = I(5), numVars = I(6), varOff = I(7);
        _bufLen = I(9);
        _bufOffset = I(13); // varBuf[0].bufOffset
        int recordCount = BinaryPrimitives.ReadInt32LittleEndian(h[(HeaderSize + 28)..]);

        SessionInfo = SessionYaml.Decode(h.Slice(sessionOff, sessionLen));

        var channels = new Dictionary<string, IbtChannel>(StringComparer.Ordinal);
        for (int i = 0; i < numVars; i++)
        {
            var v = h.Slice(varOff + i * VarHeaderSize, VarHeaderSize);
            var name = CString(v.Slice(16, 32));
            channels[name] = new IbtChannel(
                name,
                (IbtType)BinaryPrimitives.ReadInt32LittleEndian(v),
                BinaryPrimitives.ReadInt32LittleEndian(v[4..]),
                BinaryPrimitives.ReadInt32LittleEndian(v[8..]),
                CString(v.Slice(48, 64)),
                CString(v.Slice(112, 32)));
        }
        Channels = channels;

        // Some files report fewer records than are present (or zero); trust the byte count.
        int available = _bufLen > 0 ? (data.Length - _bufOffset) / _bufLen : 0;
        RecordCount = recordCount <= 0 || recordCount > available ? available : recordCount;
    }

    public static IbtFile Open(string path) => new(path, File.ReadAllBytes(path));

    /// <summary>Reads only the headers and session info, not the samples: cheap for listing sessions.</summary>
    public static string ReadSessionInfo(string path)
    {
        using var fs = File.OpenRead(path);
        Span<byte> header = stackalloc byte[HeaderSize];
        fs.ReadExactly(header);
        int sessionLen = BinaryPrimitives.ReadInt32LittleEndian(header[16..]);
        int sessionOff = BinaryPrimitives.ReadInt32LittleEndian(header[20..]);
        var buf = new byte[sessionLen];
        fs.Seek(sessionOff, SeekOrigin.Begin);
        fs.ReadExactly(buf);
        return SessionYaml.Decode(buf);
    }

    public bool Has(string channel) => Channels.ContainsKey(channel);

    /// <summary>Every sample of a channel as doubles (bools as 0/1). Throws if the channel is missing.</summary>
    public double[] Read(string channel)
    {
        var c = Channels.TryGetValue(channel, out var ch)
            ? ch : throw new KeyNotFoundException($"No channel '{channel}' in {System.IO.Path.GetFileName(Path)}");
        var data = _data.AsSpan();
        var outv = new double[RecordCount];
        for (int r = 0; r < RecordCount; r++)
        {
            var s = data[(_bufOffset + r * _bufLen + c.Offset)..];
            outv[r] = c.Type switch
            {
                IbtType.Char or IbtType.Bool => s[0],
                IbtType.Int => BinaryPrimitives.ReadInt32LittleEndian(s),
                IbtType.BitField => BinaryPrimitives.ReadUInt32LittleEndian(s),
                IbtType.Float => BinaryPrimitives.ReadSingleLittleEndian(s),
                IbtType.Double => BinaryPrimitives.ReadDoubleLittleEndian(s),
                _ => double.NaN,
            };
        }
        return outv;
    }

    static string CString(ReadOnlySpan<byte> raw)
    {
        int end = raw.IndexOf((byte)0);
        return Encoding.Latin1.GetString(end < 0 ? raw : raw[..end]);
    }
}
