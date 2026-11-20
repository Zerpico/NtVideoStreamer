using System.Text;

namespace NtStreamer.Codec.Muxer.Fmp4;

public static class Tx3gTrack
{
    public static readonly byte[] EmptySample = { 0, 0 };
    public static byte[] Frame(byte[] utf8Text)
    {
        if (utf8Text.Length == 0) return EmptySample;
        var length = Math.Min(utf8Text.Length, ushort.MaxValue);
        while (length > 0 && length < utf8Text.Length && (utf8Text[length] & 0xc0) == 0x80) length--;
        var result = new byte[length + 2];
        result[0] = (byte)(length >> 8);
        result[1] = (byte)length;
        utf8Text.AsSpan(0, length).CopyTo(result.AsSpan(2));
        return result;
    }
    public static byte[] Frame(string text) => string.IsNullOrEmpty(text) ? EmptySample : Frame(Encoding.UTF8.GetBytes(text));
}
