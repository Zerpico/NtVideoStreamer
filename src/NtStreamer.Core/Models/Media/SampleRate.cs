using System.Text.Json;
using System.Text.Json.Serialization;

namespace NtStreamer.Core.Models;

/// <summary> Частота дискретизации, Гц. <c>default</c> - не задана; в JSON - число </summary>
[JsonConverter(typeof(SampleRateJsonConverter))]
public readonly record struct SampleRate : IComparable<SampleRate>
{
    public const int MinHz = 1000;
    public const int MaxHz = 768_000;

    public static readonly SampleRate Hz8000 = new(8000);
    public static readonly SampleRate Hz11025 = new(11_025);
    public static readonly SampleRate Hz12000 = new(12_000);
    public static readonly SampleRate Hz16000 = new(16_000);
    public static readonly SampleRate Hz22050 = new(22_050);
    public static readonly SampleRate Hz24000 = new(24_000);
    public static readonly SampleRate Hz32000 = new(32_000);
    public static readonly SampleRate Hz44100 = new(44_100);
    public static readonly SampleRate Hz48000 = new(48_000);
    public static readonly SampleRate Hz96000 = new(96_000);

    public SampleRate(int hz)
    {
        if (hz is < MinHz or > MaxHz)
        {
            throw new ArgumentOutOfRangeException(nameof(hz), hz, $"Частота дискретизации - от {MinHz} до {MaxHz} Гц.");
        }

        Hz = hz;
    }

    public int Hz { get; }

    public bool IsEmpty => Hz == 0;

    public static bool TryCreate(long hz, out SampleRate rate)
    {
        rate = hz is >= MinHz and <= MaxHz ? new SampleRate((int)hz) : default;
        return !rate.IsEmpty;
    }

    public int CompareTo(SampleRate other) => Hz.CompareTo(other.Hz);

    public override string ToString() => $"{Hz} Hz";
}

public sealed class SampleRateJsonConverter : JsonConverter<SampleRate>
{
    public override SampleRate Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int hz) && SampleRate.TryCreate(hz, out var rate)
            ? rate
            : throw new JsonException($"Частота дискретизации - целое от {SampleRate.MinHz} до {SampleRate.MaxHz} Гц.");

    public override void Write(Utf8JsonWriter writer, SampleRate value, JsonSerializerOptions options) =>
        writer.WriteNumberValue(value.Hz);
}
