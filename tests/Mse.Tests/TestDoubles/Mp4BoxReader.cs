using System.Text;

namespace Mse.Tests.TestDoubles;

/// <summary>
/// Reads the fourCC of each top-level ISO-BMFF box (4-byte big-endian size + 4-byte ASCII
/// type) from a buffer — enough to assert an init segment is <c>ftyp</c>+<c>moov</c> and a
/// fragment is <c>moof</c>+<c>mdat</c>, without depending on SharpMP4 to parse its own output.
/// </summary>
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
}
