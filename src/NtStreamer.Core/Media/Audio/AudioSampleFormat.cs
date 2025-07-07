namespace NtStreamer.Core.Media.Audio;

/// <summary> Enumerates common audio sample formats </summary>
public enum AudioSampleFormat
{
    /// <summary> Unsupported/Unknown. </summary>
    None = -1,

    /// <summary> Unsigned 8-bit integer. </summary>
    UnsignedByte = 0,

    /// <summary> Signed 16-bit integer. </summary>
    SignedShort = 1,

    /// <summary> Signed 32-bit integer. </summary>
    SignedInt = 2,

    /// <summary> Single precision floating point. </summary>
    Float = 3,

    /// <summary> Double precision floating point. </summary>
    Double = 4,

    /// <summary>unsigned 8 bits, planar</summary>
    UnsignedByteP = 5,

    /// <summary> Signed 16-bit integer (planar). </summary>
    SignedShortP = 6,

    /// <summary> Signed 32-bit integer (planar). </summary>
    SignedIntP = 7,

    /// <summary> Single precision floating point (planar). </summary>
    FloatP = 8,

    /// <summary> Double precision floating point (planar). </summary>
    DoubleP = 9,

    /// <summary>signed 64 bits</summary>
    SignedLong = 10,
    /// <summary>signed 64 bits, planar</summary>
    SignedLongP = 11,
    /// <summary>Number of sample formats. DO NOT USE if linking dynamically</summary>
    NB = 12,
}

