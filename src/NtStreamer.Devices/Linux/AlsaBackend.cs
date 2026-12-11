using System.Text.RegularExpressions;
using NtStreamer.Core.Abstractions.Devices;
using NtStreamer.Core.Models;
using NtStreamer.Core.Models.Devices;
using static NtStreamer.Devices.Linux.AlsaNative;

namespace NtStreamer.Devices.Linux;

internal sealed class AlsaBackend : IAudioCaptureBackend
{
    public CaptureBackend Backend => CaptureBackend.Alsa;
    // ALSA format identifiers, bytes per sample (S24_3LE is packed, unlike S24_LE).
    private static readonly (CodecType Codec, int Id, int Bytes)[] Formats = [
        (CodecType.PCM_S16LE, 2, 2), (CodecType.PCM_S32LE, 10, 4), (CodecType.PCM_F32LE, 14, 4), (CodecType.PCM_S24LE, 32, 3)];
    private static readonly int[] Rates = [8000, 11025, 12000, 16000, 22050, 24000, 32000, 44100, 48000, 88200, 96000, 176400, 192000];

    public Task<IReadOnlyList<CaptureDeviceInfo>> EnumerateAsync(CancellationToken ct)
    {
        List<CaptureDeviceInfo> result = [];
        const string sys = "/sys/class/sound";
        if (Directory.Exists(sys)) foreach (var node in Directory.EnumerateDirectories(sys, "pcm*c"))
        {
            ct.ThrowIfCancellationRequested();
            var match = Regex.Match(Path.GetFileName(node), @"^pcmC(\d+)D(\d+)c$");
            if (!match.Success) continue;
            var card = match.Groups[1].Value; var device = match.Groups[2].Value;
            try
            {
                var cardId = File.ReadAllText($"{sys}/card{card}/id").Trim();
                var pcm = $"hw:CARD={cardId},DEV={device}";
                var identity = LinuxDevice.StableLink("/dev/snd", $"/dev/snd/controlC{card}") ?? cardId;
                var name = File.ReadLines($"/proc/asound/card{card}/pcm{device}c/info").FirstOrDefault(l => l.StartsWith("name: "))?[6..] ?? "PCM";
                result.Add(new(DeviceIds.Create(CaptureDeviceType.Audio, $"{identity}/pcm{device}"), $"{name} ({cardId})", CaptureDeviceType.Audio, Backend, pcm));
            }
            catch (IOException) { continue; } // hot unplug during enumeration
        }
        return Task.FromResult<IReadOnlyList<CaptureDeviceInfo>>(result);
    }

    public Task<CaptureDeviceDetails> GetDetailsAsync(CaptureDeviceInfo device, CancellationToken ct)
    {
        using var pcm = Open(device.SystemPath);
        int result = snd_pcm_hw_params_malloc(out var p);
        if (result < 0) throw LinuxDevice.Error(device.Name, -result);
        List<AudioCapability> modes = [];
        try
        {
            foreach (var f in Formats) for (uint channels = 1; channels <= 8; channels++)
            {
                ct.ThrowIfCancellationRequested();
                if ((result = snd_pcm_hw_params_any(pcm, p)) < 0) throw LinuxDevice.Error(device.Name, -result);
                if (snd_pcm_hw_params_set_access(pcm, p, Interleaved) < 0 || snd_pcm_hw_params_set_format(pcm, p, f.Id) < 0 || snd_pcm_hw_params_set_channels(pcm, p, channels) < 0) continue;
                foreach (var rate in Rates)
                    if (snd_pcm_hw_params_test_rate(pcm, p, (uint)rate, 0) == 0) modes.Add(new(new(rate), (int)channels, f.Codec));
            }
        }
        finally { snd_pcm_hw_params_free(p); }
        return Task.FromResult(new CaptureDeviceDetails(device, [], CapabilityGrouping.GroupAudio(modes)));
    }
    public Task<IAudioCaptureSession> OpenAudioAsync(CaptureDeviceInfo device, AudioCapability mode, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var f = Formats.FirstOrDefault(f => f.Codec == mode.Codec);
        if (f.Bytes == 0 || mode.Channels is < 1 or > 8 || mode.SampleRate.IsEmpty) throw new CaptureModeNotSupportedException(mode.ToString());
        var pcm = Open(device.SystemPath);
        try
        {
            int result = snd_pcm_set_params(pcm, f.Id, Interleaved, (uint)mode.Channels, (uint)mode.SampleRate.Hz, 0, 100000);
            if (result < 0) throw LinuxDevice.Error(device.Name, -result);
            EnableCaptureTimestamps(pcm);
            return Task.FromResult<IAudioCaptureSession>(new Session(pcm, mode, f.Bytes));
        }
        catch { pcm.Dispose(); throw; }
    }

    private sealed class Session(Pcm pcm, AudioCapability mode, int bytes) : IAudioCaptureSession
    {
        private bool _started;
        public AudioCapability Mode => mode;
        public CapturedAudio Read(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (!_started)
            {
                int result = snd_pcm_start(pcm);
                if (result < 0) throw LinuxDevice.Error("ALSA start", -result);
                _started = true;
            }
            int count = mode.SampleRate.Hz / 50, stride = bytes * mode.Channels;
            var buffer = new byte[count * stride];
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                // Timestamp and availability refer to the same hardware-pointer snapshot.
                // The first unread sample precedes that pointer by `available` frames.
                long n = snd_pcm_htimestamp(pcm, out var available, out var timestamp);
                if (n >= 0 && available > 0)
                    n = snd_pcm_readi(pcm, buffer, Math.Min((nuint)count, available));
                if (n > 0)
                {
                    if (n < count) Array.Resize(ref buffer, (int)n * stride);
                    var stamp = TimeSpan.FromTicks((long)timestamp.Seconds * TimeSpan.TicksPerSecond + timestamp.Nanoseconds / 100
                        - (long)available * TimeSpan.TicksPerSecond / mode.SampleRate.Hz);
                    return new(mode, buffer, stamp) { IsMonotonicTimestamp = true };
                }
                if (n is 0 or -11) { n = snd_pcm_wait(pcm, 100); if (n >= 0) continue; }
                if (n == -4) continue;
                if (n == -32 && snd_pcm_prepare(pcm) >= 0 && snd_pcm_start(pcm) >= 0) continue; // recoverable overrun
                throw new CaptureStreamException($"ALSA capture: errno {-n}");
            }
        }
        public void Dispose() => pcm.Dispose();
    }
}
