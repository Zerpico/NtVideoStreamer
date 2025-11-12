using System.Runtime.InteropServices;

namespace NtStreamer.Common;

// FrameBuffer.cs

public enum NalType : byte
{
    // H.264 NAL Unit Types
    H264_UNSPECIFIED = 0,
    H264_SLICE = 1,
    H264_DPA = 2,
    H264_DPB = 3,
    H264_DPC = 4,
    H264_IDR = 5,
    H264_SEI = 6,
    H264_SPS = 7,
    H264_PPS = 8,
    H264_AUD = 9,
    H264_END_SEQUENCE = 10,
    H264_END_STREAM = 11,
    H264_FILLER_DATA = 12,
    H264_SPS_EXT = 13,
    H264_PREFIX = 14,
    H264_SUB_SPS = 15,
    H264_DPS = 16,
    H264_RESERVED17 = 17,
    H264_RESERVED18 = 18,

    // H.265 NAL Unit Types
    H265_TRAIL_N = 0,
    H265_TRAIL_R = 1,
    H265_TSA_N = 2,
    H265_TSA_R = 3,
    H265_STSA_N = 4,
    H265_STSA_R = 5,
    H265_RADL_N = 6,
    H265_RADL_R = 7,
    H265_RASL_N = 8,
    H265_RASL_R = 9,
    H265_RSV_VCL_N10 = 10,
    H265_RSV_VCL_R11 = 11,
    H265_RSV_VCL_N12 = 12,
    H265_RSV_VCL_R13 = 13,
    H265_RSV_VCL_N14 = 14,
    H265_RSV_VCL_R15 = 15,
    H265_BLA_W_LP = 16,
    H265_BLA_W_RADL = 17,
    H265_BLA_N_LP = 18,
    H265_IDR_W_RADL = 19,
    H265_IDR_N_LP = 20,
    H265_CRA = 21,
    H265_RSV_IRAP_VCL22 = 22,
    H265_RSV_IRAP_VCL23 = 23,
    H265_RSV_VCL24 = 24,
    H265_RSV_VCL25 = 25,
    H265_RSV_VCL26 = 26,
    H265_RSV_VCL27 = 27,
    H265_RSV_VCL28 = 28,
    H265_RSV_VCL29 = 29,
    H265_RSV_VCL30 = 30,
    H265_RSV_VCL31 = 31,
    H265_VPS = 32,
    H265_SPS = 33,
    H265_PPS = 34,
    H265_AUD = 35,
    H265_EOS = 36,
    H265_EOB = 37,
    H265_FD = 38,
    H265_PREFIX_SEI = 39,
    H265_SUFFIX_SEI = 40,

    // AV1 NAL Unit Types (OBU types)
    AV1_OBU_SEQUENCE_HEADER = 1,
    AV1_OBU_TEMPORAL_DELIMITER = 2,
    AV1_OBU_FRAME_HEADER = 3,
    AV1_OBU_TILE_GROUP = 4,
    AV1_OBU_METADATA = 5,
    AV1_OBU_FRAME = 6,
    AV1_OBU_REDUNDANT_FRAME_HEADER = 7,
    AV1_OBU_TILE_LIST = 8,
    AV1_OBU_PADDING = 15
}


public class FrameBuffer : IDisposable
{
    public delegate FrameBuffer FuncCreateFrame(int startSize, int index, bool addStart);

    public static Dictionary<string, FuncCreateFrame> MapCreateFrame = new Dictionary<string, FuncCreateFrame>();

    // буфер для данных
    private byte[] _buffer = [];
    private GCHandle _pinnedHandle;
    private bool _isPinned = false;
    private bool _disposed = false;

    // props
    public ulong Dts { get; } = 0;

    public ulong Pts { get; } = 0;

    public int StartSizeValue { get; private set; } = 0;

    public string Codec { get; protected internal set; } = "";

    public int TrackType { get; protected set; } = 0;

    public int TrackIndex { get; protected internal set; }

    // Virtual methods
    public virtual bool KeyFrame => false;
    public virtual bool MetaFrame => false;
    public virtual bool StartFrame => false;
    public virtual NalType GetNalType() => NalType.H264_UNSPECIFIED;

