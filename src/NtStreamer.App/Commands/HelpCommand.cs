using NtStreamer.App.Helpers;

namespace NtStreamer.App.Commands;

public class HelpCommand : Command
{
    private readonly Func<IReadOnlyList<Command>> _availableCommands;

    internal override string Name => "help";
    internal override string Description => "Show help for commands";
    internal override IReadOnlyList<string> Aliases => ["--help"];

    public HelpCommand(Func<IReadOnlyList<Command>> availableCommands)
    {
        _availableCommands = availableCommands;
    }

    internal override Task RunAsync(string[] argumentsCommand, TextWriter cout, TextWriter error)
    {
        if (argumentsCommand.Length != 0)
        {
            var topLevelCommandName = argumentsCommand[0].ToLowerInvariant();
            var topLevelCommand =
                _availableCommands().FirstOrDefault(c => c.Name == topLevelCommandName);

            if (topLevelCommand != null)
            {
                topLevelCommand.PrintUsage(cout);
                return Task.CompletedTask;
            }

            throw new CommandUsageException(
                $"Command '{argumentsCommand[0]}' not found. " +
                $"Type `{ProgramInfo.Name} help` for available commands");
        }

        PrintUsage(Console.Out);
        return Task.CompletedTask;
    }

    public override void PrintUsage(TextWriter output)
    {
        output.WriteLine($"Usage: {ProgramInfo.Name} <command> [<args>]");
        output.WriteLine();
        output.WriteLine("Available commands are:");

        var commands = _availableCommands();
        int termColumnWidth = commands.Count == 0
            ? 13
            : commands.Max(c => ("  " + c.DisplayName).Length) + 1;

        foreach (var item in commands)
        {
            Printing.Define("  " + item.DisplayName, item.Description, termColumnWidth, output);
        }

        output.WriteLine();
        output.WriteLine("Type `" + ProgramInfo.Name + " help <command>` for detailed help");
        output.WriteLine("Application is launched by default with `run` command");
    }
}
