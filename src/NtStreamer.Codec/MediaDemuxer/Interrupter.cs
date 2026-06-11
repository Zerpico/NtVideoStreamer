using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using FFmpeg.AutoGen;

namespace NtStreamer.Codec.MediaDemuxer;

public unsafe class Interrupter
{
    public int ForceInterrupt { get; set; }
    public Requester Requester { get; private set; }
    public int Interrupted { get; private set; }
    protected Demuxer demuxer;
    public Interrupter(Demuxer demuxer)
    {
        this.demuxer = demuxer;
    }

    public void ReadRequest()
    {
        Requester = Requester.Read;
    }

    public void SeekRequest()
    {
        Requester = Requester.Seek;
    }

    public void OpenRequest()
    {
        Requester = Requester.Open;
    }

    public void CloseRequest()
    {
        Requester = Requester.Close;
    }
}

public enum Requester
{
    Close,
    Open,
    Read,
    Seek
}