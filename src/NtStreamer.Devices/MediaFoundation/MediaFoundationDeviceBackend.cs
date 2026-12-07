using System.Runtime.InteropServices;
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
        return Task.Run(() =>
        {
            _runtime.EnsureStarted();
            try
            {
                return ReadDetails(device);
            }
            catch (SharpGenException ex) when (IsBusy(ex.HResult))
            {
                throw new CaptureDeviceBusyException(
                    $"Устройство '{device.Name}' занято другим приложением или доступ к нему запрещён.", ex);
            }
        }, cancellationToken);
    }

    public Task<CapturedFrame> CaptureFrameAsync(CaptureDeviceInfo device, VideoModeRequest mode, CancellationToken cancellationToken)
    {
        if (device.Type != CaptureDeviceType.Video)
        {
            throw new CaptureModeNotSupportedException($"Снимок доступен только для видеоустройств, '{device.Name}' - аудио.");
        }

        return Task.Run(() =>
        {
            _runtime.EnsureStarted();
            try
            {
                return CaptureFrame(device, mode, cancellationToken);
            }
            catch (SharpGenException ex) when (cancellationToken.IsCancellationRequested)
            {
                // Отмена гасит источник, и ReadSample выходит с ошибкой MF.
                throw new OperationCanceledException("Захват кадра отменён.", ex, cancellationToken);
            }
            catch (SharpGenException ex) when (IsBusy(ex.HResult))
            {
                throw new CaptureDeviceBusyException(
                    $"Устройство '{device.Name}' занято другим приложением или доступ к нему запрещён.", ex);
            }
        }, cancellationToken);
    }

    private CapturedFrame CaptureFrame(CaptureDeviceInfo device, VideoModeRequest mode, CancellationToken cancellationToken)
    {
        using var collection = MediaFactory.MFEnumVideoDeviceSources();
        var key = SystemPathKey(device.Type);
        var activate = collection.FirstOrDefault(a =>
            string.Equals(TryGetString(a, key), device.SystemPath, StringComparison.OrdinalIgnoreCase));
        if (activate is null)
        {
            throw new CaptureDeviceBusyException($"Устройство '{device.Name}' отключено.");
        }

        var source = activate.ActivateObject<IMFMediaSource>();
        try
        {
            // ReadSample блокирующий и токен не слушает: при отмене гасим источник, и чтение прерывается.
            using var cancelRegistration = cancellationToken.Register(() => Release(source.Shutdown));
            cancellationToken.ThrowIfCancellationRequested();

            using var reader = MediaFactory.MFCreateSourceReaderFromMediaSource(source, null!);
            reader.SetStreamSelection(SourceReaderIndex.AllStreams, false);
            reader.SetStreamSelection(SourceReaderIndex.FirstVideoStream, true);
            SelectMode(reader, device, mode);

            return ReadFrame(reader, device, cancellationToken);
        }
        finally
        {
            Release(source.Shutdown);
            source.Dispose();
            Release(() => activate.ShutdownObject().CheckError());
        }
    }

    /// <summary>
    /// Без параметров сохраняем текущий режим, если он подходит для JPEG:
    /// при общем доступе к камере смена режима может быть недоступна.
    /// </summary>
    private static void SelectMode(IMFSourceReader reader, CaptureDeviceInfo device, VideoModeRequest mode)
    {
        if (mode.IsAuto)
        {
            using var current = reader.GetCurrentMediaType(SourceReaderIndex.FirstVideoStream);
            if (TryReadVideoMode(current, out var videoMode) && CapabilityGrouping.SupportsSnapshot(videoMode))
            {
                return;
            }
        }

        var native = new List<VideoMode>();
        var indices = new List<int>();
        int index = 0;
        foreach (var type in NativeTypes(reader, SourceReaderIndex.FirstVideoStream))
        {
            using (type)
            {
                if (TryReadVideoMode(type, out var videoMode))
                {
                    native.Add(videoMode);
                    indices.Add(index);
                }
            }

            index++;
        }

        int picked = CapabilityGrouping.PickMode(native, mode);
        if (picked < 0)
        {
            throw new CaptureModeNotSupportedException(
                $"У устройства '{device.Name}' нет режима {mode.Width?.ToString() ?? "*"}x{mode.Height?.ToString() ?? "*"} {mode.Format?.ToString() ?? "*"}.");
        }

        using var chosen = reader.GetNativeMediaType(SourceReaderIndex.FirstVideoStream, indices[picked]);
        reader.SetCurrentMediaType(SourceReaderIndex.FirstVideoStream, chosen);
    }

    private static CapturedFrame ReadFrame(IMFSourceReader reader, CaptureDeviceInfo device, CancellationToken cancellationToken)
    {
        int frames = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var sample = reader.ReadSample(SourceReaderIndex.FirstVideoStream, SourceReaderControlFlag.None,
                out _, out SourceReaderFlag flags, out _);

            if ((flags & (SourceReaderFlag.Error | SourceReaderFlag.EndOfStream)) != 0)
            {
                throw new CaptureDeviceBusyException($"Устройство '{device.Name}' прервало поток кадров.");
            }

            if (sample is null || (flags & SourceReaderFlag.StreamTick) != 0 || ++frames <= WarmupFrames)
            {
                continue;
            }

            using var type = reader.GetCurrentMediaType(SourceReaderIndex.FirstVideoStream);
            if (!TryReadVideoMode(type, out var videoMode))
            {
                throw new CaptureModeNotSupportedException($"Устройство '{device.Name}' отдало кадр без размера или формата.");
            }

            int stride = type.GetUInt32(MediaTypeAttributeKeys.DefaultStride, out uint s).Success ? unchecked((int)s) : 0;

            using var buffer = sample.ConvertToContiguousBuffer();
            buffer.Lock(out IntPtr data, out _, out int length);
            try
            {
                var bytes = new byte[length];
                Marshal.Copy(data, bytes, 0, length);
                return new CapturedFrame(videoMode.Width, videoMode.Height, videoMode.Format, stride, bytes);
            }
            finally
            {
                buffer.Unlock();
            }
        }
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
                string path = activate.GetString(SystemPathKey(type));
                devices.Add(new CaptureDeviceInfo(DeviceIds.Create(type, path), name, type, Backend, path));
            }
            catch (SharpGenException ex)
            {
                _logger.LogWarning(ex, "Skipping {Type} capture device without name or path", type);
            }
        }

        return devices;
    }

    private static CaptureDeviceDetails ReadDetails(CaptureDeviceInfo device)
    {
        using var collection = device.Type == CaptureDeviceType.Video
            ? MediaFactory.MFEnumVideoDeviceSources()
            : MediaFactory.MFEnumAudioDeviceSources();

        var key = SystemPathKey(device.Type);
        var activate = collection.FirstOrDefault(a =>
            string.Equals(TryGetString(a, key), device.SystemPath, StringComparison.OrdinalIgnoreCase));
        if (activate is null)
        {
            // Устройство пропало между перечислением и запросом режимов.
            return new CaptureDeviceDetails(device, [], []);
        }

        var source = activate.ActivateObject<IMFMediaSource>();
        try
        {
            using var reader = MediaFactory.MFCreateSourceReaderFromMediaSource(source, null!);
            return device.Type == CaptureDeviceType.Video
                ? new CaptureDeviceDetails(device, CapabilityGrouping.GroupVideo(ReadVideoModes(reader)), [])
                : new CaptureDeviceDetails(device, [], CapabilityGrouping.GroupAudio(ReadAudioModes(reader)));
        }
        finally
        {
            // Source reader при освобождении сам гасит источник; повторное завершение вернёт
            // MF_E_SHUTDOWN, а если reader не создался - источник нужно погасить здесь.
            Release(source.Shutdown);
            source.Dispose();
            Release(() => activate.ShutdownObject().CheckError());
        }
    }

    private static void Release(Action shutdown)
    {
        try
        {
            shutdown();
        }
        catch (SharpGenException ex) when (ex.HResult == ResultCode.Shutdown.Code)
        {
        }
    }

    private static IEnumerable<IMFMediaType> NativeTypes(IMFSourceReader reader, SourceReaderIndex stream)
    {
        for (int i = 0; ; i++)
        {
            IMFMediaType type;
            try
            {
                type = reader.GetNativeMediaType(stream, i);
            }
            catch (SharpGenException ex) when (ex.HResult == ResultCode.NoMoreTypes.Code
                                               || ex.HResult == ResultCode.Invalidstreamnumber.Code)
            {
                yield break;
            }

            yield return type;
        }
    }

    private static List<VideoMode> ReadVideoModes(IMFSourceReader reader)
    {
        var modes = new List<VideoMode>();
        foreach (var type in NativeTypes(reader, SourceReaderIndex.FirstVideoStream))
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

    private static List<AudioCapability> ReadAudioModes(IMFSourceReader reader)
    {
        var modes = new List<AudioCapability>();
        foreach (var type in NativeTypes(reader, SourceReaderIndex.FirstAudioStream))
        {
            using (type)
            {
                if (type.GetGUID(MediaTypeAttributeKeys.Subtype, out Guid subtype).Failure
                    || type.GetUInt32(MediaTypeAttributeKeys.AudioSamplesPerSecond, out uint rate).Failure
                    || type.GetUInt32(MediaTypeAttributeKeys.AudioNumChannels, out uint channels).Failure)
                {
                    continue;
                }

                uint bits = type.GetUInt32(MediaTypeAttributeKeys.AudioBitsPerSample, out uint b).Success ? b : 0;
                uint blockAlign = type.GetUInt32(MediaTypeAttributeKeys.AudioBlockAlignment, out uint a).Success ? a : 0;
                if (AudioCodec(subtype, bits, blockAlign, channels) is not { } codec
                    || !SampleRate.TryCreate(rate, out var sampleRate)
                    || channels == 0)
                {
                    continue;
                }

                modes.Add(new AudioCapability(sampleRate, (int)channels, codec));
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

    private static Guid SystemPathKey(CaptureDeviceType type) => type == CaptureDeviceType.Video
        ? CaptureDeviceAttributeKeys.SourceTypeVidcapSymbolicLink
        : CaptureDeviceAttributeKeys.SourceTypeAudcapEndpointId;

    private static string? TryGetString(IMFActivate activate, Guid key)
    {
        try
        {
            return activate.GetString(key);
        }
        catch (SharpGenException)
        {
            return null;
        }
    }

    private static bool IsBusy(int hresult) =>
        hresult is EAccessDenied or ESharingViolation or EBusy
        || hresult == ResultCode.HwMftFailedStartStreaming.Code
        || hresult == ResultCode.VideoRecordingDeviceInvalidated.Code
        || hresult == ResultCode.VideoRecordingDevicePreempted.Code
        || hresult == ResultCode.AudioRecordingDeviceInvalidated.Code;
}
