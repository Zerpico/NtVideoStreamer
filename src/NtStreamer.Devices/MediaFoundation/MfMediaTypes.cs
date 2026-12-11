using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Core.Models;
using SharpGen.Runtime;
using Vortice.MediaFoundation;

namespace NtStreamer.Devices.MediaFoundation;

[SupportedOSPlatform("windows")]
internal static class MfMediaTypes
{
    internal static bool TryReadVideoMode(IMFMediaType type, out VideoMode mode)
    {
        if (type.GetGUID(MediaTypeAttributeKeys.Subtype, out Guid subtype).Failure
            || MfVideoFormats.FromSubtype(subtype) is not { } format
            || MediaFactory.MFGetAttributeSize(type, MediaTypeAttributeKeys.FrameSize, out uint width, out uint height).Failure)
        {
            mode = default;
            return false;
        }

        var rate = MediaFactory.MFGetAttributeRatio(type, MediaTypeAttributeKeys.FrameRate, out uint num, out uint den).Success
            ? new FrameRate((int)num, (int)den)
            : default;
        mode = new VideoMode((int)width, (int)height, format, rate);
        return true;
    }

    internal static bool TryReadAudioMode(IMFMediaType type, out AudioCapability mode)
    {
        mode = null!;
        if (type.GetGUID(MediaTypeAttributeKeys.Subtype, out Guid subtype).Failure
            || type.GetUInt32(MediaTypeAttributeKeys.AudioSamplesPerSecond, out uint rate).Failure
            || type.GetUInt32(MediaTypeAttributeKeys.AudioNumChannels, out uint channels).Failure)
        {
            return false;
        }

        uint bits = type.GetUInt32(MediaTypeAttributeKeys.AudioBitsPerSample, out uint b).Success ? b : 0;
        uint blockAlign = type.GetUInt32(MediaTypeAttributeKeys.AudioBlockAlignment, out uint a).Success ? a : 0;
        if (AudioCodec(subtype, bits, blockAlign, channels) is not { } codec
            || !SampleRate.TryCreate(rate, out var sampleRate)
            || channels == 0)
        {
            return false;
        }

        mode = new AudioCapability(sampleRate, (int)channels, codec);
        return true;
    }

    internal static List<VideoMode> ReadVideoModes(MfReader reader)
    {
        var modes = new List<VideoMode>();
        foreach (var type in reader.NativeTypes())
        {
            using (type)
            {
                if (TryReadVideoMode(type, out var mode))
                {
                    modes.Add(mode);
                }
            }
        }

        return modes;
    }

    internal static List<AudioCapability> ReadAudioModes(MfReader reader)
    {
        var modes = new List<AudioCapability>();
        foreach (var type in reader.NativeTypes())
        {
            using (type)
            {
                if (TryReadAudioMode(type, out var mode))
                {
                    modes.Add(mode);
                }
            }
        }

        return modes;
    }

    /// <summary>Формат сэмплов MF как PCM-кодек; незнакомый - null, режим не поддерживаем.</summary>
    internal static CodecType? AudioCodec(Guid subtype, uint bits, uint blockAlign, uint channels)
    {
        if (subtype == AudioFormatGuids.Float)
        {
            return bits switch
            {
                32 => CodecType.PCM_F32LE,
                64 => CodecType.PCM_F64LE,
                _ => null,
            };
        }

        if (subtype != AudioFormatGuids.Pcm)
        {
            return null;
        }

        return bits switch
        {
            8 => CodecType.PCM_U8,
            16 => CodecType.PCM_S16LE,
            // 24 бита в 4-байтовом контейнере - это S32 с пустым младшим байтом.
            24 when channels > 0 && blockAlign == 4 * channels => CodecType.PCM_S32LE,
            24 => CodecType.PCM_S24LE,
            32 => CodecType.PCM_S32LE,
            _ => null,
        };
    }

}
