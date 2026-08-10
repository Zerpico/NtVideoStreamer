using System.Text;
using FluentAssertions;
using NtStreamer.Codec.Media;
using NtStreamer.Codec.Muxer;
using NtStreamer.Core.Models;

namespace Codec.Tests;

public class Tx3gMuxerTests
{
    private const string TestFramesPath = @"E:\testVideo\frames\jpg";

    private const int VideoIndex = 0;
    private const int SubtitleIndex = 1;

    private const int Width = 640;
    private const int Height = 360;
    private const double Fps = 25.0;
    private const ulong FragmentMs = 300;

    // Кадры видео для тестов — произвольные байты: MjpegTrack с явно заданными размерами
    // JPEG не разбирает, а мьюксеру содержимое кадра безразлично.
    private static byte[] FakeFrame(int index) => Enumerable.Range(0, 64).Select(i => (byte)(index + i)).ToArray();

    private sealed record Cue(double StartSeconds, double DurationSeconds, string Text);

    /// <summary>
    /// Прогнать через мьюксер <paramref name="frameCount"/> видеокадров и заданные реплики.
    /// Реплики подаются в тот момент, когда видео до них дошло, — как это делает реальный
    /// источник.
    /// </summary>
    private static List<byte[]> Mux(int frameCount, IReadOnlyList<Cue> cues, bool withSubtitleTrack = true)
    {
        var segments = new List<byte[]>();
        using var engine = new Fmp4MuxerEngine(FragmentMs, data => segments.Add(data));

        engine.InitializeTrack(new FakeVideoTrack(Width, Height, Fps)
        {
            Index = VideoIndex,
            TrackId = "v0",
            TimebaseDen = 90000
        });

        if (withSubtitleTrack)
        {
            engine.InitializeTrack(new TimedTextTrack
            {
                Index = SubtitleIndex,
                TrackId = "s0",
                Width = Width,
                Height = Height
            });
        }

        var pending = new Queue<Cue>(cues);

        for (int i = 0; i < frameCount; i++)
        {
            var timestamp = TimeSpan.FromSeconds(i / Fps);

            using (var packet = PooledMediaPacket.Create(FakeFrame(i), CodecType.MJPEG, VideoIndex, timestamp, isKeyPacket: true))
            {
                engine.ProcessPacket(packet);
            }

            while (withSubtitleTrack && pending.Count > 0 && pending.Peek().StartSeconds <= timestamp.TotalSeconds)
            {
                var cue = pending.Dequeue();
                using var cuePacket = PooledMediaPacket.Create(
                    Encoding.UTF8.GetBytes(cue.Text),
                    CodecType.MOV_TEXT,
                    SubtitleIndex,
                    TimeSpan.FromSeconds(cue.StartSeconds),
                    isKeyPacket: true);
                cuePacket.Duration = TimeSpan.FromSeconds(cue.DurationSeconds);
                engine.ProcessPacket(cuePacket);
            }
        }

        engine.Flush();
        return segments;
    }

    [Fact]
    public void Tx3gSampleEntry_HasSpecCompliantLayout()
    {
        var init = Mux(frameCount: 50, [new Cue(0.5, 1.0, "Привет")])[0];

        var trak = Fmp4FragmentReader.FindTrakByHandler(init, "sbtl");
        trak.Should().NotBeNull("в moov должна быть дорожка с хендлером sbtl");

        var stsd = Mp4BoxReader.FindPath(init, trak!, "mdia", "minf", "stbl", "stsd");
        stsd.Should().NotBeNull();

        var entries = Mp4BoxReader.ReadSampleEntries(init, stsd!);
        var tx3g = entries.FirstOrDefault(e => e.Type == "tx3g");
        tx3g.Should().NotBeNull("sample entry субтитров должен иметь тип tx3g");

        // tx3g наследует SampleEntry, а не FullBox: первые 6 байт тела — нулевой reserved,
        // затем data_reference_index. Именно здесь ошибается TextSampleEntrytx3gDup из SharpMP4,
        // поэтому проверка побайтовая.
        var reserved = init[tx3g!.BodyStart..(tx3g.BodyStart + 6)];
        reserved.Should().AllBeEquivalentTo((byte)0, "reserved[6] в SampleEntry должен быть нулевым");

        Mp4BoxReader.ReadUInt16(init, tx3g.BodyStart + 6)
            .Should().Be(1, "data_reference_index должен быть 1");

        // Дальше: displayFlags(4) + justification(2) + bg rgba(4) + RectRecord(8) + StyleRecord(12) = 30,
        // а следом обязательный бокс 'ftab'.
        const int fixedFieldsLength = 6 + 2 + 4 + 2 + 4 + 8 + 12;
        var trailing = Mp4BoxReader.ReadBoxes(init, tx3g.BodyStart + fixedFieldsLength, tx3g.End);
        trailing.Should().ContainSingle(b => b.Type == "ftab",
            "после фиксированных полей tx3g должен идти ровно один бокс ftab — если смещение не сходится, раскладка нарушена");
    }

