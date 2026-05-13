using System.Collections.ObjectModel;
using FFmpeg.AutoGen;
using NtStreamer.Codec.MediaStream;
using NtStreamer.Codec.Utils;

namespace NtStreamer.Codec.MediaDemuxer;

public unsafe partial class DecoderContext : IDisposable
{
    public int UniqueId { get; set; }

    // Demuxers
    public Demuxer MainDemuxer { get; private set; }
    public Demuxer AudioDemuxer { get; private set; }
    public Demuxer VideoDemuxer { get; private set; }

    // Streams
    public AudioStream AudioStream => (VideoDemuxer?.AudioStream) ?? AudioDemuxer.AudioStream;
    public VideoStream VideoStream => VideoDemuxer?.VideoStream;

    /// <summary>
    /// Url provided by user
    /// </summary>
    public string Url
    {
        get => _Url;
        set => _Url = FixFileUrl(value);
    }
    string _Url;

    public class OpenCompletedArgs
    {
        public string Url;
        public string Error;
        public bool Success => Error == null;

        public OpenCompletedArgs(string url = null, string error = null)
        {
            Url = url;
            Error = error;
        }
    }

    public class StreamOpenedArgs
    {
        public StreamBase Stream;
        public string Error;
        public bool Success => Error == null;
        public StreamOpenedArgs(StreamBase stream = null, string error = null) { Stream = stream; Error = error; }
    }

    public class OpenResults
    {
        public string Error;
        public bool Success => Error == null;

        public OpenResults() { }
        public OpenResults(string error) => Error = error;
    }

    public bool RequiresResync { get; set; }

    private bool _interrupt;

    public new bool Interrupt
    {
        get => _interrupt;
        set
        {
            _interrupt = value;

            if (value)
            {
                VideoDemuxer.Interrupter.ForceInterrupt = 1;
                AudioDemuxer.Interrupter.ForceInterrupt = 1;
            }
            else
            {
                VideoDemuxer.Interrupter.ForceInterrupt = 0;
                AudioDemuxer.Interrupter.ForceInterrupt = 0;
            }
        }
    }

    internal LogHandler Log;
    private bool shouldDispose;

    public DecoderContext()
    {
        Log = new LogHandler(" [DecoderContext] ");

        AudioDemuxer = new Demuxer(MediaType.Audio, UniqueId);
        VideoDemuxer = new Demuxer(MediaType.Video, UniqueId);
    }

    public void Initialize()
    {
        RequiresResync = false;

        Interrupt = true;

        AudioDemuxer.Dispose();
        VideoDemuxer.Dispose();

        Interrupt = false;
    }

    #region Start/Pause/Stop


    public void Start()
    {
        // if (RequiresResync) Resync();

        //AudioDemuxer.Start();
        // AudioDecoder.Start();

        VideoDemuxer.RunInternal();
        // VideoDecoder.Start();
    }

    public void Stop()
    {
        Interrupt = true;

        VideoDemuxer.Dispose();
        AudioDemuxer.Dispose();

        Interrupt = false;
    }

    public void StopThreads()
    {
        Interrupt = true;
        Interrupt = false;
    }

    #endregion

    public void Flush()
    {
        VideoDemuxer.DisposePackets();
        AudioDemuxer.DisposePackets();
    }

    public void Dispose()
    {
        shouldDispose = true;
        Stop();
        Interrupt = true;
    }

    public OpenCompletedArgs Open(string url)
    {
        OpenCompletedArgs args = new();

        try
        {
            Initialize();
            Url = url; // TBR: check UI update
            OpenFill();

            args.Url = Url;
            args.Error = OpenDemuxerInput(VideoDemuxer);
            if (!args.Success)
                return args;

            args.Error = OpenSuggestedVideo();

            return args;

        }
        catch (Exception e)
        {
            args.Error = !args.Success ? args.Error + "\r\n" + e.Message : e.Message;
            return args;
        }
        finally
        {
            if (shouldDispose)
            {
                Dispose();
            }
        }
    }

