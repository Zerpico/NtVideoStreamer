using NtStreamer.Core.Models;

namespace NtStreamer.Core.Abstractions.Codecs;

public interface IMediaFileBuilder
{
    MediaFileInfo? Build(string filepath);
    MediaFileInfo? Build(Stream stream);
}