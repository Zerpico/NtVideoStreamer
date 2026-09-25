using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Types;

/// <summary>MediaFrame с декодированным/сырым аудио: типобезопасный доступ к формату и layout</summary>
internal sealed unsafe class AudioFrame : MediaFrame
{
    public AudioFrame(AVFrame* pointer)
        : base(pointer)
    {
    }

    public AVSampleFormat SampleFormat
    {
        get => IsDisposed ? AVSampleFormat.AV_SAMPLE_FMT_NONE : (AVSampleFormat)Pointer->format;
        set
        {
            if (!IsDisposed)
                Pointer->format = (int)value;
        }
    }

    public int SampleRate
    {
        get => IsDisposed ? 0 : Pointer->sample_rate;
        set
        {
            if (!IsDisposed)
                Pointer->sample_rate = value;
        }
    }

    public int Channels => IsDisposed ? 0 : Pointer->ch_layout.nb_channels;

    public int NbSamples
    {
        get => IsDisposed ? 0 : Pointer->nb_samples;
        set
        {
            if (!IsDisposed)
                Pointer->nb_samples = value;
        }
    }

    /// <summary>Пустой аудио-кадр для приёма вывода декодера/ресемплера</summary>
    public static AudioFrame CreateEmpty() => new(ffmpeg.av_frame_alloc());

    /// <summary>Ставит дефолтный channel layout для заданного числа каналов</summary>
    public void SetDefaultChannelLayout(int channels)
    {
        if (!IsDisposed)
            ffmpeg.av_channel_layout_default(&Pointer->ch_layout, channels);
    }
}
