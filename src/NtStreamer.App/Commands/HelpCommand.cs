using NtStreamer.App.Helpers;

namespace NtStreamer.App.Commands;

public class HelpCommand : Command
{
    private readonly IReadOnlyList<Command> _availableCommands;

    internal override string Name => "help";
    internal override string Description => "Show help for commands";

    public HelpCommand(IReadOnlyList<Command> availableCommands)
    {
        _availableCommands = availableCommands;
    }

    internal override Task RunAsync(string[] argumentsCommand, TextWriter cout, TextWriter error)
    {
        if (argumentsCommand.Length != 0)
        {
            var topLevelCommandName = argumentsCommand[0].ToLowerInvariant();
            var topLevelCommand =
                _availableCommands.FirstOrDefault(c => c.Name == topLevelCommandName);

            if (topLevelCommand != null)
            {
                topLevelCommand.PrintUsage(cout);
                return Task.FromResult(0);
            }

            error.WriteLine($"Command {topLevelCommandName} not found");
            return Task.FromException(new ArgumentException(topLevelCommandName));
        }

        PrintUsage(Console.Out);
        return Task.CompletedTask;
    }


    public override void PrintUsage(TextWriter output)
    {
        output.WriteLine($"Usage: {ProgramInfo.Name} <command> [<args>]");
        output.WriteLine();
        output.WriteLine("Available commands are:");
        HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in _availableCommands)
        {
            Printing.Define("  " + item.Name, item.Description, 13, output);
        }

        output.WriteLine();
        output.WriteLine("Type `" + ProgramInfo.Name + " help <command>` for detailed help");
        output.WriteLine("Application is launched by default with `run` command");
    }
}