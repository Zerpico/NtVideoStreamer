namespace NtStreamer.Codec.Types;

/// <summary>
/// Базовая обёртка над unmanaged-объектом с реализацией IDisposable.
/// </summary>
/// <typeparam name="T">Тип unmanaged-объекта.</typeparam>
internal abstract unsafe class UnsafeWrapper<T> : IDisposable
    where T : unmanaged
{
    private IntPtr _pointer;
    private int _isDispose;

    /// <summary>Создаёт обёртку вокруг unmanaged-объекта</summary>
    /// <param name="pointer">Указатель на unmanaged-объект</param>
    protected UnsafeWrapper(T* pointer) => _pointer = new IntPtr(pointer);

    /// <summary>Финализатор</summary>
    ~UnsafeWrapper()
    {
        Disposing(false);
    }

    /// <summary> Указатель на объект; null после Dispose </summary>
    public T* Pointer => Volatile.Read(ref _isDispose) != 0
        ? null
        : (T*)Volatile.Read(ref _pointer);

    /// <summary> true, если объект уже освобождён </summary>
    public bool IsDisposed => Volatile.Read(ref _isDispose) != 0;

    /// <summary> Ссылка на поле указателя </summary>
    internal ref readonly IntPtr PointerRef => ref _pointer;

    /// <inheritdoc/>
    public void Dispose() => Disposing(true);

    /// <summary> Обновляет указатель на объект </summary>
    /// <param name="newPointer">Обновить указатель</param>
    protected void UpdatePointer(T* newPointer) => Interlocked.Exchange(ref _pointer, new IntPtr(newPointer));

    /// <summary>
    /// Атомарно забирает указатель для освобождения: параллельный читатель уже не получит
    /// этот объект через <see cref="Pointer"/>.
    /// </summary>
    protected T* TakePointer()
    {
        var raw = Interlocked.Exchange(ref _pointer, IntPtr.Zero);
        return raw == IntPtr.Zero ? null : (T*)raw;
    }

    /// <summary> Освобождает unmanaged-ресурсы через <see cref="TakePointer"/> </summary>
    protected abstract void OnDisposing();

    private void Disposing(bool dispose)
    {
        // Идемпотентно и потокобезопасно: финализатор и Dispose не освободят дважды.
        if (Interlocked.Exchange(ref _isDispose, 1) != 0)
            return;

        OnDisposing();
        Interlocked.Exchange(ref _pointer, IntPtr.Zero);

        if (dispose)
            GC.SuppressFinalize(this);
    }
}