    [Fact]
    public void InitSegment_ContainsSubtitleTrack()
    {
        var init = Mux(frameCount: 50, [new Cue(0.5, 1.0, "Привет")])[0];

        Mp4BoxReader.ReadTopLevelBoxTypes(init).Should().Contain("moov");

        var moov = Mp4BoxReader.FindPath(init, "moov")!;
        Mp4BoxReader.FindAll(init, moov, "trak").Should().HaveCount(2, "видео и субтитры");

        var trak = Fmp4FragmentReader.FindTrakByHandler(init, "sbtl");
        trak.Should().NotBeNull();

        var minf = Mp4BoxReader.FindPath(init, trak!, "mdia", "minf");
        minf.Should().NotBeNull();
        Mp4BoxReader.ReadBoxes(init, minf!).Should().Contain(b => b.Type == "nmhd",
            "у текстовой дорожки media header — nmhd");
    }

    [Fact]
    public void SparseCues_DoNotStallVideoFragments()
    {
        // Пять секунд видео и всего две реплики. Если разрежённый текстовый трек тормозит
        // выдачу, фрагментов будет на порядок меньше, чем без субтитров.
        var cues = new[] { new Cue(1.0, 1.5, "Первая"), new Cue(3.5, 1.0, "Вторая") };

        var withSubtitles = Mux(frameCount: 125, cues);
        var withoutSubtitles = Mux(frameCount: 125, cues, withSubtitleTrack: false);

        var videoTrackId = Fmp4FragmentReader.FindTrackIdByHandler(withSubtitles[0], "vide")!.Value;

        var videoFragmentsWith = Fmp4FragmentReader.Read(withSubtitles).Count(f => f.TrackId == videoTrackId);
        var videoFragmentsWithout = Fmp4FragmentReader.Read(withoutSubtitles)
            .Count(f => f.TrackId == Fmp4FragmentReader.FindTrackIdByHandler(withoutSubtitles[0], "vide")!.Value);

        videoFragmentsWithout.Should().BeGreaterThan(10, "пять секунд по 300 мс — это больше десяти фрагментов");
        videoFragmentsWith.Should().BeCloseTo(videoFragmentsWithout, 2,
            "добавление разрежённой текстовой дорожки не должно задерживать выдачу видео");
    }

    [Fact]
    public void GapsAreFilledWithEmptySamples()
    {
        var cues = new[] { new Cue(1.0, 1.5, "Первая"), new Cue(3.5, 1.0, "Вторая") };
        var segments = Mux(frameCount: 125, cues);

        var subtitleTrackId = Fmp4FragmentReader.FindTrackIdByHandler(segments[0], "sbtl")!.Value;
        var fragments = Fmp4FragmentReader.Read(segments).Where(f => f.TrackId == subtitleTrackId).ToList();

        fragments.Should().NotBeEmpty("текстовая дорожка должна получить свои фрагменты");

        // Дорожка обязана быть непрерывной: начало каждого фрагмента — ровно сумма
        // длительностей всех предыдущих.
        ulong expectedStart = 0;
        foreach (var fragment in fragments)
        {
            fragment.BaseMediaDecodeTime.Should().Be(expectedStart, "в текстовой дорожке не должно быть разрывов");
            expectedStart += fragment.TotalDuration;
        }

        var samples = fragments.SelectMany(f => f.Samples).ToList();

        samples.Should().Contain(s => s.Length == 2 && s[0] == 0 && s[1] == 0,
            "паузы между репликами закрываются пустыми сэмплами 00 00");

        foreach (var cue in cues)
        {
            var expected = Tx3gTrack.Frame(cue.Text);
            samples.Should().Contain(s => s.SequenceEqual(expected), $"реплика «{cue.Text}» должна попасть в mdat");
        }

        // Ни один сэмпл не должен быть короче двухбайтового поля длины.
        samples.Should().OnlyContain(s => s.Length >= 2);
    }

