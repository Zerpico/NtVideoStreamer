using System;
using NtStreamer.Codec.Media;
using Xunit;

namespace NtStreamer.Codec.Tests;

/// <summary>
/// Тесты inband-конфигурации треков:
///   * AAC — восстановление AudioSpecificConfig из ADTS-заголовка;
///   * H.265 — извлечение VPS/SPS/PPS из Annex-B access unit.
/// </summary>
public class TrackConfigTests
{
    // ─────────────────────────────── AAC / ADTS ───────────────────────────────

    [Fact]
    public void Aac_TryUpdateFromAccessUnit_ParsesAdtsHeader()
    {
        // AAC-LC (profile=1 → AOT=2), 44100 Гц (freqIndex=4), стерео (channelConfig=2).
        byte profile = 1, freqIndex = 4, channelConfig = 2;
        byte b2 = (byte)((profile << 6) | (freqIndex << 2) | ((channelConfig >> 2) & 0x01));
        byte b3 = (byte)((channelConfig & 0x03) << 6);
        var adts = new byte[] { 0xFF, 0xF1, b2, b3, 0x00, 0x00, 0x00, /* payload */ 0x21, 0x22 };

        var track = new AACTrack { Index = 1, TrackId = "trackID=1" };
        bool changed = track.TryUpdateFromAccessUnit(adts);

        Assert.True(changed);
        Assert.True(track.IsConfigReady);
        Assert.Equal(44100, track.SampleRate);
        Assert.Equal(2, track.Channels);
        // ASC: AOT(5)=2, freqIdx(4)=4, chanCfg(4)=2 → 0x12, 0x10.
        Assert.Equal(new byte[] { 0x12, 0x10 }, track.AudioSpecificConfig);
    }

    [Fact]
    public void Aac_TryUpdateFromAccessUnit_IgnoresRawAac()
    {
        // «Сырой» AAC AU (как в mp4) без ADTS-синквода — обновления не происходит.
        var raw = new byte[] { 0x21, 0x1A, 0x05, 0x00 };
        var track = new AACTrack { Index = 1, TrackId = "trackID=1" };

        Assert.False(track.TryUpdateFromAccessUnit(raw));
        Assert.False(track.IsConfigReady);
    }

    [Fact]
    public void Aac_Configure_FromContainer_IsConfigReady()
    {
        var track = new AACTrack { Index = 1, TrackId = "trackID=1" };
        track.Configure(48000, 2, new byte[] { 0x11, 0x90 });

        Assert.True(track.IsConfigReady);
        Assert.Equal(48000, track.SampleRate);
        Assert.Equal(2, track.Channels);
        var sdp = track.BuildSdpMediaSection(97);
        Assert.Contains("config=1190", sdp);
    }

    // ─────────────────────────────── H.265 NALU ───────────────────────────────

    [Fact]
    public void H265_TryUpdateFromAccessUnit_ExtractsVpsSpsPps()
    {
        var vps = HevcNalu(32, 0xAA, 0xBB);
        var sps = HevcNalu(33, 0xCC, 0xDD);
        var pps = HevcNalu(34, 0xEE);

        var au = Concat(StartCode, vps, StartCode, sps, StartCode, pps);

        var track = new H265Track { Index = 0, TrackId = "trackID=0" };
        bool changed = track.TryUpdateFromAccessUnit(au);

        Assert.True(changed);
        Assert.True(track.IsConfigReady);
        Assert.Equal(vps, track.Vps);
        Assert.Equal(sps, track.Sps);
        Assert.Equal(pps, track.Pps);
    }

    [Fact]
    public void H265_TryUpdateFromAccessUnit_NoParameterSets_NoChange()
    {
        // NAL-юнит типа 1 (TRAIL_R, не параметрический) — конфиг не меняется.
        var slice = HevcNalu(1, 0x01, 0x02, 0x03);
        var au = Concat(StartCode, slice);

        var track = new H265Track { Index = 0, TrackId = "trackID=0" };
        Assert.False(track.TryUpdateFromAccessUnit(au));
        Assert.False(track.IsConfigReady);
    }

    // ─────────────────────────────── helpers ───────────────────────────────

    private static readonly byte[] StartCode = { 0x00, 0x00, 0x00, 0x01 };

    /// <summary>HEVC NALU: 2-байтный заголовок (type в (b0&gt;&gt;1)&amp;0x3F, layerId=0, tid+1=1) + payload.</summary>
    private static byte[] HevcNalu(int nalType, params byte[] payload)
    {
        var nalu = new byte[2 + payload.Length];
        nalu[0] = (byte)((nalType & 0x3F) << 1); // forbidden=0, type, layerId high=0
        nalu[1] = 0x01;                          // layerId low=0, tid_plus1=1
        Array.Copy(payload, 0, nalu, 2, payload.Length);
        return nalu;
    }

    private static byte[] Concat(params byte[][] parts)
    {
        int len = 0;
        foreach (var p in parts) len += p.Length;
        var result = new byte[len];
        int o = 0;
        foreach (var p in parts) { Array.Copy(p, 0, result, o, p.Length); o += p.Length; }
        return result;
    }
}
