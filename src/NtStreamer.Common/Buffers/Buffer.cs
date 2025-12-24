using System;
using System.Buffers;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;


namespace NtStreamer.Common.Buffers;



public interface IBuffer : IDisposable
{
    Span<byte> Data { get; }
    int Size { get; }
    int Capacity { get; }

    string ToString();
    void Substring(int offset = 0, int size = 0);
}

public interface IWritableBuffer : IBuffer
{
    void Append(ReadOnlySpan<byte> data);
    void Assign(ReadOnlySpan<byte> data);
    void Clear();
    void Reserve(int capacity);
    void Resize(int size, byte fillValue = 0);
}



public sealed class StreamBuffer : IWritableBuffer
{
    private IMemoryOwner<byte>? _memoryOwner;
    private Memory<byte> _memory;
    private int _size;
    private int _offset;
    private readonly bool _usePool;

    public Span<byte> Data => _memory.Span.Slice(_offset, _size);
    public int Size => _size;
    public int Capacity => _memory.Length;

    public StreamBuffer(int capacity = 0, bool usePool = true)
    {
        _usePool = usePool;
        if (capacity > 0)
        {
            SetCapacity(capacity);
        }
    }

    public StreamBuffer(ReadOnlySpan<byte> data, bool usePool = true)
    {
        _usePool = usePool;
        Assign(data);
    }

    public static StreamBuffer Create(int capacity = 0, bool usePool = true)
    {
        return new StreamBuffer(capacity, usePool);
    }

    public void SetCapacity(int capacity)
    {
        if (_memoryOwner != null)
        {
            // Перевыделяем память только если нужно больше или значительно меньше
            if (capacity <= _memory.Length &&
                (_memory.Length < 2048 || capacity * 2 > _memory.Length))
            {
                return;
            }

            _memoryOwner.Dispose();
            _memoryOwner = null;
        }

        if (capacity > 0)
        {
            if (_usePool)
            {
                _memoryOwner = MemoryPool<byte>.Shared.Rent(capacity);
                _memory = _memoryOwner.Memory;
            }
            else
            {
                _memory = new byte[capacity];
            }

            _size = capacity;
            _offset = 0;
        }
    }

    public void SetSize(int size)
    {
        if (size > _memory.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(size), "Size exceeds capacity");
        }
        _size = size;
    }

    public void Assign(ReadOnlySpan<byte> data)
    {
        SetCapacity(data.Length);
        data.CopyTo(_memory.Span);
        _size = data.Length;
        _offset = 0;
    }

    public void Move(byte[] data, bool takeOwnership = true)
    {
        if (takeOwnership)
        {
            _memoryOwner?.Dispose();
            _memoryOwner = null;
            _memory = data;
        }
        else
        {
            Assign(data);
        }

        _size = data.Length;
        _offset = 0;
    }

    public void Append(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return;

        var newSize = _size + data.Length;
        if (newSize > _memory.Length)
        {
            // Перевыделяем память с запасом
            var newCapacity = Math.Max(newSize, _memory.Length * 2);
            var newBuffer = Create(newCapacity, _usePool);
            Data.CopyTo(newBuffer._memory.Span);
            data.CopyTo(newBuffer._memory.Span.Slice(_size));

            _memoryOwner?.Dispose();
            _memoryOwner = newBuffer._memoryOwner;
            _memory = newBuffer._memory;
            _size = newSize;
            _offset = 0;
        }
        else
        {
            data.CopyTo(_memory.Span.Slice(_offset + _size));
            _size = newSize;
        }
    }

    public void Substring(int offset = 0, int size = 0)
    {
        if (offset < 0 || offset > _size)
            throw new ArgumentOutOfRangeException(nameof(offset));

        if (size == 0)
            size = _size - offset;

        if (offset + size > _size)
            throw new ArgumentOutOfRangeException(nameof(size), "Substring out of range");

        _offset += offset;
        _size = size;
    }

    public void UseAllBuffer()
    {
        _size += _offset;
        _offset = 0;
    }

    public void ResetSize()
    {
        _offset = 0;
        _size = _memory.Length;
    }

    public void Clear()
    {
        _size = 0;
        _offset = 0;
    }

    public void Reserve(int capacity)
    {
        if (capacity > _memory.Length)
        {
            SetCapacity(capacity);
        }
    }

    public void Resize(int size, byte fillValue = 0)
    {
        if (size > _memory.Length)
        {
            SetCapacity(size);
        }

        if (size > _size)
        {
            _memory.Span.Slice(_offset + _size, size - _size).Fill(fillValue);
        }

        _size = size;
    }

    public override string ToString()
    {
        return System.Text.Encoding.UTF8.GetString(Data);
    }

    public void Dispose()
    {
        _memoryOwner?.Dispose();
        _memoryOwner = null;
        _memory = default;
    }

    public Memory<byte> GetMemory() => _memory.Slice(_offset, _size);

    public Memory<byte> GetMemory(int start, int length) =>
        _memory.Slice(_offset + start, Math.Min(length, _size - start));
}



