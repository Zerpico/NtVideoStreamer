using System.Drawing;
using NtStreamer.SDK.Models;
using NtStreamer.SDK.Models.Responses;

namespace NtStreamer.Client.Core.Helpers;

/// <summary>
/// Размер кадра для подсказок интерфейса («≈960×540»): считается до сохранения, когда сервера рядом нет.</summary>
/// <remarks>
/// Правило то же, что у серверного <c>VideoSizeResolver</c>, но по снимку MediaInfo, а не по живой
/// дорожке, - отсюда «≈» в подписях.</remarks>
public static class VideoSizePreview
{
    /// <summary>Размеры видеодорожки из снимка файла; null, если файл не распознан или видео в нём нет.</summary>
    public static Size? SourceSize(UploadFileResponse? file)
    {
        VideoStreamInfoResponse? video =
            file?.MediaInfo?.Streams.OfType<VideoStreamInfoResponse>().FirstOrDefault();
        return video is { Width: > 0, Height: > 0 } ? new Size(video.Width, video.Height) : null;
    }

    /// <summary>Целевой размер масштабом источника, включая увеличение (его дробью не выразить -
    /// значение больше 1 на проводе читается как пиксели). null, если размеры источника неизвестны.</summary>
    public static Size? Scale(int sourceWidth, int sourceHeight, double factor)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0 || !double.IsFinite(factor) || factor <= 0)
        {
            return null;
        }

        return new Size(Even(sourceWidth * factor), Even(sourceHeight * factor));
    }

    /// <summary>Целевой размер по намерению; null, если размеры источника неизвестны.</summary>
    public static Size? Resolve(int sourceWidth, int sourceHeight, double? width, double? height)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0)
        {
            return null;
        }

        SizeUnit w = TranscodeCatalog.Unit(width);
        SizeUnit h = TranscodeCatalog.Unit(height);

        if (w == SizeUnit.Ratio && h == SizeUnit.Ratio)
        {
            return new Size(sourceWidth, sourceHeight);
        }

        if (w == SizeUnit.Ratio)
        {
            var byHeight = Side(height, sourceHeight);
            return new Size(Ratio(sourceWidth, sourceHeight, byHeight), byHeight);
        }

        if (h == SizeUnit.Ratio)
        {
            var byWidth = Side(width, sourceWidth);
            return new Size(byWidth, Ratio(sourceHeight, sourceWidth, byWidth));
        }

        return new Size(Side(width, sourceWidth), Side(height, sourceHeight));
    }

    private static int Side(double? value, int source)
    {
        return TranscodeCatalog.Unit(value) switch
        {
            SizeUnit.Scale => Even(source * value!.Value),
            SizeUnit.Pixels => Even(value!.Value),
            _ => source
        };
    }

    private static int Ratio(int source, int sourceOther, int targetOther)
    {
        return sourceOther > 0 ? Even(source * targetOther / (double)sourceOther) : source;
    }

    /// <summary>Вниз до чётного и в границах контракта.</summary>
    private static int Even(double pixels)
    {
        var bounded = double.IsFinite(pixels) ? Math.Clamp(pixels, 2, TranscodeCatalog.MaxSize) : 2;
        return (int)Math.Round(bounded) & ~1;
    }
}