    [Fact]
    public void Tx3gMuxer_SavesMp4ToFile()
    {
        if (!Directory.Exists(TestFramesPath))
            Assert.Skip($"Нет тестовых кадров в {TestFramesPath}");

        var jpgFiles = Directory.GetFiles(TestFramesPath, "*.jpg").OrderBy(f => f).Take(125).ToArray();
        if (jpgFiles.Length == 0)
            Assert.Skip($"Нет тестовых кадров в {TestFramesPath}");

        var outputPath = @"E:\testVideo\output_subtitle_test.mp4";
        var segments = new List<byte[]>();
        using var engine = new Fmp4MuxerEngine(FragmentMs, data => segments.Add(data));

        // Ширину и высоту не задаём — MjpegTrack возьмёт их из первого настоящего JPEG.
        engine.InitializeTrack(new FakeVideoTrack(0, 0, Fps)
        {
            Index = VideoIndex,
            TrackId = "v0",
            TimebaseDen = 90000
        });
        engine.InitializeTrack(new TimedTextTrack { Index = SubtitleIndex, TrackId = "s0" });

        var cues = new Queue<Cue>([
            new Cue(0.5, 1.5, "Первая реплика"),
            new Cue(2.5, 1.5, "Вторая реплика"),
            new Cue(4.0, 1.0, "Третья реплика")
        ]);

        for (int i = 0; i < jpgFiles.Length; i++)
        {
            var timestamp = TimeSpan.FromSeconds(i / Fps);

            using (var packet = PooledMediaPacket.Create(File.ReadAllBytes(jpgFiles[i]), CodecType.MJPEG, VideoIndex, timestamp, isKeyPacket: true))
            {
                engine.ProcessPacket(packet);
            }

            while (cues.Count > 0 && cues.Peek().StartSeconds <= timestamp.TotalSeconds)
            {
                var cue = cues.Dequeue();
                using var cuePacket = PooledMediaPacket.Create(
                    Encoding.UTF8.GetBytes(cue.Text), CodecType.MOV_TEXT, SubtitleIndex,
                    TimeSpan.FromSeconds(cue.StartSeconds), isKeyPacket: true);
                cuePacket.Duration = TimeSpan.FromSeconds(cue.DurationSeconds);
                engine.ProcessPacket(cuePacket);
            }
        }

        engine.Flush();

        using (var fs = File.Create(outputPath))
        {
            foreach (var segment in segments)
                fs.Write(segment, 0, segment.Length);
        }

        new FileInfo(outputPath).Length.Should().BeGreaterThan(0, "MP4 файл не должен быть пустым");
    }

    /// <summary>
    /// Видеотрек для тестов. Размеры выставляются через protected-сеттеры базового класса,
    /// иначе мьюксер прочитает нули (как это происходит в MjpegMuxerTests, где свойства
    /// перекрыты через new).
    /// </summary>
    private sealed class FakeVideoTrack : VideoTrack
    {
        public FakeVideoTrack(int width, int height, double frameRate)
        {
            Width = width;
            Height = height;
            FrameRate = frameRate;
        }

        public override CodecType CodecType => CodecType.MJPEG;
        public override string SdpCodecName => "JPEG";
        public override bool IsConfigReady => true;
        public override string BuildSdpMediaSection(int rtpPayloadType) => string.Empty;
    }
}
