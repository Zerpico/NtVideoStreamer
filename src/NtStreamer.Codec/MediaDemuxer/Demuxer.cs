using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using FFmpeg.AutoGen;
using Microsoft.Extensions.Logging;
using NtStreamer.Codec.MediaStream;
using NtStreamer.Codec.Utils;
using static FFmpeg.AutoGen.ffmpeg;

namespace NtStreamer.Codec.MediaDemuxer;

public unsafe class Demuxer //: RunThreadBase
{
    public MediaType Type { get; private set; }
    // Format Info
    public string Url { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string LongName { get; private set; } = string.Empty;
    public string Extensions { get; private set; } = string.Empty;
    public long StartTime { get; private set; }
    public long StartRealTime { get; private set; }
    public long Duration { get; internal set; }
    public void ForceDuration(long duration) { Duration = duration; IsLive = duration != 0; }
    public Dictionary<string, string> Metadata { get; internal set; } = new();

    /// <summary> The time of first packet in the queue (zero based, substracts start time)  </summary>
    public long CurTime => CurPackets.CurTime != 0 ? CurPackets.CurTime : lastSeekTime;

    /// <summary> The buffered time in the queue (last packet time - first packet time) </summary>
    public long BufferedDuration => CurPackets.BufferedDuration;

    public AVFormatContext* FormatContext => fmtCtx;
    public bool IsLive { get; private set; }

    // Media Streams
    public ObservableCollection<AudioStream> AudioStreams { get; } = new();
    public ObservableCollection<VideoStream> VideoStreams { get; } = new();

    public List<int> EnabledStreams { get; private set; } = new List<int>();
    public Dictionary<int, StreamBase> AVStreamToStream { get; private set; } = new();
    public AudioStream AudioStream { get; private set; } = null!;
    public VideoStream VideoStream { get; private set; } = null!;

    // Media Packets
    public PacketQueue Packets { get; private set; }
    public PacketQueue AudioPackets { get; private set; }
    public PacketQueue VideoPackets { get; private set; }
    public PacketQueue SubtitlesPackets { get; private set; }
    public PacketQueue CurPackets { get; private set; }

    readonly object lockStreams = new();

    // Interrupt
    public Interrupter Interrupter { get; private set; }

    public AVPacket* packet;
    AVFormatContext* fmtCtx;
    long lastSeekTime; // To set CurTime while no packets are available

    public object lockFmtCtx = new();

    public bool Disposed { get; protected set; } = false;

    public Demuxer(MediaType type = MediaType.Video, int uniqueId = -1) //: base(uniqueId)
    {
        Type = type;
        Interrupter = new Interrupter(this);
        //CustomIOContext = new CustomIOContext(this);

        Packets = new PacketQueue(this);
        AudioPackets = new PacketQueue(this);
        VideoPackets = new PacketQueue(this);
        SubtitlesPackets = new PacketQueue(this);
        CurPackets = Packets; // Will be updated on stream switch in case of AVS

        string typeStr = Type == MediaType.Video ? "Main" : Type.ToString();
    }

    public void DisposePackets()
    {
        AudioPackets.Clear();
        VideoPackets.Clear();
        SubtitlesPackets.Clear();
        Packets.Clear();
    }

    public void Dispose()
    {
        if (Disposed)
            return;

        //lock (LockActions)
        {
            if (Disposed)
                return;

            // Stop();

            Url = string.Empty;
            lastSeekTime = 0;

            // Free Streams
            lock (lockStreams)
            {
                AudioStreams.Clear();
                VideoStreams.Clear();
                //  SubtitlesStreams.Clear();
            }

            EnabledStreams.Clear();
            AudioStream = null!;
            VideoStream = null!;
            // SubtitlesStream = null!;

            DisposePackets();

            if (fmtCtx != null)
            {
                Interrupter.CloseRequest();
                fixed (AVFormatContext** ptr = &fmtCtx) { avformat_close_input(ptr); fmtCtx = null; }
            }

            if (packet != null) fixed (AVPacket** ptr = &packet) av_packet_free(ptr);

            //CustomIOContext.Dispose();

            // Status = Status.Stopped;
            Disposed = true;

            //  Logger.Log("Disposed", LogLevel.Debug);
        }
    }

    public string Open(string url) => Open(url, null!);
    public string Open(Stream stream) => Open(null!, stream);
    public string Open(string url, Stream stream)
    {
        bool gotLockActions = false;
        bool gotLockFmtCtx = false;
        string error = string.Empty;

        try
        {
            //  Monitor.Enter(LockActions, ref gotLockActions);
            Dispose();
            //  Monitor.Enter(lockFmtCtx, ref gotLockFmtCtx);

            Url = url;

            if (string.IsNullOrEmpty(url) && stream == null)
                return "Invalid empty/null input";

            AVInputFormat* inFmt = null;
            int ret = -1;

            Disposed = false;
            //  Status = Status.Opening;

            // Allocate / Prepare Format Context
            fmtCtx = avformat_alloc_context();
            //fmtCtx->flags |= AVFMT_FLAG_DISCARD_CORRUPT;


            // Open Format Context
            Interrupter.OpenRequest();
            OpenFormat(url, inFmt, out ret);

            if (ret == AVERROR_EXIT || Interrupter.ForceInterrupt == 1)
            {
                if (ret < 0) fmtCtx = null;
                return error = "Cancelled";
            }
            if (ret < 0)
            {
                fmtCtx = null;
                return error = $"[avformat_open_input] {PtrHelpers.AvErrorToString(ret)} ({ret})";
            }

            //find stream info
            ret = avformat_find_stream_info(fmtCtx, null);
            if (ret == AVERROR_EXIT || Interrupter.ForceInterrupt == 1)
            {
                return error = "Cancelled";
            }
            if (ret < 0)
            {
                return error = $"[avformat_find_stream_info] {PtrHelpers.AvErrorToString(ret)} ({ret})";
            }

            // Prevent Multiple Immediate exit requested on eof (maybe should not use avio_feof() to test for the end)
            if (fmtCtx->pb != null)
                fmtCtx->pb->eof_reached = 0;

            bool hasVideo = FillInfo();

            if (Type == MediaType.Video && !hasVideo && AudioStreams.Count == 0)
                return error = $"No audio / video stream found";
            else if (Type == MediaType.Audio && AudioStreams.Count == 0)
                return error = $"No audio stream found";

            packet = av_packet_alloc();
            return error = null;
        }
        catch (Exception ex)
        {
            return error = $"Unknown: {ex.Message}";
        }
        finally
        {
            if (error != null)
                Dispose();
        }
    }

    private void OpenFormat(string url, AVInputFormat* inFmt, out int ret)
    {
        AVDictionary* avopt = null;
        var curOpt = Globals.DefaultVideoFormatOpt;
        foreach (var optKv in curOpt)
            av_dict_set(&avopt, optKv.Key, optKv.Value, 0);

        fixed (AVFormatContext** fmtCtxPtr = &fmtCtx)
            ret = avformat_open_input(fmtCtxPtr, url, inFmt, avopt == null ? null : &avopt);

        if (avopt != null)
        {
            if (ret >= 0)
            {
                AVDictionaryEntry* t = null;

                while ((t = av_dict_get(avopt, "", t, AV_DICT_IGNORE_SUFFIX)) != null)
                    Logger.Log($"Ignoring format option '{PtrHelpers.BytePtrToStringUtf8(t->key)}'", LogLevel.Information);
            }

            av_dict_free(&avopt);
        }
    }


    private bool FillInfo()
    {
        Name = PtrHelpers.BytePtrToStringUtf8(fmtCtx->iformat->name);
        LongName = PtrHelpers.BytePtrToStringUtf8(fmtCtx->iformat->long_name);
        Extensions = PtrHelpers.BytePtrToStringUtf8(fmtCtx->iformat->extensions);

        StartTime = fmtCtx->start_time != AV_NOPTS_VALUE ? fmtCtx->start_time * 10 : 0;
        StartRealTime = fmtCtx->start_time_realtime != AV_NOPTS_VALUE ? fmtCtx->start_time_realtime * 10 : 0;
        Duration = fmtCtx->duration > 0 ? fmtCtx->duration * 10 : 0;

        // External Streams (mainly for .sub will have as start time the first subs timestamp)
        if (fmtCtx->nb_streams == 1 && fmtCtx->streams[0]->codecpar->codec_type == AVMediaType.AVMEDIA_TYPE_SUBTITLE)
            StartTime = 0;

        IsLive = Duration == 0;

        bool hasVideo = false;
        AVStreamToStream = new Dictionary<int, StreamBase>();

        Metadata.Clear();
        AVDictionaryEntry* b = null;
        while (true)
        {
            b = av_dict_get(fmtCtx->metadata, "", b, AV_DICT_IGNORE_SUFFIX);
            if (b == null) break;
            Metadata.Add(PtrHelpers.BytePtrToStringUtf8(b->key), PtrHelpers.BytePtrToStringUtf8(b->value));
        }

        lock (lockStreams)
        {
            for (int i = 0; i < fmtCtx->nb_streams; i++)
            {
                fmtCtx->streams[i]->discard = AVDiscard.AVDISCARD_ALL;

                switch (fmtCtx->streams[i]->codecpar->codec_type)
                {
                    case AVMediaType.AVMEDIA_TYPE_AUDIO:
                        AudioStreams.Add(new AudioStream(fmtCtx->streams[i]));
                        AVStreamToStream.Add(fmtCtx->streams[i]->index, AudioStreams[^1]);
                        break;

                    case AVMediaType.AVMEDIA_TYPE_VIDEO:
                        if ((fmtCtx->streams[i]->disposition & AV_DISPOSITION_ATTACHED_PIC) != 0)
                        {
                            Logger.Log($"Excluding image stream #{i}", LogLevel.Warning);
                            continue;
                        }

                        // TBR: When AllowFindStreamInfo = false we can get valid pixel format during decoding (in case of remuxing only this might crash, possible check if usedecoders?)
                        if (((AVPixelFormat)fmtCtx->streams[i]->codecpar->format) == AVPixelFormat.AV_PIX_FMT_NONE)
                        {
                            Logger.Log($"Excluding invalid video stream #{i}", LogLevel.Warning);
                            continue;
                        }
                        VideoStreams.Add(new VideoStream(fmtCtx->streams[i], fmtCtx));
                        AVStreamToStream.Add(fmtCtx->streams[i]->index, VideoStreams[^1]);
                        hasVideo |= VideoStreams[^1].PixelFormat != AVPixelFormat.AV_PIX_FMT_NONE;
                        break;

                    default:
                        Logger.Log($"#[Unknown #{i}] {fmtCtx->streams[i]->codecpar->codec_type}", LogLevel.Warning);
                        break;
                }
            }
        }
        return hasVideo;
    }

    public int Seek(long ticks, bool forward = false)
    {
        // lock (LockActions)
        {
            if (Disposed) return -1;

            int ret;
            long savedPbPos = 0;

            Interrupter.ForceInterrupt = 1;
            lock (lockFmtCtx)
            {
                Interrupter.ForceInterrupt = 0;

                // Flush required because of the interrupt
                if (fmtCtx->pb != null)
                {
                    savedPbPos = fmtCtx->pb->pos;
                    avio_flush(fmtCtx->pb);
                    fmtCtx->pb->error = 0; // AVERROR_EXIT will stay forever and will cause the demuxer to go in Status Stopped instead of Ended (after interrupted seeks)
                    fmtCtx->pb->eof_reached = 0;
                }
                avformat_flush(fmtCtx);


                Interrupter.SeekRequest();
                if (VideoStream != null)
                {
                    ret = ticks == StartTime
                        ? avformat_seek_file(fmtCtx, -1, 0, 0, 0, 0)
                        : av_seek_frame(fmtCtx, -1, ticks / 10, forward ? AVSEEK_FLAG_FRAME : AVSEEK_FLAG_BACKWARD);
                }
                else
                {
                    ret = forward ?
                        avformat_seek_file(fmtCtx, -1, ticks / 10, ticks / 10, long.MaxValue, AVSEEK_FLAG_ANY) :
                        avformat_seek_file(fmtCtx, -1, long.MinValue, ticks / 10, ticks / 10, AVSEEK_FLAG_ANY);
                }

                if (ret < 0)
                {

                    ret = VideoStream != null
                        ? av_seek_frame(fmtCtx, -1, ticks / 10, forward ? AVSEEK_FLAG_BACKWARD : AVSEEK_FLAG_FRAME)
                        : forward ?
                            avformat_seek_file(fmtCtx, -1, long.MinValue, ticks / 10, ticks / 10, AVSEEK_FLAG_ANY) :
                            avformat_seek_file(fmtCtx, -1, ticks / 10, ticks / 10, long.MaxValue, AVSEEK_FLAG_ANY);

                    if (ret < 0)
                    {
                        //Logger.Log($"Seek failed 2/2 {Utils.AvErrorToString(ret)} ({ret})", LogLevel.Warning);

                        // Flush required because of seek failure (reset pb to last pos otherwise will be eof) - Mainly for NoTimestamps (TODO: byte seek/calc dur/percentage)
                        if (fmtCtx->pb != null)
                        {
                            avio_flush(fmtCtx->pb);
                            fmtCtx->pb->error = 0;
                            fmtCtx->pb->eof_reached = 0;
                            avio_seek(fmtCtx->pb, savedPbPos, 0);
                        }
                        avformat_flush(fmtCtx);
                    }
                    else
                        lastSeekTime = ticks - StartTime;
                }
                else
                    lastSeekTime = ticks - StartTime;

                DisposePackets();

            }

            return ret; // >= 0 for success
        }
    }

    public void RunInternal()
    {
        int ret = 0;
        int allowedErrors = 5;
        bool gotAVERROR_EXIT = false;
        long lastVideoPacketPts = 0;
        long bufferDuration = 30 * (long)1000 * 10000;
        int bufferPackets = 100;
        do
        {
            // Wait until not QueueFull
            if (BufferedDuration > bufferDuration || (bufferPackets != 0 && CurPackets.Count > bufferPackets))
            {
                while ((BufferedDuration > bufferDuration || (bufferPackets != 0 && CurPackets.Count > bufferPackets)))
                    Thread.Sleep(20);
            }

            // Wait possible someone asks for lockFmtCtx
            else if (gotAVERROR_EXIT)
            {
                gotAVERROR_EXIT = false;
                Thread.Sleep(5);
            }

            // Demux Packet
            lock (lockFmtCtx)
            {
                Interrupter.ReadRequest();
                ret = av_read_frame(fmtCtx, packet);
                if (Interrupter.ForceInterrupt != 0)
                {
                    av_packet_unref(packet);
                    gotAVERROR_EXIT = true;
                    continue;
                }

                // Possible check if interrupt/timeout and we dont seek to reset the backend pb->pos = 0?
                if (ret != 0)
                {
                    av_packet_unref(packet);
                    if (ret == AVERROR_EOF)
                    {
                        // Status = Status.Ended;
                        break;
                    }

                    allowedErrors--;
                    // Logger.Log($"{Utils.AvErrorToString(ret)} ({ret})", LogLevel.Warning);

                    if (allowedErrors == 0)
                    {
                        Logger.Log("Too many errors!", LogLevel.Error);
                        // Status = Status.Stopping;
                        break;
                    }

                    gotAVERROR_EXIT = true;
                    continue;
                }

                if (!EnabledStreams.Contains(packet->stream_index))
                {
                    av_packet_unref(packet); continue;
                }

                // Enqueue Packet (AVS Queue or Single Queue)
                switch (fmtCtx->streams[packet->stream_index]->codecpar->codec_type)
                {
                    case AVMediaType.AVMEDIA_TYPE_AUDIO:
                        AudioPackets.Enqueue(packet);
                        packet = av_packet_alloc();
                        break;

                    case AVMediaType.AVMEDIA_TYPE_VIDEO:
                        lastVideoPacketPts = packet->pts;
                        VideoPackets.Enqueue(packet);
                        packet = av_packet_alloc();
                        break;

                    case AVMediaType.AVMEDIA_TYPE_SUBTITLE:
                        SubtitlesPackets.Enqueue(packet);
                        packet = av_packet_alloc();
                        break;

                    default:
                        av_packet_unref(packet);
                        break;
                }
            }
        } while (true);
    }

    /// <summary> Gets next VideoPacket from the existing queue or demuxes it if required (Demuxer must not be running) </summary>
    public int GetNextVideoPacket()
    {
        if (VideoPackets.Count > 0)
        {
            packet = VideoPackets.Dequeue();
            return 0;
        }
        else
            return GetNextPacket(VideoStream.Index);
    }

    /// <summary> Pushes the demuxer to the next available packet (Demuxer must not be running) </summary>
    public int GetNextPacket(int streamIndex = -1)
    {
        int ret;

        while (true)
        {
            Interrupter.ReadRequest();
            ret = av_read_frame(fmtCtx, packet);

            if (ret != 0)
            {
                av_packet_unref(packet);

                if ((ret == AVERROR_EXIT && fmtCtx->pb != null && fmtCtx->pb->eof_reached != 0) || ret == AVERROR_EOF)
                {
                    packet = av_packet_alloc();
                    packet->data = null;
                    packet->size = 0;
                }

                return ret;
            }

            if (streamIndex != -1)
            {
                if (packet->stream_index == streamIndex)
                    return 0;
            }

            av_packet_unref(packet);
        }
    }

    public void EnableStream(StreamBase stream)
    {
        lock (lockFmtCtx)
        {
            // if (Disposed || stream == null || EnabledStreams.Contains(stream.Index)) return;

            EnabledStreams.Add(stream.Index);
            var ff = fmtCtx->streams[stream.Index]->discard;
            fmtCtx->streams[stream.Index]->discard = AVDiscard.AVDISCARD_DEFAULT;

            switch (stream.CodecType)
            {
                case AVMediaType.AVMEDIA_TYPE_AUDIO:
                    AudioStream = (AudioStream)stream;
                    break;

                case AVMediaType.AVMEDIA_TYPE_VIDEO:
                    VideoStream = (VideoStream)stream;
                    VideoPackets.frameDuration = (long)(VideoStream.FrameDuration > 0 ? VideoStream.FrameDuration : 30 * 1000 * 10000);
                    break;
            }

            CurPackets = VideoStream != null ? VideoPackets
                    : (AudioStream != null ? AudioPackets : SubtitlesPackets);
        }
    }
    public void DisableStream(StreamBase stream)
    {
        lock (lockFmtCtx)
        {
            if (Disposed || stream == null || !EnabledStreams.Contains(stream.Index)) return;

            /* AVDISCARD_ALL causes syncing issues between streams (TBR: bandwidth?)
             * 1) While switching video streams will not switch at the same timestamp
             * 2) By disabling video stream after a seek, audio will not seek properly
             * 3) HLS needs to update hlsCtx->first_time and read at least on package before seek to be accurate
             */

            fmtCtx->streams[stream.Index]->discard = AVDiscard.AVDISCARD_ALL;
            EnabledStreams.Remove(stream.Index);

            switch (stream.CodecType)
            {
                case AVMediaType.AVMEDIA_TYPE_AUDIO:
                    AudioStream = null;
                    AudioPackets.Clear();
                    break;

                case AVMediaType.AVMEDIA_TYPE_VIDEO:
                    VideoStream = null;
                    VideoPackets.Clear();
                    break;
            }

            CurPackets = VideoStream != null ? VideoPackets : (AudioStream != null ? AudioPackets : SubtitlesPackets);
            //  Logger.Log($"[{stream.Type} #{stream.StreamIndex}] Disabled", LogLevel.Debug);
        }
    }

    public void SwitchStream(StreamBase stream)
    {
        lock (lockFmtCtx)
        {
            if (stream.CodecType == AVMediaType.AVMEDIA_TYPE_AUDIO)
                DisableStream(AudioStream);
            else if (stream.CodecType == AVMediaType.AVMEDIA_TYPE_VIDEO)
                DisableStream(VideoStream);
            EnableStream(stream);
        }
    }

}



public unsafe class PacketQueue
{
    readonly Demuxer demuxer;
    readonly ConcurrentQueue<IntPtr> packets = new();
    public long frameDuration = 30 * 1000 * 10000; // in case of negative buffer duration calculate it based on packets count / FPS

