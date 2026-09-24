namespace NtStreamer.Codec.Types;

/// <summary>
/// Базовая обёртка над unmanaged-объектом с реализацией IDisposable.
/// </summary>
/// <typeparam name="T">Тип unmanaged-объекта.</typeparam>
internal abstract unsafe class UnsafeWrapper<T> : IDisposable
    where T : unmanaged
{
    private IntPtr _pointer;
    private bool _isDispose;

    /// <summary>Создаёт обёртку вокруг unmanaged-объекта</summary>
    /// <param name="pointer">Указатель на unmanaged-объект</param>
    protected UnsafeWrapper(T* pointer) => _pointer = new IntPtr(pointer);

    /// <summary>Финализатор</summary>
    ~UnsafeWrapper()
    {
        Disposing(false);
    }

    /// <summary> Указатель на объект; null после Dispose </summary>
    public T* Pointer => _isDispose ? null : (T*)_pointer;

    /// <summary> true, если объект уже освобождён </summary>
    public bool IsDisposed => _isDispose;

    /// <summary> Ссылка на поле указателя </summary>
    internal ref readonly IntPtr PointerRef => ref _pointer;

    /// <inheritdoc/>
    public void Dispose() => Disposing(true);

    /// <summary> Обновляет указатель на объект </summary>
    /// <param name="newPointer">Обновить указатель</param>
    protected void UpdatePointer(T* newPointer) => _pointer = new IntPtr(newPointer);

    /// <summary> Освобождает unmanaged-ресурсы </summary>
    protected abstract void OnDisposing();

    private void Disposing(bool dispose)
    {
        if (_isDispose)
            return;

        OnDisposing();
        _pointer = IntPtr.Zero;

        _isDispose = true;

        if (dispose)
            GC.SuppressFinalize(this);
    }
}