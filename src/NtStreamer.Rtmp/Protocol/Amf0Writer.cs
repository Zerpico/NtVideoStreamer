using System.Buffers;
using System.Buffers.Binary;
using System.Text;

namespace NtStreamer.Rtmp.Protocol;

public sealed class Amf0Writer
{
    private readonly ArrayBufferWriter<byte> _buffer = new(256);

    public byte[] ToArray() => _buffer.WrittenSpan.ToArray();

    public void WriteString(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        var destination = _buffer.GetSpan(bytes.Length + 5);
        var offset = 0;

        if (bytes.Length > ushort.MaxValue)
        {
            destination[offset++] = (byte)Amf0Type.LongString;
            BinaryPrimitives.WriteUInt32BigEndian(destination[offset..], (uint)bytes.Length);
            offset += 4;
        }
        else
        {
            destination[offset++] = (byte)Amf0Type.String;
            BinaryPrimitives.WriteUInt16BigEndian(destination[offset..], (ushort)bytes.Length);
            offset += 2;
        }

        bytes.CopyTo(destination[offset..]);
        _buffer.Advance(offset + bytes.Length);
    }

    public void WriteNumber(double value)
    {
        var span = _buffer.GetSpan(9);
        span[0] = (byte)Amf0Type.Number;
        BinaryPrimitives.WriteDoubleBigEndian(span[1..], value);
        _buffer.Advance(9);
    }

    public void WriteBoolean(bool value)
    {
        var span = _buffer.GetSpan(2);
        span[0] = (byte)Amf0Type.Boolean;
        span[1] = value ? (byte)1 : (byte)0;
        _buffer.Advance(2);
    }

    public void WriteNull()
    {
        _buffer.GetSpan(1)[0] = (byte)Amf0Type.Null;
        _buffer.Advance(1);
    }

    public void WriteObject(IReadOnlyDictionary<string, Amf0Value> values)
    {
        _buffer.GetSpan(1)[0] = (byte)Amf0Type.Object;
        _buffer.Advance(1);
        WriteProperties(values);
    }

    public void WriteEcmaArray(IReadOnlyDictionary<string, Amf0Value> values)
    {
        WriteEcmaArrayHeader(values.Count);
        WriteProperties(values);
    }

    public void WriteValue(Amf0Value value)
    {
        switch (value.Type)
        {
            case Amf0Type.Number:
                WriteNumber(value.Number);
                break;
            case Amf0Type.Boolean:
                WriteBoolean(value.Boolean);
                break;
            case Amf0Type.String:
                WriteString(value.String ?? string.Empty);
                break;
            case Amf0Type.Null:
                WriteNull();
                break;
            case Amf0Type.Object:
                _buffer.GetSpan(1)[0] = (byte)Amf0Type.Object;
                _buffer.Advance(1);
                WriteProperties(value.Properties);
                break;
            case Amf0Type.EcmaArray:
                WriteEcmaArrayHeader(value.Properties?.Count ?? 0);
                WriteProperties(value.Properties);
                break;
            case Amf0Type.StrictArray:
                WriteStrictArray(value.Items ?? []);
                break;
            default:
                WriteNull();
                break;
        }
    }

    private void WriteStrictArray(IReadOnlyList<Amf0Value> items)
    {
        var span = _buffer.GetSpan(5);
        span[0] = (byte)Amf0Type.StrictArray;
        BinaryPrimitives.WriteUInt32BigEndian(span[1..], (uint)items.Count);
        _buffer.Advance(5);
        foreach (var item in items)
            WriteValue(item);
    }

    private void WriteEcmaArrayHeader(int count)
    {
        var span = _buffer.GetSpan(5);
        span[0] = (byte)Amf0Type.EcmaArray;
        BinaryPrimitives.WriteUInt32BigEndian(span[1..], (uint)count);
        _buffer.Advance(5);
    }

    private void WriteProperties(IEnumerable<KeyValuePair<string, Amf0Value>>? properties)
    {
        if (properties is not null)
        {
            foreach (var (name, value) in properties)
            {
                WritePropertyName(name);
                WriteValue(value);
            }
        }

        var end = _buffer.GetSpan(3);
        end[0] = 0;
        end[1] = 0;
        end[2] = (byte)Amf0Type.ObjectEnd;
        _buffer.Advance(3);
    }

    private void WritePropertyName(string name)
    {
        var bytes = Encoding.UTF8.GetBytes(name);
        var span = _buffer.GetSpan(bytes.Length + 2);
        BinaryPrimitives.WriteUInt16BigEndian(span, (ushort)bytes.Length);
        bytes.CopyTo(span[2..]);
        _buffer.Advance(2 + bytes.Length);
    }
}
