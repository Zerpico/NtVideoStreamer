// using Microsoft.Extensions.Logging;
// using Microsoft.Extensions.Logging.Abstractions;
// using NtStreamer.Application;
// using NtStreamer.Core.Abstractions;
// using NtStreamer.Core.Models;

// namespace NtStreamer.Sources.FileSink;

// /// <summary>
// /// Простейшая реализация <see cref="MediaSubscriberBase"/> - пишет ВИДЕО-трек
// /// "как есть" в файл. Аудио и прочие треки игнорируются.
// ///
// /// Поведение:
// ///   * Подписывается только на ОДИН трек (видео), переданный в конструкторе.
// ///   * Если кодек H.264 / H.265, файл сохраняется в формате Annex-B (.h264 / .h265):
// ///       - если пакет уже в Annex-B (начинается со start-code 00 00 00 01) -
// ///         пишется как есть;
// ///       - если AVCC (4-байтные length-префиксы) - длины заменяются на start-code;
// ///       - перед первым ключевым кадром в файл сбрасываются SPS/PPS (и VPS для H.265),
// ///         взятые из <see cref="H264Track"/>/<see cref="H265Track"/>. Это нужно,
// ///         чтобы получившийся файл можно было открыть VLC/ffplay без внешнего SDP.
// ///   * Для прочих кодеков пакеты пишутся "as-is" (сырыми байтами).
// ///
// /// Использование:
// /// <code>
// /// var sub = new FileVideoSinkSubscriber(channel, "dump.h264", videoTrackIndex: 0);
// /// channel.Subscribe(sub);
// /// // ... позже ...
// /// sub.Dispose(); // закроет файл и отпишет
// /// </code>
// ///
// /// Это пример демонстрации API <see cref="MediaSubscriberBase"/>:
// /// никаких пересжатий, никакого RTP/контейнера - просто запись.
// /// </summary>
// public sealed class FileVideoSinkSubscriber : MediaSubscriberBase
// {
//     private static readonly byte[] AnnexBStartCode = { 0x00, 0x00, 0x00, 0x01 };

//     private readonly FileStream _file;
//     private readonly MediaTrack _track;
//     private readonly object _writeLock = new();
//     private bool _parameterSetsWritten;
//     private long _bytesWritten;

//     /// <param name="channel">Канал, к которому подключаемся.</param>
//     /// <param name="filePath">Путь к файлу-приёмнику (например "dump.h264").</param>
//     /// <param name="videoTrackIndex">Индекс видео-трека внутри канала.</param>
//     /// <param name="queueCapacity">Глубина очереди подписчика.</param>
//     /// <param name="logger">Логгер.</param>
//     public FileVideoSinkSubscriber(
//         IMediaChannel channel,
//         string filePath,
//         int videoTrackIndex,
//         int queueCapacity = 256,
//         ILogger<FileVideoSinkSubscriber>? logger = null)
//         : base(
//             channel,
//             subscriberId: $"file-sink:{filePath}",
//             trackIndices: new[] { videoTrackIndex },
//             queueCapacity: queueCapacity,
//             logger: logger ?? NullLogger<FileVideoSinkSubscriber>.Instance)
//     {
//         if (string.IsNullOrWhiteSpace(filePath))
//             throw new ArgumentException("filePath required", nameof(filePath));

//         var dir = Path.GetDirectoryName(Path.GetFullPath(filePath));
//         if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
//             Directory.CreateDirectory(dir);

//         // Берём метаданные трека один раз: они могут поменяться (Changed),
//         // но для простоты примера достаточно текущей ссылки на трек.
//         _track = channel.GetTrackByIndex(videoTrackIndex)
//                  ?? throw new InvalidOperationException(
//                      $"Track index {videoTrackIndex} not found on channel '{channel.Path}'.");

//         if (_track.MediaType != MediaType.Video)
//             throw new InvalidOperationException(
//                 $"Track {_track.Index} is not video (it is {_track.MediaType}).");

//         _file = new FileStream(filePath, FileMode.Create, FileAccess.Write, FileShare.Read, 64 * 1024);

//         Logger.LogInformation(
//             "FileVideoSink '{File}' opened for channel '{Path}', track {Idx} ({Codec})",
//             filePath, channel.Path, _track.Index, _track.CodecType);
//     }

