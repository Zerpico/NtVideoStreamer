namespace NtStreamer.SDK;

/// <summary>
/// Карта «фича - с какой версии сервера она есть»: опора на <c>ServerInfoResponse.Version</c>.
/// Это удобство, а не проверка запроса; версию, которую не разобрать, считаем непонимающей.</summary>
public static class ServerFeatures
{
    /// <summary>Относительный размер кадра (дроби в <c>Width</c>/<c>Height</c>).</summary>
    private static readonly Version RelativeSizes = new(0, 9, 9);

    /// <summary>Потолок битрейта и качество потока (<c>MaxBitrate</c>/<c>Quality</c>).</summary>
    private static readonly Version RateControl = new(0, 9, 10);

    /// <summary>Принимает ли сервер этой версии дроби вместо пикселей. Неизвестная версия - нет.</summary>
    public static bool SupportsRelativeSizes(Version? serverVersion) => From(serverVersion, RelativeSizes);

    /// <summary>Принимает ли сервер этой версии потолок битрейта и качество. Неизвестная версия - нет.</summary>
    public static bool SupportsRateControl(Version? serverVersion) => From(serverVersion, RateControl);

    private static bool From(Version? serverVersion, Version feature) =>
        serverVersion is { } version && version >= feature;
}
