using NtStreamer.Core.Abstractions;
using NtStreamer.Core.Abstractions.Telemetry;

namespace NtStreamer.Delivery.Common.Clients;

/// <summary>
/// Logical HTTP delivery client. Lives across requests until the idle TTL expires;
/// connection metrics are reported once per logical session.
/// </summary>
public sealed class TtlClientSession : ISubscriberIdentity
{
    private readonly ConnectionMetricsReporter _connection;
    private int _closed;

    public string SubscriberId { get; }
    public string ConnectionId => _connection.ConnectionId;
    public long DroppedPackets => 0;
    public DateTimeOffset LastSeenUtc { get; private set; }

    internal TtlClientSession(
        string subscriberId,
        ConnectionMetricsReporter connection,
        DateTimeOffset now)
    {
        SubscriberId = subscriberId;
        _connection = connection;
        LastSeenUtc = now;
    }

    public void Touch(DateTimeOffset now) => LastSeenUtc = now;

    public void ReportSent(int bytes)
    {
        if (bytes > 0 && Volatile.Read(ref _closed) == 0)
            _connection.Sent(bytes);
    }

    public void Close()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 0)
            _connection.Closed();
    }
}
