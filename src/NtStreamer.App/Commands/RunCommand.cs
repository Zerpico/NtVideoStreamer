using Mono.Options;
using NtStreamer.App.Helpers;

namespace NtStreamer.App.Commands;

public class RunCommand : Command
{
    internal override string Name => "run";
    internal override string Description => "Run the server process";
    internal override IReadOnlyList<string> Aliases => ["--run"];

    protected override OptionSet Options => new()
    {
        { "c|config=", "Config file path [$APP_CONFIG_FILE]", v => _configFilePath = v }
    };

    /// <summary>
    /// Строгая проверка аргументов. Включается только при явном вызове команды (run/--run).
    /// При неявном запуске (.NET tooling: OpenAPI, EF migrations и т.п.) системные аргументы
    /// пробрасываются в сервер без проверки.
    /// </summary>
    internal bool ValidateArguments { get; set; } = true;

    private string _configFilePath = string.Empty;

    private readonly Func<string[], Task> _runServerFunc;

    public RunCommand(Func<string[], Task> runServerFunc)
    {
        _runServerFunc = runServerFunc;
    }

    internal override async Task RunAsync(string[] argumentsCommand, TextWriter cout, TextWriter err)
    {
        List<string> leftArguments;
        try
        {
            leftArguments = Options.Parse(argumentsCommand ?? Array.Empty<string>());
        }
        catch (OptionException ex)
        {
            throw new CommandUsageException(
                $"Invalid argument for '{Name}': {ex.Message.TrimEnd('.')}. " +
                $"Type `{ProgramInfo.Name} help {Name}` for usage", ex);
        }

        // При явном run допускаются только известные опции, лишние аргументы - ошибка.
        // При неявном запуске лишние аргументы - это системные флаги инструментов .NET.
        if (ValidateArguments && leftArguments.Count > 0)
        {
            throw new CommandUsageException(
                $"Unknown argument(s) for '{Name}': {string.Join(", ", leftArguments)}. " +
                $"Type `{ProgramInfo.Name} help {Name}` for usage");
        }

        if (!string.IsNullOrEmpty(_configFilePath))
        {
            Environment.SetEnvironmentVariable("APP_CONFIG_FILE", _configFilePath, EnvironmentVariableTarget.Process);
        }

        await _runServerFunc(leftArguments.ToArray());
    }
}
