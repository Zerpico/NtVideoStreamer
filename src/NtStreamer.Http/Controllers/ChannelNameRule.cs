namespace NtStreamer.Http.Controllers;

/// <summary>
/// Имя канала, которое задают через API: оно попадает в адреса всех протоколов
/// (<c>rtsp://host/{name}</c>, <c>/hls/{name}/...</c>), поэтому только латиница, цифры, «-» и «_».
/// Каналы со старыми именами продолжают работать: правило спрашивается, только когда имя задают или меняют.
/// </summary>
internal static class ChannelNameRule
{
    internal const int MaxLength = 64;

    // Заняты маршрутами веб-клиента: /channels/new, /channels/edit/{path}.
    private static readonly string[] Reserved = ["new", "edit"];

    /// <summary>Причина, по которой имя не подходит, либо null.</summary>
    internal static string? Validate(string name)
    {
        if (name.Length is 0 or > MaxLength || !name.All(IsAllowed))
            return $"имя канала - только латинские буквы, цифры, «-» и «_», от 1 до {MaxLength} символов.";
        if (Reserved.Any(reserved => reserved.Equals(name, StringComparison.OrdinalIgnoreCase)))
            return "это имя зарезервировано, выберите другое.";
        return null;
    }

    private static bool IsAllowed(char c) => char.IsAsciiLetterOrDigit(c) || c is '-' or '_';
}
