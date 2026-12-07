using FFmpeg.AutoGen;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Codec.Types;

/// <summary>
/// AVFrame поверх буфера кадра устройства, без копирования.
/// </summary>
internal static unsafe class CapturedFrameLayout
{
    /// <summary>
    /// Разложить плоскости <paramref name="data"/> (закреплённый <c>frame.Data</c>) в <paramref name="target"/>.
    /// Буфер должен жить, пока жив кадр.
    /// </summary>
    /// <exception cref="CaptureModeNotSupportedException">Формат не знаком FFmpeg или кадр неполный</exception>
    public static void Fill(AVFrame* target, CapturedFrame frame, AVPixelFormat format, byte* data)
    {
        var linesizes = new int_array4();
        if (ffmpeg.av_image_fill_linesizes(ref linesizes, format, frame.Width) < 0)
        {
            throw new CaptureModeNotSupportedException($"Формат кадра '{frame.Format}' не поддерживается.");
        }

        // Драйвер может выравнивать строки: шаг первой плоскости берём из кадра, остальные - пропорционально.
        // Если с таким шагом кадр не помещается в буфер, значит буфер уже плотный (так его отдаёт
        // IMFMediaBuffer.Lock) - остаёмся на минимальном шаге.
        var padded = linesizes;
        int stride = Math.Abs(frame.Stride);
        if (stride > linesizes[0])
        {
            int minimal = linesizes[0];
            for (uint i = 0; i < 4; i++)
            {
                if (padded[i] > 0)
                {
                    padded[i] = (int)((long)padded[i] * stride / minimal);
                }
            }
        }

        var planes = new byte_ptrArray4();
        int required = ffmpeg.av_image_fill_pointers(ref planes, format, frame.Height, data, padded);
        if (required >= 0 && required <= frame.Data.Length)
        {
            linesizes = padded;
        }
        else
        {
            required = ffmpeg.av_image_fill_pointers(ref planes, format, frame.Height, data, linesizes);
        }

        if (required < 0 || required > frame.Data.Length)
        {
            throw new CaptureModeNotSupportedException(
                $"Кадр {frame.Width}x{frame.Height} {frame.Format} неполный: {frame.Data.Length} байт из {Math.Max(required, 0)}.");
        }

        target->format = (int)format;
        target->width = frame.Width;
        target->height = frame.Height;
        for (uint i = 0; i < 4; i++)
        {
            target->data[i] = planes[i];
            target->linesize[i] = linesizes[i];
        }

        // Отрицательный шаг - кадр снизу вверх (RGB у Media Foundation): начинаем с последней строки.
        if (frame.Stride < 0)
        {
            target->data[0] += (long)(frame.Height - 1) * target->linesize[0];
            target->linesize[0] = -target->linesize[0];
        }
    }
}