    public virtual bool IsBFrame => false;
    public virtual bool IsNewNalu => true;
    public virtual bool IsNonPicNalu => false;
   

    public FrameBuffer()
    {
    }

    ~FrameBuffer()
    {
        Dispose(false);
    }

    public void Dispose()
    {
        Dispose(true);
        GC.SuppressFinalize(this);
    }

    protected virtual void Dispose(bool disposing)
    {
        if (!_disposed)
        {
            // Освобождаем пины в любом случае
            UnpinBuffer();

            // Освобождаем управляемые ресурсы
            if (disposing)
            {
                _buffer = [];
                Codec = string.Empty;
            }

            _disposed = true;
        }
    }

    private void UnpinBuffer()
    {
        if (_isPinned && _pinnedHandle.IsAllocated)
        {
            _pinnedHandle.Free();
            _isPinned = false;
        }
    }

    private void EnsureNotPinned(string operationName)
    {
        if (_isPinned)
        {
            throw new InvalidOperationException(
                $"Cannot {operationName} while buffer is pinned for unsafe access. Call UnpinBuffer() first.");
        }
    }

    public static unsafe byte* FindNextNalu(byte* p, int bytes, out int leading)
    {
        leading = 0;
        int zeros = 0;

        for (int i = 0; i < bytes; i++)
        {
            if (p[i] == 0x01 && zeros >= 2)
            {
                leading = (zeros + 1) > 4 ? 4 : (zeros + 1);
                return p + i + 1 - leading;
            }

            zeros = p[i] != 0x00 ? 0 : (zeros + 1);
        }

        return null;
    }

    public static int StartSize(byte[] data, int len)
    {
        return StartSize(data.AsSpan(0, len));
    }

    public static int StartSize(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4)
            return 0;

        if (data[0] != 0 || data[1] != 0)
            return 0;

        if (data[2] == 1)
            return 3;

        if (data.Length >= 4 && data[2] == 0 && data[3] == 1)
            return 4;

