using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;


namespace NtStreamer.Common.Buffers;

// Базовый класс буфера
public interface IBuffer : IDisposable
{
    public abstract byte[] Data { get; }
    public abstract int Size { get; }
    public abstract int Capacity { get; }

    public virtual string ToString(Encoding? encoding = null)
    {
        encoding ??= Encoding.UTF8;
        return encoding.GetString(Data, 0, Size);
    }

    public abstract void Substring(int offset = 0, int size = 0);
    public abstract void Dispose();
}

// Буфер с фиксированным размером
public class StreamBuffer : IBuffer
{
    private byte[] _data = [];
    private int _size = 0;
    private int _offset = 0;
    private bool _ownsData;

    public StreamBuffer(int capacity = 0)
    {
        if (capacity > 0)
        {
            SetCapacity(capacity);
        }
    }

    public StreamBuffer(byte[] data, int size = 0)
    {
        Assign(data, size);
    }

    public static StreamBuffer Create() => new StreamBuffer();

    public byte[] Data => _data != null && _offset < _data.Length ?
        new ReadOnlySpan<byte>(_data, _offset, _size).ToArray() : Array.Empty<byte>();

    public int Size => _size;
    public int Capacity => _data?.Length ?? 0;

    public int BufferSize => Capacity > 0 ? Capacity - 1 : 0;

    public void ResetSize()
    {
        _offset = 0;
        _size = Capacity > 0 ? Capacity - 1 : 0;
    }

    public void SetCapacity(int capacity)
    {
        if (_data != null)
        {
            // Оптимизация переаллокации
            if (capacity <= Capacity && (Capacity < 2048 || capacity > Capacity / 2))
                return;
        }

        var newData = new byte[capacity];
        if (_data != null && _size > 0)
        {
            Array.Copy(_data, _offset, newData, 0, Math.Min(_size, capacity));
        }

        _data = newData;
        _offset = 0;
        _size = capacity > 0 ? capacity - 1 : 0;
        _ownsData = true;
    }

    public void SetSize(int size)
    {
        if (size > Capacity)
            throw new ArgumentOutOfRangeException(nameof(size), "Buffer size out of range");
        _size = size;
    }

    public void Clear()
    {
        _data = [];
        _size = 0;
    }

    public void Assign(byte[] data, int size = 0)
    {
        size = size > 0 ? size : data.Length;
        SetCapacity(size + 1);
        Array.Copy(data, 0, _data, 0, size);
        _data[size] = 0;
        SetSize(size);
    }

    public void Move(byte[] data, int size = 0, bool takeOwnership = true)
    {
        _ownsData = takeOwnership;
        size = size > 0 ? size : data.Length;
        _data = data;
        SetSize(size);
    }

    public void Substring(int offset = 0, int size = 0)
    {
        if (offset + size > _size)
            throw new ArgumentOutOfRangeException("Substring out of range");

        if (size == 0)
            size = _size - offset;

        _size = size;
        _offset += offset;
    }

    public void UseAllBuffer()
    {
        _size += _offset;
        _offset = 0;
    }

    public void Dispose()
    {
        if (_ownsData)
        {
            _data = null;
        }
    }
}

// Динамический строковый буфер
public class StringBuffer : IBuffer
{
    private byte[] _data;
    private int _length;

    public StringBuffer()
    {
        _data = Array.Empty<byte>();
        _length = 0;
    }

    public StringBuffer(string str, Encoding encoding = null)
    {
        encoding ??= Encoding.UTF8;
        _data = encoding.GetBytes(str);
        _length = _data.Length;
    }

    public StringBuffer(byte[] data)
    {
        _data = data ?? Array.Empty<byte>();
        _length = _data.Length;
    }

    public byte[] Data => _data;
    public int Size => _length;
    public int Capacity => _data.Length;

    public StringBuffer Append(string str, Encoding encoding = null)
    {
        encoding ??= Encoding.UTF8;
        return Append(encoding.GetBytes(str));
    }

    //public unsafe StringBuffer Append(byte* data, int len)
    //{
    //    if (data == null || len == 0)
    //        return this;

    //    var newData = new byte[_length + len];
    //    fixed (byte* newDataPtr = newData)
    //    {
    //        System.Buffer.MemoryCopy();
    //        Array.Copy(_data, 0, newData, 0, _length);
    //        Array.Copy(data, 0, newData, _length, data.Length);
    //    }

    //    _data = newData;
    //    _length += data.Length;
    //    return this;
    //}

    public StringBuffer Append(byte[] data)
    {
        if (data == null || data.Length == 0)
            return this;

        var newData = new byte[_length + data.Length];
        Array.Copy(_data, 0, newData, 0, _length);
        Array.Copy(data, 0, newData, _length, data.Length);

        _data = newData;
        _length += data.Length;
        return this;
    }

    public StringBuffer Assign(string str, Encoding encoding = null)
    {
        encoding ??= Encoding.UTF8;
        return Assign(encoding.GetBytes(str));
    }

    public StringBuffer Assign(byte[] data)
    {
        _data = data ?? Array.Empty<byte>();
        _length = _data.Length;
        return this;
    }

    public void Clear()
    {
        _data = Array.Empty<byte>();
        _length = 0;
    }

    public void Reserve(int capacity)
    {
        if (capacity > Capacity)
        {
            Array.Resize(ref _data, capacity);
        }
    }

    public void Substring(int offset = 0, int size = 0)
    {
        if (offset + size > _length)
            throw new ArgumentOutOfRangeException("Substring out of range");

        if (size == 0)
            size = _length - offset;

        var newData = new byte[size];
        Array.Copy(_data, offset, newData, 0, size);
        _data = newData;
        _length = size;
    }

    public void Dispose()
    {
        _data = null;
        _length = 0;
    }
}
