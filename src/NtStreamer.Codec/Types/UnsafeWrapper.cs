namespace NtStreamer.Codec.Types;

/// <summary>
/// A base class for wrappers of unmanaged objects with <see cref="IDisposable"/> implementation.
/// </summary>
/// <typeparam name="T">The type of the unmanaged object.</typeparam>
internal abstract unsafe class UnsafeWrapper<T> : IDisposable
    where T : unmanaged
{
    private IntPtr _pointer;
    private bool _isDispose;

    /// <summary>
    /// Initializes a new instance of the <see cref="UnsafeWrapper{T}"/> class.
    /// </summary>
    /// <param name="pointer">A pointer to a unmanaged object.</param>
    protected UnsafeWrapper(T* pointer) => _pointer = new IntPtr(pointer);

    /// <summary>
    /// Finalizes an instance of the <see cref="UnsafeWrapper{T}"/> class.
    /// </summary>
    ~UnsafeWrapper()
    {
        Disposing(false);
    }

    /// <summary>
    /// Gets a pointer to the underlying object.
    /// </summary>
    public T* Pointer => _isDispose ? null : (T*)_pointer;

    /// <summary>
    /// Gets a value indicating whether this instance has been disposed.
    /// </summary>
    public bool IsDisposed => _isDispose;

    /// <summary>
    /// Gets a reference to the wrapped pointer field.
    /// </summary>
    internal ref readonly IntPtr PointerRef => ref _pointer;

    /// <inheritdoc/>
    public void Dispose() => Disposing(true);

    /// <summary>
    /// Updates the pointer to the object.
    /// </summary>
    /// <param name="newPointer">The new pointer.</param>
    protected void UpdatePointer(T* newPointer) => _pointer = new IntPtr(newPointer);

    /// <summary>
    /// Free the unmanaged resources.
    /// </summary>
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