    private StreamOpenedArgs Open(StreamBase stream, bool defaultAudio = false)
    {
        StreamOpenedArgs args = null;
        try
        {
            // lock (stream.Demuxer.LockActions)
            //    lock (stream.Demuxer.lockFmtCtx)
            {
                //StreamBase oldStream = stream.Type == MediaType.Video ? VideoStream : AudioStream;
                // Close external demuxers when opening embedded
                // string ret = GetDecoderPtr(stream.Type).Open(stream);

                //   if (ret != null)
                {
                    // return stream.CodecType switch
                    // {
                    //     AVMediaType.AVMEDIA_TYPE_VIDEO => args = new StreamOpenedArgs((VideoStream)stream,
                    //         $"Failed to open video stream #{stream.Index}\r\n{ret}"),
                    //     AVMediaType.AVMEDIA_TYPE_AUDIO => args = new StreamOpenedArgs((AudioStream)stream,
                    //         $"Failed to open audio stream #{stream.Index}\r\n{ret}"),
                    //     _ => throw new ArgumentOutOfRangeException()
                    // };
                }

                // Open Audio based on new Video Stream (if not the same suggestion)
                if (defaultAudio && stream.CodecType == AVMediaType.AVMEDIA_TYPE_VIDEO)
                {
                    bool requiresChange = true;
                    SuggestAudio(out var aStream, VideoDemuxer.AudioStreams);

                    if (aStream != null)
                        Open(aStream);

                    //RequiresResync = true;

                }

                return stream.CodecType switch
                {
                    AVMediaType.AVMEDIA_TYPE_VIDEO => args = new StreamOpenedArgs((VideoStream)stream),
                    AVMediaType.AVMEDIA_TYPE_AUDIO => args = new StreamOpenedArgs((AudioStream)stream),
                    _ => throw new ArgumentOutOfRangeException()
                };

            }
        }
        catch (Exception e)
        {
            return new StreamOpenedArgs(null, e.Message);
        }
        finally
        {
            if (stream.CodecType == AVMediaType.AVMEDIA_TYPE_VIDEO)
                OnOpenVideoStreamCompleted(args);
            else if (stream.CodecType == AVMediaType.AVMEDIA_TYPE_AUDIO)
                OnOpenAudioStreamCompleted(args);
        }
    }

    public string OpenDemuxerInput(Demuxer demuxer)
    {
        string error = null;

        try
        {
            // Open Demuxer Input
            error = demuxer.Open(Url);
            if (error != null)
            {
                Log.Error($"error");
            }

            return error;

        }
        finally
        {
            // Restore HTTP Config

        }
    }

    public string OpenSuggestedVideo()
    {
        VideoStream stream = null;
        string error = null;

        SuggestVideo(out stream, VideoDemuxer.VideoStreams);

        if (stream != null)
            error = Open(stream, true).Error;

        return error;
    }

    public void SuggestVideo(out VideoStream stream, ObservableCollection<VideoStream> streams)
    {
        stream = null;

        if (Interrupt)
            return;

        stream = SuggestVideo(streams);
        if (stream != null)
            return;
    }

    public void SuggestAudio(out AudioStream stream, ObservableCollection<AudioStream> streams)
    {
        stream = null;

        if (Interrupt)
            return;

        // stream = SuggestAudio(streams);
        if (stream != null)
            return;
    }

    public VideoStream SuggestVideo(ObservableCollection<VideoStream> streams)
    {
        if (streams == null || streams.Count == 0) return null;

        // Try to find best video stream based on current screen resolution
        var iresults =
            from vstream in streams
            where vstream.CodecType == AVMediaType.AVMEDIA_TYPE_VIDEO
            orderby vstream.Height descending
            select vstream;

        List<VideoStream> results = iresults.ToList();

        if (results.Count != 0)
            return iresults.ToList()[0];
        // else
        // {
        //     // Fall-back to FFmpeg's default
        //     int streamIndex;
        //   //  lock (streams[0].Demuxer.lockFmtCtx)
        //         streamIndex = ffmpeg.av_find_best_stream(streams[0].Demuxer.FormatContext,
        //             AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, null, 0);
        //     if (streamIndex < 0) return null;

        //     foreach (var vstream in streams)
        //         if (vstream.StreamIndex == streamIndex)
        //             return vstream;
        // }

        //  if (streams.Count > 0) // FFmpeg will not suggest anything when findstreaminfo is disable
        //    return streams[0];

        return null;
    }

    private void OpenFill()
    {
        // Proper Url Format
        string scheme;
        bool isWeb = false;
        string uriType = "";
        string localPath = null;

        try
        {
            Uri uri = new(Url);
            scheme = uri.Scheme.ToLower();
            isWeb = scheme.StartsWith("http");
            uriType = uri.IsFile ? "file" : (uri.IsUnc ? "unc" : "");
            localPath = uri.LocalPath;
        }
        catch { }
    }

    private void OnOpenVideoStreamCompleted(StreamOpenedArgs args = null)
    {
        if (shouldDispose)
        {
            Dispose();
            return;
        }

        MainDemuxer = !VideoDemuxer.Disposed ? VideoDemuxer : AudioDemuxer;

        Log.Info($"[OpenVideoStream] #{"_"} => #{(args.Stream != null ? args.Stream.Index.ToString() : "_")}{(!args.Success ? " [Error: " + args.Error + "]" : "")}");
    }

    private void OnOpenAudioStreamCompleted(StreamOpenedArgs args = null)
    {
        if (shouldDispose)
        {
            Dispose();
            return;
        }

        MainDemuxer = !VideoDemuxer.Disposed ? VideoDemuxer : AudioDemuxer;

        Log.Info($"[OpenAudioStream] #{"_"} => #{(args.Stream != null ? args.Stream.Index.ToString() : "_")}{(!args.Success ? " [Error: " + args.Error + "]" : "")}");

    }

    public static string FixFileUrl(string url)
    {
        try
        {
            if (url == null || url.Length < 5)
                return url;

            if (url[..5].ToLower() == "file:")
                return new Uri(url).LocalPath;
        }
        catch { }

        return url;
    }
}