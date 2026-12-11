using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using NtStreamer.Core.Models.Devices;
using SharpGen.Runtime;
using Vortice.MediaFoundation;

namespace NtStreamer.Devices.MediaFoundation;

/// <summary>
/// Открытое устройство MF: источник и асинхронный SourceReader. Кадры читает один поток.
/// </summary>
/// <remarks>
/// Синхронный ReadSample у молчащей камеры не прерывается ни Flush, ни Shutdown источника,
/// поэтому чтение асинхронное: ждём колбэк MF и при этом слушаем отмену.
/// </remarks>
[SupportedOSPlatform("windows")]
internal sealed class MfReader : IDisposable
{
    /// <summary> Сколько Dispose ждёт, пока MF отменит висящее чтение </summary>
    private static readonly TimeSpan FlushTimeout = TimeSpan.FromSeconds(2);

    private readonly CaptureDeviceInfo _device;
    private readonly IMFActivateCollection _collection;
    private readonly IMFActivate _activate;
    private readonly IMFMediaSource _source;
    private readonly ReadCallback _callback;
    private readonly SourceReaderIndex _stream;
    private int _disposed;

    private MfReader(CaptureDeviceInfo device, IMFActivateCollection collection, IMFActivate activate,
        IMFMediaSource source, IMFSourceReader reader, ReadCallback callback, SourceReaderIndex stream)
    {
        _device = device;
        _collection = collection;
        _activate = activate;
        _source = source;
        _callback = callback;
        _stream = stream;
        Reader = reader;
    }

    public IMFSourceReader Reader { get; }

    /// <summary> Открыть устройство; null - его уже нет в системе </summary>
    public static MfReader? TryOpen(CaptureDeviceInfo device)
    {
        // Свой счётчик MFStartup: MF не гаснет, пока открыт хоть один reader.
        MediaFactory.MFStartup().CheckError();

        bool video = device.Type == CaptureDeviceType.Video;
        var callback = new ReadCallback();
        IMFActivateCollection? collection = null;
        IMFActivate? activate = null;
        IMFMediaSource? source = null;
        IMFSourceReader? reader = null;
        MfReader? opened = null;
        try
        {
            collection = video ? MediaFactory.MFEnumVideoDeviceSources() : MediaFactory.MFEnumAudioDeviceSources();
            var key = SystemPathKey(device.Type);
            activate = collection.FirstOrDefault(a =>
                string.Equals(TryGetString(a, key), device.SystemPath, StringComparison.OrdinalIgnoreCase));
            if (activate is null)
            {
                return null;
            }

            var stream = video ? SourceReaderIndex.FirstVideoStream : SourceReaderIndex.FirstAudioStream;
            source = activate.ActivateObject<IMFMediaSource>();
            using (var attributes = MediaFactory.MFCreateAttributes(1))
            {
                attributes.Set(SourceReaderAttributeKeys.AsyncCallback, callback).CheckError();
                reader = MediaFactory.MFCreateSourceReaderFromMediaSource(source, attributes);
            }

            reader.SetStreamSelection(SourceReaderIndex.AllStreams, false);
            reader.SetStreamSelection(stream, true);
            opened = new MfReader(device, collection, activate, source, reader, callback, stream);
            return opened;
        }
        finally
        {
            if (opened is null)
            {
                Close(reader, source, activate, collection, callback);
            }
        }
    }

    /// <exception cref="CaptureDeviceNotFoundException">Устройства уже нет в системе</exception>
    public static MfReader Open(CaptureDeviceInfo device) =>
        TryOpen(device) ?? throw new CaptureDeviceNotFoundException($"Устройство '{device.Name}' отключено.");

    public static Guid SystemPathKey(CaptureDeviceType type) => type == CaptureDeviceType.Video
        ? CaptureDeviceAttributeKeys.SourceTypeVidcapSymbolicLink
        : CaptureDeviceAttributeKeys.SourceTypeAudcapEndpointId;

    public IMFMediaType CurrentType() => Reader.GetCurrentMediaType(_stream);