//     /// <summary> Сколько байт уже записано на диск. </summary>
//     public long BytesWritten => Interlocked.Read(ref _bytesWritten);

//     /// <inheritdoc/>
//     protected override ValueTask SendPacketAsync(PooledMediaPacket packet, CancellationToken cancellationToken)
//     {
//         // Доставка в один писатель -> синхронная запись допустима, к тому же
//         // воркер MediaSubscriberBase обещает single-reader -> lock на всякий случай.
//         lock (_writeLock)
//         {
//             // Перед самым первым keyframe - записать parameter sets, если они есть.
//             if (!_parameterSetsWritten && packet.IsKeyPacket)
//             {
//                 WriteParameterSets();
//                 _parameterSetsWritten = true;
//             }

//             WritePacket(packet);
//         }
//         return ValueTask.CompletedTask;
//     }

//     /// <summary>
//     /// Записать SPS/PPS (+VPS для H.265) каждый со стартовым кодом Annex-B,
//     /// чтобы файл был самодостаточен и проигрывался без внешнего SDP.
//     /// </summary>
//     private void WriteParameterSets()
//     {
//         _track.CodecType == CodecType.H264
//         switch (_track.CodecType)
//         {
//             case CodecType.H264:
//                 WriteWithStartCode(h264.Sps);
//                 WriteWithStartCode(h264.Pps);
//                 break;

//             case H265Track h265:
//                 WriteWithStartCode(h265.Vps);
//                 WriteWithStartCode(h265.Sps);
//                 WriteWithStartCode(h265.Pps);
//                 break;
//         }
//     }

//     /// <summary>
//     /// Универсальная запись пакета в файл.
//     /// Для H264/H265 умеем превращать AVCC -> Annex-B (если требуется),
//     /// для остальных кодеков - просто дамп байт.
//     /// </summary>
//     private void WritePacket(PooledMediaPacket packet)
//     {
//         var data = packet.Data;
//         if (data.IsEmpty) return;

//         bool needAnnexBConversion = _track.CodecType is CodecType.H264 or CodecType.HEVC;

//         if (needAnnexBConversion && !LooksLikeAnnexB(data))
//         {
//             // AVCC: [4 byte BE length][NALU][4 byte BE length][NALU]...
//             WriteAvccAsAnnexB(data);
//         }
//         else
//         {
//             _file.Write(data);
//             Interlocked.Add(ref _bytesWritten, data.Length);
//         }
//     }

//     private void WriteAvccAsAnnexB(ReadOnlySpan<byte> data)
//     {
//         int i = 0;
//         while (i + 4 <= data.Length)
//         {
//             int len = (data[i] << 24) | (data[i + 1] << 16) | (data[i + 2] << 8) | data[i + 3];
//             i += 4;
//             if (len <= 0 || i + len > data.Length) break;

//             _file.Write(AnnexBStartCode);
//             _file.Write(data.Slice(i, len));
//             Interlocked.Add(ref _bytesWritten, AnnexBStartCode.Length + len);
//             i += len;
//         }
//     }

//     private void WriteWithStartCode(byte[]? nalu)
//     {
//         if (nalu == null || nalu.Length == 0) return;
//         _file.Write(AnnexBStartCode);
//         _file.Write(nalu);
//         Interlocked.Add(ref _bytesWritten, AnnexBStartCode.Length + nalu.Length);
//     }

//     private static bool LooksLikeAnnexB(ReadOnlySpan<byte> data)
//     {
//         if (data.Length < 3) return false;
//         if (data[0] == 0 && data[1] == 0 && data[2] == 1) return true;
//         if (data.Length >= 4 && data[0] == 0 && data[1] == 0 && data[2] == 0 && data[3] == 1) return true;
//         return false;
//     }

//     /// <summary> Закрывается при завершении воркера (после Dispose / отписки канала). </summary>
//     protected override void OnClosed()
//     {
//         try
//         {
//             lock (_writeLock)
//             {
//                 _file.Flush();
//                 _file.Dispose();
//             }
//             Logger.LogInformation(
//                 "FileVideoSink closed: wrote {Bytes} bytes (sent={Sent}, dropped={Dropped})",
//                 BytesWritten, SentPackets, DroppedPackets);
//         }
//         catch (Exception ex)
//         {
//             Logger.LogWarning(ex, "FileVideoSink: failed to close file");
//         }
//     }
// }

