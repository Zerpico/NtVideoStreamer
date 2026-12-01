namespace NtStreamer.Client.Shared.Formatting;

internal static class UploadErrors
{
    private const string ConnectionResetText =
        "Сервер разорвал соединение во время загрузки. Возможно, файл больше допустимого размера.";

    /// <summary>Обрыв транспорта HttpClient приходит как "Error while copying content to a stream".</summary>
    public static string Describe(Exception exception) =>
        exception is HttpRequestException { InnerException: IOException } or IOException
            ? ConnectionResetText
            : exception.Message;
}
