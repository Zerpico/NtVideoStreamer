using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using NtStreamer.Http.Infrastructure;
using NtStreamer.SDK.Problems;

namespace Http.Tests;

public class ApiProblemsTests
{
    [Fact]
    public void ValidationProblem_ContainsCodeTraceAndStructuredViolations()
    {
        var httpContext = new DefaultHttpContext { TraceIdentifier = "trace-1" };
        httpContext.Request.Path = "/api/v1/channels";
        var validation = new ApiValidationResult()
            .Add("path", ApiProblemCodes.Required, "Поле обязательно для заполнения.")
            .Add("width", ApiProblemCodes.OutOfRange, "Значение должно быть от 16 до 7680.",
                new Dictionary<string, object?> { ["min"] = 16, ["max"] = 7680 });

        var problem = ApiProblems.Create(
            httpContext,
            StatusCodes.Status400BadRequest,
            ApiProblemCodes.ValidationFailed,
            "Ошибка валидации",
            "Проверьте заполнение полей.",
            validation.Violations);

        problem.Status.Should().Be(400);
        problem.Type.Should().Be("https://ntstreamer.local/problems/validation-failed");
        problem.Instance.Should().Be("/api/v1/channels");
        problem.Extensions["code"].Should().Be(ApiProblemCodes.ValidationFailed);
        problem.Extensions["traceId"].Should().Be("trace-1");

        var errors = problem.Extensions["errors"].Should().BeOfType<Dictionary<string, string[]>>().Subject;
        errors["path"].Should().ContainSingle().Which.Should().Contain("обязательно");

        using var json = JsonDocument.Parse(JsonSerializer.Serialize(problem, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        var violations = json.RootElement.GetProperty("violations");
        violations.GetArrayLength().Should().Be(2);
        violations[1].GetProperty("field").GetString().Should().Be("width");
        violations[1].GetProperty("code").GetString().Should().Be(ApiProblemCodes.OutOfRange);
        violations[1].GetProperty("params").GetProperty("min").GetInt32().Should().Be(16);
        violations[1].GetProperty("params").GetProperty("max").GetInt32().Should().Be(7680);
    }

    [Fact]
    public void ApiException_UsesServerCodeAndFallbackForOldServer()
    {
        var problem = new ProblemResponse
        {
            Status = 409,
            Title = "Channel already exists",
            Detail = "Канал уже есть",
            Code = ApiProblemCodes.ChannelAlreadyExists,
            TraceId = "trace-2",
            Errors = new Dictionary<string, string[]> { ["path"] = ["Имя занято."] },
            Violations = [new ProblemViolation("path", ApiProblemCodes.InvalidValue, "Имя занято.")],
        };

        var exception = NtStreamerApiException.FromResponse(HttpStatusCode.Conflict, problem);

        exception.StatusCode.Should().Be(HttpStatusCode.Conflict);
        exception.Code.Should().Be(ApiProblemCodes.ChannelAlreadyExists);
        exception.TraceId.Should().Be("trace-2");
        exception.Detail.Should().Be("Канал уже есть");
        exception.ViolationsByField["path"].Should().ContainSingle();

        var oldServer = NtStreamerApiException.FromResponse(HttpStatusCode.InternalServerError, null);
        oldServer.Code.Should().Be(ApiProblemCodes.ServerError);
        oldServer.TraceId.Should().BeNull();
    }
}
