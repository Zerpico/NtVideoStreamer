using FluentValidation;
using FluentValidation.Results;
using NtStreamer.Http.Validation.FluentValidation;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Problems;

namespace NtStreamer.Http.Validation.Channels;

internal sealed class TranscodingConfigValidator : AbstractValidator<TranscodingConfig>
{
    public TranscodingConfigValidator()
    {
        RuleFor(x => x.Video!)
            .SetValidator(new VideoTranscodeConfigValidator())
            .When(x => x.Video is not null);

        RuleFor(x => x.Audio!)
            .SetValidator(new AudioTranscodeConfigValidator())
            .When(x => x.Audio is not null);
    }
}

internal sealed class VideoTranscodeConfigValidator : AbstractValidator<VideoTranscodeConfig>
{
    public VideoTranscodeConfigValidator()
    {
        RuleFor(x => x.Codec)
            .Must(codec => TranscodeCatalog.VideoCodecs.Contains(codec))
            .WithApi(ApiProblemCodes.UnsupportedValue,
                $"Видеокодек не поддерживается. Доступны: {string.Join(", ", TranscodeCatalog.VideoCodecs)}.");

        RuleFor(x => x.Bitrate)
            .InclusiveBetween(0, TranscodeCatalog.MaxBitrateBps)
            .When(x => x.Bitrate.HasValue)
            .WithApi(ApiProblemCodes.OutOfRange,
                $"Битрейт видео должен быть от 0 до {TranscodeCatalog.MaxBitrateBps} бит/с.",
                FluentRuleExtensions.RangeParams(0, TranscodeCatalog.MaxBitrateBps));

        RuleFor(x => x.MaxBitrate)
            .InclusiveBetween(0, TranscodeCatalog.MaxBitrateBps)
            .When(x => x.MaxBitrate.HasValue)
            .WithApi(ApiProblemCodes.OutOfRange,
                $"Потолок битрейта видео должен быть от 0 до {TranscodeCatalog.MaxBitrateBps} бит/с.",
                FluentRuleExtensions.RangeParams(0, TranscodeCatalog.MaxBitrateBps));

        RuleFor(x => x.Quality)
            .InclusiveBetween(TranscodeCatalog.MinQuality, TranscodeCatalog.MaxQuality)
            .When(x => x.Quality.HasValue)
            .WithApi(ApiProblemCodes.OutOfRange,
                $"Качество видео должно быть от {TranscodeCatalog.MinQuality} до {TranscodeCatalog.MaxQuality}.",
                FluentRuleExtensions.RangeParams(TranscodeCatalog.MinQuality, TranscodeCatalog.MaxQuality));

        RuleFor(x => x.Quality).Custom((quality, context) =>
        {
            var video = context.InstanceToValidate;
            if (quality is not null && (video.Bitrate is > 0 || video.MaxBitrate is > 0))
            {
                context.AddFailure(new ValidationFailure(nameof(VideoTranscodeConfig.Quality),
                    "Качество и битрейт видео задаются по отдельности.")
                {
                    ErrorCode = ApiProblemCodes.InvalidValue,
                });
            }
        });

        RuleFor(x => x.Width).Custom((value, context) =>
            AddSideFailure(value, nameof(VideoTranscodeConfig.Width), "Ширина", context));
        RuleFor(x => x.Height).Custom((value, context) =>
            AddSideFailure(value, nameof(VideoTranscodeConfig.Height), "Высота", context));
    }

    private static void AddSideFailure(
        double? value,
        string property,
        string label,
        ValidationContext<VideoTranscodeConfig> context)
    {
        switch (TranscodeCatalog.Unit(value))
        {
            case SizeUnit.Scale when value is < TranscodeCatalog.MinScale or > TranscodeCatalog.MaxScale:
                context.AddFailure(new ValidationFailure(property,
                    $"{label}: доля от источника только от {TranscodeCatalog.MinPercent} до {TranscodeCatalog.MaxPercent}%.")
                {
                    ErrorCode = ApiProblemCodes.OutOfRange,
                    CustomState = new Dictionary<string, object?>
                    {
                        ["min"] = TranscodeCatalog.MinScale,
                        ["max"] = TranscodeCatalog.MaxScale,
                    },
                });
                break;

            case SizeUnit.Pixels when value > TranscodeCatalog.MaxSize:
                context.AddFailure(new ValidationFailure(property,
                    $"{label}: не больше {TranscodeCatalog.MaxSize} пикселей.")
                {
                    ErrorCode = ApiProblemCodes.OutOfRange,
                    CustomState = new Dictionary<string, object?>
                    {
                        ["max"] = TranscodeCatalog.MaxSize,
                    },
                });
                break;
        }
    }
}

internal sealed class AudioTranscodeConfigValidator : AbstractValidator<AudioTranscodeConfig>
{
    public AudioTranscodeConfigValidator()
    {
        RuleFor(x => x.Codec)
            .Must(codec => TranscodeCatalog.AudioCodecs.Contains(codec))
            .WithApi(ApiProblemCodes.UnsupportedValue,
                $"Аудиокодек не поддерживается. Доступны: {string.Join(", ", TranscodeCatalog.AudioCodecs)}.");

        RuleFor(x => x.SampleRate)
            .Must((audio, rate) => TranscodeCatalog.SampleRatesFor(audio.Codec).Contains(rate))
            .WithApi(ApiProblemCodes.UnsupportedValue,
                "Частота дискретизации не поддерживается выбранным аудиокодеком.");

        RuleFor(x => x.Channels)
            .InclusiveBetween(1, TranscodeCatalog.MaxChannels)
            .WithApi(ApiProblemCodes.OutOfRange,
                $"Число каналов должно быть от 1 до {TranscodeCatalog.MaxChannels}.",
                FluentRuleExtensions.RangeParams(1, TranscodeCatalog.MaxChannels));

        RuleFor(x => x.Bitrate)
            .InclusiveBetween(0, TranscodeCatalog.MaxBitrateBps)
            .When(x => x.Bitrate.HasValue)
            .WithApi(ApiProblemCodes.OutOfRange,
                $"Битрейт аудио должен быть от 0 до {TranscodeCatalog.MaxBitrateBps} бит/с.",
                FluentRuleExtensions.RangeParams(0, TranscodeCatalog.MaxBitrateBps));
    }
}
