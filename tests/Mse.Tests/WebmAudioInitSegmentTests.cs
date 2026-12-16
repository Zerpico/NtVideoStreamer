using System.Text;
using FluentAssertions;
using NtStreamer.Codec.Media;
using NtStreamer.Codec.Muxer.Webm;
using NtStreamer.Core.Models;

namespace Mse.Tests;

/// <summary>
/// Регрессия на WebM с аудио: init-сегмент (EBML+Tracks) нельзя отдавать раньше первого
/// видео-keyframe - иначе VP9-трек пишется с PixelWidth/Height = 0, и браузер отсоединяет
/// SourceBuffer на append. Опережающее аудио до keyframe тоже игнорируется.
/// </summary>
public class WebmAudioInitSegmentTests
{
    [Fact]
    public void InitSegment_IsDeferredUntilVideoKeyframe_HasRealDimensions()
    {
        var vp9 = new Vp9Track { Index = 0, TrackId = "v0" }; // размеры ещё не разобраны
        var opus = new OpusTrack { Index = 1, TrackId = "a1" };

        var segments = new List<byte[]>();
        using var muxer = new WebmMuxer(targetClusterDurationMs: 1000, lease => segments.AddBytes(lease));
        muxer.InitializeTrack(vp9);
        muxer.InitializeTrack(opus);

        // Аудио приходит раньше видео-keyframe - init-сегмент отдавать нельзя.
        muxer.ProcessPacket(PooledMediaPacket.Create(new byte[10], CodecType.OPUS, 1, TimeSpan.Zero));
        segments.Should().BeEmpty("init must wait for the video keyframe so dimensions are known");

        // Канал разбирает размеры из keyframe до доставки подписчику.
        vp9.SetDimensions(1920, 1080, 30);
        var vp9KeyFrame = new byte[] { 0x82, 0x49, 0x83, 0x42, 0x00, 0x00, 0x00, 0x00 };
        muxer.ProcessPacket(PooledMediaPacket.Create(vp9KeyFrame, CodecType.VP9, 0, TimeSpan.Zero, isKeyPacket: true));

        segments.Should().NotBeEmpty();
        var init = segments[0];
        var initAscii = Encoding.ASCII.GetString(init);
        initAscii.Should().Contain("V_VP9");
        initAscii.Should().Contain("A_OPUS");

        // PixelWidth (EBML 0xB0, 2-байтовый размер) = 1920 (0x0780).
        IndexOf(init, new byte[] { 0xB0, 0x82, 0x07, 0x80 })
            .Should().BeGreaterThanOrEqualTo(0, "the video track must carry real dimensions, not 0x0");
    }

    private static int IndexOf(byte[] haystack, byte[] needle)
    {
        for (var i = 0; i + needle.Length <= haystack.Length; i++)
        {
            var match = true;
            for (var j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j])
                {
                    match = false;
                    break;
                }
            }
            if (match) return i;
        }
        return -1;
    }
}
