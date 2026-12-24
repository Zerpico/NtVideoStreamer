using FluentValidation;
using FluentValidation.Results;
using NtStreamer.Core.Models;
using NtStreamer.Http.Validation.FluentValidation;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Problems;

namespace NtStreamer.Http.Validation.Channels;

/// <summary>Общие правила источника-генератора, действующие во всех версиях API.</summary>
internal sealed class GeneratorSourceConfigValidator : AbstractValidator<GeneratorSourceConfig>
{
    public GeneratorSourceConfigValidator()
    {
        RuleFor(x => x.Width)
            .InclusiveBetween(GeneratorLimits.MinSide, GeneratorLimits.MaxSide)
            .WithApi(ApiProblemCodes.OutOfRange,
                $"Ширина генератора должна быть от {GeneratorLimits.MinSide} до {GeneratorLimits.MaxSide} пикселей.",
                FluentRuleExtensions.RangeParams(GeneratorLimits.MinSide, GeneratorLimits.MaxSide))
            .Must(width => width % 2 == 0)
            .WithApi(ApiProblemCodes.InvalidValue, "Ширина генератора должна быть чётной (YUV 4:2:0).");

        RuleFor(x => x.Height)
            .InclusiveBetween(GeneratorLimits.MinSide, GeneratorLimits.MaxSide)
            .WithApi(ApiProblemCodes.OutOfRange,
                $"Высота генератора должна быть от {GeneratorLimits.MinSide} до {GeneratorLimits.MaxSide} пикселей.",
                FluentRuleExtensions.RangeParams(GeneratorLimits.MinSide, GeneratorLimits.MaxSide))
            .Must(height => height % 2 == 0)
            .WithApi(ApiProblemCodes.InvalidValue, "Высота генератора должна быть чётной (YUV 4:2:0).");

        RuleFor(x => x.Fps)
            .InclusiveBetween(GeneratorLimits.MinFps, GeneratorLimits.MaxFps)
            .WithApi(ApiProblemCodes.OutOfRange,
                $"Частота кадров должна быть от {GeneratorLimits.MinFps} до {GeneratorLimits.MaxFps} fps.",
                FluentRuleExtensions.RangeParams(GeneratorLimits.MinFps, GeneratorLimits.MaxFps));

        RuleFor(x => x.Pattern)
            .Must(pattern => Enum.IsDefined(pattern))
            .WithApi(ApiProblemCodes.UnsupportedValue, "Неизвестный паттерн генератора.");
    }
}

/// <summary>Правила генератора, добавленные в API v2: битрейт и качество кодирования.</summary>
internal sealed class GeneratorSourceConfigV2Validator : AbstractValidator<GeneratorSourceConfig>
{
    public GeneratorSourceConfigV2Validator()
    {
        Include(new GeneratorSourceConfigValidator());

        RuleFor(x => x.Bitrate)
            .InclusiveBetween(0, TranscodeCatalog.MaxBitrateBps)
            .When(x => x.Bitrate.HasValue)
            .WithApi(ApiProblemCodes.OutOfRange,
                $"Битрейт должен быть от 0 до {TranscodeCatalog.MaxBitrateBps} бит/с.",
                FluentRuleExtensions.RangeParams(0, TranscodeCatalog.MaxBitrateBps));

        RuleFor(x => x.MaxBitrate)
            .InclusiveBetween(0, TranscodeCatalog.MaxBitrateBps)
            .When(x => x.MaxBitrate.HasValue)
            .WithApi(ApiProblemCodes.OutOfRange,
                $"Потолок битрейта должен быть от 0 до {TranscodeCatalog.MaxBitrateBps} бит/с.",
                FluentRuleExtensions.RangeParams(0, TranscodeCatalog.MaxBitrateBps));

        RuleFor(x => x.Quality)
            .InclusiveBetween(TranscodeCatalog.MinQuality, TranscodeCatalog.MaxQuality)
            .When(x => x.Quality.HasValue)
            .WithApi(ApiProblemCodes.OutOfRange,
                $"Качество должно быть от {TranscodeCatalog.MinQuality} до {TranscodeCatalog.MaxQuality}.",
                FluentRuleExtensions.RangeParams(TranscodeCatalog.MinQuality, TranscodeCatalog.MaxQuality));

        RuleFor(x => x.Quality).Custom((quality, context) =>
        {
            var generator = context.InstanceToValidate;
            if (quality is not null && (generator.Bitrate is > 0 || generator.MaxBitrate is > 0))
            {
                context.AddFailure(new ValidationFailure(nameof(GeneratorSourceConfig.Quality),
                    "Качество и битрейт задаются по отдельности.")
                {
                    ErrorCode = ApiProblemCodes.InvalidValue,
                });
            }
        });
    }
}

/// <summary>Общие правила файлового источника, действующие во всех версиях API.</summary>
internal sealed class FileSourceConfigValidator : AbstractValidator<FileSourceConfig>
{
    public FileSourceConfigValidator()
    {
        RuleFor(x => x.StorageFileId)
            .NotNull()
            .WithApi(ApiProblemCodes.Required,
                "Файл источника задаётся идентификатором медиахранилища.");
    }
}

/// <summary>Правила файлового источника в API v2: дополнительно проверяется перекодирование.</summary>
internal sealed class FileSourceConfigV2Validator : AbstractValidator<FileSourceConfig>
{
    public FileSourceConfigV2Validator()
    {
        Include(new FileSourceConfigValidator());

        RuleFor(x => x.Transcoding!)
            .SetValidator(new TranscodingConfigValidator())
            .When(x => x.Transcoding is not null);
    }
}

/// <summary>Правила источника-устройства: камера обязательна, перекодирование проверяется всегда.</summary>
internal sealed class DeviceSourceConfigValidator : AbstractValidator<DeviceSourceConfig>
{
    public DeviceSourceConfigValidator()
    {
        RuleFor(x => x.VideoDeviceId)
            .NotEmpty()
            .WithApi(ApiProblemCodes.Required, "Выберите камеру.");

        RuleFor(x => x.Transcoding!)
            .SetValidator(new TranscodingConfigValidator())
            .When(x => x.Transcoding is not null);
    }
}
