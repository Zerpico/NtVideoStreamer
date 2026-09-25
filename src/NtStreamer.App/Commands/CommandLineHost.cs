using NtStreamer.App.Helpers;

namespace NtStreamer.App.Commands;

internal class CommandLineHost
{
    private readonly Func<string[], Task> _runServerFunc;
    private readonly Dictionary<string, Command> _commands;
    private readonly Dictionary<string, Command> _commandIndex;
    private readonly RunCommand _defaultCommand;

    public CommandLineHost(Func<string[], Task> runServer)
    {
        _runServerFunc = runServer;
        _commands = new Dictionary<string, Command>(StringComparer.OrdinalIgnoreCase);
        _commandIndex = new Dictionary<string, Command>(StringComparer.OrdinalIgnoreCase);

        // Регистрация команд
        _defaultCommand = new RunCommand(runServer);
        RegisterCommand(_defaultCommand);
        RegisterCommand(new VersionCommand());
        RegisterCommand(new HelpCommand(() => _commands.Values.ToList()));
    }

    private void RegisterCommand(Command command)
    {
        if (!_commands.TryAdd(command.Name, command))
        {
            throw new InvalidOperationException($"Command with name '{command.Name}' already registered.");
        }

        RegisterAlias(command.Name, command);
        foreach (string alias in command.Aliases)
        {
            RegisterAlias(alias, command);
        }
    }

    private void RegisterAlias(string alias, Command command)
    {
        if (!_commandIndex.TryAdd(alias, command))
        {
            throw new InvalidOperationException($"Command name or alias '{alias}' already registered.");
        }
    }

    public async Task<int> RunAsync(string[] args)
    {
        string[] commandArgs = args;
        Command? commandToExecute = null;
        bool explicitInvocation = false;

        if (args.Length > 0)
        {
            string token = args[0];

            if (token.StartsWith("-"))
            {
                // Флаги известных команд (--help, --version, --run) выполняются как команды.
                // Любой другой флаг (например -c/--config) целиком уходит в run-команду.
                if (_commandIndex.TryGetValue(token, out var optionCommand))
                {
                    commandToExecute = optionCommand;
                    commandArgs = args.Skip(1).ToArray();
                    explicitInvocation = true;
                }
                else
                {
                    commandToExecute = _defaultCommand;
                }
            }
            else if (_commandIndex.TryGetValue(token, out var namedCommand))
            {
                commandToExecute = namedCommand;
                commandArgs = args.Skip(1).ToArray();
                explicitInvocation = true;
            }
        }
        else
        {
            commandToExecute = _defaultCommand;
        }

        // Явный run проверяет аргументы, неявный — пробрасывает системные флаги инструментов .NET.
        _defaultCommand.ValidateArguments = explicitInvocation;

        if (commandToExecute == null)
        {
            WriteErrorUsage(args[0]);
            return -1;
        }

        try
        {
            if (commandToExecute.IsShowBanner)
            {
                WriteBanner();
            }

            await commandToExecute.RunAsync(commandArgs ?? [], Console.Out, Console.Error);
            return 0;
        }
        catch (CommandUsageException ex)
        {
            WriteError(ex.Message);
            return -1;
        }
        catch (Exception ex)
        {
            await Console.Error.WriteLineAsync($"An unhandled error occurred: {ex}");
            return -1;
        }
    }

    private static void WriteErrorUsage(string commandName)
    {
        WriteError($"Unrecognized command '{commandName}'");
        Console.Error.WriteLine($"Type `{ProgramInfo.Name} help` for available commands");
    }

    private static void WriteError(string message)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.Error.Write("Error: ");
        Console.ResetColor();
        Console.Error.WriteLine(message);
    }
    private static void WriteBanner()
    {
        WriteRepeat("──", 4);
        Console.ForegroundColor = ConsoleColor.White;
        WriteRepeat($"  {ProgramInfo.Name} ");
        Console.ForegroundColor = ConsoleColor.DarkCyan;
        WriteRepeat("♦");
        Console.ForegroundColor = ConsoleColor.White;
        Console.ResetColor();
        WriteRepeat($" © {ProgramInfo.BuildTimestamp.Year} by hudaev@domination.one ");
        WriteRepeat("──", 4);
        Console.WriteLine();
    }

    private static void WriteRepeat(string s, int repeats = 1)
    {
        Enumerable.Range(1, repeats).ToList().ForEach(_ => Console.Write(s));
    }
}