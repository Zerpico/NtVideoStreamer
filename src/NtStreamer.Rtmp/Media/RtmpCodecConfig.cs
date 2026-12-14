using System.Buffers.Binary;
using NtStreamer.Codec.Media;

namespace NtStreamer.Rtmp.Media;

/// <summary>
/// Конфигурационные записи кодеков для Enhanced RTMP (ISO 14496-15) и OpusHead (RFC 7845).
/// </summary>
internal static class RtmpCodecConfig
{
    public static byte[] BuildAvcc(H264Track track)
    {
        var sps = track.Sps ?? throw new InvalidOperationException("H.264 track has no SPS.");
        var pps = track.Pps ?? throw new InvalidOperationException("H.264 track has no PPS.");

        var record = new byte[11 + sps.Length + pps.Length];
        var position = 0;

        record[position++] = 0x01;
        record[position++] = sps[1];
        record[position++] = sps[2];
        record[position++] = sps[3];
        record[position++] = 0xFF;
        record[position++] = 0xE1;
        record[position++] = (byte)(sps.Length >> 8);
        record[position++] = (byte)sps.Length;
        sps.CopyTo(record, position);
        position += sps.Length;

        record[position++] = 0x01;
        record[position++] = (byte)(pps.Length >> 8);
        record[position++] = (byte)pps.Length;
        pps.CopyTo(record, position);

        return record;
    }

    public static byte[] BuildHvcc(H265Track track)
    {
        var vps = track.Vps ?? throw new InvalidOperationException("HEVC track has no VPS.");
        var sps = track.Sps ?? throw new InvalidOperationException("HEVC track has no SPS.");
        var pps = track.Pps ?? throw new InvalidOperationException("HEVC track has no PPS.");
        if (sps.Length < 14)
            throw new InvalidOperationException("HEVC SPS is too short for the configuration record.");

        var record = new byte[38 + vps.Length + sps.Length + pps.Length];
        var position = 0;

        record[position++] = 0x01;
        record[position++] = sps[2];                     // profile_space | tier_flag | profile_idc
        sps.AsSpan(3, 4).CopyTo(record.AsSpan(position)); // general_profile_compatibility_flags
        position += 4;
        sps.AsSpan(7, 6).CopyTo(record.AsSpan(position)); // general_constraint_indicator_flags
        position += 6;
        record[position++] = sps[13];                     // general_level_idc

        var chromaFormat = Math.Clamp(track.ChromaFormatIdc ?? 1, 0, 3);
        var bitDepthLumaMinus8 = Math.Clamp((track.BitDepthLuma ?? 8) - 8, 0, 7);
        var bitDepthChromaMinus8 = Math.Clamp((track.BitDepthChroma ?? 8) - 8, 0, 7);

        record[position++] = 0xF0;
        record[position++] = 0x00;                        // min_spatial_segmentation_idc
        record[position++] = 0xFC;                        // parallelismType
        record[position++] = (byte)(0xFC | chromaFormat);          // chromaFormat
        record[position++] = (byte)(0xF8 | bitDepthLumaMinus8);    // bitDepthLumaMinus8
        record[position++] = (byte)(0xF8 | bitDepthChromaMinus8);  // bitDepthChromaMinus8
        record[position++] = 0x00;
        record[position++] = 0x00;                         // avgFrameRate
        record[position++] = 0x03;                        // lengthSizeMinusOne = 3
        record[position++] = 0x03;                        // три массива: VPS, SPS, PPS

        WriteArray(record, ref position, 32, vps);
        WriteArray(record, ref position, 33, sps);
        WriteArray(record, ref position, 34, pps);

        return record;
    }

    public static byte[] BuildVp9(Vp9Track track)
    {
        var profile = Math.Clamp(track.Profile, 0, 3);
        var bitDepth = Math.Clamp(track.BitDepth, 8, 12);
        var chromaSubsampling = Math.Clamp(track.ChromaSubsampling, 0, 7);
        var fullRange = track.FullRange ? 1 : 0;

        var record = new byte[8];
        record[0] = (byte)profile;
        record[1] = 31;   // level: 3.1, как у libflv
        record[2] = (byte)(((bitDepth & 0x0F) << 4) | ((chromaSubsampling & 0x07) << 1) | fullRange);
        record[3] = 2;    // colourPrimaries: unspecified
        record[4] = 2;    // transferCharacteristics: unspecified
        record[5] = 2;    // matrixCoefficients: unspecified
        record[6] = 0;
        record[7] = 0;    // codecInitializationDataSize
        return record;
    }

    public static byte[] BuildOpusHead(OpusTrack track)
    {
        var channels = Math.Clamp(track.Channels, 1, 255);
        var multistream = channels > 2;
        var record = new byte[19 + (multistream ? 2 + channels : 0)];
        var position = 0;

        "OpusHead"u8.CopyTo(record);
        position = 8;
        record[position++] = 1;             // version
        record[position++] = (byte)channels;
        record[position++] = 0;             // pre-skip low
        record[position++] = 0;             // pre-skip high
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(position), 48000);
        position += 4;
        record[position++] = 0;             // output gain low
        record[position++] = 0;             // output gain high
        record[position++] = (byte)(multistream ? 1 : 0); // mapping family

        if (multistream)
        {
            record[position++] = 1;                 // stream count
            record[position++] = (byte)(channels / 2); // coupled count
            for (var channel = 0; channel < channels; channel++)
                record[position++] = (byte)channel;
        }

        return record;
    }

    private static void WriteArray(byte[] record, ref int position, int nalType, byte[] nal)
    {
        record[position++] = (byte)(0x80 | nalType);
        record[position++] = 0;
        record[position++] = 1;
        record[position++] = (byte)(nal.Length >> 8);
        record[position++] = (byte)nal.Length;
        nal.CopyTo(record, position);
        position += nal.Length;
    }
}
