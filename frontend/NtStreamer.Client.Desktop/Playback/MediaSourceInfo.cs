using System;
using System.Collections.Generic;
using FFmpeg.AutoGen;

namespace NtStreamer.Client.Desktop.Playback;

internal sealed unsafe class MediaTrackInfo : IDisposable
{
    private AVCodecParameters* _parameters;

    public MediaTrackInfo(
        int streamIndex,
        AVMediaType mediaType,
        AVCodecParameters* parameters,
        AVRational timeBase)
    {
        StreamIndex = streamIndex;
        MediaType = mediaType;
        TimeBase = timeBase;
        CodecId = parameters->codec_id;

        _parameters = ffmpeg.avcodec_parameters_alloc();
        if (_parameters == null)
        {
            throw new InvalidOperationException("Failed to allocate codec parameters");
        }

        int result = ffmpeg.avcodec_parameters_copy(_parameters, parameters);
        if (result < 0)
        {
            AVCodecParameters* failed = _parameters;
            ffmpeg.avcodec_parameters_free(&failed);
            _parameters = null;
            throw new InvalidOperationException($"Failed to copy codec parameters ({result})");
        }
    }

    public int StreamIndex { get; }
    public AVMediaType MediaType { get; }
    public AVCodecID CodecId { get; }
    public AVRational TimeBase { get; }

    public AVCodecParameters* Parameters
    {
        get
        {
            if (_parameters == null)
            {
                throw new ObjectDisposedException(nameof(MediaTrackInfo));
            }

            return _parameters;
        }
    }

    public void Dispose()
    {
        if (_parameters == null)
        {
            return;
        }

        AVCodecParameters* parameters = _parameters;
        ffmpeg.avcodec_parameters_free(&parameters);
        _parameters = null;
    }
}

internal sealed class MediaSourceInfo : IDisposable
{
    private readonly List<MediaTrackInfo> _tracks;

    public MediaSourceInfo(IEnumerable<MediaTrackInfo> tracks)
    {
        _tracks = new List<MediaTrackInfo>(tracks);
    }

    public IReadOnlyList<MediaTrackInfo> Tracks => _tracks;
    public bool HasVideo => _tracks.Exists(track => track.MediaType == AVMediaType.AVMEDIA_TYPE_VIDEO);
    public bool HasAudio => _tracks.Exists(track => track.MediaType == AVMediaType.AVMEDIA_TYPE_AUDIO);

    public void Dispose()
    {
        foreach (MediaTrackInfo track in _tracks)
        {
            track.Dispose();
        }

        _tracks.Clear();
    }
}