    public long Bytes { get; private set; }
    public long BufferedDuration { get; private set; }
    public long CurTime { get; private set; }
    public int Count => packets.Count;
    public bool IsEmpty => packets.IsEmpty;

    public long FirstTimestamp { get; private set; } = AV_NOPTS_VALUE;
    public long LastTimestamp { get; private set; } = AV_NOPTS_VALUE;

    public PacketQueue(Demuxer demuxer) => this.demuxer = demuxer;

    public void Clear()
    {
        lock (packets)
        {
            while (!packets.IsEmpty)
            {
                packets.TryDequeue(out IntPtr packetPtr);
                if (packetPtr == IntPtr.Zero) continue;
                AVPacket* packet = (AVPacket*)packetPtr;
                av_packet_free(&packet);
            }

            FirstTimestamp = AV_NOPTS_VALUE;
            LastTimestamp = AV_NOPTS_VALUE;
            Bytes = 0;
            BufferedDuration = 0;
            CurTime = 0;
        }
    }

    public void Enqueue(AVPacket* packet)
    {
        lock (packets)
        {
            packets.Enqueue((IntPtr)packet);

            if (packet->dts != AV_NOPTS_VALUE || packet->pts != AV_NOPTS_VALUE)
            {
                LastTimestamp = packet->dts != AV_NOPTS_VALUE ?
                    (long)(packet->dts * demuxer.AVStreamToStream[packet->stream_index].TimebaseD) :
                    (long)(packet->pts * demuxer.AVStreamToStream[packet->stream_index].TimebaseD);

                if (FirstTimestamp == AV_NOPTS_VALUE)
                {
                    FirstTimestamp = LastTimestamp;
                    UpdateCurTime();
                }
                else
                {
                    BufferedDuration = LastTimestamp - FirstTimestamp;
                    if (BufferedDuration < 0)
                        BufferedDuration = packets.Count * frameDuration;
                }
            }
            else
                BufferedDuration = packets.Count * frameDuration;

            Bytes += packet->size;
        }
    }

