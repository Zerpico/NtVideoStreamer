using System.Text.Json;
using FluentAssertions;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;
using NtStreamer.SDK.Serialization;

namespace FrontendShared.Tests;

/// <summary>
/// Правила сериализации контрактов: enum'ы уходят строками (camelCase) и читаются
/// без учёта регистра — так старые/новые клиенты понимают друг друга.
/// </summary>
public class EnumJsonSerializationTests
{
    private static readonly JsonSerializerOptions Options = NtStreamerJsonOptions.Create();

    [Fact]
    public void Enums_SerializeAsCamelCaseStrings()
    {
        var response = new PlaybackOptionsResponse
        {
            Options = new[]
            {
                new PlaybackOptionResponse
                {
                    Id = "mse-webm",
                    Transport = StreamTransport.Ws,
                    Container = StreamContainer.Webm,
                    Path = "/mse/webm/ch",
                    Tracks = new[]
                    {
                        new PlaybackTrackResponse { Index = 0, MediaType = MediaType.Video, CodecType = CodecType.VP9 }
                    }
                }
            }
        };

        var json = JsonSerializer.Serialize(response, Options);

        json.Should().Contain("\"transport\":\"ws\"");
        json.Should().Contain("\"container\":\"webm\"");
        json.Should().Contain("\"mediaType\":\"video\"");
        json.Should().Contain("\"codecType\":\"vp9\"");
    }

    [Fact]
    public void EnumStrings_ReadCaseInsensitively()
    {
        const string json = """
        {
          "options": [
            {
              "id": "mse-fmp4",
              "transport": "WS",
              "container": "FMP4",
              "path": "/mse/fmp4/ch",
              "tracks": [
                { "index": 0, "mediaType": "VIDEO", "codecType": "H264" },
                { "index": 1, "mediaType": "Audio", "codecType": "pcm_alaw" }
              ]
            }
          ]
        }
        """;

        var parsed = JsonSerializer.Deserialize<PlaybackOptionsResponse>(json, Options);

        parsed.Should().NotBeNull();
        var option = parsed!.Options[0];
        option.Transport.Should().Be(StreamTransport.Ws);
        option.Container.Should().Be(StreamContainer.Fmp4);
        option.Tracks[0].MediaType.Should().Be(MediaType.Video);
        option.Tracks[0].CodecType.Should().Be(CodecType.H264);
        option.Tracks[1].MediaType.Should().Be(MediaType.Audio);
        option.Tracks[1].CodecType.Should().Be(CodecType.PCM_ALAW);
    }
}
