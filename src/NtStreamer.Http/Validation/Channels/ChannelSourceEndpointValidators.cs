using NtStreamer.Http.Infrastructure;
using NtStreamer.Http.Validation.FluentValidation;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Problems;

namespace NtStreamer.Http.Validation.Channels;

/// <summary>Валидация источника канала для устаревшего API v1.</summary>
internal sealed class ChannelSourceV1Validator : IEndpointRequestValidator
{
    private readonly GeneratorSourceConfigValidator _generator = new();
    private readonly FileSourceConfigValidator _file = new();
    private readonly DeviceSourceConfigValidator _device = new();

    public ApiValidationResult? Validate(object argument) =>
        argument is SourceConfig source ? ValidateSource(source) : null;

    private ApiValidationResult ValidateSource(SourceConfig source) => source switch
    {
        GeneratorSourceConfig generator => _generator.Validate(generator).ToApiValidationResult(),
        FileSourceConfig file => _file.Validate(file).ToApiValidationResult(),
        DeviceSourceConfig device => _device.Validate(device).ToApiValidationResult(),
        _ => UnknownSource(),
    };

    private static ApiValidationResult UnknownSource() =>
        new ApiValidationResult().Add("source", ApiProblemCodes.UnsupportedValue, "Неизвестный тип источника.");
}

/// <summary>Валидация источника канала для актуального API v2.</summary>
internal sealed class ChannelSourceV2Validator : IEndpointRequestValidator
{
    private readonly GeneratorSourceConfigV2Validator _generator = new();
    private readonly FileSourceConfigV2Validator _file = new();
    private readonly DeviceSourceConfigValidator _device = new();

    public ApiValidationResult? Validate(object argument) =>
        argument is SourceConfig source ? ValidateSource(source) : null;

    private ApiValidationResult ValidateSource(SourceConfig source) => source switch
    {
        GeneratorSourceConfig generator => _generator.Validate(generator).ToApiValidationResult(),
        FileSourceConfig file => _file.Validate(file).ToApiValidationResult(),
        DeviceSourceConfig device => _device.Validate(device).ToApiValidationResult(),
        _ => UnknownSource(),
    };

    private static ApiValidationResult UnknownSource() =>
        new ApiValidationResult().Add("source", ApiProblemCodes.UnsupportedValue, "Неизвестный тип источника.");
}
