using System.Runtime.InteropServices;
using System.Text;
using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Demuxer.FFmpegUtils;

/// <summary>Методы конвертации строк.</summary>
internal static class StringConverter
{
    /// <summary>Создаёт string из указателя на unmanaged UTF-8 строку.</summary>
    /// <param name="pointer">Указатель на unmanaged-строку.</param>
    /// <returns>Сконвертированная строка.</returns>
    public static string Utf8ToString(this IntPtr pointer)
    {
        var length = 0;

        while (Marshal.ReadByte(pointer, length) != 0)
        {
            ++length;
        }

        var buffer = new byte[length];
        Marshal.Copy(pointer, buffer, 0, length);

        return Encoding.UTF8.GetString(buffer);
    }

    /// <summary>Возвращает сообщение FFmpeg по коду ошибки.</summary>
    /// <param name="errorCode">Код ошибки.</param>
    /// <returns>Декодированное сообщение.</returns>
    public static unsafe string DecodeMessage(int errorCode)
    {
        const int bufferSize = 1024;
        var buffer = stackalloc byte[bufferSize];
        ffmpeg.av_strerror(errorCode, buffer, bufferSize);

        var message = new IntPtr(buffer).Utf8ToString();
        return message;
    }
}