namespace NtStreamer.App.Commands;

/// <summary>
/// Ошибка использования командной строки (неизвестный аргумент, неизвестная команда и т.п.).
/// Обрабатывается <see cref="CommandLineHost"/> без вывода стека исключения.
/// </summary>
internal sealed class CommandUsageException : Exception
{
    public CommandUsageException(string message) : base(message)
    {
    }

    public CommandUsageException(string message, Exception innerException) : base(message, innerException)
    {
    }
}
