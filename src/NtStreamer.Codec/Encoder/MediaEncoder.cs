using FFmpeg.AutoGen;

namespace NtStreamer.Codec.Encoder;

internal unsafe class MediaEncoder : IDisposable
{
    private AVCodecContext* _codecContext;
    private bool _disposedValue;

    public MediaEncoder(AVCodecContext* codecContext)
    {
        _codecContext = codecContext;
    }

    public void Dispose()
    {
        if (_disposedValue)
            return;

        //cleanup resourse 


        _disposedValue = true;
        GC.SuppressFinalize(this);
    }
}