    public AVPacket* Dequeue()
    {
        lock (packets)
            if (packets.TryDequeue(out IntPtr packetPtr))
            {
                AVPacket* packet = (AVPacket*)packetPtr;

                if (packet->dts != AV_NOPTS_VALUE || packet->pts != AV_NOPTS_VALUE)
                {
                    FirstTimestamp = packet->dts != AV_NOPTS_VALUE ?
                        (long)(packet->dts * demuxer.AVStreamToStream[packet->stream_index].TimebaseD) :
                        (long)(packet->pts * demuxer.AVStreamToStream[packet->stream_index].TimebaseD);
                    UpdateCurTime();
                }
                else
                    BufferedDuration = packets.Count * frameDuration;

                return (AVPacket*)packetPtr;
            }

        return null;
    }

    public AVPacket* Peek()
        => packets.TryPeek(out IntPtr packetPtr)
        ? (AVPacket*)packetPtr
        : (AVPacket*)null;

    internal void UpdateCurTime()
    {
        CurTime = FirstTimestamp - demuxer.StartTime;

        if (CurTime < 0)
            CurTime = 0;

        BufferedDuration = LastTimestamp - FirstTimestamp;

        if (BufferedDuration < 0)
            BufferedDuration = packets.Count * frameDuration;
    }
}