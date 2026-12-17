using NtStreamer.Core.Buffers;

namespace Codec.Tests;

internal static class LeaseTestExtensions
{
    public static void AddBytes(this List<byte[]> list, MediaBufferLease lease)
    {
        try
        {
            list.Add(lease.Data.ToArray());
        }
        finally
        {
            lease.Release();
        }
    }
}
