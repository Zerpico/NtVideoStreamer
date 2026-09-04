using System;

namespace NtStreamer.Codec.Bitstream;

public static class ExtraDataParser
{
    public static void extract_sps_pps_from_avcc(ReadOnlySpan<byte> extradata, out byte[] sps_data, out byte[] pps_data)
    {
        int size = extradata.Length;

        // AVCDecoderConfigurationRecord parsing
        // byte 0: configurationVersion (always 1)
        // byte 1: AVCProfileIndication
        // byte 2: profile_compatibility
        // byte 3: AVCLevelIndication
        // byte 4: lengthSizeMinusOne | 0xFC

        // byte 5: number of SPS (lower 5 bits)
        int num_sps = extradata[5] & 0x1F;
        int index = 6;
        sps_data = [];
        pps_data = [];

        // Extract SPS units
        for (int i = 0; i < num_sps; i++)
        {
            if (index + 2 > size)
                return;

            // Next 2 bytes are SPS length
            int sps_len = (extradata[index] << 8) | extradata[index + 1];
            index += 2;

            if (index + sps_len > size)
                return;

            sps_data = extradata.Slice(index, sps_len).ToArray();
            // At this point, sps_data holds the raw SPS packet of length sps_len
            //printf("Found SPS: Size %d\n", sps_len);

            index += sps_len;
        }

        if (index + 1 > size)
            return;

        // Next byte: number of PPS
        int num_pps = extradata[index];
        index++;

        // Extract PPS units
        for (int i = 0; i < num_pps; i++)
        {
            if (index + 2 > size)
                return;

            // Next 2 bytes are PPS length
            int pps_len = (extradata[index] << 8) | extradata[index + 1];
            index += 2;

            if (index + pps_len > size)
                return;

            pps_data = extradata.Slice(index, pps_len).ToArray();
            //  uint8_t* pps_data = &extradata[index];
            // At this point, pps_data holds the raw PPS packet of length pps_len
            //printf("Found PPS: Size %d\n", pps_len);

            index += pps_len;
        }
    }
}