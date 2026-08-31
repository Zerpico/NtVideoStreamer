using FFmpeg.AutoGen;
using NtStreamer.Codec.Demuxer.FFmpegUtils;
using NtStreamer.Codec.Demuxer.Helpers;
using NtStreamer.Codec.Types;
using NtStreamer.Core.Models;

namespace NtStreamer.Codec.Decoder;

/// <summary> Decodes compressed audio packets into raw <see cref="MediaFrame"/>s in the decoder's native format. </summary>
internal sealed unsafe class AudioDecoder : IDisposable
{
    private AVCodecContext* _codecContext;
    private readonly MediaFrame _frame = MediaFrame.CreateFlushFrame();
    private bool _disposed;

    public bool IsInitialized => _codecContext != null;

    public AVSampleFormat OutputFormat =>
        _codecContext == null ? AVSampleFormat.AV_SAMPLE_FMT_NONE : _codecContext->sample_fmt;

    public int OutputSampleRate => _codecContext == null ? 0 : _codecContext->sample_rate;

    public int OutputChannels => _codecContext == null ? 0 : _codecContext->ch_layout.nb_channels;

    /// <param name="extradata">
    /// Optional codec extradata (e.g. the AAC AudioSpecificConfig). Provide the track parameter sets when available;
    /// otherwise it is synthesized for AAC from the sample rate and channel count.
    /// </param>
    public void Initialize(CodecType codecType, int sampleRate, int channels, ReadOnlySpan<byte> extradata = default)
    {
        DisposeCodec();

        var codecId = codecType.ToAvCodecId();
        var codec = ffmpeg.avcodec_find_decoder(codecId);
        if (codec == null)
            throw new InvalidOperationException($"Audio decoder not found for codec {codecType}");

        _codecContext = ffmpeg.avcodec_alloc_context3(codec);
        if (_codecContext == null)
            throw new InvalidOperationException($"Failed to allocate audio codec context for {codecType}");

        _codecContext->sample_rate = sampleRate;
        ffmpeg.av_channel_layout_from_mask(
            &_codecContext->ch_layout, channels == 2 ? MathHelper.AvChLayoutStereo : MathHelper.AvChLayoutMono);

        var asc = !extradata.IsEmpty
            ? extradata.ToArray()
            : codecId == AVCodecID.AV_CODEC_ID_AAC ? BuildAudioSpecificConfig(sampleRate, channels) : null;

        if (asc is { Length: > 0 })
        {
            _codecContext->extradata = (byte*)ffmpeg.av_mallocz((ulong)asc.Length + ffmpeg.AV_INPUT_BUFFER_PADDING_SIZE);
            fixed (byte* ascPtr = asc)
                Buffer.MemoryCopy(ascPtr, _codecContext->extradata, asc.Length, asc.Length);
            _codecContext->extradata_size = asc.Length;
        }

        ffmpeg.avcodec_open2(_codecContext, codec, null).ThrowIfError("Failed to open audio decoder");
    }

    public bool SendPacket(FfMediaPacket packet)
    {
        if (_codecContext == null)
            throw new InvalidOperationException("Audio decoder not initialized");

        return ffmpeg.avcodec_send_packet(_codecContext, packet) >= 0;
    }

    public void SendEof()
    {
        if (_codecContext != null)
            ffmpeg.avcodec_send_packet(_codecContext, null);
    }

    /// <summary> The next decoded frame, or null when there are no more (EAGAIN/EOF). Caller disposes the frame. </summary>
    public MediaFrame? ReceiveFrame()
    {
        if (_codecContext == null)
            throw new InvalidOperationException("Audio decoder not initialized");

        var ret = ffmpeg.avcodec_receive_frame(_codecContext, _frame);
        if (ret < 0)
        {
            _frame.Wipe();
            return null;
        }

        var outputFrame = MediaFrame.CreateFlushFrame();
        if (ffmpeg.av_frame_ref(outputFrame, _frame) < 0)
        {
            outputFrame.Dispose();
            _frame.Wipe();
            return null;
        }

        _frame.Wipe();
        return outputFrame;
    }

    /// <summary> Builds a 2-byte AAC AudioSpecificConfig (LC profile) from the sample rate and channel count. </summary>
    private static byte[] BuildAudioSpecificConfig(int sampleRate, int channels)
    {
        var sampleRateIndex = sampleRate switch
        {
            96000 => 0x00,
            88200 => 0x01,
            64000 => 0x02,
            48000 => 0x03,
            44100 => 0x04,
            32000 => 0x05,
            24000 => 0x06,
            22050 => 0x07,
            16000 => 0x08,
            12000 => 0x09,
            11025 => 0x0A,
            8000 => 0x0B,
            7350 => 0x0C,
            _ => 0x08,
        };

        // profile (LC = 2) << 11 | sampleRateIndex << 7 | channels << 3
        var config = (2 << 11) | (sampleRateIndex << 7) | (channels << 3);
        return [(byte)(config >> 8), (byte)(config & 0xFF)];
    }

    private void DisposeCodec()
    {
        if (_codecContext != null)
        {
            fixed (AVCodecContext** ptr = &_codecContext)
                ffmpeg.avcodec_free_context(ptr);
            _codecContext = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        _disposed = true;
        DisposeCodec();
        _frame.Dispose();
    }
}
