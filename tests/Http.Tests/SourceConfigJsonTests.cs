using System.Text.Json;
using FluentAssertions;
using NtStreamer.Http.Validation.Channels;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Problems;
using NtStreamer.SDK.Serialization;

namespace Http.Tests;

public class SourceConfigJsonTests
{
    [Fact]
    public void NestedSourceWrapper_IsRejectedInsteadOfUsingDefaults()
    {
        const string json = """
        {
          "type": "generator",
          "path": "string",
          "enabled": true,
          "source": {
            "type": "generator",
            "width": 0,
            "height": 0
          }
        }
        """;

        var deserialize = () => JsonSerializer.Deserialize<SourceConfig>(json, NtStreamerJsonOptions.Create());

        deserialize.Should().Throw<JsonException>().WithMessage("*source*");
    }

    [Fact]
    public void FlatGeneratorWithZeroWidth_IsDeserializedAndReportedByValidator()
    {
        const string json = """
        {
          "type": "generator",
          "path": "string",
          "enabled": true,
          "width": 0,
          "height": 0,
          "fps": 25,
          "pattern": "box"
        }
        """;

        var source = JsonSerializer.Deserialize<SourceConfig>(json, NtStreamerJsonOptions.Create());
        source.Should().BeOfType<GeneratorSourceConfig>().Which.Width.Should().Be(0);

        var validation = new ChannelSourceV2Validator().Validate(source);

        validation.Should().NotBeNull();
        validation!.Violations.Should().Contain(violation =>
            violation.Field == "width" && violation.Code == ApiProblemCodes.OutOfRange);
        validation.Violations.Should().Contain(violation =>
            violation.Field == "height" && violation.Code == ApiProblemCodes.OutOfRange);
    }

    [Fact]
    public void Generator_WithOmittedNonNullableFields_IsRejected()
    {
        const string json = """
        {
          "type": "generator",
          "path": "camera-1",
          "enabled": true
        }
        """;

        var deserialize = () => JsonSerializer.Deserialize<SourceConfig>(json, NtStreamerJsonOptions.Create());

        deserialize.Should().Throw<JsonException>();
    }

    [Fact]
    public void AudioTranscode_WithOmittedNonNullableFields_IsRejected()
    {
        const string json = """
        {
          "type": "device",
          "path": "camera-1",
          "enabled": true,
          "videoDeviceId": "cam-1",
          "transcoding": {
            "audio": {}
          }
        }
        """;

        var deserialize = () => JsonSerializer.Deserialize<SourceConfig>(json, NtStreamerJsonOptions.Create());

        deserialize.Should().Throw<JsonException>();
    }
}
