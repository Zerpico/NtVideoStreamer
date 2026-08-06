using System;
using System.Collections.Generic;
using System.Linq;

namespace NtStreamer.Rtsp.Session;

internal class RtspSdpParser
{
    private string _sdp = string.Empty;
    private SdpTitle _title = new();
    public List<SdpMedia> SdpMedia = new List<SdpMedia>();

    public void Parse(string sdp)
    {
        _sdp = sdp;
        int parseTitle = 1;
        _title = new SdpTitle();
        SdpMedia media = new();

        var sdpLines = Split(sdp, "\n");
        for (int i = 0; i < sdpLines.Count; i++)
        {
            var line = sdpLines[i];
            if (line.Length < 2 || line[1] != '=')
            {
                continue;
            }
            if (line[line.Length - 1] == '\r')
            {
                line = line.Substring(0, line.Length - 1);
            }
            var key = line[0];

            if (parseTitle == 1)
            {
                if (key == 'm')
                {
                    parseTitle = 0;
                }
                else
                {
                    _title.MapTitle_[key] = line.Substring(2);
                    continue;
                }
            }

            if (parseTitle == 0)
            {
                switch (key)
                {
                    case 'm':
                        media = new SdpMedia();
                        var vecM = Split(line.Substring(2), " ");
                        if (vecM.Count < 4)
                        {
                            return;
                        }
                        media.TrackType_ = vecM[0];
                        media.Port_ = int.Parse(vecM[1]);
                        media.PayloadType_ = int.Parse(vecM[3]);
                        media.Index_ = SdpMedia.Count;
                        SdpMedia.Add(media);
                        break;

                    case 'a':
                        var strA = line.Substring(2);
                        var pos = strA.IndexOf(':');
                        if (pos != -1)
                        {
                            var aKey = strA.Substring(0, pos);
                            if (aKey == "rtpmap")
                            {
                                var value = strA.Substring(pos + 1);
                                pos = value.IndexOf(' ');
                                if (pos == -1)
                                {
                                    break;
                                }
                                var pt = value.Substring(0, pos);
                                if (pt != media.PayloadType_.ToString())
                                {
                                    media.MapAttr_[aKey] = value;
                                }
                                else
                                {
                                    var codec = value.Substring(pos + 1);
                                    var vec = Split(codec, "/");
                                    if (vec.Count < 2)
                                    {
                                        break;
                                    }
                                    media.Codec_ = vec[0];
                                    media.Samplerate_ = int.Parse(vec[1]);
                                    if (vec.Count == 3)
                                    {
                                        media.Channel_ = int.Parse(vec[2]);
                                    }
                                }
                            }
                            else if (aKey == "fmtp")
                            {
                                var value = strA.Substring(pos + 1);
                                pos = value.IndexOf(' ');
                                if (pos == -1)
                                {
                                    break;
                                }
                                var pt = value.Substring(0, pos);
                                if (pt != media.PayloadType_.ToString())
                                {
                                    media.MapAttr_[aKey] = value;
                                }
                                else
                                {
                                    media.Fmtp_ = value.Substring(pos + 1);
                                }
                            }
                            else if (aKey == "control")
                            {
                                media.Control_ = strA.Substring(pos + 1);
                            }
                            else
                            {
                                media.MapAttr_[aKey] = strA.Substring(pos + 1);
                            }
                        }
                        break;

                    default:
                        media.Mapmedia_[key] = line.Substring(2);
                        break;
                }
            }
        }
    }

    private List<string> Split(string input, string delimiter)
    {
        return input.Split(new[] { delimiter }, StringSplitOptions.None).ToList();
    }
}

// Вспомогательные классы
internal class SdpTitle
{
    public Dictionary<char, string> MapTitle_ { get; set; } = new Dictionary<char, string>();
}

internal class SdpMedia
{
    public string TrackType_ { get; set; } = string.Empty;
    public int Port_ { get; set; }
    public int PayloadType_ { get; set; }
    public int Index_ { get; set; }
    public string Codec_ { get; set; } = string.Empty;
    public int Samplerate_ { get; set; }
    public int Channel_ { get; set; }
    public string Fmtp_ { get; set; } = string.Empty;
    public string Control_ { get; set; } = string.Empty;
    public Dictionary<string, string> MapAttr_ { get; set; } = new Dictionary<string, string>();
    public Dictionary<char, string> Mapmedia_ { get; set; } = new Dictionary<char, string>();
}