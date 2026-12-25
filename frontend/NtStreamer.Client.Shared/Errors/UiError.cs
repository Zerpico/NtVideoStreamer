using System.Net;
using System.Text.Json;
using NtStreamer.SDK.Problems;

namespace NtStreamer.Client.Shared.Errors;

public sealed record UiFieldError(string Field, string Message, string? Code = null);

/// <summary>
/// Ошибка для показа пользователю. Код и технические данные хранятся отдельно от текста:
/// по коду можно подобрать локализацию, а traceId и HTTP-статус показываются в «Подробностях».
/// </summary>
public sealed record UiError(
    string Title,
    string Message,
    string? Code = null,
    int? Status = null,
    string? TraceId = null,
    string? TechnicalDetails = null,
    IReadOnlyList<UiFieldError>? FieldErrors = null)
{
    public bool HasDetails => !string.IsNullOrWhiteSpace(TechnicalDetails);

    public string? MessageFor(string field) =>
        FieldErrors?.FirstOrDefault(error => string.Equals(error.Field, field, StringComparison.OrdinalIgnoreCase))?.Message;

    public static UiError FromException(Exception exception)
    {
        if (exception is NtStreamerApiException api)
        {
            var fieldErrors = BuildFieldErrors(api);
            var (knownTitle, knownMessage) = ErrorText.Find(api.Code);

            var statusCode = api.StatusCode ?? HttpStatusCode.InternalServerError;
            var title = knownTitle
                        ?? (string.IsNullOrWhiteSpace(api.Title) ? ErrorText.ForStatus(statusCode) : api.Title!);
            var message = knownMessage
                          ?? (string.IsNullOrWhiteSpace(api.Detail) ? title : api.Detail!);

            return new UiError(
                title,
                message,
                api.Code,
                (int)statusCode,
                api.TraceId,
                BuildTechnicalDetails(api),
                fieldErrors);
        }

        if (exception is TaskCanceledException or TimeoutException)
        {
            return new UiError(
                "Сервер не ответил вовремя",
                "Проверьте подключение и попробуйте ещё раз.",
                "timeout");
        }

        if (exception is OutOfMemoryException)
        {
            return new UiError(
                "Недостаточно памяти",
                "Для операции не хватило памяти. Закройте лишние вкладки и попробуйте ещё раз или выберите файл меньшего размера.",
                "out_of_memory");
        }

        if (exception is HttpRequestException or IOException)
        {
            return new UiError(
                "Нет связи с сервером",
                "Не удалось связаться с сервером. Проверьте подключение и попробуйте ещё раз.",
                "server_unavailable");
        }

        return new UiError("Не удалось выполнить операцию", exception.Message, "client_error");
    }

    public static UiError Text(string title, string message, string? code = null) =>
        new(title, message, code);

    public static UiError Validation(string message, string? field = null) =>
        new(
            "Проверьте заполнение полей",
            message,
            ApiProblemCodes.ValidationFailed,
            FieldErrors: field is null ? null : [new UiFieldError(field, message, ApiProblemCodes.InvalidValue)]);

    private static IReadOnlyList<UiFieldError>? BuildFieldErrors(NtStreamerApiException api)
    {
        var result = new List<UiFieldError>();

        if (api.Violations is { Count: > 0 })
        {
            foreach (var violation in api.Violations)
            {
                var field = violation.Field ?? "";
                var message = field.Length > 0 ? api.Errors?.GetValueOrDefault(field)?.FirstOrDefault() : null;
                message ??= ErrorText.ForViolation(violation) ?? violation.Message ?? "Некорректное значение.";
                result.Add(new UiFieldError(field, message, violation.Code));
            }
        }
        else if (api.Errors is { Count: > 0 })
        {
            foreach (var (field, messages) in api.Errors)
            {
                foreach (var message in messages)
                    result.Add(new UiFieldError(field, message));
            }
        }

        return result.Count > 0 ? result : null;
    }

    private static string? BuildTechnicalDetails(NtStreamerApiException api)
    {
        var statusCode = api.StatusCode ?? HttpStatusCode.InternalServerError;
        var parts = new List<string>();
        parts.Add($"HTTP: {(int)statusCode} {statusCode}");
        if (!string.IsNullOrWhiteSpace(api.Code))
            parts.Add($"Код: {api.Code}");
        if (!string.IsNullOrWhiteSpace(api.TraceId))
            parts.Add($"ID ошибки: {api.TraceId}");
        if (!string.IsNullOrWhiteSpace(api.Instance))
            parts.Add($"Запрос: {api.Instance}");
        if (!string.IsNullOrWhiteSpace(api.Title))
            parts.Add($"Ответ сервера: {api.Title}");
        if (!string.IsNullOrWhiteSpace(api.Detail))
            parts.Add(api.Detail);
        return string.Join("\n", parts);
    }
}

