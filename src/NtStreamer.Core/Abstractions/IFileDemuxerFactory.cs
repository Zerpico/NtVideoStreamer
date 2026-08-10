using NtStreamer.Core.Abstractions;

namespace NtStreamer.Core.Abstractions;

public interface IFileDemuxerFactory
{
    IDemuxerFile Create(string filepath);
    IDemuxerFile Create(Stream stream);
}