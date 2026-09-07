using System.Text;
using SharpISOBMFF;

namespace NtStreamer.Codec.Muxer.Fmp4;

/// <summary>
/// Sample entry 3GPP Timed Text (tx3g), 3GPP TS 26.245 / ISO/IEC 14496-12.
///
/// <code>
/// class TextSampleEntry() extends SampleEntry('tx3g') {
///     unsigned int(32) displayFlags;
///     signed   int(8)  horizontal-justification;
///     signed   int(8)  vertical-justification;
///     unsigned int(8)  background-color-rgba[4];
///     BoxRecord        default-text-box;
///     StyleRecord      default-style;
///     FontTableBox     font-table;
/// }
/// </code>
///
/// Почему свой класс, а не <c>SharpISOBMFF.TextSampleEntrytx3gDup</c>: тот наследуется от
/// <c>FullBox</c> (version + flags = 4 байта), тогда как по спеке tx3g — это <c>SampleEntry</c>
/// (reserved[6] + data_reference_index = 8 байт). Бокс из SharpMP4 получается на два байта
/// короче и плеерами не читается.
///
/// <c>RectRecord</c>, <c>StyleRecord</c> и <c>FontTableBox</c> из SharpISOBMFF раскладку
/// соблюдают, поэтому переиспользуются как есть.
/// </summary>
internal sealed class Tx3gSampleEntry : SampleEntry
{
    public const string TYPE = "tx3g";

    private const string DefaultFontName = "Serif";
    private const ushort DefaultFontId = 1;
    private const byte DefaultFontSize = 18;

    public override string DisplayName => "Tx3gSampleEntry";

    public uint DisplayFlags { get; set; }

    /// <summary> 0 — по левому краю, 1 — по центру, -1 — по правому. </summary>
    public sbyte HorizontalJustification { get; set; }

    /// <summary> 0 — по верхнему краю, 1 — по центру, -1 — по нижнему. </summary>
    public sbyte VerticalJustification { get; set; }

    /// <summary> RGBA фона надписи. По умолчанию полностью прозрачный. </summary>
    public byte[] BackgroundColorRgba { get; set; } = new byte[4];

    /// <summary> Прямоугольник, в котором рисуется текст: top, left, bottom, right. </summary>
    public RectRecord DefaultTextBox { get; set; }

    public StyleRecord DefaultStyle { get; set; }

    public Tx3gSampleEntry(ushort width = 0, ushort height = 0)
        : base(IsoStream.FromFourCC(TYPE))
    {
        Children = new List<Box>();
        ReservedSampleEntry = new byte[6];
        DataReferenceIndex = 1;

        // Текст внизу кадра — привычное для субтитров положение.
        VerticalJustification = -1;

        DefaultTextBox = new RectRecord
        {
            Top = 0,
            Left = 0,
            Bottom = height,
            Right = width
        };
        DefaultTextBox.SetParent(this);

        DefaultStyle = new StyleRecord
        {
            StartChar = 0,
            EndChar = 0,
            FontId = DefaultFontId,
            FaceStyleFlags = 0,
            FontSize = DefaultFontSize,
            // Белый непрозрачный.
            TextColor = new byte[] { 0xFF, 0xFF, 0xFF, 0xFF }
        };
        DefaultStyle.SetParent(this);

        var fontTable = new FontTableBox { Data = BuildFontTable(DefaultFontId, DefaultFontName) };
        fontTable.SetParent(this);
        Children.Add(fontTable);
    }

    /// <summary>
    /// Тело бокса 'ftab': entry-count (u16), затем на каждый шрифт font-ID (u16),
    /// длина имени (u8) и само имя.
    /// </summary>
    private static byte[] BuildFontTable(ushort fontId, string fontName)
    {
        var nameBytes = Encoding.UTF8.GetBytes(fontName);
        var data = new byte[2 + 2 + 1 + nameBytes.Length];

        data[0] = 0x00;
        data[1] = 0x01; // одна запись
        data[2] = (byte)(fontId >> 8);
        data[3] = (byte)(fontId & 0xFF);
        data[4] = (byte)nameBytes.Length;
        nameBytes.CopyTo(data, 5);

        return data;
    }

    public override ulong Read(IsoStream stream, ulong readSize)
    {
        ulong boxSize = 0;
        boxSize += base.Read(stream, readSize);
        boxSize += stream.ReadUInt32(boxSize, readSize, out uint displayFlags, "displayFlags");
        DisplayFlags = displayFlags;
        boxSize += stream.ReadUInt8(boxSize, readSize, out byte horizontal, "horizontalJustification");
        HorizontalJustification = unchecked((sbyte)horizontal);
        boxSize += stream.ReadUInt8(boxSize, readSize, out byte vertical, "verticalJustification");
        VerticalJustification = unchecked((sbyte)vertical);
        boxSize += stream.ReadUInt8Array(boxSize, readSize, 4, out var background, "backgroundColorRgba");
        BackgroundColorRgba = background;
        boxSize += stream.ReadClass(boxSize, readSize, this, () => new RectRecord(), out RectRecord textBox, "defaultTextBox");
        DefaultTextBox = textBox;
        boxSize += stream.ReadClass(boxSize, readSize, this, () => new StyleRecord(), out StyleRecord style, "defaultStyle");
        DefaultStyle = style;
        boxSize += stream.ReadBoxArrayTillEnd(boxSize, readSize, this);
        return boxSize;
    }

    public override ulong Write(IsoStream stream)
    {
        ulong boxSize = 0;
        boxSize += base.Write(stream);
        boxSize += stream.WriteUInt32(DisplayFlags, "displayFlags");
        boxSize += stream.WriteUInt8(unchecked((byte)HorizontalJustification), "horizontalJustification");
        boxSize += stream.WriteUInt8(unchecked((byte)VerticalJustification), "verticalJustification");
        boxSize += stream.WriteUInt8Array(4, BackgroundColorRgba, "backgroundColorRgba");
        boxSize += stream.WriteClass(DefaultTextBox, "defaultTextBox");
        boxSize += stream.WriteClass(DefaultStyle, "defaultStyle");
        boxSize += stream.WriteBoxArrayTillEnd(this);
        return boxSize;
    }

    /// <summary> Размер в БИТАХ — как во всей SharpISOBMFF. </summary>
    public override ulong CalculateSize()
    {
        ulong boxSize = 0;
        boxSize += base.CalculateSize();
        boxSize += 32; // displayFlags
        boxSize += 8;  // horizontalJustification
        boxSize += 8;  // verticalJustification
        boxSize += 4 * 8; // backgroundColorRgba
        boxSize += IsoStream.CalculateClassSize(DefaultTextBox);
        boxSize += IsoStream.CalculateClassSize(DefaultStyle);
        boxSize += IsoStream.CalculateBoxArray(this);
        return boxSize;
    }
}
