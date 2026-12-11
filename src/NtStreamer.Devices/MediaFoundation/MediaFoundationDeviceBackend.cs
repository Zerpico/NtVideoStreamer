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
internal sealed class MediaFoundationDeviceBackend : IVideoCaptureBackend, IAudioCaptureBackend
{
    // HRESULT_FROM_WIN32 для «устройство занято/доступ запрещён».
    private const int EAccessDenied = unchecked((int)0x80070005);
    private const int ESharingViolation = unchecked((int)0x80070020);
    private const int EBusy = unchecked((int)0x800700AA);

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
            result.AddRange(MfDeviceCatalog.Enumerate(CaptureDeviceType.Video, _logger));
            result.AddRange(MfDeviceCatalog.Enumerate(CaptureDeviceType.Audio, _logger));
            return result;
        }, cancellationToken);
    }

    public Task<CaptureDeviceDetails> GetDetailsAsync(CaptureDeviceInfo device, CancellationToken cancellationToken)
    {
        return Run(device, () => MfDeviceCatalog.GetDetails(device), cancellationToken);
    }

    public Task<IVideoCaptureSession> OpenVideoAsync(CaptureDeviceInfo device, VideoModeRequest mode, VideoCapturePurpose purpose,
        CancellationToken cancellationToken)
    {
        return Run<IVideoCaptureSession>(device, () =>
        {
            var reader = MfReader.Open(device);
            try
            {
                if (purpose == VideoCapturePurpose.Snapshot && mode.IsAuto)
                {
                    using var current = reader.CurrentType();
                    if (MfMediaTypes.TryReadVideoMode(current, out var currentMode) && CapabilityGrouping.SupportsSnapshot(currentMode))
                        return new MfVideoSession(reader, device, currentMode);
                }

                var native = MfMediaTypes.ReadVideoModes(reader);
                int picked = purpose == VideoCapturePurpose.Snapshot
                    ? CapabilityGrouping.PickMode(native, mode) : CapabilityGrouping.PickStreamMode(native, mode);
                var target = picked >= 0 ? native[picked] : default;
                if (picked < 0 || !reader.TrySelect(t => MfMediaTypes.TryReadVideoMode(t, out var m) && m == target))
                {
                    throw new CaptureModeNotSupportedException($"У устройства '{device.Name}' нет режима {mode}.");
                }

                return new MfVideoSession(reader, device, target);
            }
            catch
            {
                reader.Dispose();
                throw;
            }
        }, cancellationToken);
    }

    public Task<IAudioCaptureSession> OpenAudioAsync(CaptureDeviceInfo device, AudioCapability mode,
        CancellationToken cancellationToken)
    {
        return Run<IAudioCaptureSession>(device, () =>
        {
            var reader = MfReader.Open(device);
            try
            {
                if (!reader.TrySelect(t => MfMediaTypes.TryReadAudioMode(t, out var m) && m == mode))
                {
                    throw new CaptureModeNotSupportedException(
                        $"У устройства '{device.Name}' нет режима {mode.SampleRate} Гц, {mode.Channels} кан., {mode.Codec}.");
                }

                return new MfAudioSession(reader, mode);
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
                    $"Устройство '{device.Name}' занято другим приложением.", ex);
            }
            catch (SharpGenException ex) when (ex.HResult == EAccessDenied)
            {
                throw new UnauthorizedAccessException($"Доступ к устройству '{device.Name}' запрещён.", ex);
            }
        }, cancellationToken);
    }

    private static bool IsBusy(int hresult) =>
        hresult is ESharingViolation or EBusy
        || hresult == ResultCode.VideoRecordingDevicePreempted.Code;
}
