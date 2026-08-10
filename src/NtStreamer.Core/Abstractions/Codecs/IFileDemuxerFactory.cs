namespace NtStreamer.Core.Abstractions.Codecs;

public interface IFileDemuxerFactory
{
    IDemuxerFile Create(string filepath);
    IDemuxerFile Create(Stream stream);
}
