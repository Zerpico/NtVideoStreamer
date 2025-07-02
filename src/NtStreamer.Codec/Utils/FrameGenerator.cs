using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Utils;

public static class FrameGenerator
{
    public static unsafe void GenerateYyv(Span<byte> buffer, int index, int width, int height, AVPixelFormat format)
    {
        byte_ptrArray4 data = default(byte_ptrArray4);
        int_array4 linesize = default(int_array4);

        fixed (byte* ptr = buffer)
            _ = ffmpeg.av_image_fill_arrays(ref data, ref linesize, ptr, format, width, height, 1);

        /* Y */
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                data[0][y * linesize[0] + x] = (byte)(x + y + index * 3);
            }
        }

        /* Cb and Cr */
        for (int y = 0; y < height / 2; y++)
        {
            for (int x = 0; x < width / 2; x++)
            {
                data[1][y * linesize[1] + x] = (byte)(128 + y + index * 2);
                data[2][y * linesize[2] + x] = (byte)(64 + x + index * 5);
            }
        }
    }

    public static unsafe byte[] YyvFrameWithLine(int offset, int width, int height, AVPixelFormat format)
    {
        byte_ptrArray4 data = default(byte_ptrArray4);
        int_array4 linesize = default(int_array4);

        var frameSize = ffmpeg.av_image_get_buffer_size(format, width, height, 1);
        byte[] buffer = new byte[frameSize];

        fixed (byte* ptr = buffer)
            _ = ffmpeg.av_image_fill_arrays(ref data, ref linesize, ptr, format, width, height, 1);

        /* Y */
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                data[0][y * linesize[0] + x] = (byte)(x + y + offset * 3);
                //if (data[0][y * linesize[0] + x] < 255 && data[0][y * linesize[0] + x] > 0 && random.Next(1, 50) > 36)
                //    data[0][y * linesize[0] + x] = (byte)(data[0][y * linesize[0] + x] + random.Next(1, 5));

            }
        }

        /* Cb and Cr */
        for (int y = 0; y < height / 2; y++)
        {
            for (int x = 0; x < width / 2; x++)
            {
                data[1][y * linesize[1] + x] = (byte)(128 + y + offset * 2);
                data[2][y * linesize[2] + x] = (byte)(64 + x + offset * 5);
            }
        }

        return buffer;
    }

    public static unsafe byte[] RandomGrayFrame(int index, int width, int height, AVPixelFormat format)
    {
        Random random = new Random();
        byte_ptrArray4 data = default(byte_ptrArray4);
        int_array4 linesize = default(int_array4);

        var frameSize = ffmpeg.av_image_get_buffer_size(format, width, height, 1);
        byte[] buffer = new byte[frameSize];

        fixed (byte* ptr = buffer)
            _ = ffmpeg.av_image_fill_arrays(ref data, ref linesize, ptr, format, width, height, 1);


        for (int y = 0; y < height; y++)
        {
            for (uint l = 0; l < 4; l++)
            {
                if (linesize[l] != 0)
                {
                    for (int x = 0; x < linesize[l]; x++)
                    {
                        data[0][y * linesize[0] + x] = (byte)(64 + x + y + index * 2);
                        if (random.Next(1, 50) < 2 && y * x % 50 == 0)
                            data[l][y * linesize[l] + x] = (byte)random.Next(1, 255);
                    }
                }
            }
        }

        return buffer;
    }
}