        return 0;
    }

    public static FrameBuffer CreateFrame(string codecName, int startSize, int index, bool addStart)
    {
        if (MapCreateFrame.TryGetValue(codecName, out var creator))
        {
            return creator(startSize, index, addStart);
        }

        var frame = new FrameBuffer();
        frame.StartSizeValue = startSize;
        frame.Codec = codecName;
        frame.TrackIndex = index;
        frame.TrackType = 1; // AudioTrackType

        return frame;
    }

    public static int GetVideoStartSize(byte[] data, int len)
    {
        return GetVideoStartSize(data.AsSpan(0, len));
    }

    public static int GetVideoStartSize(ReadOnlySpan<byte> data)
    {
        if (data.Length < 4)
            return 0;

        if (data[0] != 0 || data[1] != 0)
            return 0;

        if (data[2] == 1)
            return 3;

        if (data.Length >= 4 && data[2] == 0 && data[3] == 1)
            return 4;

        return 0;
    }

    public static void RegisterFrame(string codecName, FuncCreateFrame func)
    {
        MapCreateFrame[codecName] = func;
    }

    // Properties with multiple data access methods
    public byte[] DataArray
    {
        get
        {
            ThrowIfDisposed();
            return _buffer;
        }
    }

    public ReadOnlySpan<byte> DataSpan
    {
        get
        {
            ThrowIfDisposed();
            return _buffer;
        }
    }

    public unsafe byte* DataPointer
    {
        get
        {
            ThrowIfDisposed();
            if (_buffer.Length == 0)
                return null;

            // Пинуем буфер для unsafe доступа
            if (!_isPinned)
            {
                _pinnedHandle = GCHandle.Alloc(_buffer, GCHandleType.Pinned);
                _isPinned = true;
            }

            return (byte*)_pinnedHandle.AddrOfPinnedObject();
        }
    }

    public IntPtr DataIntPtr
    {
        get
        {
            ThrowIfDisposed();
            if (_buffer.Length == 0)
                return IntPtr.Zero;

            if (!_isPinned)
            {
                _pinnedHandle = GCHandle.Alloc(_buffer, GCHandleType.Pinned);
                _isPinned = true;
            }

            return _pinnedHandle.AddrOfPinnedObject();
        }
    }

    public bool IsPinned => _isPinned;

    public int Size
    {
        get
        {
            ThrowIfDisposed();
            return _buffer?.Length ?? 0;
        }
    }

    private void ThrowIfDisposed()
    {
        if (_disposed)
            throw new ObjectDisposedException(nameof(FrameBuffer));
    }
   
    public virtual void Split(Action<FrameBuffer> callback)
    {
        ThrowIfDisposed();
        callback(this);
    }

    // Methods to manage buffer data
    public void SetData(byte[]? data)
    {
        ThrowIfDisposed();
        EnsureNotPinned("set data");

        _buffer = data ?? [];
    }

    public void SetData(ReadOnlySpan<byte> data)
    {
        ThrowIfDisposed();
        EnsureNotPinned("set data");

        _buffer = data.ToArray();
    }

    public void AppendData(byte[]? data)
    {
        ThrowIfDisposed();
        EnsureNotPinned("append data");

        if (data == null || data.Length == 0)
            return;

        var newBuffer = new byte[_buffer.Length + data.Length];
        System.Buffer.BlockCopy(_buffer, 0, newBuffer, 0, _buffer.Length);
        System.Buffer.BlockCopy(data, 0, newBuffer, _buffer.Length, data.Length);
        _buffer = newBuffer;
    }

    public void AppendData(ReadOnlySpan<byte> data)
    {
        ThrowIfDisposed();
        EnsureNotPinned("append data");

        if (data.Length == 0)
            return;

        var newBuffer = new byte[_buffer.Length + data.Length];
        
        System.Buffer.BlockCopy(_buffer, 0, newBuffer, 0, _buffer.Length);
        data.CopyTo(newBuffer.AsSpan(_buffer.Length));
        _buffer = newBuffer;
    }

    public void Clear()
    {
        ThrowIfDisposed();
        UnpinBuffer();
        _buffer = Array.Empty<byte>();
    }

    public void EnsureCapacity(int capacity)
    {
        ThrowIfDisposed();
        EnsureNotPinned("ensure capacity");

        if (_buffer.Length < capacity)
        {
            Array.Resize(ref _buffer, capacity);
        }
    }

    // Методы для управления пинами
    public void PinBuffer()
    {
        ThrowIfDisposed();
        if (!_isPinned && _buffer != null && _buffer.Length > 0)
        {
            _pinnedHandle = GCHandle.Alloc(_buffer, GCHandleType.Pinned);
            _isPinned = true;
        }
    }

    // Метод для безопасной работы с закрепленным буфером
    public void UsingPinnedBuffer(Action<IntPtr, int> action)
    {
        ThrowIfDisposed();

        PinBuffer();
        try
        {
            action(DataIntPtr, Size);
        }
        finally
        {
            UnpinBuffer();
        }
    }
}


// Extension methods for additional functionality
public static class FrameBufferExtensions
{
    public static ReadOnlySpan<byte> GetDataSpan(this FrameBuffer frame)
    {
        return frame.DataSpan;
    }

    public static byte[] GetDataArray(this FrameBuffer frame)
    {
        return frame.DataArray;
    }

    public static void CopyTo(this FrameBuffer frame, Span<byte> destination)
    {
        frame.DataSpan.CopyTo(destination);
    }

    public static FrameBuffer CreateFromData(byte[] data, string codecName, int index = 0)
    {
        var frame = new FrameBuffer();
        frame.SetData(data);
        frame.Codec = codecName;
        frame.TrackIndex = index;
        return frame;
    }

    public static FrameBuffer CreateFromSpan(ReadOnlySpan<byte> data, string codecName, int index = 0)
    {
        var frame = new FrameBuffer();
        frame.SetData(data);
        frame.Codec = codecName;
        frame.TrackIndex = index;
        return frame;
    }

    // Pattern для безопасного использования using
    public static void UsingFrame(byte[] data, string codecName, Action<FrameBuffer> action)
    {
        using (var frame = CreateFromData(data, codecName))
        {
            action(frame);
        }
    }

    public static void UsingPinnedFrame(byte[] data, string codecName, Action<IntPtr, int> action)
    {
        using (var frame = CreateFromData(data, codecName))
        {
            frame.UsingPinnedBuffer(action);
        }
    }
}

