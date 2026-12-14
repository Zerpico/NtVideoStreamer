namespace NtStreamer.Rtmp.Protocol;

public sealed record Amf0Command(string Name, double TransactionId, IReadOnlyList<Amf0Value> Arguments);
