using System;
using System.Buffers.Binary;
using NtStreamer.Rtp;
using Xunit;

namespace NtStreamer.Rtsp.Tests;

/// <summary>
/// Тесты построения RTCP Sender Report (для A/V-синхронизации) и разбора входящих RR/SR.
/// </summary>
public class RtcpTests
{
    [Fact]
    public void WriteSenderReport_ProducesValidHeaderAndFields()
    {
        Span<byte> sr = stackalloc byte[Rtcp.SenderReportSize];
        int n = Rtcp.WriteSenderReport(sr, ssrc: 0x11223344, ntp: 0xAAAAAAAA_BBBBBBBB,
            rtpTimestamp: 0xDEADBEEF, packetCount: 100, octetCount: 20000);

        Assert.Equal(28, n);
        Assert.Equal(0x80, sr[0]);                 // V=2,P=0,RC=0
        Assert.Equal(Rtcp.PtSenderReport, sr[1]);  // PT=200
        Assert.Equal(6, BinaryPrimitives.ReadUInt16BigEndian(sr.Slice(2))); // length = 28/4 - 1
        Assert.Equal(0x11223344u, BinaryPrimitives.ReadUInt32BigEndian(sr.Slice(4)));
        Assert.Equal(0xAAAAAAAAu, BinaryPrimitives.ReadUInt32BigEndian(sr.Slice(8)));   // NTP сек
        Assert.Equal(0xBBBBBBBBu, BinaryPrimitives.ReadUInt32BigEndian(sr.Slice(12)));  // NTP доля
        Assert.Equal(0xDEADBEEFu, BinaryPrimitives.ReadUInt32BigEndian(sr.Slice(16)));  // RTP ts
        Assert.Equal(100u, BinaryPrimitives.ReadUInt32BigEndian(sr.Slice(20)));
        Assert.Equal(20000u, BinaryPrimitives.ReadUInt32BigEndian(sr.Slice(24)));
    }

    [Fact]
    public void ToNtpTimestamp_EpochPlusOneSecond_HasSecondsOne()
    {
        var oneSecondAfterEpoch = new DateTime(1900, 1, 1, 0, 0, 1, DateTimeKind.Utc);
        ulong ntp = Rtcp.ToNtpTimestamp(oneSecondAfterEpoch);

        Assert.Equal(1u, (uint)(ntp >> 32));        // секунды
        Assert.Equal(0u, (uint)(ntp & 0xFFFFFFFF)); // доля
    }

    [Fact]
    public void ParseReports_ReceiverReport_ExtractsBlock()
    {
        // RR с одним report-блоком: header(4)+reporterSsrc(4)+block(24) = 32 байта = 8 слов.
        var rr = new byte[32];
        rr[0] = 0x81;                 // V=2, RC=1
        rr[1] = Rtcp.PtReceiverReport;
        BinaryPrimitives.WriteUInt16BigEndian(rr.AsSpan(2), 7); // length = 32/4 - 1
        BinaryPrimitives.WriteUInt32BigEndian(rr.AsSpan(4), 0xCAFEBABE); // reporter SSRC

        // report-блок начинается с offset 8
        BinaryPrimitives.WriteUInt32BigEndian(rr.AsSpan(8), 0x11223344); // source SSRC (наш поток)
        rr[12] = 0x40;               // fraction lost = 64/256 = 25%
        rr[13] = 0x00; rr[14] = 0x00; rr[15] = 0x05; // cumulative lost = 5
        BinaryPrimitives.WriteUInt32BigEndian(rr.AsSpan(20), 1234); // interarrival jitter (offset 8+12)

        var reports = Rtcp.ParseReports(rr);

        Assert.Single(reports);
        var rb = reports[0];
        Assert.Equal(Rtcp.PtReceiverReport, rb.PacketType);
        Assert.Equal(0xCAFEBABEu, rb.ReporterSsrc);
        Assert.Equal(0x11223344u, rb.SourceSsrc);
        Assert.Equal(0x40, rb.FractionLost);
        Assert.Equal(5, rb.CumulativeLost);
        Assert.Equal(1234u, rb.Jitter);
    }

    [Fact]
    public void ParseReports_NonReportPacket_ReturnsEmpty()
    {
        // SDES (PT=202) без report-блоков - пропускается.
        var sdes = new byte[] { 0x81, 202, 0x00, 0x01, 0xDE, 0xAD, 0xBE, 0xEF };
        Assert.Empty(Rtcp.ParseReports(sdes));
    }

    [Fact]
    public void ParseReports_Garbage_DoesNotThrow()
    {
        var garbage = new byte[] { 0x01, 0x02, 0x03 };
        Assert.Empty(Rtcp.ParseReports(garbage));
    }
}
