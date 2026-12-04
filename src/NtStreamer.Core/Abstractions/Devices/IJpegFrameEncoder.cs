using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Core.Abstractions.Devices;

public interface IJpegFrameEncoder
{
    /// <exception cref="CaptureModeNotSupportedException">Формат кадра не поддерживается</exception>
    byte[] Encode(CapturedFrame frame);
}
