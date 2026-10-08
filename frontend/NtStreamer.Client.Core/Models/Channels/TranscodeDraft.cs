using CommunityToolkit.Mvvm.ComponentModel;
using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Core.Models.Channels;

/// <summary>
/// Черновик блока перекодирования. Как и на сервере, «не задано» означает «как в источнике»:
/// пустые ширина/высота/битрейт не попадают в конфиг, а <see cref="VideoEnabled"/> и
/// <see cref="AudioEnabled"/> решают, существует ли дорожка целиком.
/// Битрейт хранится в кбит/с - в тех же единицах его вводит пользователь, - и пересчитывается в
/// бит/с только в <see cref="Build"/>.
/// </summary>
public sealed partial class TranscodeDraft : ObservableObject
{
    /// <summary>Значения по умолчанию, совпадающие с серверными.</summary>
    public const CodecType DefaultVideoCodec = CodecType.H264;

    public const CodecType DefaultAudioCodec = CodecType.AAC;
    public const int DefaultSampleRate = 48000;
    public const int DefaultChannels = 2;
    public const int MaxChannels = 8;
    public const int MaxBitrateKbps = 100_000;

    /// <summary>Включено ли перекодирование вообще; false - источник идёт как есть (только demux).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargets))]
    public partial bool Enabled { get; set; }

    /// <summary>Перекодировать ли видео (внутри <see cref="Enabled"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargets))]
    public partial bool VideoEnabled { get; set; } = true;

    [ObservableProperty]
    public partial CodecType VideoCodec { get; set; } = DefaultVideoCodec;

    /// <summary>Целевая ширина; null - как в источнике.</summary>
    [ObservableProperty]
    public partial int? VideoWidth { get; set; }

    /// <summary>Целевая высота; null - как в источнике.</summary>
    [ObservableProperty]
    public partial int? VideoHeight { get; set; }

    /// <summary>Целевой видеобитрейт в кбит/с; null - как в источнике.</summary>
    [ObservableProperty]
    public partial int? VideoBitrateKbps { get; set; }

    /// <summary>Перекодировать ли аудио (внутри <see cref="Enabled"/>).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTargets))]
    public partial bool AudioEnabled { get; set; } = true;

    [ObservableProperty]
    public partial CodecType AudioCodec { get; set; } = DefaultAudioCodec;

    [ObservableProperty]
    public partial int AudioSampleRate { get; set; } = DefaultSampleRate;

    [ObservableProperty]
    public partial int AudioChannels { get; set; } = DefaultChannels;

    /// <summary>Целевой аудиобитрейт в кбит/с; null - как в источнике.</summary>
    [ObservableProperty]
    public partial int? AudioBitrateKbps { get; set; }

    /// <summary>Хотя бы одна дорожка включена - иначе включать перекодирование бессмысленно.</summary>
    public bool HasTargets => Enabled && (VideoEnabled || AudioEnabled);

    /// <summary>Выключает блок и возвращает серверные значения по умолчанию.</summary>
    public void Reset()
    {
        Load(null);
    }

    /// <summary>
    /// Разворачивает конфиг канала в черновик (null - «перекодирования нет»).
    /// Фильтры при этом теряются: <see cref="FilterConfig"/> на сервере пуст, и редактировать их
    /// шагам мастера нечем.
    /// </summary>
    public void Load(TranscodingConfig? config)
    {
        VideoTranscodeConfig? video = config?.Video;
        AudioTranscodeConfig? audio = config?.Audio;

        Enabled = video is not null || audio is not null;
        VideoEnabled = video is not null;
        VideoCodec = video?.Codec ?? DefaultVideoCodec;
        VideoWidth = video?.Width;
        VideoHeight = video?.Height;
        VideoBitrateKbps = FromBitsPerSecond(video?.Bitrate);
        AudioEnabled = audio is not null;
        AudioCodec = audio?.Codec ?? DefaultAudioCodec;
        AudioSampleRate = audio is { SampleRate: > 0 } ? audio.SampleRate : DefaultSampleRate;
        AudioChannels = audio is { Channels: > 0 } ? audio.Channels : DefaultChannels;
        AudioBitrateKbps = FromBitsPerSecond(audio?.Bitrate);
    }

    /// <summary>Конфиг для отправки на сервер; null, если перекодирование выключено или без дорожек.</summary>
    public TranscodingConfig? Build()
    {
        if (!HasTargets)
        {
            return null;
        }

        VideoTranscodeConfig? video = VideoEnabled
            ? new VideoTranscodeConfig
            {
                Codec = VideoCodec,
                Width = VideoWidth is > 0 ? VideoWidth : null,
                Height = VideoHeight is > 0 ? VideoHeight : null,
                Bitrate = ToBitsPerSecond(VideoBitrateKbps)
            }
            : null;

        AudioTranscodeConfig? audio = AudioEnabled
            ? new AudioTranscodeConfig
            {
                Codec = AudioCodec,
                SampleRate = AudioSampleRate > 0 ? AudioSampleRate : DefaultSampleRate,
                Channels = AudioChannels > 0 ? AudioChannels : DefaultChannels,
                Bitrate = ToBitsPerSecond(AudioBitrateKbps)
            }
            : null;

        return new TranscodingConfig { Video = video, Audio = audio };
    }

    /// <summary>
    /// Проверка межполевых правил, которые нельзя выразить атрибутом на одном поле:
    /// разрешение задаётся парой, пустое значение означает «как в источнике», а не ноль.
    /// </summary>
    /// <returns>Сообщение об ошибке или null, если всё в порядке.</returns>
    public string? Validate()
    {
        if (!Enabled)
        {
            return null;
        }

        if (!VideoEnabled && !AudioEnabled)
        {
            return "Включите перекодирование видео или аудио - либо выключите блок целиком.";
        }

        if (VideoEnabled)
        {
            if (VideoWidth is < 0 || VideoHeight is < 0)
            {
                return "Разрешение не может быть отрицательным.";
            }

            if (VideoWidth is null != VideoHeight is null)
            {
                return "Укажите ширину и высоту вместе или оставьте оба поля пустыми.";
            }

            string? videoBitrate = ValidateBitrate(VideoBitrateKbps);
            if (videoBitrate is not null)
            {
                return videoBitrate;
            }
        }

        if (AudioEnabled)
        {
            if (AudioSampleRate <= 0)
            {
                return "Частота дискретизации должна быть положительным числом.";
            }

            if (AudioChannels is <= 0 or > MaxChannels)
            {
                return $"Число каналов - от 1 до {MaxChannels}.";
            }

            string? audioBitrate = ValidateBitrate(AudioBitrateKbps);
            if (audioBitrate is not null)
            {
                return audioBitrate;
            }
        }

        return null;
    }

    private static string? ValidateBitrate(int? kbps)
    {
        if (kbps is < 0)
        {
            return "Битрейт не может быть отрицательным.";
        }

        if (kbps > MaxBitrateKbps)
        {
            return $"Битрейт не может превышать {MaxBitrateKbps} кбит/с.";
        }

        return null;
    }

    private static int? ToBitsPerSecond(int? kbps)
    {
        return kbps is > 0 ? kbps.Value * 1000 : null;
    }

    private static int? FromBitsPerSecond(int? bps)
    {
        return bps is > 0 ? bps.Value / 1000 : null;
    }
}
