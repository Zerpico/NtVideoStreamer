using System.Buffers.Binary;
using System.Text;

namespace NtStreamer.Rtmp.Protocol;

public static class Amf0Reader
{
    public static bool TryReadCommand(ReadOnlySpan<byte> data, out Amf0Command command)
    {
        command = default!;
        var offset = 0;

        if (!TryReadValue(data, ref offset, out var name) || name.Type is not (Amf0Type.String or Amf0Type.LongString))
            return false;
        if (!TryReadValue(data, ref offset, out var transaction) || transaction.Type != Amf0Type.Number)
            return false;

        var arguments = new List<Amf0Value>();
        while (offset < data.Length)
        {
            if (!TryReadValue(data, ref offset, out var argument))
                return false;
            arguments.Add(argument);
        }

        command = new Amf0Command(name.String ?? string.Empty, transaction.Number, arguments);
        return true;
    }

    public static bool TryReadValue(ReadOnlySpan<byte> data, out Amf0Value value, out int bytesRead)
    {
        var offset = 0;
        var result = TryReadValue(data, ref offset, out value);
        bytesRead = result ? offset : 0;
        return result;
    }

    private static bool TryReadValue(ReadOnlySpan<byte> data, ref int offset, out Amf0Value value)
    {
        value = Amf0Value.Null;
        if (offset >= data.Length)
            return false;

        var marker = (Amf0Type)data[offset++];
        switch (marker)
        {
            case Amf0Type.Number:
            {
                if (offset + 8 > data.Length)
                    return false;
                value = Amf0Value.Of(BinaryPrimitives.ReadDoubleBigEndian(data.Slice(offset, 8)));
                offset += 8;
                return true;
            }
            case Amf0Type.Boolean:
            {
                if (offset + 1 > data.Length)
                    return false;
                value = Amf0Value.Of(data[offset] != 0);
                offset += 1;
                return true;
            }
            case Amf0Type.String:
            {
                if (offset + 2 > data.Length)
                    return false;
                var length = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
                offset += 2;
                if (offset + length > data.Length)
                    return false;
                value = Amf0Value.Of(Encoding.UTF8.GetString(data.Slice(offset, length)));
                offset += length;
                return true;
            }
            case Amf0Type.LongString:
            case Amf0Type.XmlDocument:
            {
                if (offset + 4 > data.Length)
                    return false;
                var length = (int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
                offset += 4;
                if (length < 0 || offset + length > data.Length)
                    return false;
                var text = Encoding.UTF8.GetString(data.Slice(offset, length));
                value = marker == Amf0Type.LongString ? Amf0Value.Of(text) : Amf0Value.Null;
                offset += length;
                return true;
            }
            case Amf0Type.Object:
            case Amf0Type.TypedObject:
            {
                if (marker == Amf0Type.TypedObject)
                {
                    if (offset + 2 > data.Length)
                        return false;
                    var classNameLength = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
                    offset += 2 + classNameLength;
                    if (offset > data.Length)
                        return false;
                }

                if (!TryReadProperties(data, ref offset, out var properties))
                    return false;
                value = Amf0Value.Object(properties);
                return true;
            }
            case Amf0Type.EcmaArray:
            {
                if (offset + 4 > data.Length)
                    return false;
                offset += 4; // количество элементов не обязательно совпадает с фактическим
                if (!TryReadProperties(data, ref offset, out var properties))
                    return false;
                value = Amf0Value.EcmaArray(properties);
                return true;
            }
            case Amf0Type.StrictArray:
            {
                if (offset + 4 > data.Length)
                    return false;
                var count = (int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(offset, 4));
                offset += 4;
                if (count < 0 || count > data.Length)
                    return false;

                var items = new List<Amf0Value>(count);
                for (var i = 0; i < count; i++)
                {
                    if (!TryReadValue(data, ref offset, out var item))
                        return false;
                    items.Add(item);
                }

                value = Amf0Value.StrictArray(items);
                return true;
            }
            case Amf0Type.Date:
            {
                if (offset + 10 > data.Length)
                    return false;
                value = Amf0Value.Of(BinaryPrimitives.ReadDoubleBigEndian(data.Slice(offset, 8)));
                offset += 10;
                return true;
            }
            case Amf0Type.Reference:
            case Amf0Type.MovieClip:
            {
                if (offset + 2 > data.Length)
                    return false;
                value = Amf0Value.Null;
                offset += 2;
                return true;
            }
            case Amf0Type.Null:
            case Amf0Type.Undefined:
            case Amf0Type.Unsupported:
                value = marker == Amf0Type.Null ? Amf0Value.Null : Amf0Value.Undefined;
                return true;
            default:
                return false;
        }
    }

    private static bool TryReadProperties(ReadOnlySpan<byte> data, ref int offset,
        out Dictionary<string, Amf0Value> properties)
    {
        properties = new Dictionary<string, Amf0Value>(StringComparer.Ordinal);
        while (true)
        {
            if (offset + 3 > data.Length)
                return false;
            if (data[offset] == 0 && data[offset + 1] == 0 && data[offset + 2] == (byte)Amf0Type.ObjectEnd)
            {
                offset += 3;
                return true;
            }

            var nameLength = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset, 2));
            offset += 2;
            if (offset + nameLength > data.Length)
                return false;
            var name = Encoding.UTF8.GetString(data.Slice(offset, nameLength));
            offset += nameLength;

            if (!TryReadValue(data, ref offset, out var propertyValue))
                return false;
            properties[name] = propertyValue;
        }
    }
}
