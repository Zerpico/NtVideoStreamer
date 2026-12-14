using System.Text.Json;
using FluentAssertions;
using NtStreamer.Application.Configuration;
using NtStreamer.Core.Configuration;

namespace NtStreamer.Core.Tests;

public class ServerConfigRtmpTests
{
    [Fact]
    public void CreateDefault_HasRtmpPort1935()
    {
        var config = new ServerConfig().CreateDefault();

        config.Rtmp.Port.Should().Be(1935);
    }

    [Fact]
    public void Serialization_RoundtripsRtmpPort()
    {
        var config = new ServerConfig().CreateDefault();
        config.Rtmp = new RtmpConfig(1940);

        var json = JsonSerializer.Serialize(config, SerializationConfigContext.Default.ServerConfig);
        var restored = JsonSerializer.Deserialize(json, SerializationConfigContext.Default.ServerConfig)!;

        restored.Rtmp.Port.Should().Be(1940);
        restored.Rtmp.LogLevel.Should().Be(LogLevelConfig.Info);
    }
}
