using NtStreamer.App.Helpers;

namespace NtStreamer.App.Commands;

public class VersionCommand : Command
{
    internal override bool IsShowBanner => false;
    internal override string Name => "version";
    internal override string Description => "Print the current executable version";
    internal override IReadOnlyList<string> Aliases => ["--version"];
    internal override Task RunAsync(string[] argumentsCommand, TextWriter cout, TextWriter _)
    {
        cout.WriteLine(ProgramInfo.Version);
        return Task.CompletedTask;
    }
}