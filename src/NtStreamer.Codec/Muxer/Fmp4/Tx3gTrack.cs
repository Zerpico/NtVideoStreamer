using System.Text;
using NtStreamer.Codec.Media;
using SharpISOBMFF;
using SharpMP4.Tracks;

namespace NtStreamer.Codec.Muxer.Fmp4;

/// <summary>
/// Дорожка 3GPP Timed Text (tx3g / mov_text) для fMP4.
///
/// Хендлер 'sbtl' и заголовок 'nmhd' — так же, как их пишет mov-мьюксер ffmpeg для tx3g;
/// эту пару понимают VLC и ffmpeg.
///
/// Сэмпл tx3g — это двухбайтовая длина текста, следом сам текст в UTF-8. Пустой сэмпл
/// (<see cref="EmptySample"/>) означает «сейчас ничего не показывать»: в текстовой дорожке
/// не должно быть разрывов, поэтому паузы между репликами заполняются именно им.
/// </summary>
public sealed class Tx3gTrack : TrackBase
{
    public const string HANDLER_TYPE = "sbtl";

    /// <summary> Сэмпл нулевой длины — «пусто». Не изменять. </summary>
    public static readonly byte[] EmptySample = { 0x00, 0x00 };

    private const int MaxTextBytes = ushort.MaxValue;

    private readonly SubtitlePayloadKind _payloadKind;

    public ushort Width { get; }
    public ushort Height { get; }

    public Tx3gTrack(uint timescale, int sampleDuration, SubtitlePayloadKind payloadKind,
        ushort width = 0, ushort height = 0)
    {
        Timescale = timescale;
        DefaultSampleDuration = sampleDuration;
        _payloadKind = payloadKind;
        Width = width;
        Height = height;
    }

    public override string HandlerName => "SubtitleHandler";
    public override string HandlerType => HANDLER_TYPE;
    public override string Language { get; set; } = "und";

    public override Box CreateSampleEntryBox() => new Tx3gSampleEntry(Width, Height);

    public override void FillTkhdBox(TrackHeaderBox tkhd)
    {
        tkhd.Width = (uint)Width << 16;
        tkhd.Height = (uint)Height << 16;
        // Отрицательный layer кладёт текст поверх видео.
        tkhd.Layer = -1;
    }

    public override void ProcessSample(byte[] sample, out byte[] output, out bool isRandomAccessPoint)
    {
        // Каждая реплика самодостаточна — зависимостей между сэмплами у текста нет.
        isRandomAccessPoint = true;

        if (_payloadKind == SubtitlePayloadKind.Tx3gRaw)
        {
            output = sample.Length >= 2 ? sample : EmptySample;
            return;
        }

        output = Frame(sample);
    }

    /// <summary>
    /// Обрамить сырой UTF-8 текст в сэмпл tx3g. Длина поля — два байта, поэтому текст
    /// длиннее 65535 байт обрезается; резать приходится по границе UTF-8, иначе
    /// последний символ развалится на половину.
    /// </summary>
    public static byte[] Frame(byte[] utf8Text)
    {
        if (utf8Text == null || utf8Text.Length == 0)
            return EmptySample;

        int length = utf8Text.Length;
        if (length > MaxTextBytes)
        {
            length = MaxTextBytes;
            // Откатываемся с середины многобайтовой последовательности назад до её начала.
            while (length > 0 && (utf8Text[length] & 0xC0) == 0x80)
                length--;
        }

        var sample = new byte[2 + length];
        sample[0] = (byte)(length >> 8);
        sample[1] = (byte)(length & 0xFF);
        Array.Copy(utf8Text, 0, sample, 2, length);
        return sample;
    }

    public static byte[] Frame(string text) =>
        string.IsNullOrEmpty(text) ? EmptySample : Frame(Encoding.UTF8.GetBytes(text));

    public override ITrack Clone() =>
        new Tx3gTrack(Timescale, DefaultSampleDuration, _payloadKind, Width, Height)
        {
            Language = Language
        };
}
