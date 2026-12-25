namespace NtStreamer.SDK.Problems;

/// <summary>
/// Стабильные машинные коды ошибок API. Клиент использует их для локализации и логики,
/// поэтому значения не должны переименовываться; новые коды только добавляются.
/// </summary>
public static class ApiProblemCodes
{
    // Общие
    public const string ValidationFailed = "validation_failed";
    public const string BadRequest = "bad_request";
    public const string InvalidJson = "invalid_json";
    public const string NotFound = "not_found";
    public const string RouteNotFound = "route_not_found";
    public const string Unauthorized = "unauthorized";
    public const string Forbidden = "forbidden";
    public const string Conflict = "conflict";
    public const string RateLimited = "rate_limited";
    public const string ServerError = "server_error";
    public const string ServerUnavailable = "server_unavailable";
    public const string UnsupportedMediaType = "unsupported_media_type";
    public const string PayloadTooLarge = "payload_too_large";
    public const string HttpError = "http_error";

    // Валидация полей
    public const string Required = "required";
    public const string InvalidFormat = "invalid_format";
    public const string OutOfRange = "out_of_range";
    public const string TooLong = "too_long";
    public const string TooShort = "too_short";
    public const string InvalidValue = "invalid_value";
    public const string UnsupportedValue = "unsupported_value";

    // Сервер и каналы
    public const string InvalidProtocols = "invalid_protocols";
    public const string InvalidPort = "invalid_port";
    public const string ChannelAlreadyExists = "channel_already_exists";
    public const string ChannelNotFound = "channel_not_found";
    public const string InvalidSource = "invalid_source";
    public const string InvalidGeneratorConfiguration = "invalid_generator_configuration";

    // Устройства
    public const string DeviceNotFound = "device_not_found";
    public const string DeviceAccessDenied = "device_access_denied";
    public const string DeviceBusy = "device_busy";
    public const string DeviceTimeout = "device_timeout";
    public const string DeviceModeNotSupported = "device_mode_not_supported";
    public const string DeviceUnavailable = "device_unavailable";

    // Медиатека
    public const string FileNotFound = "file_not_found";
    public const string FileInUse = "file_in_use";
    public const string EmptyFile = "empty_file";
    public const string FileTooLarge = "file_too_large";
    public const string StorageLimitExceeded = "storage_limit_exceeded";
    public const string UnsupportedMediaFile = "unsupported_media_file";
    public const string UploadFailed = "upload_failed";
    public const string UploadNotFound = "upload_not_found";
    public const string UploadChunkMismatch = "upload_chunk_mismatch";
    public const string MediaStorageUnavailable = "media_storage_unavailable";
}
