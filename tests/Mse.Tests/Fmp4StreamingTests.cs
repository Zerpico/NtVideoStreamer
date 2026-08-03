using SharpMP4.Builders;
using SharpMP4.Common;
using SharpMP4.Tracks;
using NtStreamer.Infrastructure.Bitstream;

namespace Mse.Tests;

public class Fmp4StreamingTests
{
    [Fact]
    public void TestFragmentedMp4Builder_CreatesInitSegment()
    {
        var output = new TestMp4Output();
        var builder = new FragmentedMp4Builder(output, maxFragmentLengthInMs: 1000);

        var videoTrack = new H264Track();
        builder.AddTrack(videoTrack);

        Assert.Equal(1u, videoTrack.TrackID);
    }

    [Fact]
    public void TestNalUnitReader_ExtractsNalus()
    {
        var annexB = new byte[]
        {
            0x00, 0x00, 0x00, 0x01, 0x67, 0x42, 0xC0, 0x1E,
            0x00, 0x00, 0x00, 0x01, 0x68, 0xCE, 0x38, 0x80,
            0x00, 0x00, 0x00, 0x01, 0x65, 0x88, 0x84, 0x00
        };

        var nalus = NalUnitReader.ExtractNalus(annexB);

        Assert.Equal(3, nalus.Count);
        Assert.Equal(0x67, nalus[0].Span[0]);
        Assert.Equal(0x68, nalus[1].Span[0]);
        Assert.Equal(0x65, nalus[2].Span[0]);
    }

    [Fact]
    public void TestMp4Output_ReceivesInitSegment()
    {
        var output = new TestMp4Output();
        
        Assert.Null(output.InitSegment);
        Assert.Equal(0, output.FragmentCount);

        var stream = output.GetStream(0);
        stream.Write(new byte[] { 0x00, 0x00, 0x00, 0x1C, 0x66, 0x74, 0x79, 0x70 });
        output.Flush(stream, 0);

        Assert.NotNull(output.InitSegment);
        Assert.Equal(8, output.InitSegment!.Length);
        Assert.Equal(0, output.FragmentCount);
    }

    [Fact]
    public void TestMp4Output_ReceivesMediaFragments()
    {
        var output = new TestMp4Output();

        var stream1 = output.GetStream(1);
        stream1.Write(new byte[] { 0x00, 0x00, 0x00, 0x18, 0x6D, 0x6F, 0x6F, 0x66 });
        output.Flush(stream1, 1);

        var stream2 = output.GetStream(2);
        stream2.Write(new byte[] { 0x00, 0x00, 0x00, 0x18, 0x6D, 0x64, 0x61, 0x74 });
        output.Flush(stream2, 2);

        Assert.Null(output.InitSegment);
        Assert.Equal(2, output.FragmentCount);
        Assert.Equal(8, output.Fragments[0].Length);
        Assert.Equal(8, output.Fragments[1].Length);
    }

    [Fact]
    public void TestNalUnitReader_WithRealServerPackets()
    {
        var packet = new byte[]
        {
            0x00, 0x00, 0x00, 0x01, 0x67, 0x64, 0x00, 0x1F,
            0xAC, 0xD9, 0x40, 0x50, 0x05, 0xBB, 0x01, 0x10,
            0x00, 0x00, 0x03, 0x03, 0xE9, 0x00, 0x00, 0xEA,
            0x60, 0x10, 0x00, 0x00, 0x03, 0x01, 0xF4, 0x00,
            0x00, 0x3A, 0x98, 0x07, 0x8C, 0x18, 0xCB, 0x20,
            0x00, 0x00, 0x00, 0x01, 0x68, 0xEE, 0x38, 0x80
        };

        var nalus = NalUnitReader.ExtractNalus(packet);

        Assert.Equal(2, nalus.Count);
        Assert.Equal(36, nalus[0].Length);
        Assert.Equal(4, nalus[1].Length);
    }
}

public class TestMp4Output : IMp4Output
{
    public byte[]? InitSegment { get; private set; }
    public List<byte[]> Fragments { get; } = new();
    public int FragmentCount => Fragments.Count;
    public IMp4Logger Logger { get; set; } = new DefaultMp4Logger();

    private MemoryStream? _currentStream;

    public Stream GetStream(uint sequenceNumber)
    {
        _currentStream = new MemoryStream();
        return _currentStream;
    }

    public void Flush(Stream stream, uint sequenceNumber)
    {
        if (stream is MemoryStream ms)
        {
            var data = ms.ToArray();
            if (sequenceNumber == 0)
            {
                InitSegment = data;
            }
            else
            {
                Fragments.Add(data);
            }
        }
    }
}
