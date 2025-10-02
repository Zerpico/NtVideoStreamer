using NtStreamer.App.Helpers;

namespace NtStreamer.App.Commands;

public class VersionCommand : Command
{
    internal override string Name => "version";
    internal override string Description => "Print the current executable version";
    internal override Task RunAsync(string[] argumentsCommand, TextWriter cout, TextWriter _)
    {
        cout.WriteLine(ProgramInfo.Version);
        return Task.CompletedTask;
    }
}