using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace NtStreamer.Client.Desktop.Playback;

internal sealed unsafe class Fmp4Demuxer : IDisposable
{
    private readonly Stream _stream;
    private readonly Dictionary<int, MediaTrackInfo> _tracks = new();

    private AvioContextRead? _avio;
    private AVFormatContext* _format;
    private bool _disposed;

    public Fmp4Demuxer(Stream stream)
    {
        _stream = stream;
    }

    public MediaSourceInfo? Info { get; private set; }

    public void Open()
    {
        try
        {
            OpenCore();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void OpenCore()
    {
        _avio = new AvioContextRead(_stream);
        _format = ffmpeg.avformat_alloc_context();
        if (_format == null)
        {
            throw new InvalidOperationException("Failed to allocate AVFormatContext");
        }

        _format->pb = _avio.AvioContext;
        _format->flags |= ffmpeg.AVFMT_FLAG_DISCARD_CORRUPT;
        _format->flags |= ffmpeg.AVFMT_FLAG_CUSTOM_IO;

        AVFormatContext* format = _format;
        int result = ffmpeg.avformat_open_input(&format, null, null, null);
        _format = format;
        if (result < 0)
        {
            throw new InvalidOperationException(ErrorText(result));
        }

        result = ffmpeg.avformat_find_stream_info(_format, null);
        if (result < 0)
        {
            throw new InvalidOperationException(ErrorText(result));
        }

        var tracks = new List<MediaTrackInfo>();
        for (uint i = 0; i < _format->nb_streams; i++)
        {
            AVStream* stream = _format->streams[i];
            AVCodecParameters* parameters = stream->codecpar;

            if (parameters->codec_type != AVMediaType.AVMEDIA_TYPE_VIDEO &&
                parameters->codec_type != AVMediaType.AVMEDIA_TYPE_AUDIO)
            {
                continue;
            }

            var track = new MediaTrackInfo(
                (int)i,
                parameters->codec_type,
                parameters,
                stream->time_base);

            _tracks[(int)i] = track;
            tracks.Add(track);
        }

        if (tracks.Count == 0)
        {
            throw new InvalidOperationException("No audio or video stream in fMP4");
        }

        Info = new MediaSourceInfo(tracks);
    }

    public CompressedPacket? ReadPacket()
    {
        if (_format == null)
        {
            throw new ObjectDisposedException(nameof(Fmp4Demuxer));
        }

        while (true)
        {
            AVPacket* packet = ffmpeg.av_packet_alloc();
            if (packet == null)
            {
                throw new InvalidOperationException("Failed to allocate packet");
            }

            int result = ffmpeg.av_read_frame(_format, packet);
            if (result < 0)
            {
                AVPacket* failed = packet;
                ffmpeg.av_packet_free(&failed);

                if (result == ffmpeg.AVERROR_EOF)
                {
                    return null;
                }

                if (result == ffmpeg.AVERROR(ffmpeg.EAGAIN))
                {
                    continue;
                }

                throw new InvalidOperationException(ErrorText(result));
            }

            if (!_tracks.TryGetValue(packet->stream_index, out MediaTrackInfo? track))
            {
                AVPacket* skipped = packet;
                ffmpeg.av_packet_free(&skipped);
                continue;
            }

            double timeBase = track.TimeBase.den == 0
                ? 0.001
                : track.TimeBase.num / (double)track.TimeBase.den;

            long pts = packet->pts;
            if (pts == ffmpeg.AV_NOPTS_VALUE)
            {
                pts = packet->dts;
            }

            long dts = packet->dts;
            if (dts == ffmpeg.AV_NOPTS_VALUE)
            {
                dts = pts;
            }

            double ptsSeconds = pts == ffmpeg.AV_NOPTS_VALUE ? 0 : pts * timeBase;
            double dtsSeconds = dts == ffmpeg.AV_NOPTS_VALUE ? ptsSeconds : dts * timeBase;
            double durationSeconds = packet->duration > 0
                ? packet->duration * timeBase
                : 0;

            return new CompressedPacket(
                packet,
                packet->stream_index,
                track.MediaType,
                ptsSeconds,
                dtsSeconds,
                durationSeconds,
                (packet->flags & ffmpeg.AV_PKT_FLAG_KEY) != 0,
                1);
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        Info?.Dispose();
        Info = null;

        foreach (MediaTrackInfo track in _tracks.Values)
        {
            track.Dispose();
        }

        _tracks.Clear();

        if (_format != null)
        {
            AVFormatContext* format = _format;
            ffmpeg.avformat_close_input(&format);
            _format = null;
        }

        _avio?.Dispose();
        _avio = null;
    }

    private static string ErrorText(int code)
    {
        var buffer = stackalloc byte[256];
        ffmpeg.av_strerror(code, buffer, 256);
        return Marshal.PtrToStringUTF8((IntPtr)buffer) ?? $"FFmpeg error {code}";
    }
}
