namespace NtStreamer.Client.Shared.Services;

/// <summary>
/// Ширина окна хоста и её изменения. Реализация зависит от платформы: браузер слушает
/// <c>resize</c>, Desktop берёт размер из нативного окна Photino. Хосты без реализации
/// (например, MAUI) просто не регистрируют сервис - layout работает без автосворачивания.
/// </summary>
public interface IWindowViewport
{
    int Width { get; }

    event Action<int>? WidthChanged;

    /// <summary>Подключить источник событий. Вызывается после первого рендера layout.</summary>
    ValueTask StartAsync();
}
