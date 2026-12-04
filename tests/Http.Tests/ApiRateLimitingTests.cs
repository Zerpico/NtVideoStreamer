using System.Net;
using FluentAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using NtStreamer.Http;

namespace Http.Tests;

public class ApiRateLimitingTests
{
    private static async Task<WebApplication> StartAsync(int burstLimit, int requestsPerSecond)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddProblemDetails();
        builder.Services.AddApiRateLimiting(burstLimit, requestsPerSecond);

        var app = builder.Build();
        app.UseRouting();
        app.UseRateLimiter();
        app.MapGet("/api/v1/channels", () => "ok");
        app.MapGet("/mse/{container}/{path}", () => "ok");
        app.MapGet("/apidocs", () => "ok");
        app.MapFallback(() => "index");
        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    [Fact]
    public async Task ApiOverLimit_Returns429WithRetryAfter()
    {
        await using var app = await StartAsync(burstLimit: 2, requestsPerSecond: 1);
        var client = app.GetTestClient();
        var ct = TestContext.Current.CancellationToken;

        (await client.GetAsync("/api/v1/channels", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.GetAsync("/API/v1/channels", ct)).StatusCode.Should().Be(HttpStatusCode.OK);
        var rejected = await client.GetAsync("/api/v1/channels", ct);

        rejected.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        rejected.Headers.RetryAfter.Should().NotBeNull();
        rejected.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
    }

    [Theory]
    [InlineData("/mse/fmp4/cam1")]
    [InlineData("/")]
    [InlineData("/channels/42")]
    [InlineData("/_framework/app.wasm")]
    [InlineData("/apidocs")]
    public async Task NonApiPaths_AreNotLimited(string path)
    {
        await using var app = await StartAsync(burstLimit: 1, requestsPerSecond: 1);
        var client = app.GetTestClient();
        var ct = TestContext.Current.CancellationToken;

        for (int i = 0; i < 5; i++)
        {
            (await client.GetAsync(path, ct)).StatusCode.Should().NotBe(HttpStatusCode.TooManyRequests);
        }
    }

    [Theory]
    [InlineData("192.168.1.10", "192.168.1.10")]
    [InlineData("::ffff:192.168.1.10", "192.168.1.10")]
    [InlineData("::1", "::1")]
    [InlineData("2001:db8:1:2:aaaa:bbbb:cccc:dddd", "2001:db8:1:2::/64")]
    public void ClientKey_GroupsIpv6ByPrefix(string address, string expected)
    {
        ApiRateLimiting.ClientKey(IPAddress.Parse(address)).Should().Be(expected);
    }

    [Fact]
    public void ClientKey_NoAddress()
    {
        ApiRateLimiting.ClientKey(null).Should().Be("unknown");
    }
}
