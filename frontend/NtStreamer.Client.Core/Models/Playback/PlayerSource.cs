using NtStreamer.SDK.Models;

namespace NtStreamer.Client.Core.Models.Playback;

/// <summary>
/// Один способ воспроизведения канала: транспорт, абсолютный адрес (собранный из точек входа
/// сервера) и, для MSE, MIME с codec-строкой. Клиент выбирает из кандидатов тот источник,
/// который поддерживает его платформенный плеер (см. <c>IPlayerFactory</c> в Client.Ui).
/// </summary>
/// <param name="Transport">Транспорт доставки.</param>
/// <param name="Url">Абсолютный адрес потока: ws(s)://… для MSE, rtsp://… для нативного плеера.</param>
/// <param name="Mime">MIME для MediaSource (только MSE); null, если контейнер не MSE.</param>
public sealed record PlayerSource(StreamTransport Transport, string Url, string? Mime = null);
