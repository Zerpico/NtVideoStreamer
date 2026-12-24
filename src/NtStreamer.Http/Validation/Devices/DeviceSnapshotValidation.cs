using FluentValidation;
using FluentValidation.Results;
using NtStreamer.Http.Infrastructure;
using NtStreamer.Http.Mappers;
using NtStreamer.Http.Validation.FluentValidation;
using NtStreamer.SDK.Problems;

namespace NtStreamer.Http.Validation.Devices;

/// <summary>Query-параметры запроса снимка камеры.</summary>
internal sealed class DeviceSnapshotRequest
{
    public int? Width { get; set; }
    public int? Height { get; set; }
    public string? Format { get; set; }
}

internal sealed class DeviceSnapshotRequestValidator : AbstractValidator<DeviceSnapshotRequest>
{
    public DeviceSnapshotRequestValidator()
    {
        RuleFor(x => x.Width)
            .GreaterThan(0)
            .When(x => x.Width.HasValue)
            .WithApi(ApiProblemCodes.OutOfRange, "Ширина должна быть положительной.",
                new Dictionary<string, object?> { ["min"] = 1 });

        RuleFor(x => x.Height)
            .GreaterThan(0)
            .When(x => x.Height.HasValue)
            .WithApi(ApiProblemCodes.OutOfRange, "Высота должна быть положительной.",
                new Dictionary<string, object?> { ["min"] = 1 });

        RuleFor(x => x.Format).Custom((format, context) =>
        {
            if (!string.IsNullOrWhiteSpace(format) && !DeviceDtoMapper.TryParseVideoFormat(format.Trim(), out _))
            {
                context.AddFailure(new ValidationFailure(nameof(DeviceSnapshotRequest.Format),
                    $"Неизвестный формат кадра «{format}».")
                {
                    ErrorCode = ApiProblemCodes.UnsupportedValue,
                });
            }
        });
    }
}

internal sealed class DeviceSnapshotValidation : IEndpointRequestValidator
{
    private readonly DeviceSnapshotRequestValidator _validator = new();

    public ApiValidationResult? Validate(object argument) =>
        argument is DeviceSnapshotRequest request
            ? _validator.Validate(request).ToApiValidationResult()
            : null;
}