public sealed class ChunkedBuffer : IWritableBuffer
{
    private readonly List<byte[]> _chunks = new();
    private readonly List<int> _chunkSizes = new();
    private int _totalSize;
    private int _eraseHead;
    private int _eraseTail;
    private const int DefaultChunkSize = 8192; // 8KB chunks

    public Span<byte> Data
    {
        get
        {
            if (_chunks.Count == 0)
                return Span<byte>.Empty;

            if (_chunks.Count == 1)
                return _chunks[0].AsSpan(_eraseHead, _totalSize - _eraseHead - _eraseTail);

            // Для многопользовательского доступа возвращаем временный массив
            MoveDataIfNeeded();
            return _chunks[0].AsSpan(_eraseHead, _totalSize - _eraseHead - _eraseTail);
        }
    }

    public int Size => _totalSize - _eraseHead - _eraseTail;
    public int Capacity => CalculateCapacity();

    public ChunkedBuffer()
    {
    }

    public ChunkedBuffer(ReadOnlySpan<byte> data)
    {
        Assign(data);
    }

    private int CalculateCapacity()
    {
        int capacity = 0;
        for (int i = 0; i < _chunks.Count; i++)
        {
            capacity += _chunks[i].Length;
        }
        return capacity;
    }

    private void MoveDataIfNeeded()
    {
        if (_eraseHead > 0 && _chunks.Count > 0)
        {
            if (_chunks.Count == 1)
            {
                // Одна чанка - просто сдвигаем данные
                var chunk = _chunks[0];
                chunk.AsSpan(_eraseHead, Size).CopyTo(chunk);
                _eraseHead = 0;
                _eraseTail = chunk.Length - Size;
            }
            else
            {
                // Несколько чанков - объединяем в одну
                var newChunk = ArrayPool<byte>.Shared.Rent(Math.Max(Size, DefaultChunkSize));
                int offset = 0;

                foreach (var chunk in GetChunksWithSizes())
                {
                    chunk.data.CopyTo(newChunk.AsSpan(offset, chunk.size));
                    offset += chunk.size;
                }

                // Освобождаем старые чанки
                foreach (var chunk in _chunks)
                {
                    ArrayPool<byte>.Shared.Return(chunk);
                }

                _chunks.Clear();
                _chunkSizes.Clear();
                _chunks.Add(newChunk);
                _chunkSizes.Add(Size);
                _eraseHead = 0;
                _eraseTail = newChunk.Length - Size;
                _totalSize = newChunk.Length;
            }
        }
    }

    private IEnumerable<(byte[] data, int size)> GetChunksWithSizes()
    {
        for (int i = 0; i < _chunks.Count; i++)
        {
            int start = (i == 0) ? _eraseHead : 0;
            int end = _chunks[i].Length - ((i == _chunks.Count - 1) ? _eraseTail : 0);
            int size = end - start;

            if (size > 0)
            {
                yield return (_chunks[i], size);
            }
        }
    }

