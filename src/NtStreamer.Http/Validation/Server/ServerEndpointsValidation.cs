using FluentValidation;
using FluentValidation.Results;
using NtStreamer.Http.Infrastructure;
using NtStreamer.Http.Validation.FluentValidation;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Requests;
using NtStreamer.SDK.Problems;

namespace NtStreamer.Http.Validation.Server;

internal sealed class ServerEndpointsRequestValidator : AbstractValidator<ServerEndpointsRequest>
{
    private static readonly StreamTransport[] AllowedProtocols =
        [StreamTransport.Http, StreamTransport.Rtsp, StreamTransport.Rtmp];

    public ServerEndpointsRequestValidator()
    {
        RuleFor(x => x.Protocols).Custom((protocols, context) =>
        {
            if (protocols is null || protocols.Count == 0)
            {
                context.AddFailure(Failure("protocols", ApiProblemCodes.Required, "Укажите хотя бы один протокол."));
                return;
            }

            if (!protocols.All(protocol => AllowedProtocols.Contains(protocol.Name)))
            {
                context.AddFailure(Failure("protocols", ApiProblemCodes.UnsupportedValue,
                    "Поддерживаются только протоколы HTTP, RTSP и RTMP.",
                    new Dictionary<string, object?> { ["allowed"] = new[] { "http", "rtsp", "rtmp" } }));
            }

            if (protocols.Any(protocol => protocol.Port == 0))
            {
                context.AddFailure(Failure("protocols.port", ApiProblemCodes.OutOfRange,
                    "Порты протоколов должны быть от 1 до 65535.",
                    FluentRuleExtensions.RangeParams(1, 65535)));
            }
        });
    }

    private static ValidationFailure Failure(
        string field,
        string code,
        string message,
        IReadOnlyDictionary<string, object?>? parameters = null) =>
        new(field, message)
        {
            ErrorCode = code,
            CustomState = parameters,
        };
}

/// <summary>Endpoint-валидатор запроса изменения портов сервера.</summary>
internal sealed class ServerEndpointsValidation : IEndpointRequestValidator
{
    private readonly ServerEndpointsRequestValidator _validator = new();

    public ApiValidationResult? Validate(object argument) =>
        argument is ServerEndpointsRequest request
            ? _validator.Validate(request).ToApiValidationResult()
            : null;
}
