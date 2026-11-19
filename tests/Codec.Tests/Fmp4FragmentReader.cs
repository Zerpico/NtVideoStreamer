namespace Codec.Tests;

/// <summary>Разобранный фрагмент moof+mdat одного трека.</summary>
internal sealed class Fmp4Fragment
{
    public required uint TrackId { get; init; }
    public required ulong BaseMediaDecodeTime { get; init; }
    public required IReadOnlyList<uint> SampleDurations { get; init; }
    public required IReadOnlyList<byte[]> Samples { get; init; }

    public ulong TotalDuration => SampleDurations.Aggregate(0UL, (acc, d) => acc + d);
}

/// <summary>
/// Минимальный разбор фрагментов fMP4: ровно столько, сколько нужно тестам, чтобы
/// проверить тайминги и содержимое сэмплов конкретного трека.
/// </summary>
internal static class Fmp4FragmentReader
{
    /// <summary>
    /// Mp4BoxKit пишет общий moof с отдельным traf для каждой дорожки. Сегменты без moof
    /// (init-сегмент) пропускаются.
    /// </summary>
    public static List<Fmp4Fragment> Read(IEnumerable<byte[]> segments)
    {
        var fragments = new List<Fmp4Fragment>();

        foreach (var segment in segments)
        {
            var boxes = Mp4BoxReader.ReadBoxes(segment);
            var moof = boxes.FirstOrDefault(b => b.Type == "moof");
            var mdat = boxes.FirstOrDefault(b => b.Type == "mdat");
            if (moof == null || mdat == null)
                continue;

            foreach (var traf in Mp4BoxReader.FindAll(segment, moof, "traf"))
            {
                var tfhd = Mp4BoxReader.FindPath(segment, traf, "tfhd");
                var tfdt = Mp4BoxReader.FindPath(segment, traf, "tfdt");
                var trun = Mp4BoxReader.FindPath(segment, traf, "trun");
                if (tfhd == null || trun == null)
                    continue;

                var trackId = Mp4BoxReader.ReadUInt32(segment, tfhd.BodyStart + 4);
                ulong baseMediaDecodeTime = 0;
                if (tfdt != null)
                {
                    var version = segment[tfdt.BodyStart];
                    baseMediaDecodeTime = version == 1
                        ? ((ulong)Mp4BoxReader.ReadUInt32(segment, tfdt.BodyStart + 4) << 32)
                          | Mp4BoxReader.ReadUInt32(segment, tfdt.BodyStart + 8)
                        : Mp4BoxReader.ReadUInt32(segment, tfdt.BodyStart + 4);
                }

                var (durations, sizes, dataOffset) = ReadTrun(segment, trun);

                var samples = new List<byte[]>(sizes.Count);
                var offset = dataOffset is { } relativeOffset
                    ? moof.BodyStart - 8 + relativeOffset
                    : mdat.BodyStart;
                foreach (var size in sizes)
                {
                    if (offset + size > mdat.End)
                        break;
                    samples.Add(segment[offset..(offset + (int)size)]);
                    offset += (int)size;
                }

                fragments.Add(new Fmp4Fragment
                {
                    TrackId = trackId,
                    BaseMediaDecodeTime = baseMediaDecodeTime,
                    SampleDurations = durations,
                    Samples = samples
                });
            }
        }

        return fragments;
    }

    private static (List<uint> Durations, List<uint> Sizes, int? DataOffset) ReadTrun(byte[] data, Mp4Box trun)
    {
        var flags = Mp4BoxReader.ReadUInt32(data, trun.BodyStart) & 0x00FFFFFF;
        var sampleCount = Mp4BoxReader.ReadUInt32(data, trun.BodyStart + 4);

        var offset = trun.BodyStart + 8;
        int? dataOffset = null;
        if ((flags & 0x000001) != 0)
        { dataOffset = unchecked((int)Mp4BoxReader.ReadUInt32(data, offset)); offset += 4; }
        if ((flags & 0x000004) != 0)
            offset += 4; // first-sample-flags

        bool hasDuration = (flags & 0x000100) != 0;
        bool hasSize = (flags & 0x000200) != 0;
        bool hasFlags = (flags & 0x000400) != 0;
        bool hasCto = (flags & 0x000800) != 0;

        var durations = new List<uint>((int)sampleCount);
        var sizes = new List<uint>((int)sampleCount);

        for (uint i = 0; i < sampleCount; i++)
        {
            if (hasDuration)
            { durations.Add(Mp4BoxReader.ReadUInt32(data, offset)); offset += 4; }
            if (hasSize)
            { sizes.Add(Mp4BoxReader.ReadUInt32(data, offset)); offset += 4; }
            if (hasFlags)
                offset += 4;
            if (hasCto)
                offset += 4;
        }

        return (durations, sizes, dataOffset);
    }

    /// <summary>track_ID дорожки, у которой в moov прописан заданный handler_type</summary>
    public static uint? FindTrackIdByHandler(byte[] initSegment, string handlerType)
    {
        var moov = Mp4BoxReader.FindPath(initSegment, "moov");
        if (moov == null)
            return null;

        foreach (var trak in Mp4BoxReader.FindAll(initSegment, moov, "trak"))
        {
            var hdlr = Mp4BoxReader.FindPath(initSegment, trak, "mdia", "hdlr");
            var tkhd = Mp4BoxReader.FindPath(initSegment, trak, "tkhd");
            if (hdlr == null || tkhd == null)
                continue;

            // hdlr: version+flags (4), pre_defined (4), handler_type (4)
            var type = System.Text.Encoding.ASCII.GetString(initSegment, hdlr.BodyStart + 8, 4);
            if (type != handlerType)
                continue;

            // tkhd version 0: version+flags (4), creation (4), modification (4), track_ID (4)
            var version = initSegment[tkhd.BodyStart];
            var trackIdOffset = version == 1 ? tkhd.BodyStart + 4 + 8 + 8 : tkhd.BodyStart + 4 + 4 + 4;
            return Mp4BoxReader.ReadUInt32(initSegment, trackIdOffset);
        }

        return null;
    }

    /// <summary>Бокс trak, у которого в mdia/hdlr прописан заданный handler_type</summary>
    public static Mp4Box? FindTrakByHandler(byte[] initSegment, string handlerType)
    {
        var moov = Mp4BoxReader.FindPath(initSegment, "moov");
        if (moov == null)
            return null;

        foreach (var trak in Mp4BoxReader.FindAll(initSegment, moov, "trak"))
        {
            var hdlr = Mp4BoxReader.FindPath(initSegment, trak, "mdia", "hdlr");
            if (hdlr == null)
                continue;

            if (System.Text.Encoding.ASCII.GetString(initSegment, hdlr.BodyStart + 8, 4) == handlerType)
                return trak;
        }

        return null;
    }
}
