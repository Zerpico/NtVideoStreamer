using System;
using System.Threading;
using NtStreamer.Core.Models;

namespace NtStreamer.Core.Models;

public abstract class MediaTrack
{
    public required int Index { get; init; }
    public required string TrackId { get; init; }
    public abstract MediaType MediaType { get; }
    public abstract CodecType CodecType { get; }
    public abstract string SdpCodecName { get; }
    public int TimebaseNum { get; init; } = 1;
    public int TimebaseDen { get; init; } = 90000;
    public virtual bool RequiresKeyFrame => MediaType == MediaType.Video;
    public abstract bool IsConfigReady { get; }
    public int ConfigVersion => Volatile.Read(ref _configVersion);
    private int _configVersion;
    public event Action<MediaTrack>? Changed;
    protected void RaiseChanged() { Interlocked.Increment(ref _configVersion); Changed?.Invoke(this); }
    public virtual bool TryUpdateFromAccessUnit(ReadOnlyMemory<byte> accessUnit, bool isKeyFrame = false) => false;
    public abstract string BuildSdpMediaSection(int rtpPayloadType);

    /// <summary>
    /// Статический RTP payload type согласно RFC 3551 (если определён).
    /// null = использовать динамический payload type (96-127).
    /// </summary>
    public virtual int? StaticPayloadType => null;

    public virtual IReadOnlyList<byte[]> ParameterSets => Array.Empty<byte[]>();
}

public abstract class VideoTrack : MediaTrack
{
    public sealed override MediaType MediaType => MediaType.Video;
    public int Width { get; protected set; }
    public int Height { get; protected set; }
    public double FrameRate { get; protected set; }
}

public abstract class AudioTrack : MediaTrack
{
    public sealed override MediaType MediaType => MediaType.Audio;
    public int SampleRate { get; protected set; }
    public int Channels { get; protected set; }
    public int BitsPerSample { get; protected set; } = 16;
    public override bool RequiresKeyFrame => false;
}

public abstract class SubtitleTrack : MediaTrack
{
    public sealed override MediaType MediaType => MediaType.Subtitle;

    /// <summary> ISO 639-2/T, три буквы. "und" — язык не указан. </summary>
    public string Language { get; protected set; } = "und";

    public override bool RequiresKeyFrame => false;
}
