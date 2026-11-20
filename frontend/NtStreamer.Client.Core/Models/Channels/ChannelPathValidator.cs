namespace NtStreamer.Client.Core.Models.Channels;

/// <summary>
/// Проверка имени (пути) канала - единственного обязательного поля, по которому канал узнают все.
/// <para>
/// Сервер нормализует путь (<see cref="Normalize"/>) и сравнивает существующие каналы без учёта
/// регистра, поэтому дубликат <c>Test</c> и <c>test</c> - один и тот же канал. Имена
/// <see cref="Reserved"/> заняты служебными маршрутами фронтенда: канал с таким именем перекрыл бы
/// открытие мастера.
/// </para>
/// </summary>
public static class ChannelPathValidator
{
    /// <summary>Предельная длина имени: оно попадает в URL, заголовок карточки и имя SDP-сессии.</summary>
    public const int MaxLength = 64;

    /// <summary>Имена, по которым открывается мастер создания и правки.</summary>
    public static readonly string[] Reserved = ["new", "edit"];

    /// <summary>Символы, недопустимые в имени: разделители пути и запрещённые в файлах/URL.</summary>
    public static readonly char[] ForbiddenChars = ['/', '\\', ':', '*', '?', '"', '<', '>', '|'];

    private const string FallbackName = "channel";

    /// <summary>
    /// Приведение имени к тому виду, которое сохранит сервер: обрамляющие пробелы и слеши убираются.
    /// Повторяет <c>SourceConfig.NormalizePath</c> на сервере - расхождение здесь означало бы, что
    /// клиент проверяет одно имя, а сервер сохраняет другое.
    /// </summary>
    public static string Normalize(string? path)
    {
        return (path ?? string.Empty).Trim().Trim('/').Trim('\\');
    }

    /// <summary>
    /// Проверяет имя и возвращает приведённое к серверному виду. Ошибка - готовая подпись под поле
    /// ввода; первая же найденная проблема, чтобы не показывать пользователю список претензий.
    /// </summary>
    public static bool TryValidate(string? raw, out string path, out string? error)
    {
        path = Normalize(raw);

        if (path.Length == 0)
        {
            error = "Укажите имя канала.";
            return false;
        }

        if (path.IndexOfAny(ForbiddenChars) >= 0)
        {
            error = $"Имя не должно содержать {string.Join(' ', ForbiddenChars)}";
            return false;
        }

        if (path.Any(char.IsControl))
        {
            error = "Имя содержит недопустимые управляющие символы.";
            return false;
        }

        if (path.All(c => c == '.'))
        {
            error = "Имя не может состоять только из точек.";
            return false;
        }

        if (path.Length > MaxLength)
        {
            error = $"Имя длиннее {MaxLength} символов.";
            return false;
        }

        if (IsReserved(path))
        {
            error = $"«{path}» занято служебной страницей, выберите другое имя.";
            return false;
        }

        error = null;
        return true;
    }

    /// <summary>Занято ли имя служебным маршрутом фронтенда (без учёта регистра, как на сервере).</summary>
    public static bool IsReserved(string? path)
    {
        string normalized = Normalize(path);
        return normalized.Length > 0 && Array.Exists(Reserved, r => string.Equals(r, normalized, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Есть ли уже канал с таким именем. Сравнение без учёта регистра повторяет серверную проверку,
    /// а <paramref name="exceptPath"/> исключает правимый канал из проверки на самого себя.
    /// </summary>
    public static bool IsTaken(string path, IEnumerable<string> existingPaths, string? exceptPath = null)
    {
        foreach (string existing in existingPaths)
        {
            if (exceptPath is not null && existing.Equals(exceptPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (existing.Equals(path, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Имя канала по имени файла: без расширения, с заменой недопустимых символов на «-».
    /// Возвращает уже приведённое <see cref="Normalize"/> значение, пригодное для проверки.
    /// </summary>
    public static string Suggest(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return string.Empty;
        }

        string withoutExtension = Path.GetFileNameWithoutExtension(fileName);
        if (string.IsNullOrWhiteSpace(withoutExtension))
        {
            withoutExtension = fileName;
        }

        var buffer = new System.Text.StringBuilder(withoutExtension.Length + 1);
        foreach (char c in withoutExtension)
        {
            buffer.Append(Array.IndexOf(ForbiddenChars, c) >= 0 || char.IsControl(c) ? '-' : c);
        }

        string suggestion = Normalize(buffer.ToString()).Trim('.', ' ');

        if (suggestion.Length == 0)
        {
            suggestion = FallbackName;
        }
        else if (suggestion.Length > MaxLength)
        {
            suggestion = suggestion[..MaxLength].Trim('.', '-');
        }

        if (suggestion.Length == 0)
        {
            suggestion = FallbackName;
        }
        else if (IsReserved(suggestion))
        {
            suggestion = $"{FallbackName}-{suggestion}";
        }

        return suggestion;
    }
}
