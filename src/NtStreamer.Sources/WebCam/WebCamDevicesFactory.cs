using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MediaFoundation;
using MediaFoundation.Misc;
using MediaFoundation.Transform;


namespace NtStreamer.Sources.WebCam;

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using MediaFoundation;
using MediaFoundation.Misc;

public class VideoDeviceFactory
{
    public class VideoFormatInfo
    {
        public int Width;
        public int Height;
        public int FPS;
        public Guid SubType;

        public string SubTypeName => GetFriendlyName(SubType);

        public override string ToString() => $"{Width}x{Height} @ {FPS}fps, Format: {SubTypeName}";

        private string GetFriendlyName(Guid g)
        {
            return g switch
            {
                var _ when g == MFMediaType.RGB32 => "RGB32",
                var _ when g == MFMediaType.RGB24 => "RGB24",
                var _ when g == MFMediaType.YUY2 => "YUY2",
                var _ when g == MFMediaType.NV12 => "NV12",
                var _ when g == MFMediaType.MJPG => "MJPEG",
                _ => g.ToString()
            };
        }
    }

    public class VideoDeviceInfo
    {
        public string Name { get; set; }
        public string SymbolicLink { get; set; }
        public List<VideoFormatInfo> SupportedFormats { get; set; } = new List<VideoFormatInfo>();
    }

    public static List<VideoDeviceInfo> GetVideoDevices()
    {
        var devices = new List<VideoDeviceInfo>();

        // Инициализация Media Foundation
        MF.Startup();

        var res = MF.EnumVideoDeviceSources(out var videoSources);
        if (res != HResult.S_OK)
            return devices;

        foreach (var device in videoSources)
        {
            device.GetAllocatedString(MFAttributesClsid.MF_DEVSOURCE_ATTRIBUTE_FRIENDLY_NAME, out var name);
            device.GetAllocatedString(MFAttributesClsid.MF_DEVSOURCE_ATTRIBUTE_SOURCE_TYPE_VIDCAP_SYMBOLIC_LINK, out var symbolicLink);

            var devInfo = new VideoDeviceInfo
            {
                Name = name,
                SymbolicLink = symbolicLink
            };

            if (device.ActivateObject(typeof(IMFMediaSource).GUID, out var ppv) != HResult.S_OK)
                continue;


            devInfo.SupportedFormats.AddRange(GetDeviceFormats((IMFMediaSource)ppv));

            devices.Add(devInfo);

            Marshal.ReleaseComObject(ppv);
            Marshal.ReleaseComObject(device);
        }

        return devices;
    }

    private static List<VideoFormatInfo> GetDeviceFormats(IMFMediaSource source)
    {
        var formats = new List<VideoFormatInfo>();
        try
        {
            MF.CreateSourceReaderFromMediaSource(source, out var reader);

            for (int i = 0; ; i++)
            {
                if (reader.GetNativeMediaType(SourceReaderFirstStream.FirstVideoStream, i, out IMFMediaType mediaType) != 0)
                    break;

                var format = MediaTypeToVideoFormat(mediaType);
                if (format is not null)
                    formats.Add(format);

                Marshal.ReleaseComObject(mediaType);
            }

            Marshal.ReleaseComObject(reader);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine("Ошибка при получении форматов: " + ex.Message);
        }
        finally
        {

        }

        return formats;
    }

    private static VideoFormatInfo MediaTypeToVideoFormat(IMFMediaType mediaType)
    {
        mediaType.GetGUID(MFAttributesClsid.MF_MT_MAJOR_TYPE, out Guid majorType);
        if (majorType != MFMediaType.Video)
            return default;

        mediaType.GetGUID(MFAttributesClsid.MF_MT_SUBTYPE, out Guid subType);

        MFExtern.MFGetAttributeSize(mediaType, MFAttributesClsid.MF_MT_FRAME_SIZE, out int width, out int height);
        MFExtern.MFGetAttributeRatio(mediaType, MFAttributesClsid.MF_MT_FRAME_RATE, out int fpsNum, out int fpsDen);
        int fps = fpsDen > 0 ? fpsNum / fpsDen : 30;

        return new VideoFormatInfo
        {
            Width = width,
            Height = height,
            FPS = fps,
            SubType = subType
        };
    }
}