    /// <summary>
    /// Следующий сэмпл потока; пропускает пустые чтения (stream tick, смена типа).
    /// После отмены reader остаётся только закрыть: запрос к MF уже отправлен.
    /// </summary>
    public IMFSample Read(CancellationToken cancellationToken, out long timestamp)
    {
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = ReadNext(cancellationToken);
                if (result.Status.Failure)
                {
                    result.Sample?.Dispose();
                    result.Status.CheckError();
                }

                if ((result.Flags & (SourceReaderFlag.Error | SourceReaderFlag.EndOfStream)) != 0)
                {
                    result.Sample?.Dispose();
                    cancellationToken.ThrowIfCancellationRequested();
                    throw new CaptureStreamException($"MF ReadSample '{_device.Name}': {result.Flags}.");
                }

                if (result.Sample is not null)
                {
                    timestamp = result.Timestamp;
                    return result.Sample;
                }
            }
        }
        catch (SharpGenException ex)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new CaptureStreamException($"MF ReadSample '{_device.Name}': HRESULT 0x{ex.HResult:X8}.", ex);
        }
    }

    private ReadResult ReadNext(CancellationToken cancellationToken)
    {
        // Ожидание ставим до запроса: MF может ответить раньше, чем ReadSample вернётся.
        var pending = _callback.Expect();
        RequestSample();
        try
        {
            return pending.WaitAsync(cancellationToken).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // Запрос остался в MF: если сэмпл всё же придёт, освобождаем его здесь.
            pending.ContinueWith(static t => t.Result.Sample?.Dispose(), CancellationToken.None,
                TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
            throw;
        }
    }

    /// <summary>
    /// ReadSample в асинхронном режиме: MF требует null во всех out-параметрах, а обёртка Vortice их передаёт.
    /// </summary>
    private unsafe void RequestSample()
    {
        nint reader = Reader.NativePointer;
        var readSample = (delegate* unmanaged[Stdcall]<nint, int, int, void*, void*, void*, void*, int>)(*(void***)reader)[9];
        new Result(readSample(reader, (int)_stream, 0, null, null, null, null)).CheckError();
        GC.KeepAlive(Reader);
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
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        // Висящий запрос чтения снимаем до освобождения reader. Асинхронный Flush завершается колбэком OnFlush.
        try
        {
            Reader.Flush(_stream);
            _callback.Flushed.Wait(FlushTimeout);
        }
        catch (SharpGenException)
        {
        }

        // Source reader при освобождении сам гасит источник и отпускает колбэк;
        // повторное завершение источника вернёт MF_E_SHUTDOWN.
        Close(Reader, _source, _activate, _collection, _callback);
    }

    private static void Close(IMFSourceReader? reader, IMFMediaSource? source, IMFActivate? activate,
        IMFActivateCollection? collection, ReadCallback callback)
    {
        List<Exception>? failures = null;
        if (reader is not null) Clean(reader.Dispose);
        if (source is not null)
        {
            Clean(() => Release(source.Shutdown));
            Clean(source.Dispose);
        }
        if (activate is not null) Clean(() => Release(() => activate.ShutdownObject().CheckError()));
        if (collection is not null) Clean(collection.Dispose);
        Clean(callback.Dispose);
        Clean(() => MediaFactory.MFShutdown().CheckError());
        if (failures is not null) throw new AggregateException("MF reader cleanup failed", failures);

        void Clean(Action release)
        {
            try { release(); }
            catch (Exception ex) { (failures ??= []).Add(ex); }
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

    private readonly record struct ReadResult(Result Status, SourceReaderFlag Flags, long Timestamp, IMFSample? Sample);

    /// <summary> Колбэк асинхронного reader: MF вызывает его со своих рабочих потоков </summary>
    private sealed class ReadCallback : IMFSourceReaderCallbackBase
    {
        private TaskCompletionSource<ReadResult>? _pending;

        public ManualResetEventSlim Flushed { get; } = new();

        public Task<ReadResult> Expect()
        {
            var pending = new TaskCompletionSource<ReadResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            Volatile.Write(ref _pending, pending);
            return pending.Task;
        }

        public override void OnReadSample(Result hrStatus, SourceReaderIndex streamIndex, SourceReaderFlag streamFlags,
            long llTimestamp, IMFSample sample)
        {
            // Ссылку на сэмпл MF держит только на время вызова - берём свою.
            sample?.AddRef();
            var waiter = Interlocked.Exchange(ref _pending, null);
            if (waiter is null || !waiter.TrySetResult(new ReadResult(hrStatus, streamFlags, llTimestamp, sample)))
            {
                sample?.Dispose();
            }
        }

        public override void OnFlush(SourceReaderIndex streamIndex)
        {
            // Flush снимает висящий запрос молча, без OnReadSample.
            Interlocked.Exchange(ref _pending, null)?.TrySetCanceled();
            Flushed.Set();
        }
    }
}
