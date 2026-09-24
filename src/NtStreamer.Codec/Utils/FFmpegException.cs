namespace NtStreamer.Codec.Demuxer.FFmpegUtils;

/// <summary>Исключение, когда вызов FFmpeg вернул код ошибки (отрицательный).</summary>
[Serializable]
public class FFmpegException : Exception
{
    /// <summary>Создаёт исключение по коду ошибки</summary>
    public FFmpegException(int errorCode)
    {
        ErrorCode = errorCode;
        ErrorMessage = CreateMessage(errorCode);
    }

    /// <summary>Создаёт исключение с сообщением</summary>
    /// <param name="message">Текст исключения</param>
    public FFmpegException(string message)
        : base(message)
        => ErrorMessage = message;

    /// <summary>Создаёт исключение с сообщением и кодом ошибки</summary>
    /// <param name="message">Текст исключения</param>
    /// <param name="errorCode">Код ошибки FFmpeg</param>
    public FFmpegException(string message, int errorCode)
        : base(CreateMessage(message, errorCode))
    {
        ErrorCode = errorCode;
        ErrorMessage = StringConverter.DecodeMessage(errorCode);
    }

    /// <summary> Код ошибки, возвращённый методом FFmpeg </summary>
    public int? ErrorCode { get; }

    /// <summary> Текст, декодированный из кода ошибки </summary>
    public string ErrorMessage { get; }

    private static string CreateMessage(string msg, int errCode)
        => $"{msg} Error code: {errCode} : {StringConverter.DecodeMessage(errCode)}";

    private static string CreateMessage(int errCode)
        => $"Error code: {errCode} : {StringConverter.DecodeMessage(errCode)}";
}