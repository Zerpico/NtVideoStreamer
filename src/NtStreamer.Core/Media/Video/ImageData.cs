using System.Buffers;
using System.Drawing;

namespace NtStreamer.Core.Media.Video;

/// <summary> Represent a lightweight container for bitmap images. </summary>
public ref struct ImageData
{
    private readonly Span<byte> mSpan;
    private readonly IMemoryOwner<byte>? mPooledMemory;

    /// <summary> Initializes a new instance of the <see cref="ImageData"/> struct using a <see cref="Span{T}"/> as the data source. </summary>
    /// <param name="data">The bitmap data.</param>
    /// <param name="pixelFormat">The pixel format.</param>
    /// <param name="imageSize">The image dimensions.</param>
    /// <exception cref="ArgumentException">When data span size doesn't match size calculated from width, height and the pixel format.</exception>
    public ImageData(Span<byte> data, FramePixelFormat pixelFormat, Size imageSize)
    {
        var size = EstimateStride(imageSize.Width, pixelFormat) * imageSize.Height;
        if (data.Length < size)
        {
            throw new ArgumentException("Pixel buffer size doesn't match size required by this image format.");
        }

        mSpan = data;
        mPooledMemory = null;

        ImageSize = imageSize;
        PixelFormat = pixelFormat;
    }

    /// <summary> Initializes a new instance of the <see cref="ImageData"/> struct using a <see cref="Span{T}"/> as the data source. </summary>
    /// <param name="data">The bitmap data.</param>
    /// <param name="pixelFormat">The pixel format.</param>
    /// <param name="width">The image width.</param>
    /// <param name="height">The image height.</param>
    /// <exception cref="ArgumentException">When data span size doesn't match size calculated from width, height and the pixel format.</exception>
    public ImageData(Span<byte> data, FramePixelFormat pixelFormat, int width, int height)
        : this(data, pixelFormat, new Size(width, height))
    {
    }

    private ImageData(IMemoryOwner<byte> memory, Size size, FramePixelFormat pixelFormat)
    {
        mSpan = null;
        mPooledMemory = memory;

        ImageSize = size;
        PixelFormat = pixelFormat;
    }

    /// <summary> Gets the <see cref="Span{T}"/> object containing the bitmap data. </summary>
    public Span<byte> Data => IsPooled ? mPooledMemory!.Memory.Span : mSpan;

    /// <summary> Gets a value indicating whether this instance of <see cref="ImageData"/> uses memory pooling. </summary>
    public bool IsPooled => mPooledMemory != null;

    /// <summary> Gets the image size. </summary>
    public Size ImageSize { get; }

    /// <summary> Gets the bitmap pixel format. </summary>
    public FramePixelFormat PixelFormat { get; }

    /// <summary> Gets the estimated number of bytes in one row of image pixels. </summary>
    public int Stride => EstimateStride(ImageSize.Width, PixelFormat);

    /// <summary> Rents a memory buffer from pool and creates a new instance of <see cref="ImageData"/> class from it. </summary>
    /// <param name="imageSize">The image dimensions.</param>
    /// <param name="pixelFormat">The bitmap pixel format.</param>
    /// <returns>The new <see cref="ImageData"/> instance.</returns>
    public static ImageData CreatePooled(Size imageSize, FramePixelFormat pixelFormat)
    {
        var size = EstimateStride(imageSize.Width, pixelFormat) * imageSize.Height;
        var pool = MemoryPool<byte>.Shared;
        var memory = pool.Rent(size);
        return new ImageData(memory, imageSize, pixelFormat);
    }

    /// <summary> Creates a new instance of the <see cref="ImageData"/> class using a byte array as the data source. </summary>
    /// <param name="pixels">The byte array containing bitmap data.</param>
    /// <param name="pixelFormat">The bitmap pixel format.</param>
    /// <param name="imageSize">The image dimensions.</param>
    /// <returns>A new <see cref="ImageData"/> instance.</returns>
    public static ImageData FromArray(byte[] pixels, FramePixelFormat pixelFormat, Size imageSize)
        => new ImageData(new Span<byte>(pixels), pixelFormat, imageSize);

    /// <summary> Creates a new instance of the <see cref="ImageData"/> class using a byte array as the data source. </summary>
    /// <param name="pixels">The byte array containing bitmap data.</param>
    /// <param name="pixelFormat">The bitmap pixel format.</param>
    /// <param name="width">The image width.</param>
    /// <param name="height">The image height.</param>
    /// <returns>A new <see cref="ImageData"/> instance.</returns>
    public static ImageData FromArray(byte[] pixels, FramePixelFormat pixelFormat, int width, int height)
        => FromArray(pixels, pixelFormat, new Size(width, height));

    /// <summary> Creates a new instance of the <see cref="ImageData"/> class using a pointer to the unmanaged memory as the data source. </summary>
    /// <param name="pointer">The byte array containing bitmap data.</param>
    /// <param name="pixelFormat">The bitmap pixel format.</param>
    /// <param name="imageSize">The image dimensions.</param>
    /// <returns>A new <see cref="ImageData"/> instance.</returns>
    public static ImageData FromPointer(IntPtr pointer, FramePixelFormat pixelFormat, Size imageSize)
    {
        var span = CreateSpan(pointer, imageSize, pixelFormat);
        return new ImageData(span, pixelFormat, imageSize);
    }

    /// <summary> Creates a new instance of the <see cref="ImageData"/> class using a pointer to the unmanaged memory as the data source. </summary>
    /// <param name="pointer">The byte array containing bitmap data.</param>
    /// <param name="pixelFormat">The bitmap pixel format.</param>
    /// <param name="width">The image width.</param>
    /// <param name="height">The image height.</param>
    /// <returns>A new <see cref="ImageData"/> instance.</returns>
    public static ImageData FromPointer(IntPtr pointer, FramePixelFormat pixelFormat, int width, int height)
        => FromPointer(pointer, pixelFormat, new Size(width, height));

    /// <summary> Gets the estimated image line size based on the pixel format and width. </summary>
    /// <param name="width">The image width.</param>
    /// <param name="format">The image pixel format.</param>
    /// <returns>The size of a single line of the image measured in bytes.</returns>
    public static int EstimateStride(int width, FramePixelFormat format) => 4 * ((GetBitsPerPixel(format) * width + 31) / 32);
    
    private static unsafe Span<byte> CreateSpan(IntPtr pointer, Size imageSize, FramePixelFormat pixelFormat)
    {
        var size = EstimateStride(imageSize.Width, pixelFormat) * imageSize.Height;
        return new Span<byte>(pointer.ToPointer(), size);
    }

    private static int GetBitsPerPixel(FramePixelFormat format)
    {
        switch (format)
        {
            case FramePixelFormat.YUV420P:
                return 12;
            case FramePixelFormat.BGR24:
            case FramePixelFormat.RGB24:
                return 24;
            case FramePixelFormat.BGRA:
            case FramePixelFormat.RGBA:
            case FramePixelFormat.ARGB:
                return 32;
            case FramePixelFormat.UYVY422:
            case FramePixelFormat.YVYU422:
            case FramePixelFormat.YUV422P:
                return 16;
            case FramePixelFormat.YUV444P:
                return 24;
            case FramePixelFormat.NV12:
            case FramePixelFormat.NV21:
                return 12;
            case FramePixelFormat.GRAY16LE:
                return 16;
            case FramePixelFormat.GRAY8:
                return 8;
            case FramePixelFormat.RGB565BE:
            case FramePixelFormat.RGB565LE:
            case FramePixelFormat.BGR565BE:
            case FramePixelFormat.BGR565LE:
                return 16;
            case FramePixelFormat.RGBA64LE:
                return 64;
            case FramePixelFormat.BGR8:
            case FramePixelFormat.RGB8:
                return 8;
            default:
                return 0;
        }
    }
}
