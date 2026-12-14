namespace NtStreamer.Rtmp.Protocol;

public sealed class Amf0Value
{
    public Amf0Type Type { get; private init; }
    public double Number { get; private init; }
    public bool Boolean { get; private init; }
    public string? String { get; private init; }
    public IReadOnlyList<KeyValuePair<string, Amf0Value>>? Properties { get; private init; }
    public IReadOnlyList<Amf0Value>? Items { get; private init; }

    public static Amf0Value Of(double value) => new() { Type = Amf0Type.Number, Number = value };

    public static Amf0Value Of(string value) => new() { Type = Amf0Type.String, String = value };

    public static Amf0Value Of(bool value) => new() { Type = Amf0Type.Boolean, Boolean = value };

    public static Amf0Value Null { get; } = new() { Type = Amf0Type.Null };

    public static Amf0Value Undefined { get; } = new() { Type = Amf0Type.Undefined };

    public static Amf0Value Object(IReadOnlyDictionary<string, Amf0Value> values) => new()
    {
        Type = Amf0Type.Object,
        Properties = values.ToList()
    };

    public static Amf0Value EcmaArray(IReadOnlyDictionary<string, Amf0Value> values) => new()
    {
        Type = Amf0Type.EcmaArray,
        Properties = values.ToList()
    };

    public static Amf0Value StrictArray(IReadOnlyList<Amf0Value> items) => new()
    {
        Type = Amf0Type.StrictArray,
        Items = items
    };
}
