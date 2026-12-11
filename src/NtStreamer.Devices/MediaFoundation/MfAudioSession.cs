using System.Runtime.Versioning;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models.Devices;

namespace NtStreamer.Devices.MediaFoundation;

[SupportedOSPlatform("windows")]
internal sealed class MfAudioSession(MfReader reader, AudioCapability mode) : IAudioCaptureSession
{
    public AudioCapability Mode => mode;
    public CapturedAudio Read(CancellationToken ct)
    {
        using var sample = reader.Read(ct, out long timestamp);
        return new CapturedAudio(mode, MfReader.CopyData(sample), TimeSpan.FromTicks(timestamp));
    }

    public void Dispose() => reader.Dispose();
}
