using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using NtStreamer.Core.Models.Devices;
using SharpGen.Runtime;
using Vortice.MediaFoundation;

namespace NtStreamer.Devices.MediaFoundation;

/// <summary>
/// Открытое устройство MF: источник и синхронный SourceReader на одном потоке.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class MfReader : IDisposable
{
    private readonly CaptureDeviceInfo _device;
    private readonly IMFActivateCollection _collection;
    private readonly IMFActivate _activate;
    private readonly IMFMediaSource _source;
    private readonly SourceReaderIndex _stream;

    private MfReader(CaptureDeviceInfo device, IMFActivateCollection collection, IMFActivate activate,
        IMFMediaSource source, IMFSourceReader reader, SourceReaderIndex stream)
    {
        _device = device;
        _collection = collection;
        _activate = activate;
        _source = source;
        _stream = stream;
        Reader = reader;
    }

    public IMFSourceReader Reader { get; }

    /// <summary> Открыть устройство; null - его уже нет в системе </summary>
    public static MfReader? TryOpen(CaptureDeviceInfo device)
    {
        bool video = device.Type == CaptureDeviceType.Video;
        var collection = video ? MediaFactory.MFEnumVideoDeviceSources() : MediaFactory.MFEnumAudioDeviceSources();
        IMFActivate? activate = null;
        IMFMediaSource? source = null;
        try
        {
            var key = SystemPathKey(device.Type);
            activate = collection.FirstOrDefault(a =>
                string.Equals(TryGetString(a, key), device.SystemPath, StringComparison.OrdinalIgnoreCase));
            if (activate is null)
            {
                collection.Dispose();
                return null;
            }

            var stream = video ? SourceReaderIndex.FirstVideoStream : SourceReaderIndex.FirstAudioStream;
            source = activate.ActivateObject<IMFMediaSource>();
            var reader = MediaFactory.MFCreateSourceReaderFromMediaSource(source, null!);
            reader.SetStreamSelection(SourceReaderIndex.AllStreams, false);
            reader.SetStreamSelection(stream, true);
            return new MfReader(device, collection, activate, source, reader, stream);
        }
        catch
        {
            Shutdown(source, activate);
            collection.Dispose();
            throw;
        }
    }

    /// <exception cref="CaptureDeviceBusyException">Устройства уже нет в системе</exception>
    public static MfReader Open(CaptureDeviceInfo device) =>
        TryOpen(device) ?? throw new CaptureDeviceBusyException($"Устройство '{device.Name}' отключено.");

    public static Guid SystemPathKey(CaptureDeviceType type) => type == CaptureDeviceType.Video
        ? CaptureDeviceAttributeKeys.SourceTypeVidcapSymbolicLink
        : CaptureDeviceAttributeKeys.SourceTypeAudcapEndpointId;

    public IMFMediaType CurrentType() => Reader.GetCurrentMediaType(_stream);

    /// <summary>
    /// Следующий сэмпл потока; пропускает пустые чтения (stream tick, смена типа).
    /// </summary>
    public IMFSample Read(CancellationToken cancellationToken, out long timestamp)
    {
        // ReadSample блокирующий и токен не слушает: при отмене гасим источник, и чтение прерывается.
        using var registration = cancellationToken.Register(() => Release(_source.Shutdown));
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var sample = Reader.ReadSample(_stream, SourceReaderControlFlag.None, out _, out SourceReaderFlag flags, out timestamp);
                if ((flags & (SourceReaderFlag.Error | SourceReaderFlag.EndOfStream)) != 0)
                {
                    sample?.Dispose();
                    throw new CaptureDeviceBusyException($"Устройство '{_device.Name}' прервало поток.");
                }

                if (sample is not null)
                {
                    return sample;
                }
            }
        }
        catch (SharpGenException ex) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("Чтение с устройства отменено.", ex, cancellationToken);
        }
        catch (SharpGenException ex)
        {
            throw new CaptureDeviceBusyException($"Устройство '{_device.Name}' прервало поток.", ex);
        }
    }

    /// <summary> Копия содержимого сэмпла </summary>
    public static byte[] CopyData(IMFSample sample)
    {
        using var buffer = sample.ConvertToContiguousBuffer();
        buffer.Lock(out IntPtr data, out _, out int length);
        try
        {
            var bytes = new byte[length];
            Marshal.Copy(data, bytes, 0, length);
            return bytes;
        }
        finally
        {
            buffer.Unlock();
        }
    }

    public IEnumerable<IMFMediaType> NativeTypes()
    {
        for (int i = 0; ; i++)
        {
            IMFMediaType type;
            try
            {
                type = Reader.GetNativeMediaType(_stream, i);
            }
            catch (SharpGenException ex) when (ex.HResult == ResultCode.NoMoreTypes.Code
                                               || ex.HResult == ResultCode.Invalidstreamnumber.Code)
            {
                yield break;
            }

            yield return type;
        }
    }

    /// <summary> Сделать текущим первый нативный тип, подходящий под <paramref name="match"/> </summary>
    public bool TrySelect(Func<IMFMediaType, bool> match)
    {
        foreach (var type in NativeTypes())
        {
            using (type)
            {
                if (match(type))
                {
                    Reader.SetCurrentMediaType(_stream, type);
                    return true;
                }
            }
        }

        return false;
    }

    public void Dispose()
    {
        // Source reader при освобождении сам гасит источник; повторное завершение вернёт MF_E_SHUTDOWN.
        Reader.Dispose();
        Shutdown(_source, _activate);
        _collection.Dispose();
    }

    private static void Shutdown(IMFMediaSource? source, IMFActivate? activate)
    {
        if (source is not null)
        {
            Release(source.Shutdown);
            source.Dispose();
        }

        if (activate is not null)
        {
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
}
