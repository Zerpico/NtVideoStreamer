namespace NtStreamer.SDK;

/// <summary>Карта поддерживаемых фич</summary>
public static class ServerFeatures
{
    /// <summary>Поддерживает дроби вместо пикселей (Относительный размер кадра)</summary>
    public static bool SupportsRelativeSizes(Version? serverVersion) => From(serverVersion, new(0, 9, 9));

    /// <summary>Поддерживает потолок битрейта и качество</summary>
    public static bool SupportsRateControl(Version? serverVersion) => From(serverVersion, new(0, 9, 10));

    private static bool From(Version? serverVersion, Version feature) =>
        serverVersion is { } version && version >= feature;
}
