using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models.Devices;
using NtStreamer.Core.Models;
using SharpGen.Runtime;
using Vortice.MediaFoundation;

namespace NtStreamer.Devices.MediaFoundation;

/// <summary>
/// Камеры и микрофоны Windows через Media Foundation.
/// </summary>
/// <remarks>
/// Все вызовы MF блокирующие и уходят в пул потоков: его потоки - MTA, как MF и требует.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class MediaFoundationDeviceBackend : ICaptureDeviceBackend
{
    // HRESULT_FROM_WIN32 для «устройство занято/доступ запрещён».
    private const int EAccessDenied = unchecked((int)0x80070005);
    private const int ESharingViolation = unchecked((int)0x80070020);
    private const int EBusy = unchecked((int)0x800700AA);

    /// <summary> Первые кадры после открытия тёмные: автоэкспозиция ещё не сошлась </summary>
    private const int WarmupFrames = 5;

    private readonly MediaFoundationRuntime _runtime;
    private readonly ILogger<MediaFoundationDeviceBackend> _logger;

    public MediaFoundationDeviceBackend(MediaFoundationRuntime runtime, ILogger<MediaFoundationDeviceBackend> logger)
    {
        _runtime = runtime;
        _logger = logger;
    }

    public CaptureBackend Backend => CaptureBackend.MediaFoundation;

    public Task<IReadOnlyList<CaptureDeviceInfo>> EnumerateAsync(CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<CaptureDeviceInfo>>(() =>
        {
            _runtime.EnsureStarted();
            var result = new List<CaptureDeviceInfo>();
            result.AddRange(Enumerate(CaptureDeviceType.Video));
            result.AddRange(Enumerate(CaptureDeviceType.Audio));
            return result;
        }, cancellationToken);
    }

    public Task<CaptureDeviceDetails> GetDetailsAsync(CaptureDeviceInfo device, CancellationToken cancellationToken)
    {
        return Run(device, () =>
        {
            using var reader = MfReader.TryOpen(device);
            if (reader is null)
            {
                // Устройство пропало между перечислением и запросом режимов.
                return new CaptureDeviceDetails(device, [], []);
            }

            return device.Type == CaptureDeviceType.Video
                ? new CaptureDeviceDetails(device, CapabilityGrouping.GroupVideo(ReadVideoModes(reader)), [])
                : new CaptureDeviceDetails(device, [], CapabilityGrouping.GroupAudio(ReadAudioModes(reader)));
        }, cancellationToken);
    }

    public Task<CapturedFrame> CaptureFrameAsync(CaptureDeviceInfo device, VideoModeRequest mode, CancellationToken cancellationToken)
    {
        return Run(device, () =>
        {
            using var reader = MfReader.Open(device);
            SelectSnapshotMode(reader, device, mode);
            for (int i = 0; i < WarmupFrames; i++)
            {
                reader.Read(cancellationToken, out _).Dispose();
            }

            return ReadVideoFrame(reader, device, cancellationToken);
        }, cancellationToken);
    }

    public Task<IVideoCaptureSession> OpenVideoAsync(CaptureDeviceInfo device, VideoModeRequest mode, Action onClose,
        CancellationToken cancellationToken)
    {
        return Run<IVideoCaptureSession>(device, () =>
        {
            var reader = MfReader.Open(device);
            try
            {
                var native = ReadVideoModes(reader);
                int picked = CapabilityGrouping.PickStreamMode(native, mode);
                var target = picked >= 0 ? native[picked] : default;
                if (picked < 0 || !reader.TrySelect(t => TryReadVideoMode(t, out var m) && m == target))
                {
                    throw new CaptureModeNotSupportedException($"У устройства '{device.Name}' нет режима {mode}.");
                }

                return new VideoSession(reader, device, target, onClose);
            }
            catch
            {
                reader.Dispose();
                throw;
            }
        }, cancellationToken);
    }

    public Task<IAudioCaptureSession> OpenAudioAsync(CaptureDeviceInfo device, AudioCapability mode, Action onClose,
        CancellationToken cancellationToken)
    {
        return Run<IAudioCaptureSession>(device, () =>
        {
            var reader = MfReader.Open(device);
            try
            {
                if (!reader.TrySelect(t => TryReadAudioMode(t, out var m) && m == mode))
                {
                    throw new CaptureModeNotSupportedException(
                        $"У устройства '{device.Name}' нет режима {mode.SampleRate} Гц, {mode.Channels} кан., {mode.Codec}.");
                }

                return new AudioSession(reader, mode, onClose);
            }
            catch
            {
                reader.Dispose();
                throw;
            }
        }, cancellationToken);
    }

    private Task<T> Run<T>(CaptureDeviceInfo device, Func<T> action, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            _runtime.EnsureStarted();
            try
            {
                return action();
            }
            catch (SharpGenException ex) when (IsBusy(ex.HResult))
            {
                throw new CaptureDeviceBusyException(
                    $"Устройство '{device.Name}' занято другим приложением или доступ к нему запрещён.", ex);
            }
        }, cancellationToken);
    }

    /// <summary>
    /// Без параметров сохраняем текущий режим, если он подходит для JPEG:
    /// при общем доступе к камере смена режима может быть недоступна.
    /// </summary>
    private static void SelectSnapshotMode(MfReader reader, CaptureDeviceInfo device, VideoModeRequest mode)
    {
        if (mode.IsAuto)
        {
            using var current = reader.CurrentType();
            if (TryReadVideoMode(current, out var videoMode) && CapabilityGrouping.SupportsSnapshot(videoMode))
            {
                return;
            }
        }

        var native = ReadVideoModes(reader);
        int picked = CapabilityGrouping.PickMode(native, mode);
        if (picked < 0)
        {
            throw new CaptureModeNotSupportedException($"У устройства '{device.Name}' нет режима {mode}.");
        }

        var target = native[picked];
        reader.TrySelect(t => TryReadVideoMode(t, out var m) && m == target);
    }

    private static CapturedFrame ReadVideoFrame(MfReader reader, CaptureDeviceInfo device, CancellationToken cancellationToken)
    {
        using var sample = reader.Read(cancellationToken, out long timestamp);

        // Тип читаем на каждом кадре: драйвер может сменить stride.
        using var type = reader.CurrentType();
        if (!TryReadVideoMode(type, out var current))
        {
            throw new CaptureModeNotSupportedException($"Устройство '{device.Name}' отдало кадр без размера или формата.");
        }

        int stride = type.GetUInt32(MediaTypeAttributeKeys.DefaultStride, out uint s).Success ? unchecked((int)s) : 0;
        bool isKey = current.Format.Kind == VideoFormatKind.Raw || current.Format.Codec == CodecType.MJPEG
            || (sample.GetUInt32(SampleAttributeKeys.CleanPoint, out uint clean).Success && clean != 0);

        return new CapturedFrame(current.Width, current.Height, current.Format, stride, MfReader.CopyData(sample),
            TimeSpan.FromTicks(timestamp), isKey);
    }

    private static bool TryReadVideoMode(IMFMediaType type, out VideoMode mode)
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

    private static bool TryReadAudioMode(IMFMediaType type, out AudioCapability mode)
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

    private List<CaptureDeviceInfo> Enumerate(CaptureDeviceType type)
    {
        var devices = new List<CaptureDeviceInfo>();
        using var collection = type == CaptureDeviceType.Video
            ? MediaFactory.MFEnumVideoDeviceSources()
            : MediaFactory.MFEnumAudioDeviceSources();

        foreach (var activate in collection)
        {
            try
            {
                string name = activate.GetString(CaptureDeviceAttributeKeys.FriendlyName);
                string path = activate.GetString(MfReader.SystemPathKey(type));
                devices.Add(new CaptureDeviceInfo(DeviceIds.Create(type, path), name, type, Backend, path));
            }
            catch (SharpGenException ex)
            {
                _logger.LogWarning(ex, "Skipping {Type} capture device without name or path", type);
            }
        }

        return devices;
    }

    private static List<VideoMode> ReadVideoModes(MfReader reader)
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

    private static List<AudioCapability> ReadAudioModes(MfReader reader)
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

    private static bool IsBusy(int hresult) =>
        hresult is EAccessDenied or ESharingViolation or EBusy
        || hresult == ResultCode.HwMftFailedStartStreaming.Code
        || hresult == ResultCode.VideoRecordingDeviceInvalidated.Code
        || hresult == ResultCode.VideoRecordingDevicePreempted.Code
        || hresult == ResultCode.AudioRecordingDeviceInvalidated.Code;

    private sealed class VideoSession(MfReader reader, CaptureDeviceInfo device, VideoMode mode, Action onClose)
        : IVideoCaptureSession
    {
        public int Width => mode.Width;
        public int Height => mode.Height;
        public Core.Models.Devices.VideoFormat Format => mode.Format;
        public FrameRate FrameRate => mode.FrameRate;

        public CapturedFrame Read(CancellationToken cancellationToken) => ReadVideoFrame(reader, device, cancellationToken);

        public void Dispose()
        {
            reader.Dispose();
            onClose();
        }
    }

    private sealed class AudioSession(MfReader reader, AudioCapability mode, Action onClose) : IAudioCaptureSession
    {
        public AudioCapability Mode => mode;

        public CapturedAudio Read(CancellationToken cancellationToken)
        {
            using var sample = reader.Read(cancellationToken, out long timestamp);
            return new CapturedAudio(mode, MfReader.CopyData(sample), TimeSpan.FromTicks(timestamp));
        }

        public void Dispose()
        {
            reader.Dispose();
            onClose();
        }
    }
}
