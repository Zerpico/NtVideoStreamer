
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using MediaFoundation;
using MediaFoundation.Misc;
using MediaFoundation.Transform;

[ComVisible(true)]
public class VideoCaptureCallback : IMFSourceReaderCallback
{
    public event Action<Bitmap> OnFrameReceived;
    public event Action<byte[], int, int, int> OnRawFrameReceived; // data, stride, width, height

    public void OnReadSample(int streamIndex, int streamFlags, long timestamp, IntPtr durationPtr, IMFSample sample)
    {
        if (sample != null)
        {
            try
            {
                sample.GetBufferByIndex(0, out IMFMediaBuffer buffer);
                buffer.Lock(out IntPtr data, out _, out int length);

                // Получаем тип медиа
                MF.CreateAttributes(out IMFAttributes attrs, 0);
                sample.ConvertToContiguousBuffer(out IMFMediaBuffer contiguous);
                Marshal.ReleaseComObject(contiguous);

                // Текущий тип из SourceReader
                MF.CreateSourceReaderFromURL("", null, out IMFSourceReader reader);
                reader.GetCurrentMediaType(streamIndex, out IMFMediaType mediaType);
                Marshal.ReleaseComObject(reader);

                MFExtern.MFGetAttributeSize(mediaType, MFAttributesClsid.MF_MT_FRAME_SIZE, out int width, out int height);
                MFExtern.MFGetAttributeSize(mediaType, MFAttributesClsid.MF_MT_DEFAULT_STRIDE, out int stride, out _);
                if (stride <= 0) stride = width * 4; // RGB32 fallback

                mediaType.GetGUID(MFAttributesClsid.MF_MT_SUBTYPE, out Guid subtype);

                // Копируем данные
                byte[] frameData = new byte[length];
                Marshal.Copy(data, frameData, 0, length);

                buffer.Unlock();
                Marshal.ReleaseComObject(buffer);
                Marshal.ReleaseComObject(mediaType);

                // Выдаём raw данные
                OnRawFrameReceived?.Invoke(frameData, stride, width, height);

                // Конвертируем в Bitmap, если нужно
                if (subtype == MFMediaType.VideoFormat.RGB32)
                {
                    var bmp = new Bitmap(width, height, stride, PixelFormat.Format32bppRgb,
                        Marshal.UnsafeAddrOfPinnedArrayElement(frameData, 0));
                    var bmpCopy = new Bitmap(bmp);
                    bmp.Dispose();

                    OnFrameReceived?.Invoke(bmpCopy);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Ошибка обработки кадра: " + ex.Message);
            }
        }

        // Читаем следующий кадр
        MF.CreateSourceReaderFromURL("", null, out IMFSourceReader readerNext);
        readerNext.ReadSample(streamIndex, 0, null, null, null, null);
        Marshal.ReleaseComObject(readerNext);
    }

    public void OnEvent(int streamIndex, IMFMediaEvent pEvent) { }
    public void OnFlush(int streamIndex) { }
}
