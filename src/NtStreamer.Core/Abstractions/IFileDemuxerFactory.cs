using NtStreamer.Core.Abstractions;

namespace NtStreamer.Application.Abstractions;

public interface IFileDemuxerFactory
{
    IDemuxerFile Create(string filepath);
    IDemuxerFile Create(Stream stream);
}