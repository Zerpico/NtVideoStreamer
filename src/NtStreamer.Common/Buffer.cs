//using System;
//using System.Buffers;
//using System.Collections.Generic;
//using System.Linq;
//using System.Runtime.CompilerServices;
//using System.Runtime.InteropServices;
//using System.Threading.Tasks;

//namespace NtStreamer.Common;

//public interface Buffer
//{
//    Span<byte> GetData();
//    int GetSize();
//    int GetCapacity();
//    void Substr(int offset = 0, int size = 0);
//}
//public class StreamBuffer : Buffer, IDisposable
//{
//    int _size = 0;
//    int _capacity = 0;
//    int _offset = 0;
//    //IntPtr _data = IntPtr.Zero;
//    private IMemoryOwner<byte>? _pooledMemory;
//    private bool disposedValue;

//    public Span<byte> GetData()
//    {
//        if (_pooledMemory == null)
//            return [];
//        return _pooledMemory.Memory.Span.Slice(0, _size - _offset);
//    }

//    public int GetSize()
//    {
//        if (_pooledMemory == null)
//            return 0;
//        return _pooledMemory.Memory.Length;
//    }

//    public byte this[int pos]
//    {
//        get
//        {
//            if (pos >= _size)
//                throw new ArgumentOutOfRangeException("Buffer index out of range");
//            return GetData()[pos];
//        }
//    }

//    public void SetSize(int size)
//    {
//        if (size > _capacity)
//        {
//            throw new ArgumentOutOfRangeException("Buffer setSize out of range");
//        }
//        _size = size;
//    }

//    public int GetCapacity()
//    {
//        return _capacity;
//    }

//    void SetCapacity(int capacity)
//    {
//        if (_pooledMemory != null || _pooledMemory?.Memory.Length != 0)
//        {
//            do
//            {
//                if (capacity > _capacity)
//                {
//                    //Если запрошенная память больше текущей, то перераспределить
//                    break;
//                }

//                if (_capacity < 2 * 1024)
//                {
//                    //Менее 2 КБ, без повторного выделения памяти, прямое повторное использование
//                    return;
//                }

//                if (2 * capacity > _capacity)
//                {
//                    //Если запрошенная память превышает половину текущей памяти, она используется повторно.
//                    return;
//                }
//            } while (false);
//        }
//        _pooledMemory = MemoryPool<byte>.Shared.Rent(capacity);
//        _capacity = capacity;
//        _size = capacity - 1;
//    }

//    public void Assign(Span<byte> data)
//    {
//        SetCapacity(data.Length + 1);
//        if (_pooledMemory == null)
//            throw new ArgumentNullException("Buffer assign null");

//        data.CopyTo(_pooledMemory.Memory.Span);
//        _pooledMemory.Memory.Span[data.Length] = 0;
//        SetSize(data.Length);
//    }

//    public void Substr(int offset, int size)
//    {
//        // assert(offset + size <= _size);
//        if (offset + size > _size)
//        {
//            throw new ArgumentOutOfRangeException("StreamBuffer.Substr out_of_range");
//        }
//        if (!(size > 0))
//        {
//            size = _size - offset;
//        }
//        _size = size;
//        _capacity = size + 1;
//        _offset += offset;
//    }

//    public void UseAllBuffer()
//    {
//        _size += _offset;
//        _capacity = _size + 1;
//        _offset = 0;
//    }

//    protected virtual void Dispose(bool disposing)
//    {
//        if (!disposedValue)
//        {
//            if (disposing)
//            {
//                _pooledMemory?.Dispose();
//            }

//            disposedValue = true;
//        }
//    }

//    public void Dispose()
//    {
//        // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
//        Dispose(disposing: true);
//        GC.SuppressFinalize(this);
//    }
//}

//public class StringBuffer : Buffer, IDisposable
//{
//    int _erase_head;
//    int _erase_tail;
//    string _str;
//    private bool disposedValue;

//    public StringBuffer()
//    {
//        _erase_head = 0;
//        _erase_tail = 0;
//        _str = string.Empty;
//    }

//    public StringBuffer(string str)
//    {
//        _str = (string)str.Clone();
//        _erase_head = 0;
//        _erase_tail = 0;
//    }

//    public StringBuffer(StringBuffer that)
//    {
//        _str = (string)that._str.Clone();
//        _erase_head = that._erase_head;
//        _erase_tail = that._erase_tail;
//    }

//    protected virtual void Dispose(bool disposing)
//    {
//        if (!disposedValue)
//        {
//            if (disposing)
//            {
//                Clear();
//            }

//            disposedValue = true;
//        }
//    }

//    public void Dispose()
//    {
//        // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
//        Dispose(disposing: true);
//        GC.SuppressFinalize(this);
//    }

//    public int GetCapacity()
//    {
//        return _str.Length;
//    }

//    public string GetData()
//    {
//        unsafe
//        {
//            fixed (char* p = _str)
//            {
//                return new string(p + _erase_head);
//            }
//        }
//    }

//    public int GetSize()
//    {
//        return _str.Length - _erase_tail - _erase_head;
//    }

//    public string Substr(int pos = 0, int n = 0)
//    {
//        if (n < 0)
//        {
//            if (pos >= GetSize())
//            {
//                throw new ArgumentOutOfRangeException("StringBuffer.Substr out_of_range");
//            }
//            return _str.Substring(_erase_head + pos, GetSize() - pos);
//        }

//        if (pos + n > GetSize())
//        {
//            throw new ArgumentOutOfRangeException("StringBuffer.Substr out_of_range");
//        }
//        return _str.Substring(_erase_head + pos, n);
//    }

//    void Buffer.Substr(int offset, int size)
//    {
//        // assert(offset + _erase_head + size <= _str.size() - _erase_tail);
//        if (offset + _erase_head + size > _str.Length - _erase_tail)
//        {
//            throw new ArgumentOutOfRangeException("StringBuffer.Substr out_of_range");
//        }
//        if (size <= 0)
//        {
//            size = _str.Length - _erase_tail - offset - _erase_head;
//        }
//        _erase_head += offset;
//        _erase_tail = _str.Length - _erase_head - size;
//    }

//    public void MoveData()
//    {
//        if (_erase_head > 0)
//        {
//            _str = _str.Remove(0, _erase_head);
//            _erase_head = 0;
//        }
//    }

//    Span<byte> Buffer.GetData()
//    {
//        throw new NotImplementedException();
//    }

//    public unsafe StringBuffer Assign(char* data, int len)
//    {
//        if (len <= 0)
//            return this;

//        fixed (char* p = _str)
//        {
//            if (data >= p && data < p + _str.Length)
//            {
//                _erase_head = (int)(data - p);
//                if (data + len > p + _str.Length)
//                {
//                    throw new ArgumentOutOfRangeException("StringBuffer.Assign out_of_range");
//                }
//                _erase_tail = (int)(p + _str.Length - (data + len));
//                return this;
//            }
//        }

//        _str = new string(data, 0, len);
//        _erase_head = 0;
//        _erase_tail = 0;
//        return this;
//    }

//    public unsafe StringBuffer Assign(ReadOnlySpan<char> data)
//    {
//        fixed (char* ptr = data)
//            return Assign(ptr, data.Length);
//    }

//    public void Clear()
//    {
//        _erase_head = 0;
//        _erase_tail = 0;
//        _str = string.Empty;
//    }

//    public char this[int pos]
//    {
//        get
//        {
//            if (pos >= GetSize())
//                throw new ArgumentOutOfRangeException("Buffer index out of range");
//            return GetData()[pos];
//        }
//    }
//}