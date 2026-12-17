using FluentAssertions;
using NtStreamer.Codec.Muxer.Fmp4;
using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Models;

namespace Codec.Tests;

public class MjpegMuxerTests
{
    private const string TestFramesPath = @"E:\testVideo\frames\jpg";
    private const int TestWidth = 1920;
    private const int TestHeight = 1080;
    private const double TestFps = 25.0;
    private const int TestFrameCount = 20;

    [Fact]
    public void MjpegTrack_CreatesValidMp4()
    {
        var fragments = new List<byte[]>();
        var engine = new Fmp4Muxer(300, data => fragments.AddBytes(data));

        var track = new TestVideoTrack
        {
            Index = 0,
            TrackId = "v0",
            Width = TestWidth,
            Height = TestHeight,
            FrameRate = TestFps,
            TimebaseDen = 90000
        };

        engine.InitializeTrack(track);

        var jpgFiles = GetTestFrames(TestFrameCount);

        for (int i = 0; i < jpgFiles.Length; i++)
        {
            var jpegData = File.ReadAllBytes(jpgFiles[i]);
            var timestamp = TimeSpan.FromSeconds(i / TestFps);

            var packet = PooledMediaPacket.Create(
                jpegData,
                CodecType.MJPEG,
                streamIndex: 0,
                timestamp,
                isKeyPacket: true);

            engine.ProcessPacket(packet);
        }

        engine.Flush();
        engine.Dispose();

        fragments.Should().NotBeEmpty("должны быть сгенерированы фрагменты MP4");

        var initSegment = fragments[0];
        initSegment.Length.Should().BeGreaterThan(0, "init segment не должен быть пустым");

        var initBoxes = Mp4BoxReader.ReadTopLevelBoxTypes(initSegment);
        initBoxes.Should().Contain("ftyp", "должен содержать ftyp box");
        initBoxes.Should().Contain("moov", "должен содержать moov box");

        if (fragments.Count > 1)
        {
            var firstFragment = fragments[1];
            var fragmentBoxes = Mp4BoxReader.ReadTopLevelBoxTypes(firstFragment);
            fragmentBoxes.Should().Contain("moof", "фрагмент должен содержать moof box");
            fragmentBoxes.Should().Contain("mdat", "фрагмент должен содержать mdat box");
        }
    }

    [Fact]
    public void MjpegTrack_SavesMp4ToFile()
    {
        var jpgFiles = GetTestFrames(TestFrameCount);
        var outputPath = Path.Combine(Path.GetTempPath(), $"ntstreamer_mjpeg_{Guid.NewGuid():N}.mp4");

        try
        {
            var fragments = new List<byte[]>();
            using var engine = new Fmp4Muxer(300, data => fragments.AddBytes(data));

            var track = new TestVideoTrack
            {
                Index = 0,
                TrackId = "v0",
                Width = TestWidth,
                Height = TestHeight,
                FrameRate = TestFps,
                TimebaseDen = 90000
            };

            engine.InitializeTrack(track);

            for (int i = 0; i < jpgFiles.Length; i++)
            {
                var jpegData = File.ReadAllBytes(jpgFiles[i]);
                var timestamp = TimeSpan.FromSeconds(i / TestFps);

                var packet = PooledMediaPacket.Create(
                    jpegData,
                    CodecType.MJPEG,
                    streamIndex: 0,
                    timestamp,
                    isKeyPacket: true);

                engine.ProcessPacket(packet);
            }

            engine.Flush();

            using var fs = File.Create(outputPath);
            foreach (var fragment in fragments)
            {
                fs.Write(fragment, 0, fragment.Length);
            }

            fs.Flush();
            new FileInfo(outputPath).Length.Should().BeGreaterThan(0, "MP4 файл не должен быть пустым");
        }
        finally
        {
            File.Delete(outputPath);
        }
    }

    [Fact]
    public void MjpegTrack_ParsesDimensionsFromJpeg()
    {
        var jpgFiles = GetTestFrames(1);

        var jpegData = File.ReadAllBytes(jpgFiles[0]);

        var track = new MjpegTrack(0, 0, 90000, 3600);

        track.Width.Should().Be(0, "Width должен быть 0 до обработки");
        track.Height.Should().Be(0, "Height должен быть 0 до обработки");

        track.ProcessSample(jpegData, out var output, out var isRandomAccessPoint);

        output.Should().NotBeNull();
        isRandomAccessPoint.Should().BeTrue();
        track.Width.Should().BeGreaterThan(0, "Width должен быть определён из JPEG");
        track.Height.Should().BeGreaterThan(0, "Height должен быть определён из JPEG");
    }

    [Fact]
    public void MjpegTrack_UsesExplicitDimensions()
    {
        var jpegData = File.ReadAllBytes(GetTestFrames(1)[0]);

        const ushort explicitWidth = 1920;
        const ushort explicitHeight = 1080;
        var track = new MjpegTrack(explicitWidth, explicitHeight, 90000, 3600);

        track.Width.Should().Be(explicitWidth);
        track.Height.Should().Be(explicitHeight);

        track.ProcessSample(jpegData, out _, out _);

        track.Width.Should().Be(explicitWidth, "Width не должен измениться");
        track.Height.Should().Be(explicitHeight, "Height не должен измениться");
    }

    private static string[] GetTestFrames(int count)
    {
        if (!Directory.Exists(TestFramesPath))
            Assert.Skip($"Нет тестовых кадров в {TestFramesPath}");

        var files = Directory.GetFiles(TestFramesPath, "*.jpg")
            .OrderBy(f => f)
            .Take(count)
            .ToArray();

        if (files.Length < count)
            Assert.Skip($"В {TestFramesPath} нужно минимум {count} кадров, найдено {files.Length}");

        return files;
    }

    private class TestVideoTrack : VideoTrack
    {
        public override CodecType CodecType => CodecType.MJPEG;
        public override string SdpCodecName => "JPEG";
        public override bool IsConfigReady => true;
        public override string BuildSdpMediaSection(int rtpPayloadType) => string.Empty;

        public new int Width { get; set; }
        public new int Height { get; set; }
        public new double FrameRate { get; set; }
    }
}
