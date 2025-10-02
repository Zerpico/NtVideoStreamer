using Mono.Options;

namespace NtStreamer.App.Commands;

public abstract class Command
{
    internal abstract string Name { get; }
    internal abstract string Description { get; }
    public bool HasArgs => Options.Any();
    protected virtual OptionSet Options { get; } = new();

    internal abstract Task RunAsync(string[] argumentsCommand, TextWriter cout, TextWriter err);
    public virtual void PrintUsage(TextWriter cout)
    {
        cout.WriteLine("Name:");
        Printing.Define("  " + Name, Description, 13, cout);
        cout.WriteLine();
        cout.WriteLine("Usage:");
        var argumentLineHelp = !HasArgs ? string.Empty : "[arguments...]";
        cout.WriteLine($"  NtStreamer {Name} [command options] {argumentLineHelp} ");
        cout.WriteLine();

        if (Options.Any())
        {
            cout.WriteLine("Arguments:");
            Options.WriteOptionDescriptions(cout);
        }
    }
}