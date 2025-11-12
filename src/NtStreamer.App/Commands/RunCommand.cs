using Mono.Options;

namespace NtStreamer.App.Commands;

public class RunCommand : Command
{
    internal override string Name => "run";
    internal override string Description => "Run the server process";

    protected override OptionSet Options => new OptionSet
    {
        { "c|config=", "Config file path [$APP_CONFIG_FILE]", v => _configFilePath = v }
    };

    private string _configFilePath = string.Empty;

    private readonly Func<string[], Task> _runServerFunc;
    public RunCommand(Func<string[], Task> runServerFunc)
    {
        _runServerFunc = runServerFunc;

    }
    internal override async Task RunAsync(string[] argumentsCommand, TextWriter cout, TextWriter err)
    {
        var leftArguments = Options.Parse(argumentsCommand ?? Array.Empty<string>());
        if (!string.IsNullOrEmpty(_configFilePath))
            Environment.SetEnvironmentVariable("APP_CONFIG_FILE", _configFilePath, EnvironmentVariableTarget.Process);
        await _runServerFunc(leftArguments.ToArray());
    }
}