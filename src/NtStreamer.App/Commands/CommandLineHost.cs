using NtStreamer.App.Helpers;

namespace NtStreamer.App.Commands;

internal class CommandLineHost
{
    private readonly Func<string[], Task> _runServerFunc;
    private readonly Dictionary<string, Command> _commands;

    public CommandLineHost(Func<string[], Task> runServer)
    {
        _runServerFunc = runServer;
        _commands = new Dictionary<string, Command>(StringComparer.OrdinalIgnoreCase);

        // --- Регистрация команд ---
        RegisterCommand(new RunCommand(runServer));
        RegisterCommand(new VersionCommand());
        RegisterCommand(new HelpCommand(_commands.Values.ToList()));
        // Добавьте другие команды здесь
    }

    // Метод для регистрации команд
    private void RegisterCommand(Command command)
    {
        if (!_commands.TryAdd(command.Name, command))
        {
            throw new InvalidOperationException($"Command with name '{command.Name}' already registered.");
        }
    }

    // Метод для запуска парсинга и выполнения
    public async Task<int> RunAsync(string[] args)
    {
        string[] commandArgs = args;
        Command? commandToExecute = null;

        // --- Определение команды для выполнения ---
        if (args.Length > 0 && !args[0].StartsWith("-"))        
        {
            _commands.TryGetValue(args[0], out var cmd);
            commandToExecute = cmd;
            commandArgs = args.Skip(1).ToArray();
        }
        else
        {
            commandToExecute = _commands.Single(s => s.Value is RunCommand).Value;
        }

        if (commandToExecute == null)
        {
            WriteErrorUsage(args[0]);
            return -1;
        }

        // --- Выполнение команды ---
        try
        {
            WriteBanner();
            await commandToExecute.RunAsync(commandArgs ?? [], Console.Out, Console.Error);
            return 0;
        }
        catch (Exception ex)
        {
            await Console.Error.WriteLineAsync($"An unhandled error occurred: {ex}");
            return -1; 
        }
    }

    private static void WriteErrorUsage(string commandName)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.Error.Write("Error: ");
        Console.ResetColor();
        Console.Error.WriteLine($"Unrecognized command '{commandName}'");
        Console.Error.WriteLine($"Type `{ProgramInfo.Name} help` for available commands");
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