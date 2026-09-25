using System.Text;

namespace Codec.Tests;

/// <summary>Найденный бокс: тип и границы его тела в исходном буфере.</summary>
internal sealed record Mp4Box(string Type, int BodyStart, int End)
{
    public int BodyLength => End - BodyStart;
}

internal static class Mp4BoxReader
{
    public static List<string> ReadTopLevelBoxTypes(byte[] data)
    {
        var types = new List<string>();
        var offset = 0;
        while (offset + 8 <= data.Length)
        {
            var size = (uint)((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);
            var type = Encoding.ASCII.GetString(data, offset + 4, 4);
            types.Add(type);

            if (size < 8) break;
            offset += (int)size;
        }
        return types;
    }

    /// <summary>Боксы, лежащие подряд в диапазоне [start, end).</summary>
    public static List<Mp4Box> ReadBoxes(byte[] data, int start, int end)
    {
        var boxes = new List<Mp4Box>();
        var offset = start;
        while (offset + 8 <= end)
        {
            var size = (int)ReadUInt32(data, offset);
            if (size < 8 || offset + size > end)
                break;

            boxes.Add(new Mp4Box(
                Encoding.ASCII.GetString(data, offset + 4, 4),
                offset + 8,
                offset + size));
            offset += size;
        }
        return boxes;
    }

    public static List<Mp4Box> ReadBoxes(byte[] data) => ReadBoxes(data, 0, data.Length);

    public static List<Mp4Box> ReadBoxes(byte[] data, Mp4Box parent) => ReadBoxes(data, parent.BodyStart, parent.End);

    /// <summary>
    /// Спуститься по цепочке типов, например <c>["moov", "trak", "mdia", "hdlr"]</c>.
    /// На каждом уровне берётся первый подходящий бокс; null - если путь оборвался.
    /// </summary>
    public static Mp4Box? FindPath(byte[] data, params string[] path) =>
        FindPath(data, 0, data.Length, path);

    public static Mp4Box? FindPath(byte[] data, Mp4Box root, params string[] path) =>
        FindPath(data, root.BodyStart, root.End, path);

    private static Mp4Box? FindPath(byte[] data, int start, int end, string[] path)
    {
        Mp4Box? current = null;
        var boxes = ReadBoxes(data, start, end);

        foreach (var type in path)
        {
            current = boxes.FirstOrDefault(b => b.Type == type);
            if (current == null)
                return null;
            boxes = ReadBoxes(data, current);
        }

        return current;
    }

    /// <summary>Все боксы указанного типа на данном уровне.</summary>
    public static List<Mp4Box> FindAll(byte[] data, Mp4Box parent, string type) =>
        ReadBoxes(data, parent).Where(b => b.Type == type).ToList();

    /// <summary>
    /// Записи sample entry внутри stsd. Тело stsd - version+flags (4 байта) и
    /// entry_count (4 байта), дальше идут обычные боксы.
    /// </summary>
    public static List<Mp4Box> ReadSampleEntries(byte[] data, Mp4Box stsd) =>
        ReadBoxes(data, stsd.BodyStart + 8, stsd.End);

    public static uint ReadUInt32(byte[] data, int offset) =>
        (uint)((data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3]);

    public static ushort ReadUInt16(byte[] data, int offset) =>
        (ushort)((data[offset] << 8) | data[offset + 1]);
}
