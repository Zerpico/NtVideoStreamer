using FluentAssertions;
using NtStreamer.Rtmp.Protocol;

namespace Rtmp.Tests;

public class Amf0Tests
{
    [Fact]
    public void WriterReader_RoundtripsConnectCommand()
    {
        var writer = new Amf0Writer();
        writer.WriteString("connect");
        writer.WriteNumber(1);
        writer.WriteObject(new Dictionary<string, Amf0Value>
        {
            ["app"] = Amf0Value.Of("live"),
            ["objectEncoding"] = Amf0Value.Of(0)
        });

        Amf0Reader.TryReadCommand(writer.ToArray(), out var command).Should().BeTrue();

        command.Name.Should().Be("connect");
        command.TransactionId.Should().Be(1);
        command.Arguments[0].Properties!.Single(p => p.Key == "app").Value.String.Should().Be("live");
    }

    [Fact]
    public void Reader_SkipsUnknownReferenceAndKeepsParsing()
    {
        var bytes = new byte[]
        {
            0x03,                         // object
            0x00, 0x01, (byte)'a',        // "a"
            0x07, 0x00, 0x00,             // reference
            0x00, 0x01, (byte)'b',        // "b"
            0x00, 0x40, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, // 2.0
            0x00, 0x00, 0x09              // object end
        };

        Amf0Reader.TryReadValue(bytes, out var value, out _).Should().BeTrue();
        value.Properties!.Single(p => p.Key == "b").Value.Number.Should().Be(2.0);
    }

    [Fact]
    public void Writer_UsesLongStringForLargeString()
    {
        var text = new string('x', 70_000);
        var writer = new Amf0Writer();
        writer.WriteString(text);

        var bytes = writer.ToArray();
        bytes[0].Should().Be(0x0C);
        Amf0Reader.TryReadValue(bytes, out var value, out _).Should().BeTrue();
        value.String.Should().Be(text);
    }

    [Fact]
    public void WriterReader_RoundtripsEcmaArrayAndStrictArray()
    {
        var writer = new Amf0Writer();
        writer.WriteEcmaArray(new Dictionary<string, Amf0Value>
        {
            ["code"] = Amf0Value.Of("ok"),
            ["index"] = Amf0Value.Of(3)
        });
        writer.WriteValue(Amf0Value.StrictArray([Amf0Value.Of(1), Amf0Value.Null]));

        Amf0Reader.TryReadValue(writer.ToArray(), out var ecma, out var read);
        Amf0Reader.TryReadValue(writer.ToArray().AsSpan(read), out var array, out _);

        ecma.Type.Should().Be(Amf0Type.EcmaArray);
        ecma.Properties!.Single(p => p.Key == "code").Value.String.Should().Be("ok");
        array.Items!.Should().HaveCount(2);
        array.Items[1].Type.Should().Be(Amf0Type.Null);
    }

    [Fact]
    public void Reader_ReturnsFalseForTruncatedValue()
    {
        Amf0Reader.TryReadValue(new byte[] { 0x00, 0x01 }, out _, out _).Should().BeFalse();
    }
}
