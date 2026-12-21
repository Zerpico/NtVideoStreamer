using System.Text;

namespace NtStreamer.Client.Shared.ViewModels;

/// <summary>
/// Имя нового канала в мастере: проверка и подсказка. Имя попадает в адреса всех протоколов,
/// поэтому только латиница, цифры, «-» и «_».
/// </summary>
public static class ChannelPathRules
{
    public const int MaxLength = 64;

    // Заняты маршрутами веб-клиента: /channels/new, /channels/edit/{path}.
    private static readonly string[] Reserved = ["new", "edit"];

    /// <summary>Текст ошибки для пользователя либо null, если имя подходит.</summary>
    public static string? Validate(string path)
    {
        if (path.Length == 0)
            return "Укажите имя канала.";
        if (path.Length > MaxLength || !path.All(IsAllowed))
            return $"Имя канала: только латинские буквы, цифры, «-» и «_», до {MaxLength} символов.";
        if (IsReserved(path))
            return "Это имя зарезервировано. Выберите другое.";
        return null;
    }

    /// <summary>Имя для канала с камеры: <c>cam1</c>, <c>cam2</c>, … - первое свободное.</summary>
    public static string ForDevice(IReadOnlySet<string> existing) => NextNumbered("cam", existing);

    /// <summary>
    /// Имя для канала из файла: имя файла латиницей (<c>Отпуск 2024.mp4</c> → <c>otpusk-2024</c>).
    /// Ничего не осталось - <c>video1</c>, <c>video2</c>, …; имя занято - <c>-2</c>, <c>-3</c>, ….
    /// </summary>
    public static string ForFile(string filename, IReadOnlySet<string> existing)
    {
        var name = Slugify(Path.GetFileNameWithoutExtension(filename));
        if (name.Length == 0)
            return NextNumbered("video", existing);
        if (!IsTaken(name, existing))
            return name;

        for (var n = 2; ; n++)
        {
            var suffix = "-" + n;
            var candidate = name[..Math.Min(name.Length, MaxLength - suffix.Length)].TrimEnd('-', '_') + suffix;
            if (!IsTaken(candidate, existing))
                return candidate;
        }
    }

    /// <summary>Строчная латиница, цифры, «-» и «_»; кириллица транслитерируется, остальное - «-».</summary>
    public static string Slugify(string text)
    {
        var builder = new StringBuilder(text.Length);
        foreach (var c in text.ToLowerInvariant())
        {
            var part = IsAllowed(c) ? c.ToString() : Transliterate(c) ?? "-";
            foreach (var p in part)
            {
                if (p == '-' && (builder.Length == 0 || builder[^1] == '-'))
                    continue;
                builder.Append(p);
            }
        }

        var result = builder.ToString().TrimEnd('-');
        return result.Length > MaxLength ? result[..MaxLength].TrimEnd('-') : result;
    }

    private static bool IsAllowed(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';

    private static bool IsReserved(string path) =>
        Reserved.Any(reserved => reserved.Equals(path, StringComparison.OrdinalIgnoreCase));

    private static bool IsTaken(string path, IReadOnlySet<string> existing) =>
        IsReserved(path) || existing.Contains(path);

    private static string NextNumbered(string prefix, IReadOnlySet<string> existing)
    {
        for (var n = 1; ; n++)
        {
            var candidate = prefix + n;
            if (!IsTaken(candidate, existing))
                return candidate;
        }
    }

    private static string? Transliterate(char c) => c switch
    {
        'а' => "a", 'б' => "b", 'в' => "v", 'г' => "g", 'д' => "d", 'е' => "e", 'ё' => "e",
        'ж' => "zh", 'з' => "z", 'и' => "i", 'й' => "y", 'к' => "k", 'л' => "l", 'м' => "m",
        'н' => "n", 'о' => "o", 'п' => "p", 'р' => "r", 'с' => "s", 'т' => "t", 'у' => "u",
        'ф' => "f", 'х' => "kh", 'ц' => "ts", 'ч' => "ch", 'ш' => "sh", 'щ' => "shch",
        'ъ' => "", 'ы' => "y", 'ь' => "", 'э' => "e", 'ю' => "yu", 'я' => "ya",
        'і' => "i", 'ї' => "yi", 'є' => "ye", 'ґ' => "g",
        _ => null
    };
}
