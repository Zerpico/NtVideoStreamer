using System.Runtime.InteropServices;
using NtStreamer.Client.Shared.Services;

namespace NtStreamer.Client.Desktop.Services;

public class FormFactor : IFormFactor
{
    public string GetFormFactor() => "Desktop";

    public string GetPlatform() => RuntimeInformation.OSDescription;
}
