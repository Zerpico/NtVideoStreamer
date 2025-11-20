public class VideoCaptureSession : IDisposable
{
    private IMFSourceReader _sourceReader;
    private VideoCaptureCallback _callback;
    private bool _isRunning;

    public event Action<Bitmap> OnFrameReceived
    {
        add => _callback.OnFrameReceived += value;
        remove => _callback.OnFrameReceived -= value;
    }

    public event Action<byte[], int, int, int> OnRawFrameReceived
    {
        add => _callback.OnRawFrameReceived += value;
        remove => _callback.OnRawFrameReceived -= value;
    }

    public bool StartCapture(string deviceName = null, string symbolicLink = null,
        int width = 640, int height = 480, int fps = 30, Guid pixelFormat = default)
    {
        if (_isRunning) return false;

        MF.Startup();

        var videoSources = MF.EnumVideoDeviceSources();
        IMFActivate selectedActivate = null;

        foreach (var dev in videoSources)
        {
            dev.GetAllocatedString(MFAttributesClsid.MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME, out var name);
            dev.GetAllocatedString(MFAttributesClsid.MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK, out var symLink);

            if ((deviceName != null && name == deviceName) ||
                (symbolicLink != null && symLink == symbolicLink))
            {
                selectedActivate = dev;
                break;
            }

            Marshal.ReleaseComObject(dev);
        }

        if (selectedActivate == null)
            throw new ArgumentException("Устройство не найдено.");

        // Создаём callback
        _callback = new VideoCaptureCallback();

        var attrs = new MFAttributes();
        attrs.SetUnknown(MFAttributesClsid.MF_SOURCE_READER_MEDIASOURCE, selectedActivate);
        attrs.SetUINT32(MFAttributesClsid.MF_READWRITE_ENABLE_HARDWARE_TRANSFORMS, 1);
        attrs.SetUINT32(MFAttributesClsid.MF_SOURCE_READER_ASYNC_CALLBACK, 1);

        MF.CreateSourceReaderFromAttributes(attrs, _callback, out _sourceReader);

        int streamIndex = (int)MFSourceReader.MF_SOURCE_READER_FIRST_VIDEO_STREAM;

        // Находим подходящий формат
        IMFMediaType foundType = null;
        for (int i = 0; ; i++)
        {
            if (_sourceReader.GetNativeMediaType(streamIndex, i, out IMFMediaType type) != 0)
                break;

            type.GetGUID(MFAttributesClsid.MF_MT_SUBTYPE, out Guid subtype);
            MFExtern.MFGetAttributeSize(type, MFAttributesClsid.MF_MT_FRAME_SIZE, out int w, out int h);
            MFExtern.MFGetAttributeRatio(type, MFAttributesClsid.MF_MT_FRAME_RATE, out int fpsNum, out int fpsDen);
            int currentFps = fpsDen > 0 ? fpsNum / fpsDen : 30;

            if (w == width && h == height && currentFps == fps &&
                (pixelFormat == default || subtype == pixelFormat))
            {
                foundType = type;
                break;
            }

            Marshal.ReleaseComObject(type);
        }

        if (foundType == null)
            throw new InvalidOperationException("Запрошенный формат не поддерживается.");

        _sourceReader.SetCurrentMediaType(streamIndex, IntPtr.Zero, foundType);
        _sourceReader.SetStreamSelection(streamIndex, true);

        _isRunning = true;
        _sourceReader.ReadSample(streamIndex, 0, null, null, null, null);

        return true;
    }

    public void Stop()
    {
        if (!_isRunning) return;

        _isRunning = false;
        _sourceReader?.Shutdown();
        _sourceReader?.Dispose();
        _sourceReader = null;
    }

    public void Dispose()
    {
        Stop();
        _callback = null;
        MF.Shutdown();
    }
}