    public void Append(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0) return;

        int remaining = data.Length;
        int dataOffset = 0;

        // Пытаемся использовать существующее пространство
        if (_chunks.Count > 0 && _eraseTail > 0)
        {
            var lastChunk = _chunks[^1];
            int available = Math.Min(_eraseTail, remaining);

            data.Slice(0, available).CopyTo(lastChunk.AsSpan(lastChunk.Length - _eraseTail));
            _eraseTail -= available;
            remaining -= available;
            dataOffset += available;
        }

        // Добавляем новые чанки если нужно
        while (remaining > 0)
        {
            int chunkSize = Math.Max(DefaultChunkSize, remaining);
            var chunk = ArrayPool<byte>.Shared.Rent(chunkSize);

            int copySize = Math.Min(chunkSize, remaining);
            data.Slice(dataOffset, copySize).CopyTo(chunk);

            _chunks.Add(chunk);
            _chunkSizes.Add(copySize);
            _totalSize += chunkSize;

            dataOffset += copySize;
            remaining -= copySize;
        }
    }

    public void Assign(ReadOnlySpan<byte> data)
    {
        Clear();
        Append(data);
    }

    public void Clear()
    {
        foreach (var chunk in _chunks)
        {
            ArrayPool<byte>.Shared.Return(chunk);
        }

        _chunks.Clear();
        _chunkSizes.Clear();
        _totalSize = 0;
        _eraseHead = 0;
        _eraseTail = 0;
    }

    public void Reserve(int capacity)
    {
        // Для чанкованного буфера резервирование менее критично
        if (capacity > Capacity)
        {
            // Добавляем новый чанк если нужно
            int needed = capacity - Capacity;
            if (needed > 0)
            {
                var chunk = ArrayPool<byte>.Shared.Rent(Math.Max(DefaultChunkSize, needed));
                _chunks.Add(chunk);
                _chunkSizes.Add(0);
                _totalSize += chunk.Length;
                _eraseTail += chunk.Length;
            }
        }
    }

    public void Resize(int size, byte fillValue = 0)
    {
        if (size > Size)
        {
            // Увеличиваем размер
            var padding = new byte[size - Size];
            Array.Fill(padding, fillValue);
            Append(padding);
        }
        else if (size < Size)
        {
            // Уменьшаем размер
            _eraseTail += Size - size;
        }
    }

    public void Substring(int offset = 0, int size = 0)
    {
        if (offset < 0 || offset > Size)
            throw new ArgumentOutOfRangeException(nameof(offset));

        if (size == 0)
            size = Size - offset;

        if (offset + size > Size)
            throw new ArgumentOutOfRangeException(nameof(size), "Substring out of range");

        // Находим позицию в чанках
        int currentOffset = 0;
        for (int i = 0; i < _chunks.Count; i++)
        {
            int chunkStart = (i == 0) ? _eraseHead : 0;
            int chunkEnd = _chunks[i].Length - ((i == _chunks.Count - 1) ? _eraseTail : 0);
            int chunkSize = chunkEnd - chunkStart;

            if (offset < currentOffset + chunkSize)
            {
                // Нашли стартовый чанк
                int chunkOffset = offset - currentOffset;
                _eraseHead = chunkStart + chunkOffset;

                // Теперь ищем конечную позицию
                int remaining = size;
                int eraseTailAccum = 0;

                for (int j = i; j < _chunks.Count && remaining > 0; j++)
                {
                    int currentChunkStart = (j == 0) ? _eraseHead : 0;
                    int currentChunkEnd = _chunks[j].Length - ((j == _chunks.Count - 1) ? _eraseTail : 0);
                    int currentChunkSize = currentChunkEnd - currentChunkStart;

                    int takeFromChunk = Math.Min(currentChunkSize, remaining);
                    remaining -= takeFromChunk;

                    if (remaining == 0)
                    {
                        // Это последний чанк
                        eraseTailAccum += currentChunkSize - takeFromChunk;
                    }
                    else
                    {
                        // Полностью используем этот чанк
                    }
                }

                _eraseTail = eraseTailAccum;
                return;
            }

            currentOffset += chunkSize;
        }

        throw new InvalidOperationException("Invalid substring operation");
    }

    public void Erase(int pos, int count = -1)
    {
        if (pos < 0 || pos >= Size)
            throw new ArgumentOutOfRangeException(nameof(pos));

        if (count == -1 || pos + count >= Size)
        {
            // Удаляем с позиции до конца
            Substring(0, pos);
        }
        else if (count > 0)
        {
            if (pos + count > Size)
                throw new ArgumentOutOfRangeException(nameof(count));

            // Создаем новый буфер без удаленной части
            var newBuffer = new ChunkedBuffer();

            // Копируем первую часть
            if (pos > 0)
            {
                newBuffer.Append(Data.Slice(0, pos));
            }

            // Копируем вторую часть
            if (pos + count < Size)
            {
                newBuffer.Append(Data.Slice(pos + count));
            }

            // Заменяем текущий буфер
            Clear();
            Append(newBuffer.Data);
            newBuffer.Dispose();
        }
    }

    public void Insert(int pos, ReadOnlySpan<byte> data)
    {
        if (pos < 0 || pos > Size)
            throw new ArgumentOutOfRangeException(nameof(pos));

        if (data.Length == 0) return;

        if (pos == 0)
        {
            // Вставка в начало
            MoveDataIfNeeded();
            _eraseHead -= data.Length;
            if (_eraseHead < 0)
            {
                // Нужно перевыделить память
                var newBuffer = new ChunkedBuffer();
                newBuffer.Append(data);
                newBuffer.Append(Data);
                Clear();
                Append(newBuffer.Data);
                newBuffer.Dispose();
            }
            else
            {
                data.CopyTo(_chunks[0].AsSpan(_eraseHead));
            }
        }
        else if (pos == Size)
        {
            // Вставка в конец
            Append(data);
        }
        else
        {
            // Вставка в середину
            var newBuffer = new ChunkedBuffer();
            newBuffer.Append(Data.Slice(0, pos));
            newBuffer.Append(data);
            newBuffer.Append(Data.Slice(pos));
            Clear();
            Append(newBuffer.Data);
            newBuffer.Dispose();
        }
    }

    public byte this[int index]
    {
        get
        {
            if (index < 0 || index >= Size)
                throw new IndexOutOfRangeException();

            int currentOffset = 0;
            for (int i = 0; i < _chunks.Count; i++)
            {
                int chunkStart = (i == 0) ? _eraseHead : 0;
                int chunkEnd = _chunks[i].Length - ((i == _chunks.Count - 1) ? _eraseTail : 0);
                int chunkSize = chunkEnd - chunkStart;

                if (index < currentOffset + chunkSize)
                {
                    int chunkIndex = index - currentOffset;
                    return _chunks[i][chunkStart + chunkIndex];
                }

                currentOffset += chunkSize;
            }

            throw new IndexOutOfRangeException();
        }
    }

    public override string ToString()
    {
        return System.Text.Encoding.UTF8.GetString(Data);
    }

    public void Dispose()
    {
        Clear();
    }

    public Memory<byte> GetMemory()
    {
        MoveDataIfNeeded();
        return _chunks.Count > 0 ? _chunks[0].AsMemory(_eraseHead, Size) : Memory<byte>.Empty;
    }

    public Memory<byte> GetMemory(int start, int length)
    {
        var memory = GetMemory();
        if (start < 0 || start >= memory.Length)
            throw new ArgumentOutOfRangeException(nameof(start));

        length = Math.Min(length, memory.Length - start);
        return memory.Slice(start, length);
    }
}


/*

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
*/