/// <summary>Русские тексты ошибок по стабильным кодам. Позже сюда добавляются другие языки/ресурсы.</summary>
internal static class ErrorText
{
    private static readonly Dictionary<string, (string Title, string Message)> Known = new(StringComparer.Ordinal)
    {
        [ApiProblemCodes.ValidationFailed] = ("Ошибка валидации", "Проверьте заполнение полей."),
        [ApiProblemCodes.BadRequest] = ("Некорректный запрос", "Проверьте параметры запроса."),
        [ApiProblemCodes.InvalidJson] = ("Некорректный запрос", "Тело запроса не является корректным JSON."),
        [ApiProblemCodes.NotFound] = ("Не найдено", "Запрошенные данные не найдены на сервере."),
        [ApiProblemCodes.RouteNotFound] = ("Метод API не найден", "Сервер не поддерживает этот метод API. Возможно, клиент новее сервера."),
        [ApiProblemCodes.Unauthorized] = ("Требуется авторизация", "Войдите в систему и попробуйте ещё раз."),
        [ApiProblemCodes.Forbidden] = ("Доступ запрещён", "Недостаточно прав для выполнения операции."),
        [ApiProblemCodes.Conflict] = ("Конфликт состояния", "Операция конфликтует с текущим состоянием сервера."),
        [ApiProblemCodes.RateLimited] = ("Слишком много запросов", "Подождите немного и попробуйте ещё раз."),
        [ApiProblemCodes.ServerError] = ("Внутренняя ошибка сервера", "Не удалось выполнить операцию. Попробуйте ещё раз чуть позже."),
        [ApiProblemCodes.ServerUnavailable] = ("Сервер временно недоступен", "Попробуйте ещё раз чуть позже."),
        [ApiProblemCodes.UnsupportedMediaType] = ("Неподдерживаемый формат", "Формат данных не поддерживается сервером."),
        [ApiProblemCodes.PayloadTooLarge] = ("Слишком большой запрос", "Размер запроса превышает допустимый лимит."),
        [ApiProblemCodes.ChannelAlreadyExists] = ("Канал уже существует", "Канал с таким именем уже есть на сервере."),
        [ApiProblemCodes.ChannelNotFound] = ("Канал не найден", "Возможно, канал уже удалён."),
        [ApiProblemCodes.DeviceBusy] = ("Устройство занято", "Устройство уже используется другим каналом."),
        [ApiProblemCodes.DeviceNotFound] = ("Устройство не найдено", "Устройство не подключено к серверу."),
        [ApiProblemCodes.DeviceTimeout] = ("Устройство не ответило", "Устройство не ответило вовремя. Попробуйте ещё раз."),
        [ApiProblemCodes.MediaStorageUnavailable] = ("Хранилище недоступно", "Не удалось открыть медиатеку: база данных хранилища недоступна."),
        [ApiProblemCodes.StorageLimitExceeded] = ("Недостаточно места", "В хранилище недостаточно свободного места для файла."),
        [ApiProblemCodes.FileTooLarge] = ("Файл слишком большой", "Размер файла превышает допустимый лимит сервера."),
        [ApiProblemCodes.EmptyFile] = ("Пустой файл", "Выбранный файл пуст."),
        [ApiProblemCodes.UnsupportedMediaFile] = ("Неподдерживаемый файл", "Файл не распознан как медиафайл."),
        [ApiProblemCodes.UploadFailed] = ("Не удалось сохранить файл", "Сервер не смог сохранить файл."),
        [ApiProblemCodes.UploadNotFound] = ("Загрузка не найдена", "Сессия загрузки не найдена или уже завершена."),
        [ApiProblemCodes.UploadChunkMismatch] = ("Нарушен порядок загрузки", "Часть файла пришла не в том порядке. Попробуйте загрузить файл ещё раз."),
        [ApiProblemCodes.FileInUse] = ("Файл используется", "Файл сейчас используется и не может быть удалён."),
        [ApiProblemCodes.FileNotFound] = ("Файл не найден", "Возможно, файл уже удалён из медиатеки."),
    };

    public static (string? Title, string? Message) Find(string code) =>
        Known.TryGetValue(code, out var text) ? text : (null, null);

    public static string ForStatus(HttpStatusCode statusCode) => (int)statusCode switch
    {
        400 => "Некорректный запрос",
        401 => "Требуется авторизация",
        403 => "Доступ запрещён",
        404 => "Не найдено",
        409 => "Конфликт состояния",
        413 => "Слишком большой запрос",
        415 => "Неподдерживаемый формат",
        429 => "Слишком много запросов",
        502 or 503 or 504 => "Сервер временно недоступен",
        >= 500 => "Внутренняя ошибка сервера",
        _ => "Ошибка запроса",
    };

    public static string? ForViolation(ProblemViolation violation)
    {
        var parameters = violation.Params;
        return violation.Code switch
        {
            ApiProblemCodes.Required => "Поле обязательно для заполнения.",
            ApiProblemCodes.TooLong => parameters is not null && parameters.TryGetValue("max", out var max)
                ? $"Длина не должна превышать {Value(max)} символов."
                : "Слишком длинное значение.",
            ApiProblemCodes.TooShort => parameters is not null && parameters.TryGetValue("min", out var min)
                ? $"Длина должна быть не меньше {Value(min)} символов."
                : "Слишком короткое значение.",
            ApiProblemCodes.OutOfRange => parameters is not null
                                           && parameters.TryGetValue("min", out var lower)
                                           && parameters.TryGetValue("max", out var upper)
                ? $"Значение должно быть от {Value(lower)} до {Value(upper)}."
                : "Значение вне допустимого диапазона.",
            ApiProblemCodes.InvalidFormat => "Неверный формат значения.",
            ApiProblemCodes.UnsupportedValue => "Недопустимое значение.",
            _ => null,
        };
    }

    private static string Value(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString() ?? "",
        JsonValueKind.Number => element.GetRawText(),
        JsonValueKind.True => "да",
        JsonValueKind.False => "нет",
        _ => element.GetRawText(),
    };
}
