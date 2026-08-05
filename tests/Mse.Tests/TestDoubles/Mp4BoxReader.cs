using System.Text;

namespace Mse.Tests.TestDoubles;

/// <summary>
/// Reads the fourCC of each top-level ISO-BMFF box (4-byte big-endian size + 4-byte ASCII
/// type) from a buffer — enough to assert an init segment is <c>ftyp</c>+<c>moov</c> and a
/// fragment is <c>moof</c>+<c>mdat</c>, without depending on SharpMP4 to parse its own output.
/// </summary>
internal static class Mp4BoxReader
{
    public static List<string> ReadTopLevelBoxTypes(byte[] data)
    {
        var types = new List<string>();
        var offset = 0;
        while (offset + 8 <= data.Length)
        {
            var size = (uint)((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);
            var type = Encoding.ASCII.GetString(data, offset + 4, 4);
            types.Add(type);

            if (size < 8) break;
            offset += (int)size;
        }
        return types;
    }

    internal readonly record struct TrunEntry(uint Duration, uint Size, int CompositionOffset);

    internal readonly record struct Trun(byte Version, uint Flags, IReadOnlyList<TrunEntry> Entries);

    /// <summary>
    /// Parses <c>moof &gt; traf &gt; trun</c> out of a fragment. Needed to assert that composition
    /// time offsets (the <c>0x800</c> flag) actually reach the wire — stock SharpMP4 omits them,
    /// which is why <see cref="NtStreamer.Application.Mse.CustomFragmentedMp4Builder"/> exists.
    /// </summary>
    public static Trun ReadTrun(byte[] fragment)
    {
        var moof = FindBox(fragment, 0, fragment.Length, "moof")
                   ?? throw new InvalidOperationException("no moof box");
        var traf = FindBox(fragment, moof.BodyStart, moof.End, "traf")
                   ?? throw new InvalidOperationException("no traf box");
        var trun = FindBox(fragment, traf.BodyStart, traf.End, "trun")
                   ?? throw new InvalidOperationException("no trun box");

        var offset = trun.BodyStart;
        var version = fragment[offset];
        var flags = (uint)((fragment[offset + 1] << 16) | (fragment[offset + 2] << 8) | fragment[offset + 3]);
        offset += 4;

        var sampleCount = ReadUInt32(fragment, ref offset);
        if ((flags & 0x1) != 0) offset += 4; // data_offset
        if ((flags & 0x4) != 0) offset += 4; // first_sample_flags

        var entries = new List<TrunEntry>((int)sampleCount);
        for (var i = 0; i < sampleCount; i++)
        {
            uint duration = 0, size = 0;
            var compositionOffset = 0;

            if ((flags & 0x100) != 0) duration = ReadUInt32(fragment, ref offset);
            if ((flags & 0x200) != 0) size = ReadUInt32(fragment, ref offset);
            if ((flags & 0x400) != 0) offset += 4; // sample_flags
            if ((flags & 0x800) != 0)
            {
                var raw = ReadUInt32(fragment, ref offset);
                compositionOffset = version == 0 ? (int)raw : unchecked((int)raw);
            }

            entries.Add(new TrunEntry(duration, size, compositionOffset));
        }

        return new Trun(version, flags, entries);
    }

    private readonly record struct BoxRange(int BodyStart, int End);

    private static BoxRange? FindBox(byte[] data, int start, int end, string type)
    {
        var offset = start;
        while (offset + 8 <= end)
        {
            var size = (int)ReadUInt32(data, offset);
            if (size < 8) return null;

            if (Encoding.ASCII.GetString(data, offset + 4, 4) == type)
                return new BoxRange(offset + 8, Math.Min(offset + size, end));

            offset += size;
        }
        return null;
    }

    private static uint ReadUInt32(byte[] data, int offset) =>
        (uint)((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);

    private static uint ReadUInt32(byte[] data, ref int offset)
    {
        var value = ReadUInt32(data, offset);
        offset += 4;
        return value;
    }
}
