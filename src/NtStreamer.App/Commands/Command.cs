using Mono.Options;

namespace NtStreamer.App.Commands;

public abstract class Command
{
    internal virtual bool IsShowBanner => true;
    internal abstract string Name { get; }
    internal abstract string Description { get; }
    internal virtual IReadOnlyList<string> Aliases => Array.Empty<string>();
    internal string DisplayName => Aliases.Count == 0 ? Name : $"{Name}, {string.Join(", ", Aliases)}";
    public bool HasArgs => Options.Any();
    protected virtual OptionSet Options { get; } = new();

    internal abstract Task RunAsync(string[] argumentsCommand, TextWriter cout, TextWriter err);
    public virtual void PrintUsage(TextWriter cout)
    {
        cout.WriteLine("Name:");
        Printing.Define("  " + DisplayName, Description, ("  " + DisplayName).Length + 1, cout);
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