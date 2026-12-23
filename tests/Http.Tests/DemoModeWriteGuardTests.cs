using System.Net;
using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Core.Access;
using NtStreamer.Http;
using NtStreamer.SDK;

namespace Http.Tests;

public class DemoModeWriteGuardTests
{
    private static async Task<WebApplication> StartAsync(bool demoMode)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddProblemDetails();
        builder.Services.AddSingleton<IServerAccessPolicy>(new ServerAccessPolicy(demoMode));

        var app = builder.Build();
        app.UseRouting();
        app.UseMiddleware<DemoModeWriteGuardMiddleware>();
        app.MapGet("/api/v1/channels", () => Results.Ok("read"));
        app.MapMethods("/api/v1/channels", [HttpMethods.Options], () => Results.Ok("preflight"));
        app.MapPost("/api/v1/channels", () => Results.Ok("written"));
        app.MapPut("/api/v1/channels/{path}", () => Results.Ok("written"));
        app.MapPatch("/api/v1/channels/{path}/enable", () => Results.Ok("written"));
        app.MapDelete("/api/v1/channels/{path}", () => Results.Ok("written"));
        app.MapPost("/hubs/metrics/channels/negotiate", () => Results.Ok("negotiated"));
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    [Theory]
    [InlineData("POST", "/api/v1/channels")]
    [InlineData("PUT", "/api/v1/channels/cam1")]
    [InlineData("PATCH", "/api/v1/channels/cam1/enable")]
    [InlineData("DELETE", "/api/v1/channels/cam1")]
    public async Task DemoMode_RejectsEveryMutatingApiMethod(string method, string path)
    {
        await using var app = await StartAsync(demoMode: true);
        using var request = new HttpRequestMessage(new HttpMethod(method), path)
        {
            Content = new StringContent("{\"path\":\"cam1\"}")
        };

        using var response = await app.GetTestClient().SendAsync(request, TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        body.RootElement.GetProperty("status").GetInt32().Should().Be(403);
        body.RootElement.GetProperty("title").GetString().Should().Be(DemoModeProblem.Title);
        body.RootElement.GetProperty("detail").GetString().Should().Be(DemoModeProblem.Detail);
        body.RootElement.GetProperty("code").GetString().Should().Be(ApiErrorCodes.DemoMode);
    }

    [Fact]
    public async Task DemoMode_AllowsReadsPreflightAndSignalRTransport()
    {
        await using var app = await StartAsync(demoMode: true);
        var client = app.GetTestClient();
        var ct = TestContext.Current.CancellationToken;

        (await client.GetAsync("/api/v1/channels", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/v1/channels");
        (await client.SendAsync(preflight, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsync("/hubs/metrics/channels/negotiate", null, ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task NormalMode_AllowsMutations()
    {
        await using var app = await StartAsync(demoMode: false);
        using var response = await app.GetTestClient().PostAsync(
            "/api/v1/channels", new StringContent("{}"), TestContext.Current.CancellationToken);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("false", false)]
    [InlineData("0", false)]
    [InlineData("true", true)]
    [InlineData("TRUE", true)]
    [InlineData("1", true)]
    public void EnvironmentValue_IsParsedStrictly(string? value, bool expected)
    {
        ServerAccessPolicy.ParseDemoMode(value).Should().Be(expected);
    }

    [Theory]
    [InlineData("yes")]
    [InlineData("on")]
    [InlineData("2")]
    public void InvalidEnvironmentValue_StopsStartup(string value)
    {
        Action parse = () => ServerAccessPolicy.ParseDemoMode(value);
        parse.Should().Throw<InvalidOperationException>();
    }
}