//public class FrameBuffer : IDisposable
//{
//    // Статический пул для переиспользования объектов
//    private static readonly ObjectPool<FrameBuffer> _pool = ObjectPool.Create<FrameBuffer>();

//    // Реестр фабричных методов
//    private static readonly Dictionary<string, Func<int, int, bool, FrameBuffer>> _mapCreateFrame = new();

//    // Для отслеживания использования в пуле
//    private bool _isRented;

//    bool _isKeyframe = false;
//    public int Profile { get; protected set; } = 0;
//    public int TrackIndex { get; protected set; } = 0;
//    public int TrackType { get; protected set; } = 0;
//    public ulong Dts { get; protected set; } = 0;
//    public ulong Pts { get; protected set; } = 0;
//    public int StartSize { get; protected set; } = 0;
//    public string Codec { get; protected set; } = string.Empty;

//    public ReadOnlySpan<char> GetData() => Buffer.GetData().AsSpan();
//    public int GetSize() => Buffer.GetSize();

//    protected StringBuffer Buffer = new();

//    // Освобождение для возврата в пул
//    public void Dispose()
//    {
//        if (_isRented)
//        {
//            // Сбрасываем состояние
//            _isKeyframe = false;
//            Profile = 0;
//            TrackIndex = 0;
//            TrackType = 0;
//            Dts = 0;
//            Pts = 0;
//            StartSize = 0;

//            _isRented = false;
//            _pool.Return(this);
//        }
//    }

//    public virtual bool IsKeyFrame() => _isKeyframe;
//    public virtual bool IsMetaFrame() => _isKeyframe;
//    public virtual bool IsStartFrame() => false;
//    public virtual char GetNalType() => (char)0;
//    public virtual void Split(Action<FrameBuffer> callback) => callback(this);
//    public virtual bool IsBFrame() => false;
//    public virtual bool IsNewNalu() => true;
//    public virtual bool IsNonPicNalu() => false;

//    protected ReadOnlySpan<char> FindNextNalu(ReadOnlySpan<char> data, int leading)
//    {
//        int i, zeros;
//        for (zeros = i = 0; i < data.Length; i++)
//        {
//            if (0x01 == data[i] && zeros >= 2)
//            {
//                Debug.Assert(i >= zeros);
//                leading = (zeros + 1) > 4 ? 4 : (zeros + 1); // zeros + 0x01
//                return data[(i + 1 - leading)..];
//            }

//            zeros = 0x00 != data[i] ? 0 : (zeros + 1);
//        }

//        return null;
//    }

//    protected unsafe char* FindNextNalu(char* p, long bytes, ref int leading)
//    {
//        int i, zeros;
//        for (zeros = i = 0; i < bytes; i++)
//        {
//            if (0x01 == p[i] && zeros >= 2)
//            {
//                Debug.Assert(i >= zeros);
//                leading = (zeros + 1) > 4 ? 4 : (zeros + 1); // zeros + 0x01
//                return p + i + 1 - leading;
//            }

//            zeros = 0x00 != p[i] ? 0 : (zeros + 1);
//        }

//        return null;
//    }

//    public static int GetStartSize(ReadOnlySpan<byte> data)
//    {
//        if (data.Length < 4)
//        {
//            return 0;
//        }

//        if (BitConverter.ToInt16(data) != 0)
//        {
//            return 0;
//        }

//        if (data[2] == 1)
//        {
//            return 3;
//        }

//        if (BitConverter.ToInt16(data[..2]) == 0x1000)
//        {
//            return 4;
//        }

//        return 0;
//    }

//    // Создание объекта из пула объектов
//    public static FrameBuffer CreateFrame(string codecName, int startSize, int index, bool addStart)
//    {
//        if (_mapCreateFrame.TryGetValue(codecName, out var factory))
//        {
//            return factory(startSize, index, addStart);
//        }

//        // Базовое создание через пул
//        var frame = _pool.Get();
//        frame._isRented = true;
//        frame.StartSize = startSize;
//        frame.Codec = codecName;
//        frame.TrackIndex = index;
//        frame.TrackType = 1;

//        return frame;
//    }

//    public static void RegisterFrame(string codecName, Func<int, int, bool, FrameBuffer> factory)
//    {
//        _mapCreateFrame[codecName] = factory;
//    }
//}